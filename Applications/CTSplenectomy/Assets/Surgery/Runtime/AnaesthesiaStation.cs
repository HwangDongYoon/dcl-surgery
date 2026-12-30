using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DCL.Surgery
{
    /// <summary>The anaesthesia machine beside the head (modelled by tools/ct_splenectomy/anaesthesia_station.py, loaded with the room): here the tube in the
    /// patient's mouth, the two breathing hoses to the machine, and the picture on its monitor. Display only (user decision 2026-12-27); nothing can be
    /// operated and no gas is modelled. Lengths are display choices.</summary>
    sealed class AnaesthesiaStation : MonoBehaviour
    {
        const float TubeRadius = 0.0065f, HoseRadius = 0.0112f, Rib = 0.0017f, Pitch = 0.0066f, Cuff = 0.034f, Inside = 0.035f, Outside = 0.055f, Joint = 0.03f, Arm = 0.034f, Apart = 0.019f, Sag = 0.11f; // m
        const float UnderHem = 0.08f, Inward = 0.09f, Below = 0.035f, HeadZ = 0.80f, Settled = 1.5f; // m, m, m, m, s: where the hoses come out under the full drape; the cloth has come to rest
        internal static AnaesthesiaStation Current { get; private set; }
        internal PatientVitals Vitals => SurgerySession.Instance != null ? SurgerySession.Instance.Vitals : null;
        internal bool HosesUnderDrape { get; private set; }
        SurgeryWorld world; SurgerySession session; List<Renderer> machine; Bounds bounds; Vector3[] ports, ways, sockets; Vector3 mouth, along; bool blocked, drip, shown = true; float due, again = float.PositiveInfinity;
        MeshRenderer tube, joint, line, fall, tape, hub, tie; Renderer stand; readonly MeshRenderer[] hoses = new MeshRenderer[2], cables = new MeshRenderer[2]; readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

        internal static AnaesthesiaStation Create(GameObject scene, SurgeryProfile profile, List<Renderer> machine, float[] ports, float[] ways, float[] sockets)
        {
            var s = scene.AddComponent<AnaesthesiaStation>(); Current = s; s.world = scene.GetComponent<SurgeryWorld>(); s.machine = machine; s.bounds = machine[0].bounds; foreach (var r in machine) s.bounds.Encapsulate(r.bounds);
            Vector3 At(float[] v, int i) => new Vector3(v[3 * i], v[3 * i + 1], v[3 * i + 2]); s.ports = new[] { At(ports, 0), At(ports, 1) }; s.ways = new[] { At(ways, 0), At(ways, 1) }; s.sockets = new[] { At(sockets, 0), At(sockets, 1) };
            string who = PatientChoice.IsPharaoh ? "pharaoh" : "golden"; float rise = profile.Get("anaesthesia.tube_rise_" + who, "deg") * Mathf.Deg2Rad;
            s.mouth = new Vector3(0, profile.Get("anaesthesia.mouth_" + who + ".y", "m"), profile.Get("anaesthesia.mouth_" + who + ".z", "m")); s.along = new Vector3(0, Mathf.Sin(rise), Mathf.Cos(rise));
            // Clear or milky plastic lets part of the light through and throws back much less than white paint: as white, all of it burned out under the lamps, the ribs and the joints with it (N935).
            s.tube = s.Part("Endotracheal tube", new Color(0.62f, 0.63f, 0.58f), 0.75f, 0.35f); s.joint = s.Part("Breathing circuit connector", new Color(0.46f, 0.52f, 0.55f), 0.7f, 0.35f);
            for (int i = 0; i < 2; i++) s.hoses[i] = s.Part("Breathing hose " + (i + 1), new Color(0.56f, 0.59f, 0.585f), 0.6f, 0.35f);
            // Woven tape, half a millimetre a thread; pure white swallowed its creases (N469).
            s.fall = s.Part("Drip line to the table", new Color(0.64f, 0.67f, 0.665f), 0.7f, 0.45f); s.fall.shadowCastingMode = ShadowCastingMode.Off; s.stand = Array.Find(scene.GetComponentsInChildren<Renderer>(true), r => r.name.StartsWith("Room drip paper", StringComparison.Ordinal));
            s.line = s.Part("Drip line", new Color(0.64f, 0.67f, 0.665f), 0.7f, 0.45f); s.tape = s.Part("Catheter tape", new Color(0.66f, 0.65f, 0.61f), 0.15f, 0.42f); ExistingSurgicalScene.Detail(s.tape.sharedMaterial, "CottonDetail", 0.020f, 0.0761f, new Vector4(0.7f, 0.5f, 0.3f, 0)); s.tie = s.Part("Tube tie", new Color(0.70f, 0.69f, 0.65f), 0.12f, 0.42f); ExistingSurgicalScene.Detail(s.tie.sharedMaterial, "CottonDetail", 0.020f, 0.0761f, new Vector4(0.7f, 0.5f, 0.3f, 0)); s.hub = s.Part("Catheter hub", new Color(0.78f, 0.30f, 0.42f), 0.6f, 0.45f);
            for (int i = 0; i < 2; i++) s.cables[i] = s.Part("Monitor cable " + (i + 1), i == 0 ? new Color(0.62f, 0.65f, 0.66f) : new Color(0.30f, 0.34f, 0.37f), 0.45f);
            foreach (var r in machine) if (r.name == "Anaesthesia glass") Glass(r);
            // Many ceiling lamps leave no sharp shadow of a pipe or a hose; from one lamp they lay on the floor like a tangle of branches (N379). Only the bodies cast one.
            var bodies = new[] { "Anaesthesia housing", "Anaesthesia canister", "Anaesthesia black", "Anaesthesia white" };
            foreach (var r in machine) if (Array.IndexOf(bodies, r.name) < 0) r.shadowCastingMode = ShadowCastingMode.Off;
            foreach (var r in new[] { s.hoses[0], s.hoses[1], s.cables[0], s.cables[1] }) r.shadowCastingMode = ShadowCastingMode.Off;
            // Without a graphics device (-nographics self-tests) no letter can be drawn and the picture only raised errors.
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) s.Screen(machine.Find(r => r.name == "Anaesthesia monitor screen"));
            return s;
        }
        MeshRenderer Part(string name, Color colour, float smooth, float fill = 0) // fill: light of the room on the side away from the lamp; without it the white hoses looked half dark grey (N415)
        {
            var g = new GameObject(name); g.transform.SetParent(transform, false); g.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var m = new Material(Shader.Find(fill > 0 ? "DCL/RoomSurface" : "DCL/StandardLit")) { color = colour }; if (fill > 0) m.SetFloat("_Fill", fill); m.SetFloat("_Glossiness", smooth); m.SetFloat("_Metallic", 0); var mesh = new Mesh { name = name }; owned.Add(m); owned.Add(mesh);
            g.AddComponent<MeshFilter>().sharedMesh = mesh; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = m; return r;
        }
        // Clear plastic and glass: the dark base colour is added over what is behind, so only the reflections stay bright.
        internal static void Glass(Renderer r)
        {
            var m = r.sharedMaterial; m.SetFloat("_Mode", 3); m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0); m.renderQueue = (int)RenderQueue.Transparent; r.shadowCastingMode = ShadowCastingMode.Off;
        }
        // The picture of the room's monitor is the same element as the window on the learner's screen, drawn once into a texture when a number changes.
        void Screen(Renderer face)
        {
            var picture = new RenderTexture(448, 320, 0, RenderTextureFormat.ARGB32) { name = "Monitor picture", useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear }; owned.Add(picture);
            var settings = ScriptableObject.CreateInstance<PanelSettings>(); owned.Add(settings); settings.name = "Room monitor"; settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("SurgeryTheme");
            settings.targetTexture = picture; settings.clearColor = true; settings.colorClearValue = Color.black; settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            var host = new GameObject("Room monitor picture"); host.transform.SetParent(transform, false); var document = host.AddComponent<UIDocument>(); document.panelSettings = settings;
            document.rootVisualElement.pickingMode = PickingMode.Ignore; owned.Add(Localization.Watch(document.rootVisualElement)); document.rootVisualElement.Add(new VitalsMonitor(true));
            face.GetComponent<MeshFilter>().sharedMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            // Shown as a bright surface: the shader's emission variant is not in the build.
            var m = face.sharedMaterial; m.SetTexture("_MainTex", picture); m.SetColor("_Color", new Color(2.2f, 2.2f, 2.2f, 1)); m.SetFloat("_Glossiness", 0.1f); face.shadowCastingMode = ShadowCastingMode.Off;
        }
        void OnDestroy() { if (session != null) session.Changed -= Mark; foreach (var o in owned) if (o != null) Destroy(o); if (Current == this) Current = null; }
        void Mark() { due = 0; again = Time.unscaledTime + Settled; }
        /// <summary>A camera turned round to the head end would look at the patient through the machine: it steps aside, as a wall of the room does.</summary>
        internal void Clear(Ray view, float distance) { var b = bounds; b.Expand(0.1f); blocked = b.IntersectRay(view, out float hit) && hit < distance; }

        void LateUpdate()
        {
            if (session == null && SurgerySession.Instance != null) { session = SurgerySession.Instance; session.Changed += Mark; }
            bool now = !blocked && !UltrasoundGuide.Active; // an ultrasound examination is done awake
            if (now != shown) { shown = now; foreach (var r in machine) r.enabled = shown; Show(); }
            if (line.enabled != (drip && shown && world.LimbTiesShown)) Show();
            bool stands = stand != null && stand.enabled; if (fall.enabled != stands) fall.enabled = stands; // the stand steps aside for a camera behind it
            if (Time.unscaledTime >= again) { again = float.PositiveInfinity; due = 0; }
            if (due > Time.unscaledTime) return; due = float.PositiveInfinity; Build();
        }
        void Show() { tube.enabled = joint.enabled = tie.enabled = shown && !HosesUnderDrape; foreach (var h in hoses) h.enabled = shown; foreach (var c in cables) c.enabled = shown; line.enabled = tape.enabled = hub.enabled = drip && shown && world.LimbTiesShown; }
        void Build()
        {
            HosesUnderDrape = world.FullDrapeVisible; cloth = HosesUnderDrape ? world.FullDrapeBeyond(0.15f, 0.35f) : null; var from = new Vector3[2]; Vector3 way;
            if (HosesUnderDrape)
            {
                // Under the full drape nobody sees the head: only the hoses that come out below its hem are drawn.
                Hem(HeadZ, out var end); way = Vector3.down;
                for (int i = 0; i < 2; i++) from[i] = end + new Vector3(0, 0, (i == 0 ? 1 : -1) * Apart);
            }
            else
            {
                way = along; var end = mouth + along * Outside; if (world.PatientBody is Transform patient) Tie(patient); Sweep(tube, new List<Vector3> { mouth - along * Inside, mouth, end }, k => TubeRadius, 32);
                var fork = end + along * Joint; var body = new List<Vector3> { end - along * 0.012f, end, fork, fork + along * 0.005f, fork + along * 0.008f }; Sweep(joint, body, k => TubeRadius * (k == 0 ? 1.25f : k < 3 ? 1.45f : k == 3 ? 1.2f : 0.6f), 32); // 14 sides showed as an octagon from close up (N685)
                var mesh = joint.GetComponent<MeshFilter>().sharedMesh; var pieces = new CombineInstance[3]; pieces[0] = new CombineInstance { mesh = Instantiate(mesh), transform = Matrix4x4.identity };
                for (int i = 0; i < 2; i++)
                {
                    from[i] = fork + along * Arm + new Vector3((i == 0 ? -1 : 1) * Apart, 0, 0); var arm = new Mesh();
                    // Each arm begins inside the body and swings out in a curve; it stuck through the body with a cut end and had one corner (N563).
                    var out1 = new Vector3((i == 0 ? -1 : 1) * Apart, 0, 0); var way3 = Smooth(new List<Vector3> { fork - along * 0.012f, fork + out1 * 0.12f, Vector3.Lerp(fork, fork + along * Arm, 0.45f) + out1 * 0.58f, from[i] - along * 0.004f, from[i] + along * 0.01f });
                    var v = UltrasoundProbeModel.Tube(way3, way3.ConvertAll(_ => TubeRadius * 1.3f), 32);
                    arm.SetVertices(v.v); arm.SetTriangles(v.t, 0); pieces[i + 1] = new CombineInstance { mesh = arm, transform = Matrix4x4.identity };
                }
                mesh.Clear(); mesh.CombineMeshes(pieces, true); mesh.RecalculateNormals(); mesh.RecalculateBounds(); foreach (var p in pieces) Destroy(p.mesh);
            }
            // Each hose goes to the port on its own side, so that the two do not cross.
            int first = (from[0] - ports[0]).sqrMagnitude + (from[1] - ports[1]).sqrMagnitude <= (from[0] - ports[1]).sqrMagnitude + (from[1] - ports[0]).sqrMagnitude ? 0 : 1;
            for (int i = 0; i < 2; i++) { int p = i ^ first; Hose(hoses[i], from[i], way, ports[p], ways[p], HosesUnderDrape ? 0 : Sag); }
            // The cables of the monitor hang down and end under the drape, or lie on the table and go under the patient's side.
            var top = world.TableHeadCorner;
            for (int i = 0; i < 2; i++)
            {
                var a = sockets[i]; float s = 0.012f * i, loose = 0.07f * i; List<Vector3> way2; // the second one hangs looser, so that the two do not run like a pair of rods (N358)
                if (HosesUnderDrape) { var hem = Hem(HeadZ - 0.06f, out var end); way2 = new List<Vector3> { a, a + new Vector3(0, -0.02f, -0.03f), Hang(a, hem, 0.16f + loose, 0.36f, 0.14f - loose, HeadZ, s), Hang(a, hem, 0.24f + loose, 0.80f, 0.44f + loose, HeadZ, s), new Vector3(hem.x + 0.10f, hem.y - 0.15f - 2 * s, HeadZ + 0.03f + s), new Vector3(end.x, end.y, HeadZ - 0.07f + s) }; }
                else way2 = new List<Vector3> { a, a + new Vector3(0, -0.02f, -0.03f), Hang(a, top, 0.20f + loose, 0.36f, 0.32f - loose, top.z, s), Hang(a, top, 0.42f + loose, 0.84f, 0.78f, top.z, s), new Vector3(top.x + 0.02f, top.y + 0.012f, top.z - 0.10f + s), new Vector3(top.x - 0.06f, top.y + 0.006f, top.z - 0.16f + 2.5f * s), new Vector3(0.12f, top.y + 0.006f, top.z - 0.30f + 3 * s), new Vector3(0.03f, top.y + 0.006f, top.z - 0.42f + s) };
                float thick = i == 0 ? 0.0024f : 0.0032f; var lain = Smooth(way2); if (!HosesUnderDrape) Lie(lain, thick);
                Sweep(cables[i], lain, k => thick);
            }
            drip = world.CatheterSite(out var ring, out var limb, out var front); if (drip) Drip(ring, limb, front, top.y); Fall(drip); Show();
        }
        // The gauze that ties the tube to the muzzle, laid on the outline of each patient by tools/ct_splenectomy/tube_tie.py; the tube stuck in the hair of a closed
        // mouth (N554). Vertices in patient metres.
        void Tie(Transform body)
        {
            var b = Resources.Load<TextAsset>(PatientChoice.IsPharaoh ? "TubeTiePharaoh" : "TubeTieGolden").bytes; int n = BitConverter.ToInt32(b, 0), m = BitConverter.ToInt32(b, 4); if (b.Length != 8 + 12 * n + 4 * m) throw new System.IO.InvalidDataException("Tube tie malformed");
            var v = new Vector3[n]; for (int i = 0; i < n; i++) v[i] = body.TransformPoint(new Vector3(BitConverter.ToSingle(b, 8 + 12 * i), BitConverter.ToSingle(b, 12 + 12 * i), BitConverter.ToSingle(b, 16 + 12 * i)));
            var t = new int[m]; Buffer.BlockCopy(b, 8 + 12 * n, t, 0, 4 * m); var mesh = tie.GetComponent<MeshFilter>().sharedMesh; mesh.Clear(); mesh.vertices = v; mesh.triangles = t; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }
        // The line hangs from the roller clamp on the stand (operating_room.py) in a slack loop, comes over the edge of the table, lies on it, and runs in a
        // loose loop up to a catheter in the vein on the front of the foreleg, held by a band of tape (N410). 25 mm tape and the way of the line are display choices.
        // No bend from the clamp to the table is narrower than 38 mm (N693). The loop leans towards the tail: straight across the table, its way up and its way on hid each other from the head side, and the line seemed to end in the air (N723). The last two points: over the rail and over the edge of the table.
        static readonly Vector3[] Hanging = { new Vector3(0.660f, 0.401f, 0.424f), new Vector3(0.650f, 0.201f, 0.462f), new Vector3(0.648f, 0.021f, 0.482f), new Vector3(0.640f, -0.159f, 0.455f), new Vector3(0.605f, -0.279f, 0.418f), new Vector3(0.550f, -0.324f, 0.375f),
            new Vector3(0.4585f, -0.3104f, 0.3415f), new Vector3(0.430f, -0.239f, 0.3435f), new Vector3(0.420f, -0.138f, 0.386f), new Vector3(0.353f, -0.0835f, 0.4555f), new Vector3(0.2945f, -0.0705f, 0.518f) };
        const int Loop = 6, Spread = 14 * 7 + 1, Edge = 14 * 9; const float LineRadius = 0.0022f; // points down to the bottom of the loop; steps of the smoothed way: where the bends start to spread, where the part on the table begins
        List<Vector3> course;
        // The outermost point of the full drape at z, and a place inside it that lies below the cloth: where the hem stands out in a slant, ends 8 cm above it came through (N703).
        List<Vector3> cloth;
        Vector3 Hem(float z, out Vector3 inside)
        {
            const float near = 0.03f; var hem = new Vector3(0, 0, z); foreach (var p in cloth) if (Mathf.Abs(p.z - z) < near && p.x > hem.x) hem = new Vector3(p.x, p.y, z);
            float x = hem.x - Inward, y = hem.y + UnderHem; foreach (var p in cloth) if (Mathf.Abs(p.z - z) < 2 * near && Mathf.Abs(p.x - x) < near) y = Mathf.Min(y, p.y - Below);
            inside = new Vector3(x, y, z); return hem;
        }
        // The part from the stand to the table. Under the full drape it goes in below the hem, as the cables do: its fixed end stood out of the cloth (N698).
        void Fall(bool drawn)
        {
            List<Vector3> way;
            if (HosesUnderDrape)
            {
                var hem = Hem(0.45f, out var end); way = new List<Vector3>(Hanging).GetRange(0, Loop);
                way.Add(new Vector3(hem.x + 0.03f, Mathf.Min(way[Loop - 1].y + 0.01f, hem.y - 0.06f), 0.45f)); way.Add(end); way = Smooth(way);
            }
            else way = (drawn ? course : Smooth(new List<Vector3>(Hanging))).GetRange(0, Edge + 1);
            var thin = new List<Vector3>(); for (int i = 0; i < way.Count; i += 2) thin.Add(way[i]); if (way.Count % 2 == 0) thin.Add(way[way.Count - 1]);
            Sweep(fall, thin, k => LineRadius, 10);
        }
        void Drip(Vector3[] ring, Vector3 limb, Vector3 front, float table)
        {
            const int around = 48; const float r = LineRadius; Tape(ring, limb, around);
            Vector3 vein = ring[2 * around] + front * 0.0012f, mouthpiece = vein + limb * 0.013f; Sweep(hub, new List<Vector3> { vein - limb * 0.006f, vein + limb * 0.004f, mouthpiece }, k => k == 2 ? 0.0034f : 0.0026f);
            // The way over the table: over its edge, a little way in, then in one wide bend to the head end, over the two cables of the monitor, round behind the paw
            // and up to the hub. The leg of Pharaoh lies near the edge: there the line comes down from the hub in one open loop. With a way in and back again it
            // turned in a hook of 5 mm beside the rail, in which a real line would kink (N555, N693). Checked against the skin of golden: at least 4 mm free up to the hub, 3 mm over the cables.
            const float over = 0.016f; Vector3 ahead = new Vector3(limb.x, 0, limb.z).normalized, aside = new Vector3(ahead.z, 0, -ahead.x); float high = mouthpiece.y - table;
            Vector3 At(float forward, float sideways, float y) { var p = mouthpiece + ahead * forward + aside * sideways; p.y = table + y; return p; }
            Vector3 first = new Vector3(0.235f, table + 0.006f, 0.54f), turn = At(0.06f, 0.12f, over);
            var middle = (first + turn) / 2; middle.y = table + 0.013f; var way = new List<Vector3>(Hanging);
            if (turn.x < 0.285f) way.AddRange(new[] { first, middle, turn, At(0.09f, 0.035f, Mathf.Max(over, high * 0.25f)) });
            else way.AddRange(new[] { new Vector3(0.261f, table - 0.004f, 0.537f), new Vector3(0.221f, table + 0.016f, 0.5965f), new Vector3(0.235f, table + 0.106f, 0.642f) });
            way.AddRange(new[] { At(0.055f, 0.010f, Mathf.Max(0.006f, high * 0.8f)), mouthpiece + limb * 0.022f + front * 0.004f, mouthpiece - limb * 0.004f }); course = Smooth(way);
            // Tubing is springy: what is left of the corners between the points spreads out.
            for (int pass = 0; pass < 25; pass++) { var before = course[Spread - 1]; for (int i = Spread; i < course.Count - 4; i++) { var p = (before + 2 * course[i] + course[i + 1]) / 4; before = course[i]; if (p.x < 0.33f) p.y = Mathf.Max(p.y, table + r); course[i] = p; } }
            Sweep(line, course.GetRange(Edge, course.Count - Edge), k => r);
        }
        // The tape goes round the measured outline of the limb a little more than once: its end lies on the first turn, slightly askew, on the upper side of the leg
        // where it is seen. Both edges come down to the skin and fine creases run across it; one plain ring looked like a paper cup (N463).
        void Tape(Vector3[] ring, Vector3 limb, int around)
        {
            const int fine = 160, lap = 26; float[] across = { 0, 0.03f, 0.09f, 0.20f, 0.35f, 0.50f, 0.65f, 0.80f, 0.91f, 0.97f, 1 }, drop = { 1.9f, 1.0f, 0.3f, 0, 0, 0, 0, 0, 0.3f, 1.0f, 1.9f }; int rows = across.Length;
            var middle = new Vector3[3]; for (int k = 0; k < 3; k++) for (int i = 0; i < around; i++) middle[k] += ring[k * around + i] / around;
            int top = 0; for (int i = 1; i < around; i++) if (ring[around + i].y > ring[around + top].y) top = i;
            Vector3 On(int k, float at)
            {
                int i = Mathf.FloorToInt(at); float t = at - i; Vector3 P(int j) => ring[k * around + (i + j + 2 * around) % around]; Vector3 a = P(-1), b = P(0), c = P(1), d = P(2);
                return 0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
            }
            var v = new List<Vector3>(); var t3 = new List<int>(); int columns = fine + lap + 2;
            for (int c = 0; c < columns; c++)
            {
                bool cut = c == columns - 1; int step = Mathf.Min(c, fine + lap); float turn = (step - fine - lap) / (float)fine, at = top + turn * around, second = Mathf.SmoothStep(0, 1, (step - fine + 6) / 6f); // the last column drops from the cut end to the turn below
                for (int j = 0; j < rows; j++)
                {
                    float w = across[j], h = 2 * w; int k = h < 1 ? 0 : 1; Vector3 p = Vector3.Lerp(On(k, at), On(k + 1, at), h - k), axis = Vector3.Lerp(middle[k], middle[k + 1], h - k), out1 = (p - axis).normalized;
                    float angle = turn * 2 * Mathf.PI, crease = 0.16f * Mathf.Sin(23 * angle + 5 * w) * Mathf.Sin(3 * angle + 1.3f) + 0.10f * Mathf.Sin(41 * angle - 7 * w + 0.8f) + 0.12f * Mathf.Sin(9 * angle + 11 * w);
                    v.Add(p + out1 * (0.001f * (-drop[j] + crease * (drop[j] > 1.5f ? 0 : 1) + (cut ? 0 : 0.7f * second))) + limb * (0.0016f * second - 0.0008f));
                }
            }
            bool turned = Vector3.Dot(Vector3.Cross(v[rows + 5] - v[5], v[6] - v[5]), v[5] - middle[1]) < 0;
            for (int c = 0; c < columns - 1; c++) for (int j = 0; j < rows - 1; j++) { int a = c * rows + j, b = a + rows, d = a + 1, e = b + 1; t3.AddRange(turned ? new[] { a, d, b, b, d, e } : new[] { a, b, d, b, e, d }); }
            var mesh = tape.GetComponent<MeshFilter>().sharedMesh; mesh.Clear(); mesh.SetVertices(v); mesh.SetTriangles(t3, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }
        // A cable climbs over whatever lies on the table: on the flat course it ran into the mattress of Pharaoh, and its cut end showed (N572).
        void Lie(List<Vector3> way, float thick)
        {
            const float climb = 0.7f; int n = way.Count; var need = new float[n]; for (int i = 0; i < n; i++) need[i] = world.SupportHeight(way[i].x, way[i].z) + thick + 0.001f;
            for (int i = 0; i < n; i++) { var p = way[i]; for (int j = 0; j < n; j++) p.y = Mathf.Max(p.y, need[j] - climb * new Vector2(way[j].x - p.x, way[j].z - p.z).magnitude); way[i] = p; }
            for (int pass = 0; pass < 6; pass++) for (int i = 1; i < n - 1; i++) { var p = way[i]; p.y = Mathf.Max(need[i], (way[i - 1].y + 2 * p.y + way[i + 1].y) / 4); way[i] = p; }
        }
        // A cable falls almost straight from its socket and only then swings over to where it ends; a line from one to the other looked like a stick (N295).
        static Vector3 Hang(Vector3 a, Vector3 end, float over, float down, float along, float z, float s) => new Vector3(Mathf.Lerp(a.x, end.x, over), Mathf.Lerp(a.y, end.y, down) - 2 * s, Mathf.Lerp(a.z, z, along) + s);
        static void Hose(MeshRenderer target, Vector3 a, Vector3 out1, Vector3 b, Vector3 out2, float sag)
        {
            float reach = Mathf.Max(0.12f, Vector3.Distance(a, b) * (sag > 0 ? 0.25f : 0.38f)); Vector3 c1 = a + out1 * reach, c2 = b + out2 * reach; var dense = new List<Vector3>();
            for (int i = 0; i <= 200; i++) { float t = i / 200f, u = 1 - t; dense.Add(u * u * u * a + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * b + Vector3.down * (sag * 16 * t * t * u * u)); }
            var path = new List<Vector3> { a }; float step = Pitch / 4, left = step;
            for (int i = 1; i < dense.Count; i++) { float l = Vector3.Distance(dense[i - 1], dense[i]), at = left; for (; at <= l; at += step) path.Add(Vector3.Lerp(dense[i - 1], dense[i], at / l)); left = at - l; }
            int cuff = Mathf.RoundToInt(Cuff / step), last = path.Count - 1; // plain sleeve at both ends
            Sweep(target, path, k => k <= cuff || k >= last - cuff ? HoseRadius + Rib * 1.5f : HoseRadius + (k % 4 == 1 || k % 4 == 2 ? Rib : 0));
            Sleeve(target, path, 0, 1, cuff); Sleeve(target, path, last, -1, cuff);
        }
        static List<Vector3> Smooth(List<Vector3> p)
        {
            var path = new List<Vector3>();
            for (int i = 0; i < p.Count - 1; i++) for (int k = 0; k < 14; k++)
            {
                Vector3 a = p[Mathf.Max(i - 1, 0)], b = p[i], c = p[i + 1], d = p[Mathf.Min(i + 2, p.Count - 1)]; float t = k / 14f;
                path.Add(0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t));
            }
            path.Add(p[p.Count - 1]); return path;
        }
        // The plain sleeve at an end of a hose, round and with a rounded lip, over the 14 sides that serve the ribs (N685).
        static void Sleeve(MeshRenderer target, List<Vector3> path, int end, int step, int cuff)
        {
            const float wide = HoseRadius + Rib * 1.5f + 0.0003f; Vector3 lip = (path[end] - path[end + step]).normalized * 0.0015f; var way = new List<Vector3> { path[end] + lip, path[end] + lip * 0.3f }; var radii = new List<float> { wide - 0.0014f, wide };
            for (int k = 4; k <= cuff; k += 4) { way.Add(path[end + step * k]); radii.Add(wide); }
            way.Add(path[end + step * (cuff + 1)]); radii.Add(wide - 0.0014f);
            var ring = UltrasoundProbeModel.Tube(way, radii, 36); var mesh = target.GetComponent<MeshFilter>().sharedMesh; int from = mesh.vertexCount; var v = new List<Vector3>(mesh.vertices); var t = new List<int>(mesh.triangles);
            v.AddRange(ring.v); foreach (int i in ring.t) t.Add(i + from);
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }
        static void Sweep(MeshRenderer target, List<Vector3> path, Func<int, float> radius, int sides = 14)
        {
            var radii = new List<float>(); for (int i = 0; i < path.Count; i++) radii.Add(radius(i)); var tube = UltrasoundProbeModel.Tube(path, radii, sides); var mesh = target.GetComponent<MeshFilter>().sharedMesh;
            mesh.Clear(); mesh.indexFormat = IndexFormat.UInt32; mesh.SetVertices(tube.v); mesh.SetTriangles(tube.t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        }
    }
    public sealed partial class SurgeryWorld
    {
        internal List<Vector3> FullDrapeBeyond(float x, float z) => procedureVisuals.FullDrapeBeyond(x, z);
        internal bool LimbTiesShown => limbTies != null && limbTies.Shown;
        [Serializable] sealed class CatheterFile { public Catheter iv; }
        [Serializable] sealed class Catheter { public float[] axis, front, ring; }
        /// <summary>Where the drip enters: the outline of the tape on the far foreleg, measured on the patient (tools/pharaoh_patient/iv_site.py): 3 rows of 48 points
        /// from the elbow to the wrist, the first of each row over the vein. limb points to the paw, front to the side of the vein.</summary>
        internal bool CatheterSite(out Vector3[] ring, out Vector3 limb, out Vector3 front)
        {
            ring = null; limb = front = Vector3.zero; if (patientAsset == null || !ExteriorShown) return false; var iv = JsonUtility.FromJson<CatheterFile>(Resources.Load<TextAsset>(PatientChoice.Folder + "ties").text)?.iv; if (iv?.ring == null || iv.ring.Length == 0) return false;
            if (iv.ring.Length != 432 || iv.axis.Length != 3 || iv.front.Length != 3) throw new System.IO.InvalidDataException("Catheter site malformed");
            var body = patientAsset.transform; ring = new Vector3[144]; for (int i = 0; i < 144; i++) ring[i] = body.TransformPoint(new Vector3(iv.ring[3 * i], iv.ring[3 * i + 1], iv.ring[3 * i + 2]));
            limb = body.TransformDirection(new Vector3(iv.axis[0], iv.axis[1], iv.axis[2])).normalized; front = body.TransformDirection(new Vector3(iv.front[0], iv.front[1], iv.front[2])).normalized; return true;
        }
        internal Transform PatientBody => ExteriorShown ? patientAsset.transform : null;
        internal float SupportHeight(float x, float z) => existing.TableHeight(x, z); // the table, or the mattress on it
        internal Vector3 TableHeadCorner => existing.WorkingTableBounds.max; // far side, head end, top
    }
}
