using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DCL.Surgery
{
    // Synthetic B-mode image from the scene's organ meshes (ultrasound guide), made the way convolutional ray-tracing simulators make it
    // (Burger et al. 2013, IEEE TMI 32:609; Salehi et al. 2015, MICCAI): every scan line is raycast through a private physics scene
    // holding the organ surfaces. Along the line each tissue has an acoustic impedance and attenuation (literature values for soft tissue,
    // fat, blood, bone and gas), so interfaces reflect ((Z2-Z1)/(Z2+Z1), strongest when the beam meets them square on), gas and bone
    // shadow, and fluid shows posterior enhancement against soft-tissue time-gain compensation. Tissue-fixed random scatterers
    // (brightness mu0, density mu1, spread sigma0) are convolved coherently with an axial x lateral Gaussian point-spread function whose
    // lateral width grows away from the focus, and the envelope is log-compressed over a 66 dB dynamic range, which gives real speckle.
    // Relative organ brightness follows the small-animal teaching order (renal medulla < cortex <= liver < spleen; fat bright).
    // Educational approximation: brightness and layer values are display choices, clinicalValidation=false.
    public sealed class UltrasoundScanner : IDisposable
    {
        public enum Organ : byte { Air, Wall, Liver, Spleen, Lesion, Kidney, Stomach, Bowel, Artery, Vein, Bone }
        public static readonly string[] Names = { "", "복벽", "간", "비장", "비장 종괴(가상 병변)", "신장", "위(장기)", "장", "동맥", "정맥", "뼈" };
        public static readonly Color32[] Colours = {
            new Color32(0,0,0,0), new Color32(230,190,120,255), new Color32(190,70,60,255), new Color32(150,60,190,255), new Color32(255,220,40,255),
            new Color32(60,200,120,255), new Color32(255,140,60,255), new Color32(80,170,255,255), new Color32(255,60,80,255), new Color32(60,90,255,255), new Color32(240,240,240,255) };
        // Inner organs win over the ones they sit in (a vessel inside the liver, the lesion inside the spleen).
        static readonly Organ[] Priority = { Organ.Bone, Organ.Lesion, Organ.Artery, Organ.Vein, Organ.Kidney, Organ.Spleen, Organ.Liver, Organ.Stomach, Organ.Bowel };

        // Probe types differ in footprint, image shape, frequency (resolution against depth) and speckle size.
        public sealed class Probe
        {
            public string name, use; public bool linear; public float radius, halfAngle, width, megahertz, minDepth, maxDepth, defaultDepth;
            public float Wavelength => 1540f / (megahertz * 1e6f);       // metres, soft tissue
        }
        public static readonly Probe[] Probes = {
            new Probe{name="마이크로컨벡스",use="소동물 복부 기본 · 7 MHz",radius=0.010f,halfAngle=35*Mathf.Deg2Rad,megahertz=7,minDepth=0.03f,maxDepth=0.12f,defaultDepth=0.07f},
            new Probe{name="리니어",use="얕은 구조 · 고해상도 · 12 MHz",linear=true,width=0.038f,megahertz=12,minDepth=0.02f,maxDepth=0.06f,defaultDepth=0.04f},
            new Probe{name="컨벡스",use="큰 개 · 깊은 복부 · 4 MHz",radius=0.040f,halfAngle=30*Mathf.Deg2Rad,megahertz=4,minDepth=0.06f,maxDepth=0.20f,defaultDepth=0.12f},
            new Probe{name="위상배열",use="작은 창 · 심장 · 3 MHz",radius=0.0015f,halfAngle=40*Mathf.Deg2Rad,megahertz=3,minDepth=0.06f,maxDepth=0.20f,defaultDepth=0.12f},
        };

        public const int Lines = 256, Samples = 400, Width = 420, Height = 380;
        public readonly byte[] Label = new byte[Lines * Samples];
        readonly float[] echo = new float[Lines * Samples], re = new float[Lines * Samples], im = new float[Lines * Samples], tmpRe = new float[Lines * Samples], tmpIm = new float[Lines * Samples];
        public float Focus => 0.6f * Depth;                             // transmit focus depth, metres below the face
        readonly float[] lutLine = new float[Width * Height], lutSample = new float[Width * Height];
        public readonly Color32[] Pixels = new Color32[Width * Height];
        public readonly int[] Area = new int[Names.Length];
        public readonly Vector2[] Centre = new Vector2[Names.Length];   // image pixels from the top-left, per organ
        public Probe Type { get; private set; } = Probes[0];
        public float Depth { get; private set; } = Probes[0].defaultDepth;
        public float MetresPerPixel { get; private set; }
        public float TopY { get; private set; }                         // image row 0 in metres along the beam from the image origin
        public double LastScanMs { get; private set; }
        public int FrontHits, BackHits;
        // Lines traced again because they missed or doubled a surface, and lines that still differ from both neighbours after that (all scans so far).
        public int StrayLines, StrayLeft;
        readonly Scene scene; readonly PhysicsScene physics; readonly Dictionary<Collider, Organ> organOf = new Dictionary<Collider, Organ>();
        readonly CtVolume ct; readonly Matrix4x4 ctFrame; readonly float liverHu;   // contrast CT inside the organs (null without the volume)
        readonly List<(float at, Organ organ, bool enter, float cos)>[] crossings = new List<(float, Organ, bool, float)>[Lines];
        readonly float[] shown = new float[Lines * Samples]; bool haveShown;   // the previous frame, for persistence
        Vector3 shift;                                                         // breathing: anatomy offset under the probe

        // The scan starts at the CT body surface: the V59 exterior sits up to ~5 cm above it on the ventral abdomen, and the CT organs
        // are placed against the CT body, so measuring from the V59 skin would show a body wall several centimetres thick.
        public float Gap { get; private set; }

        // Skin-fitted scan (user 2026-12-12, "스캔을 피부에 맞춤"): the Pharaoh exterior stands 4-11 cm above the CT body from the mid
        // abdomen to the xiphoid, so with skinHeight given the CT anatomy is stretched column by column (x, z) about the CT body's
        // dorsal floor until its ventral wall meets that exterior. Organs then lie up to about 1.9 times deeper than in the CT:
        // a display choice for a patient whose exterior is not this CT's own. The surgical spleen and its lesion already sit against
        // the exterior and are left alone. Ratio limits 0.4-2.5 and the 3 cm minimum column: display choices.
        const float StretchCell = 0.005f; float[] stretch; int stretchNx, stretchNz; float stretchX0, stretchZ0, floorY;
        readonly List<Mesh> stretchedMeshes = new List<Mesh>();
        float Ratio(float x, float z)
        {
            float u = Mathf.Clamp((x - stretchX0) / StretchCell - 0.5f, 0, stretchNx - 1.001f), v = Mathf.Clamp((z - stretchZ0) / StretchCell - 0.5f, 0, stretchNz - 1.001f);
            int i = (int)u, j = (int)v, k = j * stretchNx + i; float fu = u - i, fv = v - j;
            return Mathf.Lerp(Mathf.Lerp(stretch[k], stretch[k + 1], fu), Mathf.Lerp(stretch[k + stretchNx], stretch[k + stretchNx + 1], fu), fv);
        }
        // CT-placed point to where the skin-fitted scan shows it, and back (identity without the stretch).
        public Vector3 Stretched(Vector3 p) { if (stretch != null) p.y = floorY + (p.y - floorY) * Ratio(p.x, p.z); return p; }
        Vector3 Unstretched(Vector3 p) { if (stretch != null) p.y = floorY + (p.y - floorY) / Ratio(p.x, p.z); return p; }
        void BuildStretch(IEnumerable<(string id, MeshFilter filter)> sources, Func<float, float, float> skinHeight)
        {
            var points = new List<Vector3>();
            foreach (var (id, filter) in sources)
                if (id == "body" && filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable) { var m = filter.transform.localToWorldMatrix; foreach (var v in filter.sharedMesh.vertices) points.Add(m.MultiplyPoint3x4(v)); }
            if (points.Count == 0) { Debug.Log("DCL_US stretch off: no readable CT body"); return; }
            Vector3 min = points[0], max = min; foreach (var p in points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            int nx = Mathf.CeilToInt((max.x - min.x) / StretchCell) + 2, nz = Mathf.CeilToInt((max.z - min.z) / StretchCell) + 2;
            // CT ventral wall per column: the highest body vertex in the cell.
            var wall = new float[nx * nz]; for (int k = 0; k < wall.Length; k++) wall[k] = float.NegativeInfinity;
            foreach (var p in points) { int k = (int)((p.z - min.z) / StretchCell) * nx + (int)((p.x - min.x) / StretchCell); wall[k] = Mathf.Max(wall[k], p.y); }
            var ratio = new float[nx * nz]; var known = new bool[nx * nz]; int measured = 0; float low = float.MaxValue, high = 0;
            for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
            {
                int k = j * nx + i; ratio[k] = 1; float w = wall[k] - min.y, s = skinHeight(min.x + (i + 0.5f) * StretchCell, min.z + (j + 0.5f) * StretchCell) - min.y;
                if (!(w > 0.03f) || !float.IsFinite(s) || !(s > 0.03f)) continue;
                ratio[k] = Mathf.Clamp(s / w, 0.4f, 2.5f); known[k] = true; measured++; low = Mathf.Min(low, ratio[k]); high = Mathf.Max(high, ratio[k]);
            }
            // Columns without both surfaces take their neighbours' ratio, outward from the measured ones; then two 3 x 3 smoothing passes.
            for (bool changed = measured > 0; changed;)
            {
                changed = false; var next = (float[])ratio.Clone(); var nextKnown = (bool[])known.Clone();
                for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i; if (known[k]) continue; float sum = 0; int n = 0;
                    if (i > 0 && known[k - 1]) { sum += ratio[k - 1]; n++; } if (i + 1 < nx && known[k + 1]) { sum += ratio[k + 1]; n++; }
                    if (j > 0 && known[k - nx]) { sum += ratio[k - nx]; n++; } if (j + 1 < nz && known[k + nx]) { sum += ratio[k + nx]; n++; }
                    if (n > 0) { next[k] = sum / n; nextKnown[k] = true; changed = true; }
                }
                ratio = next; known = nextKnown;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                var next = new float[nx * nz];
                for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
                {
                    float sum = 0; int n = 0;
                    for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++) { int qi = i + di, qj = j + dj; if (qi < 0 || qj < 0 || qi >= nx || qj >= nz) continue; sum += ratio[qj * nx + qi]; n++; }
                    next[j * nx + i] = sum / n;
                }
                ratio = next;
            }
            stretchNx = nx; stretchNz = nz; stretchX0 = min.x; stretchZ0 = min.z; floorY = min.y; stretch = ratio;
            Debug.Log("DCL_US stretch on floor=" + floorY.ToString("F3") + " cells=" + nx + "x" + nz + " measured=" + measured + " ratio=" + low.ToString("F2") + ".." + high.ToString("F2"));
        }
        Mesh StretchedMesh(MeshFilter filter)
        {
            var source = filter.sharedMesh; var m = filter.transform.localToWorldMatrix; var v = source.vertices; var t = source.triangles;
            for (int i = 0; i < v.Length; i++) v[i] = Stretched(m.MultiplyPoint3x4(v[i]));
            if (m.determinant < 0) for (int i = 0; i < t.Length; i += 3) (t[i], t[i + 1]) = (t[i + 1], t[i]); // mirrored transform: keep the faces outward
            var mesh = new Mesh { name = source.name + " skin-fitted", indexFormat = v.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.vertices = v; mesh.triangles = t; stretchedMeshes.Add(mesh); return mesh;
        }

        // The organ meshes are flat triangles some millimetres wide. Met by a scan line, each gave one brightness and a corner to the next, so a gut
        // wall was drawn as bright straight pieces with gaps (#212 N38). A line now meets the curved surface those triangles stand for: the direction
        // is blended between the corners, and the point moves onto their tangent planes (Phong tessellation, Boubekeur and Alexa 2008).
        readonly Dictionary<Collider, (Vector3[] v, Vector3[] n, int[] t)> curved = new Dictionary<Collider, (Vector3[], Vector3[], int[])>();
        const float Curve = 0.75f, CurveLimit = 0.002f; // share of the way to the tangent planes; at most this far along the line (m)
        // One job per organ beside the building of the colliders: one after the other they held the opening of the scan for about 0.4 s on Windows (N518).
        readonly List<(Collider c, System.Threading.Tasks.Task<(Vector3[] v, Vector3[] n, int[] t)> job)> curving = new List<(Collider, System.Threading.Tasks.Task<(Vector3[], Vector3[], int[])>)>();
        void Curved(Collider c, Mesh mesh, Matrix4x4 world)
        {
            if (!mesh.isReadable) return; var v = mesh.vertices; var t = mesh.triangles; curving.Add((c, System.Threading.Tasks.Task.Run(() => CurveOf(v, t, world))));
        }
        static (Vector3[] v, Vector3[] n, int[] t) CurveOf(Vector3[] v, int[] t, Matrix4x4 world)
        {
            var sum = new Dictionary<Vector3, Vector3>(v.Length); var n = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++) v[i] = world.MultiplyPoint3x4(v[i]);
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], d = v[t[i + 2]], face = Vector3.Cross(b - a, d - a); // longer for a larger triangle
                for (int j = 0; j < 3; j++) { sum.TryGetValue(v[t[i + j]], out var before); sum[v[t[i + j]]] = before + face; }
            }
            for (int i = 0; i < v.Length; i++) n[i] = sum.TryGetValue(v[i], out var total) ? total.normalized : Vector3.zero;
            return (v, n, t);
        }
        // How squarely the line meets the surface (0 to 1), and how much further along the line the curved surface lies.
        (float cos, float further) Meet(in RaycastHit hit, Vector3 dir)
        {
            float flat = Vector3.Dot(hit.normal, dir); int i = hit.triangleIndex * 3;
            if (!curved.TryGetValue(hit.collider, out var m) || i < 0 || i + 2 >= m.t.Length) return (Mathf.Abs(flat), 0);
            var w = hit.barycentricCoordinate; Vector3 p = hit.point, normal = Vector3.zero, onto = Vector3.zero;
            for (int j = 0; j < 3; j++) { var n = m.n[m.t[i + j]]; normal += w[j] * n; onto -= w[j] * Vector3.Dot(p - m.v[m.t[i + j]], n) * n; }
            float smooth = Vector3.Dot(normal.normalized, dir); if (normal == Vector3.zero) return (Mathf.Abs(flat), 0);
            return (Mathf.Abs(smooth), Mathf.Abs(flat) < 0.2f ? 0 : Mathf.Clamp(Curve * Vector3.Dot(onto, hit.normal) / flat, -CurveLimit, CurveLimit));
        }

        // skinHeight (x, z in world metres, non-finite off the patient): fit the CT anatomy to this exterior (see above); null scans the CT as it is.
        public UltrasoundScanner(IEnumerable<(string id, MeshFilter filter)> sources, Matrix4x4 ctUnfit, Func<float, float, float> skinHeight = null)
        {
            Mesh kidneyMesh = null;
            if (skinHeight != null) BuildStretch(sources, skinHeight);
            scene = SceneManager.CreateScene("Ultrasound organs " + Guid.NewGuid().ToString("N"), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            physics = scene.GetPhysicsScene(); for (int l = 0; l < Lines; l++) crossings[l] = new List<(float, Organ, bool, float)>();
            foreach (var (id, filter) in sources)
            {
                if (filter == null || filter.sharedMesh == null) continue;
                Organ organ = id switch { "body" => Organ.Wall, "liver" => Organ.Liver, "spleen" => Organ.Spleen, "lesion" => Organ.Lesion, "kidneys" => Organ.Kidney, "stomach" => Organ.Stomach, "bowel" => Organ.Bowel, "artery" => Organ.Artery, "vein" => Organ.Vein, "bone" => Organ.Bone, _ => Organ.Air };
                if (organ == Organ.Air) continue;
                var g = new GameObject("Ultrasound " + id); SceneManager.MoveGameObjectToScene(g, scene);
                bool fitted = stretch != null && organ != Organ.Spleen && organ != Organ.Lesion && filter.sharedMesh.isReadable; // fitted meshes are in world metres
                if (!fitted) { g.transform.SetPositionAndRotation(filter.transform.position, filter.transform.rotation); g.transform.localScale = filter.transform.lossyScale; }
                var c = g.AddComponent<MeshCollider>(); c.sharedMesh = fitted ? StretchedMesh(filter) : filter.sharedMesh; organOf[c] = organ;
                if (organ != Organ.Wall) Curved(c, c.sharedMesh, g.transform.localToWorldMatrix);
                if (organ == Organ.Kidney) kidneyMesh = filter.sharedMesh;
                if (organ == Organ.Liver) { ct = CtVolume.Load(); ctFrame = ctUnfit * filter.transform.worldToLocalMatrix; liverHu = ct?.InsideMedian(filter.sharedMesh, ctUnfit) ?? float.NaN; }
            }
            string why = ct == null ? "no volume" : "liverHU=" + liverHu.ToString("F0") + (kidneyMesh != null ? " kidneyHU=" + ct.InsideMedian(kidneyMesh, ctUnfit).ToString("F0") : "");
            if (float.IsNaN(liverHu) || liverHu < 40 || liverHu > 250) ct = null; // frame or volume does not match: keep the mesh-only image
            Debug.Log("DCL_US ct " + (ct != null ? "on " : "off ") + why);
            foreach (var (c, job) in curving) curved[c] = job.Result; curving.Clear();
            SetProbe(0, Probes[0].defaultDepth);
        }
        public void Dispose() { if (scene.IsValid()) SceneManager.UnloadSceneAsync(scene); foreach (var m in stretchedMeshes) UnityEngine.Object.Destroy(m); stretchedMeshes.Clear(); }

        public void SetProbe(int type, float depth)
        {
            haveShown = false; Type = Probes[Mathf.Clamp(type, 0, Probes.Length - 1)]; Depth = Mathf.Clamp(depth, Type.minDepth, Type.maxDepth);
            float r = Type.linear ? 0 : Type.radius, far = r + Depth;
            float halfWidth = Type.linear ? Type.width / 2 : far * Mathf.Sin(Type.halfAngle);
            TopY = Type.linear ? 0 : r * Mathf.Cos(Type.halfAngle);
            MetresPerPixel = Mathf.Max(2 * halfWidth / Width, (far - TopY) / Height);
            for (int j = 0; j < Height; j++) for (int i = 0; i < Width; i++)
            {
                float x = (i + 0.5f - Width / 2f) * MetresPerPixel, y = TopY + (j + 0.5f) * MetresPerPixel, line, sample;
                if (Type.linear) { line = (x / Type.width + 0.5f) * Lines - 0.5f; sample = y / Depth * Samples - 0.5f; }
                else { float range = Mathf.Sqrt(x * x + y * y), angle = Mathf.Atan2(x, y); line = (angle / Type.halfAngle * 0.5f + 0.5f) * Lines - 0.5f; sample = (range - r) / Depth * Samples - 0.5f; }
                bool inside = line >= -0.5f && line <= Lines - 0.5f && sample >= -0.5f && sample <= Samples - 0.5f;
                lutLine[j * Width + i] = inside ? Mathf.Clamp(line, 0, Lines - 1) : -1; lutSample[j * Width + i] = Mathf.Clamp(sample, 0, Samples - 1);
            }
        }

        // Image origin: the virtual apex behind a curved face, or the face centre of a linear probe. beam points into the body,
        // lateral along the footprint (image left to right).
        public Vector3 ImageOrigin(Vector3 contact, Vector3 beam) => contact - beam * (Type.linear ? 0 : Type.radius);
        public Vector3 ImagePoint(Vector3 contact, Vector3 beam, Vector3 lateral, float x, float y) => ImageOrigin(contact, beam) + lateral * x + beam * y;

        // shift: where the organs have moved under the probe (breathing); the body wall stays with the probe and the skin, so the
        // organs slide beneath it. persistence: share of the previous frame kept in this one, as scanners average frames.
        public void Scan(Vector3 contact, Vector3 beam, Vector3 lateral, float gain, Vector3 shift = default, float persistence = 0)
        {
            this.shift = shift; contact += shift;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            bool backfaces = Physics.queriesHitBackfaces; Physics.queriesHitBackfaces = true; FrontHits = BackHits = 0;
            try
            {
                // Gap from the probe face to the CT body surface along the beam (from 8 cm outside, so a CT surface above the face counts too).
                Gap = 0; float above = 0.08f, travelled = 0; var from = contact - beam * above;
                for (int k = 0; k < 32; k++)
                {
                    if (!physics.Raycast(from + beam * travelled, beam, out var hit, 0.2f - travelled, ~0, QueryTriggerInteraction.Ignore)) break;
                    travelled += hit.distance; if (organOf.TryGetValue(hit.collider, out var o) && o == Organ.Wall) { Gap = travelled - above; break; } travelled += 1e-5f;
                }
                contact += beam * Gap;
                for (int l = 0; l < Lines; l++) Trace(l, contact, beam, lateral); // physics queries stay on the main thread
                RepairStrays(contact, beam, lateral);
                Parallel.For(0, Lines, l => ScanLine(l, contact, beam, lateral));
                Beamform(gain, persistence);
            }
            finally { Physics.queriesHitBackfaces = backfaces; }
            LastScanMs = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        (Vector3 from, Vector3 dir) Ray(float l, Vector3 contact, Vector3 beam, Vector3 lateral)
        {
            float t = (l + 0.5f) / Lines;
            Vector3 dir, from;
            if (Type.linear) { dir = beam; from = contact + lateral * ((t - 0.5f) * Type.width); }
            else { float a = (t * 2 - 1) * Type.halfAngle; dir = (Mathf.Cos(a) * beam + Mathf.Sin(a) * lateral).normalized; from = ImageOrigin(contact, beam) + dir * Type.radius; }
            return (from - dir * 0.004f, dir); // start just outside the CT skin
        }
        // A ray along an edge of an organ mesh can miss one surface or meet it twice. Parity then keeps the line inside that organ down to the bottom
        // of the image: a thin straight line in the organ's colour. Such a line ends inside where both neighbours end outside, or the reverse; it
        // is traced again a little to the side. A real narrow structure gives the same answer again and stays.
        void RepairStrays(Vector3 contact, Vector3 beam, Vector3 lateral)
        {
            for (int l = 1; l + 1 < Lines; l++)
            {
                if (!Stray(l)) continue; StrayLines++;
                foreach (float aside in new[] { 0.25f, -0.25f }) { Trace(l, contact, beam, lateral, aside); if (!Stray(l)) break; }
                if (Stray(l)) StrayLeft++;
            }
        }
        bool Stray(int l) { int odd = EndsInside(l), before = EndsInside(l - 1), after = EndsInside(l + 1); return ((odd ^ before) & (odd ^ after)) != 0; }
        int EndsInside(int l) { int bits = 0; foreach (var c in crossings[l]) bits ^= 1 << (int)c.organ; return bits; }
        void Trace(int l, Vector3 contact, Vector3 beam, Vector3 lateral, float aside = 0) // aside: share of the line spacing
        {
            var (from, dir) = Ray(l + aside, contact, beam, lateral); var crossings = this.crossings[l];
            crossings.Clear(); float travelled = 0;
            for (int k = 0; k < 96; k++)
            {
                if (!physics.Raycast(from + dir * travelled, dir, out var hit, Depth + 0.006f - travelled, ~0, QueryTriggerInteraction.Ignore)) break;
                travelled += hit.distance; if (organOf.TryGetValue(hit.collider, out var o)) { bool facing = Vector3.Dot(hit.normal, dir) < 0; var (cos, further) = Meet(hit, dir); crossings.Add((travelled - 0.004f + further, o, facing, cos)); if (facing) FrontHits++; else BackHits++; } travelled += 1e-5f;
            }
            crossings.Sort((a, b) => a.at.CompareTo(b.at));
        }
        void ScanLine(int l, Vector3 contact, Vector3 beam, Vector3 lateral)
        {
            var (from, dir) = Ray(l, contact, beam, lateral); var crossings = this.crossings[l];
            int row = l * Samples; float step = Depth / Samples;
            // Wall layers are measured along the line from the CT skin entry, so an oblique line shows them thicker, as a real beam does.
            // No CT skin within the first 8 mm of this part of the face: no coupling, the whole line stays black.
            float entry = float.NaN; foreach (var c in crossings) if (c.organ == Organ.Wall) { entry = c.at; break; }
            if (float.IsNaN(entry) || entry > 0.008f) { for (int s = 0; s < Samples; s++) { Label[row + s] = 0; re[row + s] = im[row + s] = 0; } return; }
            Span<int> inside = stackalloc int[Names.Length]; int next = 0;
            Organ previous = Organ.Air, segmentOrgan = Organ.Air; Tissue lastTissue = Tissue.Gel;
            float entered = 0, exitAt = float.MaxValue, cos = 1, cosIn = 1, cosOut = 1, transmit = 1, gasAt = -1, gasSpacing = 2.2f, gasDecay = 0; int wallState = 0;
            float f = Type.megahertz, cell = 0.6f * Type.Wavelength, nominal = 0.55f * Neper;
            for (int s = 0; s < Samples; s++)
            {
                float depth = (s + 0.5f) * step; var p = from + dir * depth; int k = row + s;
                while (next < crossings.Count && crossings[next].at <= depth) { var c = crossings[next++]; inside[(int)c.organ] ^= 1; cos = c.cos; } // parity: every surface crossing toggles (one closed mesh per organ)
                Organ organ = Organ.Air; foreach (var candidate in Priority) if (inside[(int)candidate] > 0) { organ = candidate; break; }
                if (organ == Organ.Air && inside[(int)Organ.Wall] > 0) organ = Organ.Wall;
                if (organ == Organ.Wall) p -= shift; // the wall's layers and speckle stay with the probe
                if (organ != previous)
                {
                    entered = depth; exitAt = float.MaxValue; cosIn = cosOut = cos; // this organ's segment ends at its next surface crossing on the line
                    for (int n = next; n < crossings.Count; n++) if (crossings[n].organ == organ) { exitAt = crossings[n].at; cosOut = crossings[n].cos; break; }
                }
                Label[k] = (byte)organ; previous = organ; re[k] = im[k] = 0;
                if (organ == Organ.Air || transmit < 1e-6f && gasAt < 0) continue;
                float into = depth - entered, toExit = exitAt - depth, wall = Mathf.Min(into, toExit), below = depth - entry;
                // The layers of a gut or vessel wall have their thickness across the wall, so an oblique line stays longer in each of them.
                bool layered = organ is Organ.Stomach or Organ.Bowel or Organ.Artery or Organ.Vein; if (layered) cos = into <= toExit ? cosIn : cosOut;
                float across = layered ? Mathf.Min(into * Mathf.Max(cosIn, 0.25f), toExit * Mathf.Max(cosOut, 0.25f)) : wall;
                var tissue = TissueAt(organ, below, into, toExit, across, exitAt - entered, p, gasAt >= 0);
                if (ct != null) tissue = FromCt(organ, tissue, p, wall, below, ref wallState);
                if (gasAt < 0 && tissue == Tissue.Gas)
                {
                    // Reverberation differs along the gas surface: ring spacing, ring-down length, and some patches give only a dirty shadow.
                    gasAt = depth; float g = Noise(p, 0.004f);
                    gasSpacing = 2.0f + 0.4f * Noise(p + new Vector3(0.05f, 0, 0), 0.003f); gasDecay = g > 0.3f ? 1.5f + 5f * (g - 0.3f) : 0;
                }
                // Interface: specular echo (phase-coherent across lines, so a capsule draws as a line) and the transmitted share.
                if (tissue != lastTissue)
                {
                    var (z1, z2) = (Props[(int)lastTissue].z, Props[(int)tissue].z); float r = (z2 - z1) / (z2 + z1);
                    if (lastTissue != Tissue.Gel)
                    {
                        // Rough interfaces: the echo varies along the surface. At a mesh surface met at a grazing angle, refraction
                        // turns most of the beam away (edge shadow beside round organs and loops).
                        float rough = 0.45f + 1.1f * Noise(p, 0.0015f);
                        re[k] += transmit * Mathf.Abs(r) * (0.15f + 0.85f * Mathf.Pow(cos, 6)) * rough; transmit *= 1 - r * r;
                        if (organ != segmentOrgan) { transmit *= 0.25f + 0.75f * Mathf.Sqrt(cos); }
                    }
                    segmentOrgan = organ;
                    lastTissue = tissue;
                }
                var tp = Props[(int)tissue];
                // Tissue-fixed scatterers: brightness mu0 + sigma0 * N(0,1) where a uniform draw falls under the density mu1; random phase.
                int qx = Mathf.FloorToInt(p.x / cell), qy = Mathf.FloorToInt(p.y / cell), qz = Mathf.FloorToInt(p.z / cell);
                if (Hash(qx, qy, qz, 1) < tp.mu1)
                {
                    float gauss = (Hash(qx, qy, qz, 2) + Hash(qx, qy, qz, 3) + Hash(qx, qy, qz, 4) - 1.5f) * 2;
                    bool fat = tissue is Tissue.Fat or Tissue.SubcutaneousFat or Tissue.SinusFat;
                    float texture = tp.coarse > 0 ? Mathf.Max(0, 1 + tp.coarse * (Noise(p, fat ? 0.005f : 0.0025f) - 0.5f) * 2) : 1; // organ echotexture beyond speckle
                    // Thin layers (capsules, gut and vessel walls, fascia) are bright by reflection: met edge-on they nearly vanish.
                    if (tissue is Tissue.VesselWall or Tissue.Serosa or Tissue.Submucosa or Tissue.Fascia or Tissue.Skin) texture *= 0.15f + 0.85f * cos * cos;
                    if (tissue == Tissue.Muscle) texture *= 0.4f + 1.2f * Mathf.Pow(Noise(new Vector3(p.x * 0.15f, p.y, p.z * 0.15f), 0.0005f), 2); // fibres along the skin
                    float a = Scatter * Mathf.Max(0, tp.mu0 + tp.sigma0 * gauss) * texture * transmit, phase = Hash(qx, qy, qz, 5) * 2 * Mathf.PI;
                    re[k] += a * Mathf.Cos(phase); im[k] += a * Mathf.Sin(phase);
                }
                // Gas: almost total reflection, then reverberation ring-down and haze to the bottom of the image (dirty shadow).
                if (gasAt >= 0)
                {
                    float after = (depth - gasAt) * 1000, ring = Mathf.Repeat(after, gasSpacing);
                    if (gasDecay > 0 && after > 0.3f && ring < step * 1000) { float n = Noise(p, 0.0018f); if (n > 0.35f) re[k] += 0.1f * Mathf.Exp(-after / gasDecay) * (n - 0.35f) * 2.6f; } // broken, uneven bands
                    float haze = 0.007f * Mathf.Exp(-after / 30f) * (0.4f + 1.2f * Noise(p, 0.0015f)), phase = Hash(qx, qy, qz, 6) * 2 * Mathf.PI;
                    re[k] += haze * Mathf.Cos(phase); im[k] += haze * Mathf.Sin(phase);
                }
                // Round-trip attenuation against soft-tissue time-gain compensation: fluid enhances, bone and gas shadow.
                transmit = Mathf.Min(4, transmit * Mathf.Exp(-2 * (tp.alpha * Neper - nominal) * f * step));
            }
        }

        // Coherent point-spread function (axial Gaussian, lateral Gaussian widening away from the focus), then envelope detection.
        void Beamform(float gain, float persistence)
        {
            float step = Depth / Samples, lambda = Type.Wavelength; // axial: two-cycle pulse
            float axial = Mathf.Max(2f * lambda / 2.355f / step, 1f); int ra = Mathf.Min(6, Mathf.CeilToInt(3 * axial));
            Span<float> wa = stackalloc float[2 * ra + 1]; float na = 0;
            for (int d = -ra; d <= ra; d++) { wa[d + ra] = Mathf.Exp(-0.5f * d * d / (axial * axial)); na += wa[d + ra] * wa[d + ra]; }
            na = 1 / Mathf.Sqrt(na); var weights = wa.ToArray();
            Parallel.For(0, Lines, l =>
            {
                int row = l * Samples;
                for (int s = 0; s < Samples; s++)
                {
                    float sr = 0, si = 0;
                    for (int d = -ra; d <= ra; d++) { int q = s + d; if (q < 0 || q >= Samples) continue; sr += weights[d + ra] * re[row + q]; si += weights[d + ra] * im[row + q]; }
                    tmpRe[row + s] = sr * na; tmpIm[row + s] = si * na;
                }
            });
            Parallel.For(0, Samples, s =>
            {
                Span<float> wl = stackalloc float[17];
                float z = (s + 0.5f) * step, spacing = Type.linear ? Type.width / Lines : (Type.radius + z) * 2 * Type.halfAngle / Lines;
                float width = 4f * lambda / 2.355f * (1 + 1.5f * Mathf.Abs(z - Focus) / Depth); // effective f-number 4 at the focus
                float lat = Mathf.Max(width / spacing, 1.2f); int rl = Mathf.Min(8, Mathf.CeilToInt(3 * lat)); float nl = 0;
                for (int d = -rl; d <= rl; d++) { wl[d + rl] = Mathf.Exp(-0.5f * d * d / (lat * lat)); nl += wl[d + rl] * wl[d + rl]; }
                nl = gain / Mathf.Sqrt(nl);
                for (int l = 0; l < Lines; l++)
                {
                    float sr = 0, si = 0;
                    for (int d = -rl; d <= rl; d++) { int q = l + d; if (q < 0 || q >= Lines) continue; sr += wl[d + rl] * tmpRe[q * Samples + s]; si += wl[d + rl] * tmpIm[q * Samples + s]; }
                    re[l * Samples + s] = Mathf.Sqrt(sr * sr + si * si) * nl; // re is free once the axial pass has run
                }
            });
            // Speckle reduction as scanners apply it (incoherent 3 x 3 smoothing of the envelope, like spatial compounding).
            Parallel.For(0, Lines, l => { for (int s = 0; s < Samples; s++)
            {
                float sum = 0, weight = 0;
                for (int dl = -1; dl <= 1; dl++) for (int ds = -1; ds <= 1; ds++)
                {
                    int ql = l + dl, qs = s + ds; if (ql < 0 || ql >= Lines || qs < 0 || qs >= Samples) continue;
                    float w = (2 - Mathf.Abs(dl)) * (2 - Mathf.Abs(ds)); sum += w * re[ql * Samples + qs]; weight += w;
                }
                int k = l * Samples + s; float e = sum / weight;
                echo[k] = shown[k] = haveShown ? Mathf.Lerp(e, shown[k], persistence) : e;
            } });
            haveShown = true;
        }

        // ---------- tissues ----------
        enum Tissue : byte { Gel, Skin, SubcutaneousFat, Muscle, Fascia, Fat, Liver, Spleen, Lesion, Cortex, Medulla, SinusFat, Mucosa, Submucosa, Muscularis, Serosa, Content, Mucus, Gas, VesselWall, Blood, Bone, SoftTissue }
        // z: impedance (MRayl); alpha: attenuation (dB/cm/MHz); mu0/mu1/sigma0: scatterer brightness, density, spread; coarse: echotexture.
        // Impedance and attenuation are literature values for the tissue class (soft tissue 1.6-1.7, fat 1.38, blood 1.61, bone 7.8,
        // gas 0.0004 MRayl); the scatterer values are display choices that set the relative brightness.
        static readonly (float z, float alpha, float mu0, float mu1, float sigma0, float coarse)[] Props = {
            (1.50f, 0.00f, 0, 0, 0, 0),             // gel
            (1.99f, 1.00f, 0.9f, 0.8f, 0.3f, 0),    // skin
            (1.38f, 0.63f, 0.3f, 0.35f, 0.3f, 0.4f),// subcutaneous fat
            (1.70f, 1.09f, 0.45f, 0.7f, 0.3f, 0),   // muscle
            (1.99f, 1.00f, 1.1f, 0.9f, 0.2f, 0),    // fascia, peritoneum
            (1.38f, 0.63f, 0.9f, 0.6f, 0.5f, 0.9f), // intra-abdominal fat
            (1.65f, 0.60f, 0.38f, 1.0f, 0.25f, 0.25f),// liver
            (1.65f, 0.50f, 0.9f, 1.0f, 0.12f, 0.05f),// spleen
            (1.60f, 0.60f, 0.28f, 0.7f, 0.45f, 0.6f),// lesion (virtual)
            (1.62f, 1.00f, 0.32f, 0.9f, 0.25f, 0.15f),// renal cortex
            (1.62f, 1.00f, 0.05f, 0.3f, 0.1f, 0),   // renal medulla
            (1.38f, 0.63f, 0.9f, 0.7f, 0.35f, 0.4f),// renal sinus fat
            (1.62f, 1.00f, 0.08f, 0.4f, 0.1f, 0),   // gut mucosa
            (1.70f, 1.00f, 0.9f, 0.9f, 0.2f, 0),    // submucosa
            (1.62f, 1.00f, 0.08f, 0.4f, 0.1f, 0),   // muscularis
            (1.99f, 1.00f, 0.9f, 0.9f, 0.2f, 0),    // serosa
            (1.58f, 0.40f, 0.5f, 0.5f, 0.5f, 0.6f), // ingesta
            (1.55f, 0.20f, 0.12f, 0.25f, 0.2f, 0),  // mucus, fluid
            (0.0004f, 40f, 0, 0, 0, 0),              // gas
            (1.99f, 1.09f, 0.8f, 0.9f, 0.2f, 0),    // vessel wall
            (1.61f, 0.18f, 0.004f, 0.05f, 0.01f, 0),// blood
            (7.80f, 20f, 0, 0, 0, 0),                // bone
            (1.63f, 0.80f, 0.45f, 0.85f, 0.25f, 0.2f),// soft tissue the meshes leave out (pancreas, lymph nodes, gut outside the bowel mesh)
        };
        const float Neper = 100 / 8.686f, Scatter = 0.05f;   // dB/cm to nepers/m; scatter scale (liver speckle ~35 dB below a gas echo)

        // Layers inside an organ segment, from distances along this line: into (from where the line entered), toExit, wall (nearer of
        // the two) and chord (segment length). Gut walls show the five layers; the kidney grades from cortex to medulla to sinus fat.
        // The contrast CT behind the meshes shows what they leave out: enhanced vessels and the gallbladder inside the liver, where the
        // gut really holds gas, and the unsegmented tissue between organs. Thresholds are against this scan's own liver (portal phase:
        // parenchyma ~125 HU, vessels ~155, bile ~50, fat -40 to -95, gas below -900; CT noise SD ~6.5 HU).
        bool Bile(Vector3 q)
        {
            const float r = 0.0025f; float limit = liverHu - 35;
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2) { var o = q; o[axis] += r * sign; float h = ct.Sample(o); if (!(h < limit && h > -30)) return false; }
            return true;
        }
        Tissue FromCt(Organ organ, Tissue tissue, Vector3 p, float wall, float below, ref int wallState)
        {
            p = Unstretched(p); // the volume is read where the CT holds this point
            float hu = ct.Sample(ctFrame.MultiplyPoint3x4(p)); if (float.IsNaN(hu)) return tissue;
            switch (organ)
            {
                case Organ.Liver when tissue == Tissue.Liver:
                    float d = hu - liverHu;
                    if (hu > 190 || wall < 0.0015f) return tissue; // above contrast blood, or at the mesh rim: rib, cartilage or wall partial volume
                    if (d > 22) return Tissue.Blood;        // hepatic and portal veins
                    if (d > 14) return Tissue.VesselWall;   // their rim: the bright wall line of a portal vein
                    if (hu < -20) return Tissue.Fat;         // the smoothed mesh reaches past the liver into fat
                    // Gallbladder, cysts: anechoic fluid (bile is acoustically close to blood). Only 3 mm or more inside the mesh: nearer the
                    // surface, low values are diaphragm and wall muscle (~77 HU) the smoothed mesh reaches over.
                    // Bile also needs low values all round (Bile): the partial-volume rim between hilar fat and liver passes through the
                    // same HU, and would otherwise draw an anechoic ring round every fat island. That rim takes the nearer tissue.
                    if (d < -45 && wall > 0.003f) return Bile(ctFrame.MultiplyPoint3x4(p)) ? Tissue.Blood : hu < 40 ? Tissue.Fat : tissue;
                    return tissue;
                case Organ.Stomach or Organ.Bowel when tissue is Tissue.Gas or Tissue.Content or Tissue.Mucus:
                    return hu < -400 ? Tissue.Gas : tissue == Tissue.Gas ? Tissue.Content : tissue;
                // Body wall and the space between organs, along the line from the CT skin: subcutaneous fat until the first muscle,
                // muscle until the first fat after it (the peritoneal side), then the cavity. Layer thickness is this dog's own;
                // fascia and peritoneum show as the fat/muscle impedance step. Past 25 mm the line is in the cavity regardless.
                case Organ.Wall when tissue != Tissue.Skin:
                    if (below > 0.025f) wallState = 2;
                    if (hu < -400 && wallState == 2) return Tissue.Gas; // air above it is only the smoothed skin mesh standing proud
                    if (hu < -20) { if (wallState == 1) wallState = 2; return wallState == 0 ? Tissue.SubcutaneousFat : Tissue.Fat; }
                    if (wallState < 2) { wallState = 1; return Tissue.Muscle; }
                    return hu > 145 && hu < 190 ? Tissue.Blood : Tissue.SoftTissue;
            }
            return tissue;
        }

        // Original abdomen CT (Resources/CTVolume: signed 16-bit, 512 x 512 x 174, 0.363 x 0.363 x 2 mm), averaged 2 x 2 in plane.
        // The organ meshes share its grid (Resources/CT/manifest.json): mesh x, y, z in metres = voxel i, j, k about centre_kji.
        // The chunks are generated locally (not in git); without them the scanner keeps the mesh-only image.
        sealed class CtVolume
        {
            [Serializable] class Grid { public int width, height, depth, chunk_depth; public float[] spacing_mm; }
            [Serializable] class Frame { public float[] centre_kji; }
            short[] hu; int nx, ny, nz; float si, sj, sk, ci, cj, ck;
            static CtVolume cached;

            public static CtVolume Load()
            {
                if (cached != null) return cached;
                var g = Resources.Load<TextAsset>("CTVolume/manifest"); var f = Resources.Load<TextAsset>("CT/manifest"); if (g == null || f == null) return null;
                var grid = JsonUtility.FromJson<Grid>(g.text); var centre = JsonUtility.FromJson<Frame>(f.text).centre_kji;
                if (grid.spacing_mm == null || grid.spacing_mm.Length < 3 || centre == null || centre.Length < 3) return null;
                var v = new CtVolume { nx = grid.width / 2, ny = grid.height / 2, nz = grid.depth, si = grid.spacing_mm[0] / 1000, sj = grid.spacing_mm[1] / 1000, sk = grid.spacing_mm[2] / 1000, ck = centre[0], cj = centre[1], ci = centre[2] };
                v.hu = new short[v.nx * v.ny * v.nz]; int plane = grid.width * grid.height * 2;
                for (int c = 0; c * grid.chunk_depth < grid.depth; c++)
                {
                    var asset = Resources.Load<TextAsset>("CTVolume/chunk_" + c.ToString("000")); if (asset == null) return null;
                    var b = asset.bytes; Resources.UnloadAsset(asset);
                    for (int s = 0; s < grid.chunk_depth && c * grid.chunk_depth + s < grid.depth; s++)
                    {
                        int k = c * grid.chunk_depth + s, o = s * plane; if (o + plane > b.Length) return null;
                        for (int y = 0; y < v.ny; y++) for (int x = 0; x < v.nx; x++)
                        {
                            int a = o + (2 * y * grid.width + 2 * x) * 2, r = a + grid.width * 2;
                            v.hu[(k * v.ny + y) * v.nx + x] = (short)(((short)(b[a] | b[a + 1] << 8) + (short)(b[a + 2] | b[a + 3] << 8) + (short)(b[r] | b[r + 1] << 8) + (short)(b[r + 2] | b[r + 3] << 8)) / 4);
                        }
                    }
                }
                return cached = v;
            }

            // Trilinear HU at a point in the mesh frame (metres); NaN outside the scan.
            public float Sample(Vector3 m)
            {
                float x = ((ci + m.x / si) - 0.5f) / 2, y = ((cj + m.y / sj) - 0.5f) / 2, z = ck + m.z / sk;
                int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y), z0 = Mathf.FloorToInt(z);
                if (x0 < 0 || y0 < 0 || z0 < 0 || x0 + 1 >= nx || y0 + 1 >= ny || z0 + 1 >= nz) return float.NaN;
                float fx = x - x0, fy = y - y0, fz = z - z0; int i = (z0 * ny + y0) * nx + x0, dy = nx, dz = nx * ny;
                float a = Mathf.Lerp(hu[i], hu[i + 1], fx), b = Mathf.Lerp(hu[i + dy], hu[i + dy + 1], fx);
                float c = Mathf.Lerp(hu[i + dz], hu[i + dz + 1], fx), d = Mathf.Lerp(hu[i + dz + dy], hu[i + dz + dy + 1], fx);
                return Mathf.Lerp(Mathf.Lerp(a, b, fy), Mathf.Lerp(c, d, fy), fz);
            }

            // Median HU 4 mm inside an organ surface (vertices stepped against their normals): the organ's own parenchyma level,
            // and a check that the mesh frame lands on the volume.
            public float InsideMedian(Mesh mesh, Matrix4x4 toCt)
            {
                var v = mesh.vertices; var n = mesh.normals; if (n == null || n.Length != v.Length) return float.NaN;
                var values = new List<float>();
                for (int i = 0; i < v.Length; i += Mathf.Max(1, v.Length / 4000)) { float h = Sample(toCt.MultiplyPoint3x4(v[i] - n[i] * 0.004f)); if (!float.IsNaN(h)) values.Add(h); }
                if (values.Count < 100) return float.NaN; values.Sort(); return values[values.Count / 2];
            }
        }

        static Tissue TissueAt(Organ organ, float below, float into, float toExit, float wall, float chord, Vector3 p, bool gas)
        {
            float mm = wall * 1000;
            switch (organ)
            {
                case Organ.Wall:
                    float b = below * 1000;
                    return b < 1.2f ? Tissue.Skin : b < 4 ? Tissue.SubcutaneousFat : b < 9 ? Tissue.Muscle : b < 9.6f ? Tissue.Fascia : Tissue.Fat;
                case Organ.Liver: return Tissue.Liver;
                case Organ.Spleen: return Tissue.Spleen;
                case Organ.Lesion: return Tissue.Lesion;
                case Organ.Kidney:
                    float depthIn = chord > 0 ? wall / (chord / 2) : 0;          // 0 at the capsule, 1 at the middle of the chord
                    if (chord < 0.006f || depthIn < 0.32f) return Tissue.Cortex;
                    if (depthIn > 0.78f) return Tissue.SinusFat;
                    return Noise(p, 0.004f) > 0.35f ? Tissue.Medulla : Tissue.Cortex; // pyramids separated by cortical columns
                case Organ.Stomach: case Organ.Bowel:
                    float scale = organ == Organ.Stomach ? 1.6f : 1f;            // wall ~4 mm (stomach) / ~2.5 mm (small intestine)
                    if (mm < 0.5f * scale) return Tissue.Serosa;
                    if (mm < 1.0f * scale) return Tissue.Muscularis;
                    if (mm < 1.6f * scale) return Tissue.Submucosa;
                    if (mm < 2.4f * scale) return Tissue.Mucosa;
                    // Lumen: which loops hold gas is fixed in the tissue; the rest hold mucus and fluid with ingesta.
                    if (gas || Noise(p, 0.012f) > 0.6f) return Tissue.Gas;
                    return Noise(p, 0.002f) > 0.55f ? Tissue.Content : Tissue.Mucus;
                case Organ.Artery: case Organ.Vein:
                    return mm < (organ == Organ.Artery ? 0.6f : 0.35f) ? Tissue.VesselWall : Tissue.Blood;
                case Organ.Bone: return Tissue.Bone;
            }
            return Tissue.Fat;
        }

        // Grey image plus organ colours: highlight 0-1 tints every organ; the focused organ is always tinted strongly and outlined.
        // compare 0-1: the image left of that fraction of the width shows the anatomy (flat organ colours with outlines) instead.
        readonly byte[] pixelOrgan = new byte[Width * Height];
        const float DynamicRange = 66;
        public void Compose(float highlight, Organ focus, float compare = 0)
        {
            Array.Clear(Area, 0, Area.Length); var sums = new Vector2[Names.Length];
            for (int j = 0; j < Height; j++) for (int i = 0; i < Width; i++)
            {
                int k = j * Width + i; float line = lutLine[k]; pixelOrgan[k] = 255;
                if (line < 0) { Pixels[(Height - 1 - j) * Width + i] = new Color32(0, 0, 0, 0); continue; }
                float sample = lutSample[k]; int l0 = (int)line, s0 = (int)sample, l1 = Mathf.Min(l0 + 1, Lines - 1), s1 = Mathf.Min(s0 + 1, Samples - 1); float fl = line - l0, fs = sample - s0;
                float e = Mathf.Lerp(Mathf.Lerp(echo[l0 * Samples + s0], echo[l0 * Samples + s1], fs), Mathf.Lerp(echo[l1 * Samples + s0], echo[l1 * Samples + s1], fs), fl);
                float grey = e > 0 ? Mathf.Clamp01((20 * Mathf.Log10(e) + DynamicRange) / DynamicRange) : 0; // log compression
                var organ = (Organ)Label[Mathf.RoundToInt(line) * Samples + Mathf.RoundToInt(sample)]; pixelOrgan[k] = (byte)organ;
                Area[(int)organ]++; sums[(int)organ] += new Vector2(i, j);
                byte g = (byte)(grey * 255); var c = new Color32(g, g, g, 255);
                float tint = organ == Organ.Air || organ == Organ.Wall && focus != Organ.Wall ? 0 : organ == focus ? 0.6f : highlight * 0.5f;
                if (tint > 0) { var o = Colours[(int)organ]; float lift = 0.35f + 0.65f * grey; c = new Color32((byte)Mathf.Lerp(g, o.r * lift, tint), (byte)Mathf.Lerp(g, o.g * lift, tint), (byte)Mathf.Lerp(g, o.b * lift, tint), 255); }
                Pixels[(Height - 1 - j) * Width + i] = c;
            }
            for (int o = 0; o < Names.Length; o++) Centre[o] = Area[o] > 0 ? sums[o] / Area[o] : Vector2.zero;
            int split = Mathf.RoundToInt(Mathf.Clamp01(compare) * Width);
            for (int j = 0; j < Height; j++) for (int i = 0; i < Width; i++)
            {
                int k = j * Width + i, o = pixelOrgan[k]; if (o == 255) continue;
                // Edge: an organ boundary within 2 px (the fan border counts as air).
                bool edge = false;
                for (int d = 1; d <= 2 && !edge; d++) edge = OrganAt(i - d, j) != o || OrganAt(i + d, j) != o || OrganAt(i, j - d) != o || OrganAt(i, j + d) != o;
                int p = (Height - 1 - j) * Width + i;
                if (i < split)
                {
                    var c = (Color)Colours[o] * (o == (int)Organ.Air ? 0 : o == (int)Organ.Wall ? 0.45f : o == (int)focus ? 0.95f : 0.7f);
                    if (edge && o != (int)Organ.Air) c = Color.Lerp(c, Color.white, 0.55f);
                    c.a = 1; Pixels[p] = c;
                }
                else if (edge && focus != Organ.Air && o == (int)focus) Pixels[p] = Colours[o];
                if (split > 0 && split < Width && (i == split || i == split - 1)) Pixels[p] = new Color32(255, 255, 255, 255);
            }
            // Marks painted beside the fan take alpha 254: the panel shows them the same, and the scan plane inside the patient, which draws the
            // border of alpha 255 (UltrasoundFan.shader), leaves them out. A mark over the fan keeps the fan's alpha, so it cuts no hole in it.
            void Mark(int p, byte r, byte g, byte b) => Pixels[p] = new Color32(r, g, b, Pixels[p].a == 255 ? (byte)255 : (byte)254);
            // Depth marks: one dot per centimetre down the right edge.
            for (float cm = 0.01f; cm < Depth; cm += 0.01f)
            {
                int j = Mathf.RoundToInt(((Type.linear ? 0 : Type.radius) + cm - TopY) / MetresPerPixel); if (j < 1 || j >= Height - 1) continue;
                for (int dj = -1; dj <= 1; dj++) for (int di = 3; di <= 5; di++) Mark((Height - 1 - (j + dj)) * Width + Width - di, 220, 220, 220);
            }
            // Focus mark: a small triangle left of the depth dots.
            int fj = Mathf.RoundToInt(((Type.linear ? 0 : Type.radius) + Focus - TopY) / MetresPerPixel);
            for (int dj = -4; dj <= 4; dj++) for (int di = 0; di <= 4 - Mathf.Abs(dj); di++)
            { int j = fj + dj; if (j >= 0 && j < Height) Mark((Height - 1 - j) * Width + Width - 9 - di, 240, 200, 60); }
        }

        int OrganAt(int i, int j) { if (i < 0 || j < 0 || i >= Width || j >= Height) return 0; int o = pixelOrgan[j * Width + i]; return o == 255 ? 0 : o; }

        public Organ LabelAtPixel(int i, int j)
        {
            if (i < 0 || j < 0 || i >= Width || j >= Height) return Organ.Air;
            int k = j * Width + i; if (lutLine[k] < 0) return Organ.Air;
            return (Organ)Label[Mathf.RoundToInt(lutLine[k]) * Samples + Mathf.RoundToInt(lutSample[k])];
        }

        // Value noise fixed to the tissue (world metres), so speckle stays with the organ as the probe slides.
        static float Noise(Vector3 p, float cell)
        {
            p /= cell; int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            float fx = p.x - x, fy = p.y - y, fz = p.z - z; fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            float a = Mathf.Lerp(Hash(x, y, z), Hash(x + 1, y, z), fx), b = Mathf.Lerp(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), fx);
            float c = Mathf.Lerp(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), fx), d = Mathf.Lerp(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), fx);
            return Mathf.Lerp(Mathf.Lerp(a, b, fy), Mathf.Lerp(c, d, fy), fz);
        }
        static float Hash(int x, int y, int z, int seed = 0) { unchecked { uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791) ^ (uint)(seed * 2654435761u); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h & 0xffffff) / 16777215f; } }
    }
}
