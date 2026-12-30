using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Procedural transducer models for the ultrasound guide (user 2026-12-10: the probe should look like the real thing). Each type
    // is lofted from rounded-rectangle cross-sections: acoustic lens, nose, grip, tail, ribbed strain relief and cable. Sizes follow
    // typical small-animal transducers of each kind; no vendor shape or asset is copied. Local frame: origin at the lens apex
    // (the skin contact), +y up the handle, +x the scan-plane lateral axis (image right), +z the elevation axis.
    static class UltrasoundProbeModel
    {
        // A cross-section of the housing: height above the lens apex, lateral and elevation half sizes, how much of the lens arc
        // it follows (1 = sits on the arc, 0 = level), and whether it belongs to the grip band.
        struct Ring { public float y, x, z, arc; public bool grip; public Ring(float y, float x, float z, float arc = 0, bool grip = false) { this.y = y; this.x = x; this.z = z; this.arc = arc; this.grip = grip; } }

        sealed class Shape { public float lensX, lensZ, radius; public Ring[] rings; }

        // Index matches UltrasoundScanner.Probes: micro-convex, linear, convex, phased array. radius 0 = flat lens.
        static readonly Shape[] Shapes =
        {
            new Shape { lensX = 0.0068f, lensZ = 0.0045f, radius = 0.010f, rings = new[] {
                new Ring(0.0060f, 0.0088f, 0.0068f, 0.7f), new Ring(0.0150f, 0.0098f, 0.0078f, 0.2f), new Ring(0.0300f, 0.0112f, 0.0090f),
                new Ring(0.0480f, 0.0132f, 0.0108f, 0, true), new Ring(0.0750f, 0.0145f, 0.0116f, 0, true), new Ring(0.1000f, 0.0140f, 0.0111f, 0, true),
                new Ring(0.1170f, 0.0122f, 0.0097f), new Ring(0.1240f, 0.0090f, 0.0078f) } },
            new Shape { lensX = 0.0215f, lensZ = 0.0052f, radius = 0, rings = new[] {
                new Ring(0.0080f, 0.0235f, 0.0085f), new Ring(0.0180f, 0.0222f, 0.0096f), new Ring(0.0350f, 0.0168f, 0.0106f),
                new Ring(0.0550f, 0.0146f, 0.0110f, 0, true), new Ring(0.0900f, 0.0152f, 0.0116f, 0, true), new Ring(0.1200f, 0.0138f, 0.0106f, 0, true),
                new Ring(0.1350f, 0.0108f, 0.0088f), new Ring(0.1420f, 0.0078f, 0.0070f) } },
            new Shape { lensX = 0.0230f, lensZ = 0.0085f, radius = 0.040f, rings = new[] {
                new Ring(0.0100f, 0.0256f, 0.0110f, 0.9f), new Ring(0.0220f, 0.0242f, 0.0124f, 0.5f), new Ring(0.0400f, 0.0192f, 0.0130f, 0.1f),
                new Ring(0.0600f, 0.0165f, 0.0124f, 0, true), new Ring(0.0950f, 0.0172f, 0.0130f, 0, true), new Ring(0.1300f, 0.0156f, 0.0120f, 0, true),
                new Ring(0.1450f, 0.0122f, 0.0096f), new Ring(0.1520f, 0.0086f, 0.0076f) } },
            new Shape { lensX = 0.0095f, lensZ = 0.0075f, radius = 0, rings = new[] {
                new Ring(0.0100f, 0.0116f, 0.0096f), new Ring(0.0220f, 0.0126f, 0.0106f), new Ring(0.0400f, 0.0136f, 0.0110f),
                new Ring(0.0580f, 0.0144f, 0.0114f, 0, true), new Ring(0.0900f, 0.0146f, 0.0116f, 0, true), new Ring(0.1150f, 0.0134f, 0.0106f, 0, true),
                new Ring(0.1270f, 0.0100f, 0.0082f), new Ring(0.1330f, 0.0074f, 0.0066f) } },
        };

        const int Around = 48;          // vertices per cross-section
        const float Exponent = 2.8f;    // superellipse: 2 = ellipse, higher = squarer

        // Half length and half width of the face that lies on the skin (m).
        public static Vector2 Face(int type) { var s = Shapes[Mathf.Clamp(type, 0, Shapes.Length - 1)]; return new Vector2(s.lensX, s.lensZ); }

        // Material order: housing, grip, lens, rubber (strain relief and cable), marker.
        public static GameObject Build(int type, Material[] materials, List<Object> owned)
        {
            var s = Shapes[Mathf.Clamp(type, 0, Shapes.Length - 1)];
            float Arc(float x) { if (s.radius <= 0) return 0; float c = Mathf.Min(Mathf.Abs(x), s.radius * 0.98f); return s.radius - Mathf.Sqrt(s.radius * s.radius - c * c); }
            Vector3 Point(float a, float hx, float hz, float y, float arc, float rise = 0)
            {
                float c = Mathf.Cos(a), n = Mathf.Sin(a), x = hx * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2 / Exponent), z = hz * Mathf.Sign(n) * Mathf.Pow(Mathf.Abs(n), 2 / Exponent);
                return new Vector3(x, y + arc * Arc(x) + rise, z);
            }

            var root = new GameObject("Ultrasound probe (" + UltrasoundScanner.Probes[type].name + ")");

            // Housing: lens edge, a 0.6 mm rim the lens sits in, then the profile rings; capped at the tail.
            // The profile is smoothed (Catmull-Rom) so the body reads as one moulded shell, the grip band sits in parting grooves,
            // and the tail is domed where the strain relief leaves it.
            var rings = new List<Ring> { new Ring(0, s.lensX, s.lensZ, 1), new Ring(0.0006f, s.lensX + 0.0012f, s.lensZ + 0.0012f, 1) };
            rings.AddRange(Grooved(Smooth(s.rings, 5)));
            var last = rings[rings.Count - 1];
            for (int j = 1; j <= 5; j++) { float a = j / 5f * Mathf.PI / 2, k = 0.55f + 0.45f * Mathf.Cos(a); rings.Add(new Ring(last.y + 0.005f * Mathf.Sin(a), last.x * k, last.z * k)); }
            var v = new List<Vector3>(); var housing = new List<int>(); var grip = new List<int>();
            foreach (var r in rings) for (int i = 0; i < Around; i++) v.Add(Point(2 * Mathf.PI * i / Around, r.x, r.z, r.y, r.arc));
            for (int k = 0; k + 1 < rings.Count; k++)
            {
                var list = rings[k].grip && rings[k + 1].grip ? grip : housing;
                for (int i = 0; i < Around; i++) { int a = k * Around + i, b = k * Around + (i + 1) % Around, c = a + Around, d = b + Around; list.AddRange(new[] { a, c, b, b, c, d }); }
            }
            int tail = v.Count; var top = rings[rings.Count - 1]; v.Add(new Vector3(0, top.y + 0.001f, 0));
            for (int i = 0; i < Around; i++) housing.AddRange(new[] { (rings.Count - 1) * Around + i, tail, (rings.Count - 1) * Around + (i + 1) % Around });
            Add(root, "housing", v, new[] { housing, grip }, new[] { materials[0], materials[1] }, owned);

            // Acoustic lens: concentric rings that follow the arc, bulging 0.5 mm in elevation like a focusing lens.
            v = new List<Vector3>(); var lens = new List<int>(); const int Steps = 6;
            for (int k = 1; k <= Steps; k++)
            {
                float f = (float)k / Steps;
                for (int i = 0; i < Around; i++)
                {
                    var p = Point(2 * Mathf.PI * i / Around, s.lensX * f, s.lensZ * f, 0, 1);
                    float e = p.z / s.lensZ; p.y -= 0.0005f * (1 - e * e); v.Add(p);
                }
            }
            v.Add(new Vector3(0, -0.0005f, 0)); int centre = v.Count - 1;
            for (int i = 0; i < Around; i++) lens.AddRange(new[] { centre, i, (i + 1) % Around });
            for (int k = 0; k + 1 < Steps; k++) for (int i = 0; i < Around; i++)
            {
                int a = k * Around + i, b = k * Around + (i + 1) % Around, c = a + Around, d = b + Around; lens.AddRange(new[] { a, c, b, b, c, d });
            }
            Add(root, "lens", v, new[] { lens }, new[] { materials[2] }, owned);

            // Orientation ridge on the -x side of the nose: the side shown at the image's left, as the cyan dot in the image marks.
            var nose = s.rings[0]; float side = Mathf.Lerp(s.lensX + 0.0012f, nose.x, 0.6f);
            var ridge = Box(new Vector3(-side - 0.0006f, nose.y * 0.6f + 0.002f, 0), new Vector3(0.0018f, 0.005f, 0.0034f));
            Add(root, "orientation ridge", ridge.v, new[] { ridge.t }, new[] { materials[4] }, owned);

            // Strain relief (ribbed, tapering) and cable, swept along a gentle curve away from the hand.
            // Strain relief; the cable itself is drawn by Cable() each frame from the anchor at its end.
            float y0 = top.y - 0.001f, relief = Mathf.Min(top.x, top.z) * 1.02f;
            var path = new List<Vector3>(); var radii = new List<float>();
            for (int i = 0; i <= 60; i++) { float t = i / 60f; path.Add(new Vector3(0, y0 + 0.04f * t, 0)); radii.Add(Mathf.Lerp(relief, 0.0032f, Mathf.Sqrt(t)) + (t < 0.92f ? 0.00045f * Mathf.Max(0, Mathf.Sin(t * 60 * Mathf.PI / 3)) : 0)); }
            var tube = Tube(path, radii, 20);
            Add(root, "strain relief", tube.v, new[] { tube.t }, new[] { materials[3] }, owned);
            var anchor = new GameObject("cable anchor"); anchor.transform.SetParent(root.transform, false); anchor.transform.localPosition = path[path.Count - 1];
            return root;
        }

        public const float CableRadius = 0.0028f;
        // World path of the cable: out of the strain relief, down onto what lies beside the probe (patient or table), across the table, over its
        // edge to the floor and back under the table, so that no cut end is seen. side: -1 or 1, the long side of the table it leaves by.
        // shift: how far along the table it moves on the way down, to pass beside a limb.
        public static List<Vector3> CablePath(Vector3 anchor, Vector3 up, float side, float shift, SurgeryWorld world)
        {
            const float step = 0.015f, launch = 0.12f, clear = 1.6f * CableRadius, bend = 0.012f, under = 0.15f; const int round = 12; // m; rounding passes; display choices
            float z0 = anchor.z + up.z * 0.05f, z = z0 + shift; world.UltrasoundLanding(anchor.x, z, side, out _, out float table, out float edge, out float floor);
            var path = new List<Vector3>(); int n = Mathf.Max(2, Mathf.CeilToInt((side * (edge - anchor.x) + clear) / step)), from = Mathf.Min(n - 1, Mathf.RoundToInt(launch / step));
            // Beside a patient on its side the cable starts below the flank: until it is clear of it only the table and the bag carry it.
            var rest = new float[n + 1]; bool clearOfBody = false; float last = side * (edge - anchor.x) + clear; float X(int i) => anchor.x + side * Mathf.Min(step * i, last); // the last point lies just outside the rail
            for (int i = 0; i <= n; i++)
            {
                float body = float.NegativeInfinity, carried = table, along = Mathf.Lerp(z0, z, (float)i / from);
                for (int k = -1; k <= 1; k++) { world.UltrasoundLanding(anchor.x + side * step * (i + k / 2f), along, side, out float at, out float carrier, out _, out _); body = Mathf.Max(body, at); carried = Mathf.Max(k == -1 ? carrier : carried, world.UltrasoundBagHeight(anchor.x + side * step * (i + k / 2f), along)); } // half a step back: the line down to the rail must not cut the corner of the table
                clearOfBody |= !(body > anchor.y);
                rest[i] = (clearOfBody && body > carried ? body : carried) + clear;
            }
            // A stiff cable does not follow every hollow: it hangs between the places that carry it.
            var y = (float[])rest.Clone(); for (int pass = 0; pass < 40; pass++) for (int i = from; i < n; i++) y[i] = Mathf.Max(rest[i], (y[Mathf.Max(i - 1, from)] + y[i + 1]) / 2);
            Vector3 land = new Vector3(anchor.x + side * step * from, y[from], z), c1 = anchor + up * 0.07f, c2 = land + new Vector3(-side * 0.03f, 0.02f, 0);
            for (int i = 0; i < 16; i++)
            {
                float t = i / 16f, u = 1 - t; var p = u * u * u * anchor + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * land;
                float at = side * (p.x - anchor.x) / step; if (at > 0) p.y = Mathf.Max(p.y, Mathf.Lerp(rest[Mathf.Min((int)at, n)], rest[Mathf.Min((int)at + 1, n)], at - (int)at)); path.Add(p);
            }
            for (int i = from; i <= n; i++) path.Add(new Vector3(X(i), y[i], z));
            // A cable has no sharp corner: where it met the belly it turned twice within 2 cm and looked like a hook (2026-12-27). The first points keep
            // the direction of the strain relief, the last one stays outside the rail, and no point sinks below what carries it.
            for (int pass = 0; pass < round; pass++) for (int i = 2; i < path.Count - 1; i++)
            {
                var p = path[i] / 2 + (path[i - 1] + path[i + 1]) / 4; float at = side * (p.x - anchor.x) / step;
                if (at > 0) p.y = Mathf.Max(p.y, Mathf.Lerp(rest[Mathf.Min((int)at, n)], rest[Mathf.Min((int)at + 1, n)], at - (int)at)); path[i] = p;
            }
            float x = path[path.Count - 1].x, top = y[n], low = (float.IsFinite(floor) ? floor : table - 1) + CableRadius;
            for (int i = 1; i <= 6; i++) { float a = i * Mathf.PI / 12; path.Add(new Vector3(x + side * bend * Mathf.Sin(a), top - bend * (1 - Mathf.Cos(a)), z)); }
            for (int i = 1; i <= 8; i++) path.Add(new Vector3(x + side * bend, Mathf.Lerp(top - bend, low + 2 * bend, i / 8f), z));
            for (int i = 1; i <= 6; i++) { float a = i * Mathf.PI / 12; path.Add(new Vector3(x + side * bend * (2 * Mathf.Cos(a) - 1), low + 2 * bend * (1 - Mathf.Sin(a)), z)); }
            path.Add(new Vector3(x - side * under, low, z)); return path;
        }
        public static void Cable(Mesh mesh, Transform probe, List<Vector3> path, float radius = CableRadius)
        {
            var radii = new List<float>(); var local = new List<Vector3>(); foreach (var p in path) { local.Add(probe.InverseTransformPoint(p)); radii.Add(radius); }
            var tube = Tube(local, radii, 16);
            mesh.Clear(); mesh.SetVertices(tube.v); mesh.SetTriangles(tube.t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }

        static List<Ring> Smooth(Ring[] r, int per)
        {
            var o = new List<Ring>();
            for (int k = 0; k + 1 < r.Length; k++)
            {
                Ring a = r[Mathf.Max(k - 1, 0)], b = r[k], c = r[k + 1], d = r[Mathf.Min(k + 2, r.Length - 1)];
                for (int j = 0; j < per; j++)
                {
                    float t = (float)j / per;
                    float C(float p0, float p1, float p2, float p3) => 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);
                    o.Add(new Ring(Mathf.Lerp(b.y, c.y, t), C(a.x, b.x, c.x, d.x), C(a.z, b.z, c.z, d.z), Mathf.Lerp(b.arc, c.arc, t), j == 0 ? b.grip : b.grip && c.grip));
                }
            }
            o.Add(r[r.Length - 1]); return o;
        }

        // A 0.5 mm parting groove wherever the grip band starts or ends (the groove takes the grip material, so it reads as a seam).
        static List<Ring> Grooved(List<Ring> r)
        {
            var o = new List<Ring> { r[0] };
            for (int k = 1; k + 1 < r.Count; k++)
            {
                bool before = r[k - 1].grip && r[k].grip, after = r[k].grip && r[k + 1].grip; var c = r[k];
                if (before == after) { o.Add(c); continue; }
                o.Add(new Ring(c.y - 0.0006f, c.x, c.z, c.arc, true)); o.Add(new Ring(c.y, c.x - 0.0005f, c.z - 0.0005f, c.arc, true)); o.Add(new Ring(c.y + 0.0006f, c.x, c.z, c.arc, true));
            }
            o.Add(r[r.Count - 1]); return o;
        }

        static void Add(GameObject root, string name, List<Vector3> vertices, List<int>[] submeshes, Material[] materials, List<Object> owned)
        {
            var mesh = new Mesh { name = "Ultrasound probe " + name }; mesh.SetVertices(vertices); mesh.subMeshCount = submeshes.Length;
            for (int i = 0; i < submeshes.Length; i++) mesh.SetTriangles(submeshes[i], i);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); owned.Add(mesh);
            var g = new GameObject(name); g.transform.SetParent(root.transform, false);
            g.AddComponent<MeshFilter>().sharedMesh = mesh; g.AddComponent<MeshRenderer>().sharedMaterials = materials;
        }

        static (List<Vector3> v, List<int> t) Box(Vector3 centre, Vector3 size)
        {
            var v = new List<Vector3>(); var t = new List<int>(); var h = size / 2;
            void Face(Vector3 n, Vector3 a, Vector3 b)
            {
                int i = v.Count; var c = centre + Vector3.Scale(n, h);
                v.Add(c - Vector3.Scale(a, h) - Vector3.Scale(b, h)); v.Add(c + Vector3.Scale(a, h) - Vector3.Scale(b, h)); v.Add(c + Vector3.Scale(a, h) + Vector3.Scale(b, h)); v.Add(c - Vector3.Scale(a, h) + Vector3.Scale(b, h));
                t.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }
            Face(Vector3.right, Vector3.forward, Vector3.up); Face(Vector3.left, Vector3.back, Vector3.up); Face(Vector3.up, Vector3.right, Vector3.forward);
            Face(Vector3.down, Vector3.left, Vector3.forward); Face(Vector3.forward, Vector3.left, Vector3.up); Face(Vector3.back, Vector3.right, Vector3.up);
            return (v, t);
        }

        internal static (List<Vector3> v, List<int> t) Tube(List<Vector3> path, List<float> radii, int sides)
        {
            var v = new List<Vector3>(); var t = new List<int>(); var normal = Vector3.right;
            for (int k = 0; k < path.Count; k++)
            {
                var tangent = (path[Mathf.Min(k + 1, path.Count - 1)] - path[Mathf.Max(k - 1, 0)]).normalized;
                normal = Vector3.ProjectOnPlane(normal, tangent).normalized; var binormal = Vector3.Cross(tangent, normal); // parallel transport: no twist
                for (int i = 0; i < sides; i++) { float a = 2 * Mathf.PI * i / sides; v.Add(path[k] + radii[k] * (Mathf.Cos(a) * normal + Mathf.Sin(a) * binormal)); }
            }
            for (int k = 0; k + 1 < path.Count; k++) for (int i = 0; i < sides; i++)
            {
                int a = k * sides + i, b = k * sides + (i + 1) % sides, c = a + sides, d = b + sides; t.AddRange(new[] { a, b, c, b, d, c });
            }
            int end = v.Count; v.Add(path[path.Count - 1]);
            for (int i = 0; i < sides; i++) t.AddRange(new[] { (path.Count - 1) * sides + i, (path.Count - 1) * sides + (i + 1) % sides, end });
            return (v, t);
        }
    }
}
