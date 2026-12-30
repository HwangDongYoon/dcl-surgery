using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Organ = DCL.Surgery.UltrasoundScanner.Organ;

namespace DCL.Surgery
{
    // Ultrasound guide (user 2026-12-10): a home-menu mode apart from the surgical protocol. The left 3/5 of the screen shows the V59
    // patient with the probe and its scan plane; the right 2/5 shows the synthetic B-mode image. The organ-colour slider tints the
    // organs in the image, and pointing at the image or the legend highlights one organ and names it.
    public sealed class UltrasoundGuide : MonoBehaviour
    {
        public static bool Active => instance != null;
        static UltrasoundGuide instance;
        const float ViewShare = 0.6f;

        SurgeryWorld world; Camera cam; List<Renderer> covers = new List<Renderer>(); Rect priorRect; Vector3 priorOrbit, priorFocus;
        UltrasoundScanner scanner; Texture2D image; readonly Dictionary<Organ, Vector3> organCentres = new Dictionary<Organ, Vector3>();
        GameObject probe, fan; Transform cableAnchor; Mesh cableMesh, fanMesh; Material fanMaterial; Material[] probeMaterials; readonly List<UnityEngine.Object> probeMeshes = new List<UnityEngine.Object>();
        Vector2 probeXZ; float rotation, tilt, highlight = 0, gain = 1, compare; int probeType; Organ hovered = Organ.Air, legendHovered = Organ.Air, pinned = Organ.Air, dominant = Organ.Air, sweepOrgan = Organ.Air;
        bool dragging, panning, dirty = true, recolour, frozen, sweeping, breathing = true; float breathTime; Button breathButton;
        // Breathing: the organs slide cranio-caudally under the probe, with a pause at end-expiration. About 17 breaths a minute and
        // 6 mm of organ travel: display choices for a resting dog, not measured. Persistence keeps 35 % of the previous frame while
        // the image runs continuously (scanners average frames; a single still scan has nothing to average).
        const float BreathPeriod = 3.5f, Excursion = 0.006f, Persistence = 0.35f;
        Vector3 Breath(float time) => Vector3.forward * (Excursion * Mathf.Pow(0.5f - 0.5f * Mathf.Cos(time * 2 * Mathf.PI / BreathPeriod), 2));
        readonly List<Vector3> kidneyCentres = new List<Vector3>(); // left and right
        readonly Dictionary<Organ, Vector3> organSizes = new Dictionary<Organ, Vector3>();
        Vector2 sweepCentre, sweepAxis; float sweepAmplitude, sweepPhase;
        Vector3 contact, beam, lateral;
        // Patient position (user 2026-12-12): untied dorsal or lateral recumbency. The probe, the scan and the organs stay in the frame
        // the patient was installed in; frame maps it to where the turned patient is shown.
        static readonly string[] Positions = { "복배상 (등을 바닥에)", "우측 외측상 (오른쪽을 바닥에)", "좌측 외측상 (왼쪽을 바닥에)" };
        int position = 1; Matrix4x4 frame = Matrix4x4.identity; readonly List<Button> positionButtons = new List<Button>();
        Vector3 Shown(Vector3 installed) => frame.MultiplyPoint3x4(installed);
        void SetPosition(int next)
        {
            position = next; cableShift = 0; stood = false; frame = world.UltrasoundPosition(position); UpdateProbe(); UpdateFan();
            // Dorsal: from above the abdomen. Lateral: from the ventral side, which now faces sideways.
            var ventral = frame.MultiplyVector(Vector3.up);
            world.CameraFocus = Shown(contact); world.CameraOrbit = position == 1 ? new Vector3(priorOrbit.x, 55, 0.45f) : new Vector3(ventral.x < 0 ? 60 : -60, 35, 0.6f);
            for (int i = 0; i < positionButtons.Count; i++) positionButtons[i].style.backgroundColor = i + 1 == position ? new Color(0.1f, 0.3f, 0.4f) : new Color(0.14f, 0.17f, 0.21f);
        }
        // UI
        PanelSettings settings; UIDocument document; VisualElement root, imageBox, nameLayer, legend, probeRow; Image view;
        Label focusLabel, readout, probeUse, imageTitle, frozenBadge, anatomyTag, scanTag, cardText; Slider depthSlider, colourSlider, compareSlider; Button presetButton, sweepButton, freezeButton; VisualElement presetMenu;
        readonly List<Button> probeButtons = new List<Button>(); readonly Dictionary<Organ, Label> nameTags = new Dictionary<Organ, Label>(); readonly Dictionary<Organ, VisualElement> chips = new Dictionary<Organ, VisualElement>();

        // Scan presets (reference apps: an organ and a plane, then a slow sweep through the organ).
        static readonly (string name, Organ organ, float rotation)[] Presets = {
            ("간 · 세로 훑기", Organ.Liver, 0), ("간 · 가로 훑기", Organ.Liver, 90), ("비장 · 세로 훑기", Organ.Spleen, 0), ("비장 · 가로 훑기", Organ.Spleen, 90),
            ("비장 종괴 · 가로 훑기", Organ.Lesion, 90), ("신장 · 세로 훑기", Organ.Kidney, 0), ("신장 · 가로 훑기", Organ.Kidney, 90), ("위 · 가로 훑기", Organ.Stomach, 90), ("장 · 세로 훑기", Organ.Bowel, 0) };
        const string FreeScan = "자유 스캔";
        // Description card: what each structure looks like on ultrasound (general teaching points; the image here is synthetic).
        static readonly string[] Notes = { "", 
            "피부·피하지방·근육이 띠 모양 층으로 겹쳐 보입니다. 장기보다 먼저, 영상 맨 위에 나옵니다.",
            "고르고 고운 반점 무늬의 중간 밝기. 같은 깊이에서 보통 비장보다 어둡습니다. 안쪽 혈관은 검은 관으로 보입니다.",
            "간보다 밝고 더 촘촘하고 고른 무늬. 몸 왼쪽 앞배, 위 옆에 납작하게 놓입니다.",
            "이 프로그램이 넣은 가상 병변입니다. 주변 비장과 다른 고르지 않은 밝기로 보입니다. 실제 종괴의 모양은 다양합니다.",
            "밝은 바깥층(피질)과 어두운 안쪽(수질)이 구분됩니다. 척추 양옆, 깊은 등쪽에 있습니다.",
            "벽이 밝은 층과 어두운 층이 번갈아 보입니다. 안의 내용물(음식·액체·가스)에 따라 모습이 달라집니다.",
            "얇은 층 구조의 벽. 가스가 든 곳은 밝은 선 뒤로 흐린 그림자와 반복되는 띠(잔향)가 생깁니다.",
            "검은(무에코) 관 모양. 실제 검사에서는 도플러로 박동하는 흐름을 확인합니다.",
            "검은(무에코) 관 모양. 탐촉자로 누르면 동맥보다 쉽게 눌립니다.",
            "표면이 아주 밝은 선으로 보이고, 그 뒤는 소리가 지나가지 못해 검은 그림자(음향 음영)가 생깁니다." };

        public static void Enter(SurgerySession session)
        {
            if (instance != null || session == null || !session.IsHome) return;
            var world = session.GetComponent<SurgeryWorld>(); if (world == null || world.UltrasoundCamera == null) return;
            instance = new GameObject("Ultrasound guide").AddComponent<UltrasoundGuide>();
            instance.Begin(world);
        }

        void Begin(SurgeryWorld target)
        {
            world = target; cam = world.UltrasoundCamera;
            var sources = new List<(string, MeshFilter)>(world.UltrasoundSources());
            foreach (var (id, filter) in sources)
            {
                var b = filter.sharedMesh.bounds; var centre = filter.transform.TransformPoint(b.center);
                if (id == "kidneys")
                {
                    // One mesh, two kidneys at different heights and levels: the middle of its box, or of half of it, lies in neither. Each side's own centre.
                    foreach (int side in new[] { 1, -1 })
                    {
                        var sum = Vector3.zero; int count = 0; foreach (var v in filter.sharedMesh.vertices) if ((v.x - b.center.x) * side > 0) { sum += v; count++; }
                        if (count > 0) kidneyCentres.Add(filter.transform.TransformPoint(sum / count));
                    }
                    if (kidneyCentres.Count > 0) centre = kidneyCentres[0];
                }
                Organ o = id switch { "liver" => Organ.Liver, "spleen" => Organ.Spleen, "lesion" => Organ.Lesion, "kidneys" => Organ.Kidney, "stomach" => Organ.Stomach, "bowel" => Organ.Bowel, _ => Organ.Air };
                if (o != Organ.Air) { organCentres[o] = centre; var size = Vector3.Scale(b.size, filter.transform.lossyScale); organSizes[o] = new Vector3(Mathf.Abs(size.x) * (o == Organ.Kidney ? 0.5f : 1), Mathf.Abs(size.y), Mathf.Abs(size.z)); }
            }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            // Pharaoh (user 2026-12-12, "스캔을 피부에 맞춤"): its exterior is not the CT's own, so the scan fits the CT anatomy to it.
            scanner = new UltrasoundScanner(sources, world.UltrasoundCtUnfit(), world.UltrasoundSkinHeight);
            foreach (var o in new List<Organ>(organCentres.Keys)) if (o != Organ.Spleen && o != Organ.Lesion) organCentres[o] = scanner.Stretched(organCentres[o]);
            for (int i = 0; i < kidneyCentres.Count; i++) kidneyCentres[i] = scanner.Stretched(kidneyCentres[i]);
            Debug.Log("DCL_US ready colliders ms=" + ((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0") + " world=" + world.transform.position);
            image = new Texture2D(UltrasoundScanner.Width, UltrasoundScanner.Height, TextureFormat.RGBA32, false) { name = "Ultrasound image", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            if (organCentres.TryGetValue(Organ.Liver, out var start0)) probeXZ = new Vector2(start0.x, start0.z);
            BuildVisuals(); BuildUI();
            SurgeryUI.SetHidden(true); covers = world.UltrasoundHideCovers();
            priorRect = cam.rect; priorOrbit = world.CameraOrbit; priorFocus = world.CameraFocus;
            cam.rect = new Rect(0, 0, ViewShare, 1); SurgeryWorld.UltrasoundFraming = true;
            world.UltrasoundClip(true); AimAt(Organ.Liver); SetPosition(1);
        }

        public void Exit()
        {
            if (instance != this) return;
            SurgeryWorld.UltrasoundFraming = false; world.UltrasoundPosition(0); world.UltrasoundClip(false); cam.rect = priorRect; world.CameraOrbit = priorOrbit; world.CameraFocus = priorFocus;
            SurgeryUI.SetHidden(false); foreach (var r in covers) if (r != null) r.enabled = true;
            Shader.SetGlobalVector("_DCLGelAlong", Vector4.zero); scanner.Dispose(); Destroy(probe); foreach (var m in probeMeshes) Destroy(m); foreach (var m in probeMaterials) Destroy(m); Destroy(fan); Destroy(fanMesh); Destroy(fanMaterial); Destroy(image); Destroy(settings);
            instance = null; Destroy(gameObject);
        }

        // Puts the probe on the ventral skin straight above an organ, scan plane along the body.
        public void AimAt(Organ organ)
        {
            if (!organCentres.TryGetValue(organ, out var c)) c = organCentres.TryGetValue(Organ.Liver, out var liver) ? liver : Vector3.zero;
            StopSweep(); rotation = 0;
            if (organ != Organ.Kidney || kidneyCentres.Count < 2 || frozen || depthSlider == null) { AimAt(organ, c); InView(); Choose(organ); return; }
            // Of the two kidneys the probe takes the one that shows more.
            int most = -1; Vector2 bestXZ = default; float bestTilt = 0, bestDepth = 0;
            foreach (var one in kidneyCentres)
            {
                rotation = 0; AimAt(organ, one); int shown = rotation == 0 ? Shows(organ) : 0; if (shown <= most) continue;
                most = shown; bestXZ = probeXZ; bestTilt = tilt; bestDepth = scanner.Depth; organCentres[organ] = one;
            }
            probeXZ = bestXZ; rotation = 0; tilt = bestTilt; UpdateProbe(); scanner.SetProbe(probeType, bestDepth); depthSlider.SetValueWithoutNotify(scanner.Depth * 100); InView(); Choose(organ);
            // Where a limb closes the place over the organ, the probe was still where it stood before.
            void InView() { if (depthSlider != null && !frozen && organCentres.ContainsKey(organ) && (rotation != 0 || Shows(organ) == 0)) Around(organ, 0); }
        }
        // The organ the user chose, and where the probe was put for it: the title names it until the probe is moved.
        Organ chosen = Organ.Air; (Vector2, float, float) chosenAt;
        void Choose(Organ organ) { chosen = organ; chosenAt = (probeXZ, rotation, tilt); recolour = true; }
        void AimAt(Organ organ, Vector3 c)
        {
            probeXZ = new Vector2(c.x, c.z); tilt = 0; dirty = true; UpdateProbe();
            if (depthSlider == null) return;
            // Depth that shows the organ with 3 cm to spare below its centre.
            void Depth() => scanner.SetProbe(probeType, Vector3.Distance(contact, c) + 0.03f);
            Depth();
            // Where the skin is steep (the Pharaoh's deep chest and tucked belly) the beam from straight above passes the organ, or
            // starts outside the CT body and stays black. The probe then backs away against the beam's lean, up to 15 cm over clipped
            // skin, and takes the place that shows the most of the organ. An organ that shows from straight above keeps that place,
            // unless the beam leans more than 30 degrees (0.5) and the organ fills under a tenth of the image (Pharaoh kidney, stomach).
            // ponytail: up to 21 trial scans (about 0.15 s) on such a preset, twice for the kidneys; solve the contact from the skin slope if the hitch is felt.
            var lean = new Vector2(beam.x, beam.z);
            bool there = probeXZ == new Vector2(c.x, c.z) && rotation == 0; // not so where a limb leaves no room for the handle
            int most = !frozen && organCentres.ContainsKey(organ) ? there ? Shows(organ) : 0 : -1; // an organ that does not show is searched for whatever the lean
            int fan = 0; foreach (int a in scanner.Area) fan += a;
            if (most == 0 || most > 0 && lean.magnitude > 0.5f && most * 10 < fan)
            {
                // At each place the probe is rocked toward the organ, as a scanning hand does.
                var best = probeXZ; float bestRock = 0;
                for (int k = 0; k <= 20; k++)
                {
                    var xz = new Vector2(c.x, c.z) - lean.normalized * (k * 0.0075f); var p = new Vector3(xz.x, Skin(xz.x, xz.y), xz.y);
                    if (!SkinSlope(xz, out var slope) || slope.y <= 0.3f || !world.UltrasoundClipped(p)) continue;
                    probeXZ = xz; rotation = 0; Rock(c); if (probeXZ != xz || rotation != 0) continue; Depth();
                    int shown = Shows(organ); if (shown > most) { most = shown; best = probeXZ; bestRock = tilt; }
                }
                probeXZ = best; tilt = bestRock; UpdateProbe(); Depth(); most = best == new Vector2(c.x, c.z) && bestRock == 0 ? most : Shows(organ);
            }
            // The skin also slopes along the body, so the beam passes the organ's centre and shows one end of it (Pharaoh kidney). Where the
            // organ fills under a fifth of the image, the probe slides along the body until the beam meets the centre, if that shows more.
            if (most > 0 && most * 5 < fan)
            {
                var from = (probeXZ, tilt);
                for (int k = 0; k < 4; k++)
                {
                    float z = c.z - beam.z / Mathf.Max(-beam.y, 0.5f) * (contact.y - c.y); if (!float.IsFinite(Skin(probeXZ.x, z)) || !world.UltrasoundClipped(new Vector3(probeXZ.x, Skin(probeXZ.x, z), z))) break;
                    probeXZ = new Vector2(probeXZ.x, z); Rock(c);
                }
                Depth(); if (Shows(organ) <= most) { (probeXZ, tilt) = from; UpdateProbe(); Depth(); }
            }
            depthSlider.SetValueWithoutNotify(scanner.Depth * 100);
        }
        // Tilts the probe where it is toward a point beside its scan plane.
        void Rock(Vector3 toward)
        {
            tilt = 0; UpdateProbe(); tilt = Mathf.Clamp(heldTilt + Vector3.SignedAngle(beam, Vector3.ProjectOnPlane(toward - contact, lateral), lateral), -35, 35); UpdateProbe();
        }
        // Self-test: each scan position shows its own organ, on the first probe, before its sweep starts.
        internal static string PresetAudit(SurgerySession session)
        {
            Enter(session); if (instance == null) throw new Exception("The ultrasound guide does not open from the start page");
            var guide = instance; string shares; bool complete;
            try { shares = guide.PresetShares(out complete); shares = "complete=" + complete + " " + shares + " " + guide.CableAudit(); } finally { guide.Exit(); }
            if (!complete) throw new Exception("An ultrasound scan position does not show its organ: " + shares);
            return shares;
        }
        // Share of the image that each scan position's organ fills, with the patient on its back and on either side. Complete when each fills at
        // least 2 %, a small but clear patch, in the plane the menu names. Every other organ of the list must show when it is chosen.
        string PresetShares(out bool complete)
        {
            const float least = 0.02f; var shares = new List<string>(); complete = true; int back = position;
            for (int p = 1; p <= 3 && (p == 1 || world.UltrasoundCanPosition); p++)
            {
                SetPosition(p); shares.Add("position=" + p);
                for (int k = 0; k < Presets.Length; k++)
                {
                    var preset = Presets[k]; if (!organCentres.ContainsKey(preset.organ)) continue; SetProbe(0); ApplyPreset(k);
                    float share = Share(preset.organ); dirty = true; Refresh();
                    // Probe, slider and title all name the plane of the menu.
                    bool plane = rotation == preset.rotation && Mathf.Abs(rotationSlider.value - preset.rotation) < 0.1f && imageTitle.text.Contains(preset.rotation == 90 ? "가로 단면" : "세로 단면"); complete &= share >= least && plane; shares.Add(preset.organ + "/" + preset.rotation + "=" + (share * 100).ToString("F1") + "%" + (plane ? "" : "(other-plane)"));
                    AimAt(preset.organ); dirty = true; Refresh();
                    if (!imageTitle.text.StartsWith("영상: " + UltrasoundScanner.Names[(int)preset.organ] + " ·")) { complete = false; shares.Add("title is '" + imageTitle.text + "'"); }
                }
                // Head on the image left lengthwise, the patient's right across. The organs tell which way that is: liver ahead of the kidneys, spleen on the left.
                if (organCentres.TryGetValue(Organ.Liver, out var liver) && organCentres.TryGetValue(Organ.Spleen, out var spleen) && kidneyCentres.Count > 1)
                {
                    var middle = (kidneyCentres[0] + kidneyCentres[1]) / 2; tilt = 0; probeXZ = new Vector2(liver.x, liver.z);
                    rotation = 0; UpdateProbe(); bool head = rotation != 0 || lateral.z * (liver.z - middle.z) < 0; probeXZ = new Vector2(liver.x, liver.z); rotation = 90; UpdateProbe(); bool side = rotation != 90 || lateral.x * (spleen.x - middle.x) > 0;
                    complete &= head && side; shares.Add("head-left=" + head + " patient-right-left=" + side);
                }
                foreach (var organ in new List<Organ>(organCentres.Keys))
                {
                    if (Array.Exists(Presets, q => q.organ == organ)) continue; SetProbe(0); AimAt(organ); float share = Share(organ); complete &= share > 0; shares.Add(organ + "=" + (share * 100).ToString("F1") + "%");
                }
            }
            StopSweep(); SetPosition(back); return string.Join(" ", shares);
            float Share(Organ organ) { int shown = Shows(organ), all = 0; foreach (int a in scanner.Area) all += a; return (float)shown / Mathf.Max(all, 1); }
        }
        // Image pixels of an organ with the probe where it is now.
        int Shows(Organ organ) { scanner.Scan(contact, beam, lateral, gain); scanner.Compose(0, Organ.Air); return scanner.Area[(int)organ]; }

        // ---------- probe ----------
        float Skin(float x, float z) => world.UltrasoundSkinHeight(x, z);
        Vector3 SkinNormal(Vector2 xz) => SkinSlope(xz, out var n) ? n : Vector3.up;
        // False at the rim of the skin seen from above, where a flank turns under: no slope can be read there.
        bool SkinSlope(Vector2 xz, out Vector3 normal)
        {
            const float e = 0.004f; float hx = Skin(xz.x + e, xz.y) - Skin(xz.x - e, xz.y), hz = Skin(xz.x, xz.y + e) - Skin(xz.x, xz.y - e);
            var n = new Vector3(-hx / (2 * e), 1, -hz / (2 * e));
            normal = n.normalized; return float.IsFinite(n.x) && float.IsFinite(n.z);
        }
        // glide: seconds since the last call while the probe is dragged or swept; it then leans over at a hand's pace. 0 = at once.
        void UpdateProbe(float glide = 0)
        {
            if (!float.IsFinite(Skin(probeXZ.x, probeXZ.y))) return;
            const float handSpeed = 0.6f; // m/s: dragged, it goes the way step by step, so it stops at the edge of a closed place instead of jumping across
            if (glide > 0 && stood) { var on = Vector2.MoveTowards(heldAt.at, probeXZ, handSpeed * glide); if (float.IsFinite(Skin(on.x, on.y))) probeXZ = on; }
            Vector3 n = default, u = default; Stand();
            // A hand cannot hold the probe where a thigh, the bag or the table is: it leans to the nearest tilt that is free. The wanted tilt is kept,
            // so the probe comes back to it past the obstacle. Image, slider and text all use the tilt it is held at.
            const float leanStep = 2.5f, most = 35, leanRate = 240; // degrees, the tilt's own range, degrees per second
            float before = heldTilt; freeTilt = tilt; bool anywhere = true;
            if (cableAnchor != null && !Free(tilt))
            {
                float up = Nearest(1), down = Nearest(-1); anywhere = !float.IsNaN(up) || !float.IsNaN(down);
                if (anywhere)
                {
                    bool higher = float.IsNaN(down) || !float.IsNaN(up) && up - tilt <= tilt - down;
                    if (glide > 0 && before != tilt && !float.IsNaN(before > tilt ? up : down)) higher = before > tilt; // stays on the side it already leans to
                    freeTilt = higher ? up : down;
                }
            }
            // Where no tilt is free the probe stays where it was.
            if (!anywhere && stood) { (probeXZ, rotation) = heldAt; Stand(); Place(freeTilt = before); }
            else Place(glide > 0 ? Mathf.MoveTowards(before, freeTilt, leanRate * glide) : freeTilt);
            stood |= anywhere; heldAt = (probeXZ, rotation); if (tiltSlider != null) SyncSliders();
            dirty = true;
            void Stand()
            {
                n = SkinNormal(probeXZ); var along = Vector3.ProjectOnPlane(Vector3.forward, n).normalized; var across = Vector3.Cross(n, along);
                // Image left to right. Convention (Today's Veterinary Practice, Small Animal Abdominal Ultrasonography): the head is on the image left in the
                // long plane and the patient's right in the transverse plane, so the mark on the probe points to the head, then turns to the patient's right.
                u = (Mathf.Sin(rotation * Mathf.Deg2Rad) * across - Mathf.Cos(rotation * Mathf.Deg2Rad) * along).normalized;
            }
            bool Free(float t) { Place(t); return world.UltrasoundHandleFree(probe.transform.position, cableAnchor.position); }
            float Nearest(float side)
            {
                float blocked = tilt;
                while (blocked * side < most)
                {
                    float t = Mathf.Clamp(blocked + side * leanStep, -most, most); if (!Free(t)) { blocked = t; continue; }
                    for (int i = 0; i < 5; i++) { float half = (blocked + t) / 2; if (Free(half)) t = half; else blocked = half; } // to a tenth of a degree, or it would twitch by a step
                    return t;
                }
                return float.NaN;
            }
            void Place(float t)
            {
                heldTilt = t; beam = Quaternion.AngleAxis(t, u) * -n; lateral = u;
                // The face presses 1.5 mm into the skin, as a scanning hand does.
                contact = new Vector3(probeXZ.x, Skin(probeXZ.x, probeXZ.y), probeXZ.y) - n * 0.0015f;
                var rotationQ = Quaternion.LookRotation(Vector3.Cross(lateral, -beam), -beam);
                probe.transform.SetPositionAndRotation(Shown(contact), frame.rotation * rotationQ);
                // Coupling gel: a wet film with a raised rim round the face, drawn by the skin (PatientCutaway). Its width is a display choice.
                const float gel = 0.012f; var face = UltrasoundProbeModel.Face(probeType); // m
                Shader.SetGlobalVector("_DCLGelAt", new Vector4(contact.x, contact.y, contact.z, face.x - face.y)); Shader.SetGlobalVector("_DCLGelAlong", new Vector4(lateral.x, lateral.y, lateral.z, face.y + gel));
            }
        }
        float heldTilt, freeTilt; // the tilt the probe is held at, and the one it leans over to
        (Vector2 at, float turn) heldAt; bool stood; // where it was held last, in this position of the patient

        bool SkinHit(Vector2 screen, out Vector2 xz)
        {
            xz = default; var ray = cam.ScreenPointToRay(screen); var installed = frame.inverse; ray = new Ray(installed.MultiplyPoint3x4(ray.origin), installed.MultiplyVector(ray.direction)); float previous = 0;
            for (float t = 0.05f; t < 4f; t += 0.003f)
            {
                var p = ray.GetPoint(t); float h = Skin(p.x, p.z);
                if (float.IsFinite(h) && p.y <= h)
                {
                    float a = previous, b = t;
                    for (int i = 0; i < 14; i++) { float m = (a + b) / 2; var q = ray.GetPoint(m); float hm = Skin(q.x, q.z); if (float.IsFinite(hm) && q.y <= hm) b = m; else a = m; }
                    var hit = ray.GetPoint(b); xz = new Vector2(hit.x, hit.z);
                    return SkinNormal(xz).y > 0.3f && world.UltrasoundClipped(hit); // the probe goes only where the coat is clipped
                }
                previous = t;
            }
            return false;
        }

        void Update()
        {
            var mouse = Mouse.current; var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.escapeKey.wasPressedThisFrame) { Exit(); return; }
                if (keys.spaceKey.wasPressedThisFrame) ToggleFreeze();
                float turn = (keys.eKey.isPressed ? 1 : 0) - (keys.qKey.isPressed ? 1 : 0), lean = (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0);
                if (turn != 0 || lean != 0) StopSweep();
                if (turn != 0) { rotation = Mathf.Repeat(rotation + turn * 90 * Time.unscaledDeltaTime, 360); UpdateProbe(Time.unscaledDeltaTime); SyncSliders(); }
                if (lean != 0) { tilt = Mathf.Clamp(heldTilt + lean * 30 * Time.unscaledDeltaTime, -35, 35); UpdateProbe(); SyncSliders(); }
            }
            if (mouse != null)
            {
                var position = mouse.position.ReadValue(); bool inView = position.x < Screen.width * ViewShare;
                if (mouse.leftButton.wasPressedThisFrame && inView) { if (SkinHit(position, out var xz)) { StopSweep(); dragging = true; probeXZ = xz; UpdateProbe(); } else panning = true; }
                else if (mouse.leftButton.isPressed)
                {
                    if (dragging && SkinHit(position, out var xz)) { probeXZ = xz; UpdateProbe(Time.unscaledDeltaTime); }
                    else if (panning) world.Pan(mouse.delta.ReadValue());
                }
                if (!mouse.leftButton.isPressed) dragging = panning = false;
                if (inView && mouse.rightButton.isPressed) world.Orbit(mouse.delta.ReadValue().x, mouse.delta.ReadValue().y);
                float scroll = mouse.scroll.ReadValue().y; if (inView && scroll != 0) world.Zoom(Mathf.Sign(scroll));
            }
            if (sweeping && !frozen) SweepTo(sweepPhase + Time.unscaledDeltaTime * Mathf.PI * 2 / 6f); // one sweep cycle in 6 s
            if (!dragging && !sweeping && heldTilt != freeTilt) UpdateProbe(Time.unscaledDeltaTime);
            if (breathing && !frozen) { breathTime += Time.unscaledDeltaTime; dirty = true; }
            Refresh();
        }
        void Refresh()
        {
            // Frozen: the image and its plane stay as they were; the probe may still move.
            if (dirty && !frozen) { scanner.Scan(contact, beam, lateral, gain, breathing ? Breath(breathTime) : Vector3.zero, breathing ? Persistence : 0); dirty = false; recolour = true; UpdateFan(); }
            if (recolour) { Recolour(); recolour = false; }
        }

        Organ Focus => legendHovered != Organ.Air ? legendHovered : hovered != Organ.Air ? hovered : pinned;
        void Recolour()
        {
            scanner.Compose(highlight, Focus, compare); image.SetPixels32(scanner.Pixels); image.Apply(false);
            var focus = Focus;
            focusLabel.text = focus == Organ.Air ? "장기를 가리키거나 클릭하세요" : UltrasoundScanner.Names[(int)focus] + (focus == pinned && hovered == Organ.Air && legendHovered == Organ.Air ? "  (고정됨)" : "");
            focusLabel.style.color = focus == Organ.Air ? new Color(0.6f, 0.66f, 0.72f) : (Color)UltrasoundScanner.Colours[(int)focus];
            cardText.text = focus == Organ.Air ? "영상이나 아래 목록의 장기를 가리키면 이름과 초음파 소견이 나옵니다. 클릭하면 고정되고, 영상에 없는 장기를 누르면 탐촉자가 그 위로 갑니다." : Notes[(int)focus];
            int total = 0, best = 0; foreach (var a in scanner.Area) total += a;
            for (int o = 2; o < scanner.Area.Length; o++) if (scanner.Area[o] > scanner.Area[best]) best = o;
            dominant = best > 0 && scanner.Area[best] > total / 50 ? (Organ)best : Organ.Air;
            float turn = Mathf.Repeat(rotation, 180); string plane = turn < 20 || turn > 160 ? "세로 단면" : turn > 70 && turn < 110 ? "가로 단면" : "사선 단면";
            bool aimed = chosen != Organ.Air && chosenAt == (probeXZ, rotation, tilt) && scanner.Area[(int)chosen] > total / 50;
            var titled = sweeping ? sweepOrgan : aimed ? chosen : dominant; // the organ being swept or chosen, not whatever fills most of the frame
            imageTitle.text = "영상: " + (titled == Organ.Air ? "장기 없음" : UltrasoundScanner.Names[(int)titled]) + " · " + plane + (sweeping ? " · 훑는 중" : "");
            frozenBadge.style.display = frozen ? DisplayStyle.Flex : DisplayStyle.None;
            anatomyTag.style.display = scanTag.style.display = compare > 0.02f && compare < 0.98f ? DisplayStyle.Flex : DisplayStyle.None;
            readout.text = scanner.Type.name + " · 깊이 " + (scanner.Depth * 100).ToString("F0") + " cm · 게인 " + gain.ToString("F1") + " · 회전 " + rotation.ToString("F0") + "° · 기울기 " + heldTilt.ToString("F0") + "°";
            RefreshLegend(); PlaceNameTags();
        }

        // ---------- 3D visuals ----------
        void BuildVisuals()
        {
            var lit = Shader.Find("DCL/StandardLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material M(Color c, float smooth) { var m = new Material(lit) { color = c }; m.SetFloat("_Glossiness", smooth); m.SetFloat("_Smoothness", smooth); return m; }
            // housing (light grey plastic), grip band (soft-touch grey), lens (dark blue-grey silicone), rubber (strain relief, cable), marker
            probeMaterials = new[] { M(new Color(0.90f, 0.91f, 0.90f), 0.72f), M(new Color(0.20f, 0.21f, 0.23f), 0.3f), M(new Color(0.16f, 0.19f, 0.23f), 0.35f),
                M(new Color(0.07f, 0.07f, 0.08f), 0.3f), M(new Color(0.2f, 0.85f, 1f), 0.5f) };
            BuildProbeModel();
            fanMaterial = new Material(Resources.Load<Shader>("UltrasoundFan")); fanMaterial.mainTexture = image; fanMaterial.SetFloat("_Opacity", 0.9f);
            fanMesh = new Mesh { name = "Ultrasound scan plane" };
            fan = new GameObject("Ultrasound scan plane"); fan.AddComponent<MeshFilter>().sharedMesh = fanMesh; fan.AddComponent<MeshRenderer>().sharedMaterial = fanMaterial;
        }
        void BuildProbeModel()
        {
            if (probe != null) Destroy(probe); foreach (var m in probeMeshes) Destroy(m); probeMeshes.Clear();
            probe = UltrasoundProbeModel.Build(probeType, probeMaterials, probeMeshes);
            cableAnchor = probe.transform.Find("cable anchor"); cableMesh = new Mesh { name = "Ultrasound probe cable" }; probeMeshes.Add(cableMesh);
            var cable = new GameObject("cable"); cable.transform.SetParent(probe.transform, false);
            cable.AddComponent<MeshFilter>().sharedMesh = cableMesh; cable.AddComponent<MeshRenderer>().sharedMaterial = probeMaterials[3];
        }
        float cableSide = 1, cableShift; Matrix4x4 cableDrawn; float cableDrawnSide;
        // The cable leaves by the side the probe points to; with the patient on its back, by the side away from the viewer.
        void TurnCable()
        {
            float lean = probe.transform.up.x, view = probe.transform.position.x - cam.transform.position.x;
            // On its side the patient lies between the probe and one edge of the table: the cable leaves by the edge the belly faces, not over the flank.
            float belly = frame.MultiplyVector(Vector3.up).x; if (Mathf.Abs(belly) > 0.6f) cableSide = Mathf.Sign(belly); else
            if (Mathf.Abs(lean) > 0.6f) cableSide = Mathf.Sign(lean); else if (Mathf.Abs(view) > 0.15f) cableSide = Mathf.Sign(view);
        }
        // The nearest free way along the table: the last one while it stays free, so that the cable does not jump as the probe moves.
        static readonly float[] CableShifts = { 0, 0.05f, -0.05f, 0.1f, -0.1f, 0.15f, -0.15f, 0.2f, -0.2f, 0.3f, -0.3f }; // m
        List<Vector3> CablePath()
        {
            // The side it leaves by is a matter of looks: where no way on that side is free it takes the other.
            List<Vector3> best = null; float shift = 0; int least = int.MaxValue;
            foreach (float side in new[] { cableSide, -cableSide }) for (int i = -1; i < CableShifts.Length && least > 0; i++)
            {
                float s = i < 0 ? cableShift : CableShifts[i]; var path = UltrasoundProbeModel.CablePath(cableAnchor.position, probe.transform.up, side, s, world);
                int crossings = world.UltrasoundCrossings(path); if (crossings < least) { least = crossings; best = path; shift = s; }
            }
            cableShift = shift; return best;
        }
        void LateUpdate()
        {
            if (probe == null || cableAnchor == null || cam == null) return; TurnCable(); var at = probe.transform.localToWorldMatrix;
            if (cableDrawn == at && cableDrawnSide == cableSide && cableMesh.vertexCount > 0) return;
            cableDrawn = at; cableDrawnSide = cableSide; UltrasoundProbeModel.Cable(cableMesh, probe.transform, CablePath());
        }
        // Self-test: in every position, over the clipped field and at the ends of the tilt, no piece of the cable passes through the skin.
        (int position, Vector2 at, float turn, float tilt) leanedAt; readonly List<(int position, Vector2 at, float turn, float tilt)> cableFaults = new List<(int, Vector2, float, float)>();
        // A pointer drag of 0.2 m/s at 60 frames a second, with nine pictures on the way. The probe must neither jump nor swing over at once.
        IEnumerator DragSeries(string directory, string name, Vector2 from, Vector2 to, float turn, float lean)
        {
            stood = false; SetProbe(0); probeXZ = from; rotation = turn; tilt = lean; UpdateProbe(); int frames = Mathf.CeilToInt(Vector2.Distance(from, to) / 0.2f * 60), inside = 0, still = 0; float swing = 0, stride = 0; string tilts = "";
            var middle = (from + to) / 2; world.CameraFocus = Shown(new Vector3(middle.x, contact.y, middle.y)); world.CameraOrbit = new Vector3(world.CameraOrbit.x, 30, 0.75f);
            for (int i = 0; i < frames; i++)
            {
                float was = heldTilt; var stand = heldAt.at; var next = Vector2.Lerp(from, to, (i + 1f) / frames); if (float.IsFinite(Skin(next.x, next.y))) probeXZ = next;
                UpdateProbe(1f / 60); float moved = Vector2.Distance(probeXZ, stand); stride = Mathf.Max(stride, moved); swing = Mathf.Max(swing, Mathf.Abs(heldTilt - was)); if (moved == 0) still++;
                if (!world.UltrasoundHandleFree(probe.transform.position, cableAnchor.position)) inside++; tilts += (i == 0 ? "" : ",") + heldTilt.ToString("F0");
                if (i % Mathf.Max(1, frames / 8) != 0) continue;
                freeTilt = heldTilt; dirty = true; Refresh(); yield return null; yield return new WaitForEndOfFrame(); var step = Capture(); File.WriteAllBytes(Path.Combine(directory, name + "-" + (i / Mathf.Max(1, frames / 8)) + ".jpg"), step.EncodeToJPG(88)); Destroy(step);
            }
            Debug.Log("DCL_US drag " + name + " position=" + position + " from=" + from.ToString("F2") + " to=" + to.ToString("F2") + " asked=" + lean + " frames=" + frames + " largestSwing=" + swing.ToString("F1") + "deg largestStride=" + (stride * 1000).ToString("F1") + "mm touching=" + inside + " standingStill=" + still + " end=" + probeXZ.ToString("F2") + " tilts=" + tilts); rotation = tilt = 0;
        }
        string CableAudit()
        {
            string limbs = "", untrue = ""; float farthest = 0; int leaned = 0, refused = 0; var clock = System.Diagnostics.Stopwatch.StartNew(); int bagged = 0;
            int paths = 0, skipped = 0, blocked = 0, crossing = 0; float table; world.UltrasoundLanding(0, 0, 1, out _, out table, out _, out _); string first = "";
            for (int p = 1; p <= 3 && (p == 1 || world.UltrasoundCanPosition); p++)
            {
                SetPosition(p); SetProbe(0); world.UltrasoundSkinForget(); var at = probeXZ;
                foreach (float x in new[] { -0.04f, 0, 0.04f }) foreach (float z in new[] { -0.10f, 0, 0.10f, 0.18f }) foreach (float turn in new[] { 0f, 90f }) foreach (float lean in new[] { -35f, 0, 35f })
                {
                    if (!float.IsFinite(Skin(x, z))) continue; probeXZ = new Vector2(x, z); rotation = turn; tilt = lean; UpdateProbe(); TurnCable(); if (probeXZ != new Vector2(x, z) || rotation != turn) { refused++; continue; } // no tilt is free there
                    if (Mathf.Abs(heldTilt - lean) > 0.01f)
                    {
                        // Where it leans, image plane, slider and text show the tilt it has. The text comes with the image, 40 ms, so it is read at four places.
                        leaned++; if (Mathf.Abs(heldTilt - lean) > farthest) { farthest = Mathf.Abs(heldTilt - lean); leanedAt = (p, probeXZ, turn, lean); }
                        float plane = Vector3.SignedAngle(-SkinNormal(probeXZ), beam, lateral); if (leaned <= 4) { dirty = true; Refresh(); }
                        if (Mathf.Abs(plane - heldTilt) > 0.1f || Mathf.Abs(tiltSlider.value - heldTilt) > 0.1f || leaned <= 4 && !readout.text.EndsWith("기울기 " + heldTilt.ToString("F0") + "°"))
                            untrue += $" [position={p} probe=({x},{z}) turn={turn} asked={lean} held={heldTilt:F1} image={plane:F1} slider={tiltSlider.value:F1} text={readout.text}]";
                    }
                    if (cableAnchor.position.y < table) { skipped++; continue; }
                    // Measured on the handle alone, without the cable: where it stands in a limb the cable begins inside the patient.
                    float inside = world.UltrasoundInsideSkin(probe.transform.position + probe.transform.up * 0.02f, cableAnchor.position);
                    if (inside > 0) { blocked++; limbs += $" [position={p} probe=({x},{z}) turn={turn} tilt={lean} inside={inside:F1}cm]"; continue; }
                    if (world.UltrasoundBagHeight(cableAnchor.position.x, cableAnchor.position.z) > cableAnchor.position.y) bagged++; cableShift = 0; var path = CablePath(); paths++;
                    int found = world.UltrasoundCableFaults(path); if (found > 0) { crossing++; cableFaults.Add((p, probeXZ, turn, lean)); if (crossing <= 6) first += $" [position={p} probe=({x},{z}) turn={turn} tilt={lean} pieces={found} from={path[0]:F3} shift={cableShift}]"; }
                }
                probeXZ = at; rotation = tilt = 0; UpdateProbe();
            }
            SetPosition(1); if (crossing > 0) throw new Exception("The probe cable passes through the skin, places: " + crossing + " of " + paths + first + " probe-in-limb=" + blocked + limbs + " handle-end-in-bag=" + bagged + " no-tilt-free=" + refused);
            if (blocked + bagged + skipped > 0) throw new Exception("The probe handle stands in a limb at " + blocked + " places, its end in the bag at " + bagged + " and below the table at " + skipped + ":" + limbs);
            if (untrue != "") throw new Exception("Where the probe leans away, the image, the slider or the text shows another tilt:" + untrue);
            return "seconds=" + (clock.ElapsedMilliseconds / 1000) + " cable-paths=" + paths + " no-tilt-free=" + refused + " leaned-away=" + leaned + " farthest=" + farthest.ToString("F1") + "deg handle-in-limb=0 handle-end-in-bag=0 handle-below-table=0 shown-tilt-true=True";
        }
        void UpdateFan()
        {
            float w = UltrasoundScanner.Width * scanner.MetresPerPixel, h = UltrasoundScanner.Height * scanner.MetresPerPixel, top = scanner.TopY;
            // Image x runs along +lateral (line 0 is on the -lateral side, where the orientation mark sits).
            var start = contact + beam * scanner.Gap; // the image begins at the CT skin under the V59 exterior
            Vector3 P(float u, float v) => Shown(scanner.ImagePoint(start, beam, lateral, (u - 0.5f) * w, top + (1 - v) * h));
            fanMesh.vertices = new[] { P(0, 0), P(1, 0), P(1, 1), P(0, 1) }; fanMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            fanMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 }; fanMesh.RecalculateBounds();
        }

        // ---------- UI ----------
        void BuildUI()
        {
            settings = ScriptableObject.CreateInstance<PanelSettings>(); settings.name = "DCL ultrasound guide";
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("SurgeryTheme");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize; settings.referenceResolution = new Vector2Int(1600, 1000); settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight; settings.match = 0.5f;
            document = gameObject.AddComponent<UIDocument>(); document.panelSettings = settings; document.sortingOrder = 200;
            root = document.rootVisualElement; root.pickingMode = PickingMode.Ignore;
            var font = Localization.Watch(root);

            var tip = Text("탐촉자 드래그: 제모된 배 위 · 빈 곳 드래그: 이동 · 우클릭: 회전 · 휠: 확대 · Q/E: 탐촉자 회전 · W/S: 기울이기 · Space: 영상 정지 · Esc: 나가기", 13, new Color(0.85f, 0.9f, 0.95f), root);
            tip.style.position = Position.Absolute; tip.style.left = 16; tip.style.bottom = 14; tip.style.width = Length.Percent(56);
            tip.style.backgroundColor = new Color(0.04f, 0.06f, 0.08f, 0.7f); Pad(tip, 8); tip.style.whiteSpace = WhiteSpace.Normal;

            var panel = new VisualElement(); root.Add(panel);
            panel.style.position = Position.Absolute; panel.style.right = 0; panel.style.top = 0; panel.style.bottom = 0; panel.style.width = Length.Percent(40);
            panel.style.backgroundColor = new Color(0.035f, 0.045f, 0.06f, 1); Pad(panel, 16); panel.style.flexDirection = FlexDirection.Column;

            var header = Row(panel); header.style.justifyContent = Justify.SpaceBetween; header.style.alignItems = Align.Center;
            var titles = new VisualElement(); header.Add(titles);
            Text("초음파 가이드", 22, Color.white, titles).style.unityFontStyleAndWeight = FontStyle.Bold;
            Text((PatientChoice.IsPharaoh ? "파라오 하운드" : "골든 리트리버") + " · 복부 · 교육용 합성 영상", 12, new Color(0.6f, 0.66f, 0.72f), titles);
            AddButton("← 처음 화면", Exit, header);

            var positionRow = Row(panel); positionRow.style.marginTop = 6; positionRow.style.flexWrap = Wrap.Wrap; positionRow.style.alignItems = Align.Center;
            Text("자세", 13, new Color(0.6f, 0.66f, 0.72f), positionRow).style.marginRight = 6;
            for (int i = 0; i < Positions.Length; i++) { int k = i + 1; var b = AddButton(Positions[i], () => SetPosition(k), positionRow); positionButtons.Add(b); b.SetEnabled(i == 0 || world.UltrasoundCanPosition); }
            probeRow = Row(panel); probeRow.style.marginTop = 6; probeRow.style.flexWrap = Wrap.Wrap;
            for (int i = 0; i < UltrasoundScanner.Probes.Length; i++) { int k = i; probeButtons.Add(AddButton(UltrasoundScanner.Probes[i].name, () => SetProbe(k), probeRow)); }
            probeUse = Text("", 12, new Color(0.6f, 0.66f, 0.72f), panel);

            var scanRow = Row(panel); scanRow.style.marginTop = 4; scanRow.style.alignItems = Align.Center; scanRow.style.flexWrap = Wrap.Wrap;
            // Scan presets: a button that opens a row of choices under it (UI Toolkit's dropdown keeps its light theme on this dark panel).
            presetButton = AddButton("", () => presetMenu.style.display = presetMenu.style.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None, scanRow);
            presetButton.style.backgroundColor = new Color(0.1f, 0.3f, 0.4f); SetPresetLabel(FreeScan);
            sweepButton = AddButton("▶ 훑기", () => { if (sweeping) StopSweep(); else StartSweep(dominant != Organ.Air ? dominant : Organ.Liver); }, scanRow);
            freezeButton = AddButton("영상 정지 (Space)", ToggleFreeze, scanRow);
            AddButton("강조 지우기", ClearHighlight, scanRow);
            breathButton = AddButton("호흡 켜짐", () => { breathing = !breathing; breathTime = 0; dirty = true; breathButton.text = breathing ? "호흡 켜짐" : "호흡 꺼짐"; }, scanRow);

            imageTitle = Text("", 15, Color.white, panel); imageTitle.style.marginTop = 6; imageTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            imageBox = new VisualElement(); panel.Add(imageBox); imageBox.style.flexGrow = 1; imageBox.style.marginTop = 4; imageBox.style.backgroundColor = Color.black;
            view = new Image { image = image, scaleMode = ScaleMode.ScaleToFit }; imageBox.Add(view); view.style.flexGrow = 1;
            nameLayer = new VisualElement { pickingMode = PickingMode.Ignore }; imageBox.Add(nameLayer); nameLayer.style.position = Position.Absolute; nameLayer.style.left = 0; nameLayer.style.top = 0; nameLayer.style.right = 0; nameLayer.style.bottom = 0;
            var mark = new VisualElement { pickingMode = PickingMode.Ignore }; imageBox.Add(mark); mark.style.position = Position.Absolute; mark.style.left = 10; mark.style.top = 10; mark.style.width = 9; mark.style.height = 9;
            mark.style.backgroundColor = new Color(0.2f, 0.85f, 1f); Round(mark, 5);
            frozenBadge = Text("■ 정지", 13, Color.white, imageBox); frozenBadge.pickingMode = PickingMode.Ignore; frozenBadge.style.position = Position.Absolute; frozenBadge.style.right = 10; frozenBadge.style.top = 8;
            frozenBadge.style.backgroundColor = new Color(0.75f, 0.2f, 0.2f, 0.9f); Pad(frozenBadge, 4); Round(frozenBadge, 4); frozenBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            // One word on each side of the image, in the corners that the fan leaves black.
            Label Side(string text) { var tag = Text(text, 14, Color.white, nameLayer); tag.style.position = Position.Absolute; tag.style.bottom = 6; tag.style.unityFontStyleAndWeight = FontStyle.Bold; return tag; }
            anatomyTag = Side("해부"); anatomyTag.style.left = 10; scanTag = Side("초음파"); scanTag.style.right = 10;
            view.RegisterCallback<PointerMoveEvent>(e => { var o = PickImage(e.localPosition); if (o != hovered) { hovered = o; recolour = true; } });
            view.RegisterCallback<PointerLeaveEvent>(_ => { if (hovered != Organ.Air) { hovered = Organ.Air; recolour = true; } });
            view.RegisterCallback<PointerDownEvent>(e => { pinned = PickImage(e.localPosition); recolour = true; });
            imageBox.RegisterCallback<GeometryChangedEvent>(_ => { PlaceNameTags(); recolour = true; });

            // Over the image, like any drop-down: in the column it took the height of the rows below it, and the buttons lay over the sliders (N40).
            presetMenu = Row(imageBox); presetMenu.style.position = Position.Absolute; presetMenu.style.left = presetMenu.style.right = presetMenu.style.top = 0; presetMenu.style.flexWrap = Wrap.Wrap; presetMenu.style.display = DisplayStyle.None; presetMenu.style.backgroundColor = new Color(0.08f, 0.1f, 0.13f); Pad(presetMenu, 4); Round(presetMenu, 6);
            for (int i = 0; i < Presets.Length; i++) { int k = i; if (organCentres.ContainsKey(Presets[i].organ)) AddButton(Presets[i].name, () => { presetMenu.style.display = DisplayStyle.None; ApplyPreset(k); }, presetMenu); }

            readout = Text("", 12, new Color(0.6f, 0.66f, 0.72f), panel); readout.style.marginTop = 2;
            // Structure list: every organ the guide knows; the ones not in this image are dimmed, and pressing one moves the probe over it.
            legend = Row(panel); legend.style.flexWrap = Wrap.Wrap; legend.style.marginTop = 2;
            for (int o = 1; o < UltrasoundScanner.Names.Length; o++)
            {
                var organ = (Organ)o; var chip = Row(legend); chip.style.alignItems = Align.Center; chip.style.marginRight = 6; chip.style.marginTop = 3; Pad(chip, 3); Round(chip, 4); chips[organ] = chip;
                var dot = new VisualElement(); chip.Add(dot); dot.style.width = 10; dot.style.height = 10; Round(dot, 5); dot.style.marginRight = 5; dot.style.backgroundColor = (Color)UltrasoundScanner.Colours[o];
                Text(UltrasoundScanner.Names[o], 13, new Color(0.88f, 0.9f, 0.93f), chip);
                chip.RegisterCallback<PointerEnterEvent>(_ => { legendHovered = organ; recolour = true; });
                chip.RegisterCallback<PointerLeaveEvent>(_ => { if (legendHovered == organ) { legendHovered = Organ.Air; recolour = true; } });
                chip.RegisterCallback<PointerDownEvent>(_ => { pinned = organ; if (scanner.Area[(int)organ] == 0 && organCentres.ContainsKey(organ)) { AimAt(organ); SyncSliders(); } recolour = true; });
            }
            var card = new VisualElement(); panel.Add(card); card.style.marginTop = 6; card.style.backgroundColor = new Color(0.08f, 0.1f, 0.13f); Pad(card, 10); Round(card, 6); card.style.minHeight = 78;
            focusLabel = Text("", 17, Color.white, card); focusLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            cardText = Text("", 13, new Color(0.85f, 0.88f, 0.92f), card); cardText.style.whiteSpace = WhiteSpace.Normal; cardText.style.marginTop = 2;
            Text("교육용 합성 영상 · 판독 기준 아님", 11, new Color(0.5f, 0.55f, 0.6f), card).style.marginTop = 2;

            var sliders = Row(panel); sliders.style.flexWrap = Wrap.Wrap; sliders.style.marginTop = 2;
            colourSlider = SliderRow("장기 색 표시", 0, 1, highlight, v => { highlight = v; recolour = true; }, sliders);
            compareSlider = SliderRow("해부 비교", 0, 1, compare, v => { compare = v; recolour = true; }, sliders);
            depthSlider = SliderRow("깊이 (cm)", 2, 20, scanner.Depth * 100, v => { scanner.SetProbe(probeType, v / 100); dirty = true; }, sliders);
            SliderRow("게인", 0.4f, 2.5f, gain, v => { gain = v; dirty = true; }, sliders);
            rotationSlider = SliderRow("탐촉자 회전 (°)", 0, 180, 0, v => { StopSweep(); rotation = v; UpdateProbe(); }, sliders);
            tiltSlider = SliderRow("기울이기 (°)", -35, 35, 0, v => { StopSweep(); tilt = v; UpdateProbe(); }, sliders);
            var turns = Row(panel); turns.style.marginTop = 2;
            AddButton("세로 (몸 길이 방향)", () => { StopSweep(); rotation = 0; UpdateProbe(); SyncSliders(); }, turns);
            AddButton("가로 (몸 단면 방향)", () => { StopSweep(); rotation = 90; UpdateProbe(); SyncSliders(); }, turns);
            // Only the image gives way when the column is too tall; squeezed rows overlap.
            foreach (var row in panel.Children()) if (row != imageBox) row.style.flexShrink = 0;
            imageBox.style.minHeight = 0; imageBox.style.flexBasis = 0;
            SetProbe(0);
        }

        void ApplyPreset(int index)
        {
            var p = Presets[index]; AimAt(p.organ); rotation = p.rotation;
            if (rotation != 0) // AimAt's tilt is for the lengthwise plane; across, the probe is rocked only when the organ fills under a tenth of the image
            {
                tilt = 0; UpdateProbe();
                if (rotation == p.rotation && !frozen && organCentres.TryGetValue(p.organ, out var c)) { int shown = Shows(p.organ); if (shown * 10 < Fan()) { Rock(c); if (Shows(p.organ) <= shown) tilt = 0; } }
                UpdateProbe(); if (rotation != p.rotation || !frozen && Few()) Across();
                if (rotation != p.rotation) AimAt(p.organ);
            }
            UpdateProbe(); SyncSliders(); StartSweep(p.organ);
            SetPresetLabel(p.name);
            int Fan() { int all = 0; foreach (int a in scanner.Area) all += a; return all; }
            bool Few() => Shows(p.organ) * 50 < Fan(); // under 2 % of the image, the least the self-test takes for "in view"
            // A limb leaves no room here in this plane, or the probe leans away from it so far that the beam passes the organ: another place close by.
            // Of the two kidneys the other one is tried when this one does not come into view.
            void Across()
            {
                if (frozen || !organCentres.TryGetValue(p.organ, out var first)) return;
                var kept = (probeXZ, rotation, tilt, scanner.Depth, first); int most = rotation == p.rotation ? Shows(p.organ) : 0; var tries = new List<Vector3> { first };
                if (p.organ == Organ.Kidney) foreach (var k in kidneyCentres) if (k != first) tries.Add(k);
                foreach (var one in tries)
                {
                    organCentres[p.organ] = one; if (!Around(p.organ, p.rotation)) continue; scanner.SetProbe(probeType, Vector3.Distance(contact, one) + 0.03f);
                    int shown = Shows(p.organ); if (shown > most) { most = shown; kept = (probeXZ, rotation, tilt, scanner.Depth, one); if (!Few()) break; }
                }
                Vector3 chosen; float depth; (probeXZ, rotation, tilt, depth, chosen) = kept; organCentres[p.organ] = chosen; UpdateProbe();
                scanner.SetProbe(probeType, depth); depthSlider.SetValueWithoutNotify(scanner.Depth * 100);
            }
        }
        // Over the organ a limb leaves no room for the probe in this plane: it takes the place within 6 cm that has room and shows the most of the
        // organ. With none, it stays lengthwise over the organ, so the chosen organ is in view either way.
        // ponytail: up to 48 trial scans (about 0.4 s), only for such a preset, twice for the kidneys.
        bool Around(Organ organ, float turn)
        {
            if (frozen || !organCentres.TryGetValue(organ, out var c)) return false;
            var stay = (probeXZ, rotation, tilt); var home = new Vector2(c.x, c.z); var best = home; float bestTilt = 0; int most = 0;
            for (int i = -3; i <= 3; i++) for (int j = -3; j <= 3; j++)
            {
                var xz = home + new Vector2(i, j) * 0.02f; float h = Skin(xz.x, xz.y); if (!float.IsFinite(h) || SkinNormal(xz).y <= 0.3f || !world.UltrasoundClipped(new Vector3(xz.x, h, xz.y))) continue;
                bool There() => probeXZ == xz && rotation == turn;
                probeXZ = xz; rotation = turn; tilt = 0; UpdateProbe(); if (!There()) continue; Rock(c); if (!There()) continue;
                int shown = Shows(organ); if (shown > most) { most = shown; best = xz; bestTilt = tilt; }
            }
            (probeXZ, rotation, tilt) = most > 0 ? (best, turn, bestTilt) : stay; UpdateProbe(); return most > 0;
        }
        // Sweep: the probe slides to and fro across its scan plane through the organ, so the image steps through it.
        void StartSweep(Organ organ)
        {
            var size = organSizes.TryGetValue(organ, out var s) ? s : new Vector3(0.04f, 0, 0.04f);
            float r = rotation * Mathf.Deg2Rad; sweepAxis = new Vector2(Mathf.Cos(r), Mathf.Sin(r)); // horizontal, across the scan plane
            sweepAmplitude = Mathf.Clamp(0.35f * Mathf.Abs(Vector2.Dot(sweepAxis, new Vector2(size.x, size.z))), 0.01f, 0.04f);
            sweepCentre = probeXZ; sweepPhase = 0; sweeping = true; sweepOrgan = organ; sweepButton.text = "■ 훑기 멈춤"; recolour = true;
        }
        void SweepTo(float phase) { sweepPhase = phase; probeXZ = sweepCentre + sweepAxis * (sweepAmplitude * Mathf.Sin(phase)); UpdateProbe(Time.unscaledDeltaTime); }
        void StopSweep()
        {
            if (!sweeping) return; sweeping = false; Choose(sweepOrgan); sweepButton.text = "▶ 훑기"; SetPresetLabel(FreeScan); recolour = true;
        }
        void SetPresetLabel(string name) => presetButton.text = "스캔 위치: " + name + "  ▾";
        void ToggleFreeze()
        {
            frozen = !frozen; freezeButton.text = frozen ? "영상 재개 (Space)" : "영상 정지 (Space)";
            freezeButton.style.backgroundColor = frozen ? new Color(0.6f, 0.2f, 0.2f) : new Color(0.12f, 0.15f, 0.19f); recolour = true;
        }
        void ClearHighlight() { pinned = hovered = legendHovered = Organ.Air; colourSlider.value = 0; recolour = true; }
        Slider rotationSlider, tiltSlider;
        void SyncSliders() { rotationSlider.SetValueWithoutNotify(Mathf.Repeat(rotation, 180)); tiltSlider.SetValueWithoutNotify(heldTilt); }

        void SetProbe(int type)
        {
            probeType = type; var p = UltrasoundScanner.Probes[type]; scanner.SetProbe(type, p.defaultDepth);
            depthSlider.lowValue = p.minDepth * 100; depthSlider.highValue = p.maxDepth * 100; depthSlider.SetValueWithoutNotify(p.defaultDepth * 100);
            probeUse.text = p.use + (p.linear ? " · 직사각 영상" : " · 부채꼴 영상");
            for (int i = 0; i < probeButtons.Count; i++) probeButtons[i].style.backgroundColor = i == type ? new Color(0.1f, 0.45f, 0.6f) : new Color(0.12f, 0.15f, 0.19f);
            if (probe != null) { BuildProbeModel(); UpdateProbe(); }
        }

        // Displayed image rectangle inside the ScaleToFit element, in element-local pixels.
        Rect ImageRect()
        {
            var r = view.contentRect; float aspect = (float)UltrasoundScanner.Width / UltrasoundScanner.Height;
            float w = r.width, h = r.height; if (w / Mathf.Max(h, 1) > aspect) w = h * aspect; else h = w / aspect;
            return new Rect((r.width - w) / 2, (r.height - h) / 2, w, h);
        }
        Organ PickImage(Vector2 local)
        {
            var r = ImageRect(); if (r.width < 1) return Organ.Air;
            var o = scanner.LabelAtPixel((int)((local.x - r.x) / r.width * UltrasoundScanner.Width), (int)((local.y - r.y) / r.height * UltrasoundScanner.Height));
            return o == Organ.Air ? Organ.Air : o;
        }

        // Organ names over the image while the colour slider is up (centre of each organ's area; a curved organ may put it just outside).
        void PlaceNameTags()
        {
            if (scanner == null || nameLayer == null) return; var r = ImageRect(); int total = UltrasoundScanner.Width * UltrasoundScanner.Height;
            for (int o = 2; o < UltrasoundScanner.Names.Length; o++)
            {
                var organ = (Organ)o; bool show = (highlight > 0.15f || organ == Focus) && scanner.Area[o] > total / 200;
                if (!nameTags.TryGetValue(organ, out var tag)) { if (!show) continue; tag = Text(UltrasoundScanner.Names[o], 14, Color.white, nameLayer); tag.style.position = Position.Absolute; tag.style.unityFontStyleAndWeight = FontStyle.Bold; Pad(tag, 3); Round(tag, 4); nameTags[organ] = tag; }
                tag.style.display = show ? DisplayStyle.Flex : DisplayStyle.None; if (!show) continue;
                var c = scanner.Centre[o]; tag.style.left = r.x + c.x / UltrasoundScanner.Width * r.width - 20; tag.style.top = r.y + c.y / UltrasoundScanner.Height * r.height - 10;
                var colour = (Color)UltrasoundScanner.Colours[o]; tag.style.backgroundColor = new Color(colour.r * 0.55f, colour.g * 0.55f, colour.b * 0.55f, 0.85f);
            }
        }

        void RefreshLegend()
        {
            int total = UltrasoundScanner.Width * UltrasoundScanner.Height;
            foreach (var (organ, chip) in chips)
            {
                bool present = scanner.Area[(int)organ] > total / 400;
                chip.style.opacity = present ? 1 : 0.3f;
                chip.style.backgroundColor = organ == Focus ? new Color(1, 1, 1, 0.14f) : new Color(0, 0, 0, 0);
            }
        }

        Slider SliderRow(string label, float low, float high, float value, Action<float> changed, VisualElement parent)
        {
            var row = Row(parent); row.style.alignItems = Align.Center; row.style.marginTop = 3; row.style.width = Length.Percent(50); row.style.paddingRight = 8;
            var name = Text(label, 12, new Color(0.8f, 0.84f, 0.88f), row); name.style.width = 116; name.style.flexShrink = 0; name.style.whiteSpace = WhiteSpace.Normal; // wraps in the longer languages
            var slider = new Slider(low, high) { value = value }; row.Add(slider); slider.style.flexGrow = 1;
            slider.RegisterValueChangedCallback(e => changed(e.newValue)); return slider;
        }
        static Label Text(string text, int size, Color colour, VisualElement parent) { var l = new Label(text); l.style.fontSize = size; l.style.color = colour; parent.Add(l); return l; }
        static VisualElement Row(VisualElement parent) { var r = new VisualElement(); r.style.flexDirection = FlexDirection.Row; parent.Add(r); return r; }
        static Button AddButton(string text, Action click, VisualElement parent)
        {
            var b = new Button(click) { text = text }; parent.Add(b); b.style.fontSize = 13; b.style.color = Color.white; b.style.backgroundColor = new Color(0.12f, 0.15f, 0.19f);
            b.focusable = false; // Space freezes the image; a focused button would also take it as a press
            Pad(b, 6); b.style.marginRight = 6; b.style.marginTop = 4; Round(b, 6); b.style.borderLeftWidth = b.style.borderRightWidth = b.style.borderTopWidth = b.style.borderBottomWidth = 0;
            return b;
        }
        static void Pad(VisualElement e, float p) { e.style.paddingLeft = e.style.paddingRight = e.style.paddingTop = e.style.paddingBottom = p; }
        static void Round(VisualElement e, float r) { e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = r; }

        // ---------- headless check: -ultrasoundShot <dir> ----------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void ShotHook()
        {
            var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "-ultrasoundShot");
            if (i >= 0 && i + 1 < args.Length) new GameObject("Ultrasound shot").AddComponent<UltrasoundShot>().directory = args[i + 1];
        }
        internal IEnumerator Shots(string directory)
        {
            Directory.CreateDirectory(directory);
            foreach (var r in covers) Debug.Log("DCL_US hidden cover " + r.name);
            breathing = false; // still images: no breathing, no persistence
            uiTarget = new RenderTexture(1600, 1000, 0, RenderTextureFormat.ARGB32); settings.targetTexture = uiTarget; settings.clearColor = true; settings.colorClearValue = Color.clear;
            var plan = new List<(string name, Organ organ, int type)> { ("liver-micro", Organ.Liver, 0), ("liver-linear", Organ.Liver, 1), ("liver-convex", Organ.Liver, 2), ("liver-phased", Organ.Liver, 3),
                ("spleen", Organ.Spleen, 0), ("kidney", Organ.Kidney, 0), ("stomach", Organ.Stomach, 0), ("bowel", Organ.Bowel, 0) };
            for (int type = 0; type < UltrasoundScanner.Probes.Length; type++)
            {
                SetProbe(type); AimAt(Organ.Liver); tilt = 20; UpdateProbe(); Refresh(); yield return null; yield return new WaitForEndOfFrame();
                var view = cam.transform; var keep = (view.position, view.rotation); var up = probe.transform.up;
                // Frame the whole probe (about 0.3 m with its cable) whatever the camera's field of view.
                float distance = 0.17f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad); var aim = probe.transform.position + up * 0.08f;
                view.position = aim + (probe.transform.forward * 0.8f + probe.transform.right * 0.55f + up * 0.25f).normalized * distance; view.LookAt(aim);
                Debug.Log("DCL_US probe shot type=" + type + " fov=" + cam.fieldOfView.ToString("F1") + " distance=" + distance.ToString("F2") + " near=" + cam.nearClipPlane);
                var shot = Capture(); File.WriteAllBytes(Path.Combine(directory, "probe-" + type + ".jpg"), shot.EncodeToJPG(88)); Destroy(shot);
                view.SetPositionAndRotation(keep.position, keep.rotation); tilt = 0;
            }
            foreach (var (name, organ, type) in plan)
            {
                SetProbe(type); AimAt(organ); world.CameraFocus = Shown(contact); hovered = name == "liver-micro" ? Organ.Liver : name == "spleen" ? Organ.Lesion : Organ.Air; recolour = true;
                Refresh(); yield return null; Refresh(); yield return null; yield return new WaitForEndOfFrame();
                File.WriteAllBytes(Path.Combine(directory, "us-" + name + ".png"), image.EncodeToPNG());
                var hover = hovered; hovered = Organ.Air; recolour = true; Refresh(); File.WriteAllBytes(Path.Combine(directory, "grey-" + name + ".png"), image.EncodeToPNG()); hovered = hover; recolour = true; Refresh();
                var shot = Capture(); File.WriteAllBytes(Path.Combine(directory, "view-" + name + ".jpg"), shot.EncodeToJPG(88)); Destroy(shot);
                var parts = new List<string>(); int total = 0; foreach (var a in scanner.Area) total += a;
                for (int o = 1; o < scanner.Area.Length; o++) if (scanner.Area[o] > 0) parts.Add(UltrasoundScanner.Names[o] + "=" + (100f * scanner.Area[o] / Mathf.Max(total, 1)).ToString("F1") + "%");
                Debug.Log("DCL_US shot=" + name + " probe=" + scanner.Type.name + " depth=" + scanner.Depth + " scanMs=" + scanner.LastScanMs.ToString("F1") + " contact=" + contact.ToString("F3") + " beam=" + beam.ToString("F2") + " gap=" + scanner.Gap.ToString("F3") + " centre=" + (organCentres.TryGetValue(organ, out var oc) ? oc.ToString("F3") : "-") + " " + string.Join(" ", parts));
            }
            try { Debug.Log("DCL_US cable " + CableAudit()); } catch (Exception e) { Debug.Log("DCL_US cable FAIL " + e.Message); }
            Debug.Log("DCL_US presets " + PresetShares(out bool complete) + " complete=" + complete); StopSweep();
            // Breathing: at full inspiration the liver moves under a body wall that stays put.
            SetProbe(0); AimAt(Organ.Liver); dirty = true; Refresh(); var restLiver = scanner.Centre[(int)Organ.Liver]; var restLabel = (byte[])scanner.Label.Clone();
            scanner.Scan(contact, beam, lateral, gain, Breath(BreathPeriod / 2)); recolour = true; Refresh();
            int wallSame = 0, wallTotal = 0; for (int q = 0; q < restLabel.Length; q++) if (restLabel[q] == (byte)Organ.Wall) { wallTotal++; if (scanner.Label[q] == restLabel[q]) wallSame++; }
            Debug.Log("DCL_US breath liverCentre=" + restLiver.ToString("F1") + "->" + scanner.Centre[(int)Organ.Liver].ToString("F1") + " wallKept=" + (100f * wallSame / Mathf.Max(1, wallTotal)).ToString("F1") + "% scanMs=" + scanner.LastScanMs.ToString("F1"));
            File.WriteAllBytes(Path.Combine(directory, "grey-breath-in.png"), image.EncodeToPNG());
            // Positions: the patient untied on its back and on either side, close and wide. The scan itself must not change with the position.
            SetProbe(0); AimAt(Organ.Liver); dirty = true; Refresh(); var dorsalImage = (Color32[])scanner.Pixels.Clone();
            for (int p = 1; p <= 3 && (p == 1 || world.UltrasoundCanPosition); p++)
            {
                SetPosition(p); dirty = true; Refresh(); yield return null; yield return null; yield return new WaitForEndOfFrame();
                long differ = 0; for (int q = 0; q < dorsalImage.Length; q++) differ += Mathf.Abs(dorsalImage[q].r - scanner.Pixels[q].r);
                Debug.Log("DCL_US position shot=" + p + " meanGreyDifference=" + ((float)differ / dorsalImage.Length).ToString("F2") + " contact=" + contact.ToString("F4") + " contactShown=" + Shown(contact).ToString("F3"));
                if (p > 1) Debug.Log("DCL_US rest position=" + p + " " + world.UltrasoundRestAudit());
                var close = Capture(); File.WriteAllBytes(Path.Combine(directory, "view-position-" + p + ".jpg"), close.EncodeToJPG(88)); Destroy(close);
                var orbit = world.CameraOrbit; var centre = Shown(new Vector3(contact.x, contact.y - 0.1f, 0.05f));
                foreach (var (tag, yaw, elevation) in new[] { ("wide", orbit.x, orbit.y), ("top", 0f, 85f) })
                {
                    world.CameraFocus = centre; world.CameraOrbit = new Vector3(yaw, elevation, 2.1f); yield return null; yield return new WaitForEndOfFrame();
                    var wide = Capture(); File.WriteAllBytes(Path.Combine(directory, "view-position-" + p + "-" + tag + ".jpg"), wide.EncodeToJPG(88)); Destroy(wide);
                }
            }
            // The places of the cable check: where the probe leans away farthest, and up to six where the cable passes through the skin.
            var places = new List<(int position, Vector2 at, float turn, float tilt)> { leanedAt }; places.AddRange(cableFaults.GetRange(0, Mathf.Min(6, cableFaults.Count)));
            for (int k = 0; k < places.Count; k++)
            {
                if (places[k].position == 0) continue; SetPosition(places[k].position); SetProbe(0); probeXZ = places[k].at; rotation = places[k].turn; tilt = places[k].tilt; UpdateProbe(); dirty = true; Refresh();
                foreach (float yaw in new[] { 0f, 180f })
                {
                    world.CameraFocus = cableAnchor.position; world.CameraOrbit = new Vector3(world.CameraOrbit.x + yaw, 40, 0.6f); yield return null; yield return null; yield return new WaitForEndOfFrame();
                    var deep = Capture(); File.WriteAllBytes(Path.Combine(directory, "place-" + (k == 0 ? "handle" : "cable" + k) + (yaw == 0 ? "-a" : "-b") + ".jpg"), deep.EncodeToJPG(88)); Destroy(deep);
                }
                rotation = tilt = 0;
            }
            if (leanedAt.position != 0)
            {
                float side = leanedAt.at.y < 0.05f ? 1 : -1; SetPosition(leanedAt.position);
                yield return DragSeries(directory, "drag", leanedAt.at + new Vector2(0, side * 0.16f), leanedAt.at - new Vector2(0, side * 0.08f), leanedAt.turn, leanedAt.tilt);
            }
            // Where the probe can be held: a dot every 2 cm of the clipped field. Green in both planes, yellow in one of them, red in none.
            for (int p = 1; p <= 3 && (p == 1 || world.UltrasoundCanPosition); p++)
            {
                SetPosition(p); SetProbe(0); fan.SetActive(false); probe.SetActive(false); var dots = new List<UnityEngine.Object>(); var count = new int[3]; var open = new List<Vector2>(); var closed = new List<Vector2>(); var centre = probeXZ;
                for (int i = -10; i <= 10; i++) for (int j = -20; j <= 25; j++)
                {
                    var xz = new Vector2(i, j) * 0.02f; float h = Skin(xz.x, xz.y); if (!float.IsFinite(h) || SkinNormal(xz).y <= 0.3f || !world.UltrasoundClipped(new Vector3(xz.x, h, xz.y))) continue;
                    int free = 0; foreach (float turn in new[] { 90f, 0f }) { stood = true; heldAt = (centre, 0); probeXZ = xz; rotation = turn; tilt = 0; UpdateProbe(); if (probeXZ == xz) free++; else if (turn == 0) closed.Add(xz); if (probeXZ == xz && turn == 0) open.Add(xz); }
                    count[2 - free]++; var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere); dot.transform.position = Shown(new Vector3(xz.x, h, xz.y)); dot.transform.localScale = Vector3.one * 0.009f; dot.layer = probe.layer;
                    var skin = new Material(Shader.Find("DCL/StandardLit")) { color = free == 2 ? Color.green : free == 1 ? Color.yellow : Color.red }; dot.GetComponent<Renderer>().sharedMaterial = skin; dots.Add(dot); dots.Add(skin);
                }
                stood = false; probeXZ = centre; rotation = 0; UpdateProbe();
                Debug.Log("DCL_US room position=" + p + " both-planes=" + count[0] + " one-plane=" + count[1] + " none=" + count[2]);
                world.CameraFocus = Shown(new Vector3(0, contact.y, 0.05f)); world.CameraOrbit = new Vector3(world.CameraOrbit.x, p == 1 ? 80 : 15, 1f); yield return null; yield return new WaitForEndOfFrame();
                var map = Capture(); File.WriteAllBytes(Path.Combine(directory, "room-" + p + ".jpg"), map.EncodeToJPG(90)); Destroy(map); foreach (var o in dots) Destroy(o); fan.SetActive(true); probe.SetActive(true);
                // A drag from the open field straight into the closed place that lies nearest to it.
                if (closed.Count == 0 || open.Count == 0) continue; Vector2 to = closed[0], near = open[0]; float gap = float.MaxValue;
                foreach (var c in closed) foreach (var o in open) if (Vector2.Distance(c, o) < gap && open.Contains(o + (o - c) * 3)) { gap = Vector2.Distance(c, o); to = c; near = o; }
                yield return DragSeries(directory, "closed-" + p, near + (near - to) * 3, to + (to - near) * 3, 0, 0);
            }
            SetPosition(1);
            // Controls without a pointer: the breathing button toggles and the image runs only while it is on, also as the probe moves;
            // a drag takes the probe only where the coat is clipped.
            void Press(Button b) { using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); } }
            int Changed(Color32[] a) { int n = 0; for (int q = 0; q < a.Length; q++) if (a[q].r != scanner.Pixels[q].r) n++; return n; }
            breathing = true; breathButton.text = "호흡 켜짐"; SetProbe(0); AimAt(Organ.Liver); dirty = true; Refresh();
            Press(breathButton); yield return null; bool off = !breathing; string offText = breathButton.text; dirty = true; Refresh(); var still = (Color32[])scanner.Pixels.Clone();
            breathTime += BreathPeriod / 2; dirty = true; Refresh(); int stillChange = Changed(still);
            Press(breathButton); yield return null; bool on = breathing; string onText = breathButton.text; dirty = true; Refresh(); var breath0 = (Color32[])scanner.Pixels.Clone();
            breathTime += BreathPeriod / 2; dirty = true; Refresh(); int breathChange = Changed(breath0);
            var from = contact; probeXZ += new Vector2(0.02f, -0.03f); UpdateProbe(); breathTime += 0.2f; Refresh(); int dragChange = Changed(breath0);
            Debug.Log("DCL_US breath button off=" + off + " '" + offText + "' stillChange=" + stillChange + " on=" + on + " '" + onText + "' breathChange=" + breathChange + " dragMoved=" + (contact - from).magnitude.ToString("F3") + " dragChange=" + dragChange);
            breathing = false;
            bool Takes(float x, float z) => SkinHit(cam.WorldToScreenPoint(Shown(new Vector3(x, Skin(x, z), z))), out _);
            world.CameraFocus = Shown(new Vector3(0, contact.y, 0.2f)); world.CameraOrbit = new Vector3(priorOrbit.x, 80, 1.2f); yield return null;
            Debug.Log("DCL_US clip drag liver=" + Takes(organCentres[Organ.Liver].x, organCentres[Organ.Liver].z) + " midAbdomen=" + Takes(0, 0.05f) + " chest=" + Takes(0, 0.42f) + " caudal=" + Takes(0, -0.3f));
            // Reference features: preset sweep, anatomy compare with a pinned organ, freeze with the description card.
            SetProbe(0); hovered = Organ.Air; int spleenCross = Array.FindIndex(Presets, p => p.organ == Organ.Spleen && p.rotation == 90);
            ApplyPreset(spleenCross); var swept = new List<string>();
            foreach (var phase in new[] { -Mathf.PI / 2, 0, Mathf.PI / 2 }) { SweepTo(phase); Refresh(); swept.Add(contact.ToString("F3") + ":" + UltrasoundScanner.Names[(int)dominant] + "/" + imageTitle.text + "=" + scanner.Area[(int)Organ.Spleen]); }
            Debug.Log("DCL_US sweep amplitude=" + sweepAmplitude.ToString("F3") + " " + string.Join(" ", swept));
            presetMenu.style.display = DisplayStyle.Flex; yield return null; yield return new WaitForEndOfFrame();
            var menuShot = Capture(); File.WriteAllBytes(Path.Combine(directory, "view-menu.jpg"), menuShot.EncodeToJPG(88)); Destroy(menuShot); presetMenu.style.display = DisplayStyle.None;
            world.CameraFocus = Shown(contact); pinned = Organ.Spleen; compareSlider.value = 0.5f;
            Refresh(); yield return null; Refresh(); yield return null; yield return new WaitForEndOfFrame();
            File.WriteAllBytes(Path.Combine(directory, "us-compare.png"), image.EncodeToPNG());
            var compareShot = Capture(); File.WriteAllBytes(Path.Combine(directory, "view-compare.jpg"), compareShot.EncodeToJPG(88)); Destroy(compareShot);
            // Single lines that leak an organ colour to the bottom of the image, over 200 probe places of one sweep.
            int stray = scanner.StrayLines, left = scanner.StrayLeft; for (int i = 0; i < 200; i++) { SweepTo(i * 2 * Mathf.PI / 200); Refresh(); }
            Debug.Log("DCL_US stray lines over 200 scans: traced again=" + (scanner.StrayLines - stray) + " left=" + (scanner.StrayLeft - left)); SweepTo(Mathf.PI / 2); Refresh();
            compareSlider.value = 0; pinned = Organ.Lesion; ToggleFreeze(); Refresh(); var held = (Color32[])scanner.Pixels.Clone();
            for (int i = 0; i < 20; i++) { SweepTo(sweepPhase + 0.3f); recolour = true; Refresh(); yield return null; }
            bool same = true; for (int i = 0; i < held.Length && same; i++) same = held[i].r == scanner.Pixels[i].r && held[i].g == scanner.Pixels[i].g;
            Debug.Log("DCL_US freeze held=" + same + " frozen=" + frozen + " sweeping=" + sweeping);
            yield return new WaitForEndOfFrame();
            var freezeShot = Capture(); File.WriteAllBytes(Path.Combine(directory, "view-freeze.jpg"), freezeShot.EncodeToJPG(88)); Destroy(freezeShot);
            ToggleFreeze(); StopSweep(); ClearHighlight(); Refresh();
            Debug.Log("DCL_US unfreeze scanned=" + !frozen + " sweeping=" + sweeping + " pinned=" + pinned + " highlight=" + highlight);
        }
        // Camera view (left 3/5) with the guide's UI panel, which the shot run renders into uiTarget, laid over it.
        RenderTexture uiTarget;
        Texture2D Capture()
        {
            const int W = 1600, H = 1000; var rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.Default, RenderTextureReadWrite.Default, UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.msaaSampleCount); var prior = RenderTexture.active; var target = cam.targetTexture;
            cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var shot = new Texture2D(W, H, TextureFormat.RGBA32, false); shot.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            var ui = new Texture2D(W, H, TextureFormat.RGBA32, false); RenderTexture.active = uiTarget; ui.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            cam.targetTexture = target; RenderTexture.active = prior; RenderTexture.ReleaseTemporary(rt);
            var px = shot.GetPixels32(); var over = ui.GetPixels32(); Destroy(ui);
            for (int i = 0; i < px.Length; i++) { var o = over[i]; if (o.a == 0) continue; float a = o.a / 255f; px[i] = new Color32((byte)Mathf.Lerp(px[i].r, o.r, a), (byte)Mathf.Lerp(px[i].g, o.g, a), (byte)Mathf.Lerp(px[i].b, o.b, a), 255); }
            shot.SetPixels32(px); shot.Apply(false); return shot;
        }
    }

    sealed class UltrasoundShot : MonoBehaviour
    {
        internal string directory;
        IEnumerator Start()
        {
            for (int i = 0; i < 600 && (SurgerySession.Instance == null || !SurgerySession.Instance.IsHome); i++) yield return null;
            for (int i = 0; i < 30; i++) yield return null;
            var shotWorld = SurgerySession.Instance.GetComponent<SurgeryWorld>(); string before = shotWorld.UltrasoundExteriorDigest();
            UltrasoundGuide.Enter(SurgerySession.Instance);
            var guide = FindAnyObjectByType<UltrasoundGuide>();
            if (guide == null) { Debug.LogError("DCL_US shot failed: guide did not open"); Application.Quit(1); yield break; }
            yield return guide.Shots(directory);
            guide.Exit(); string after = shotWorld.UltrasoundExteriorDigest(); Debug.Log("DCL_US exterior restored=" + (before == after) + " before=" + before + " after=" + after);
            Debug.Log("DCL_US shots done " + directory); Application.Quit(0);
        }
    }
}
