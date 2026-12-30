using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery
{
    // Stage 10 bleeding sites sit on the retained patient-side stumps; a divided stump keeps its cut position (dividedExits).
    public sealed partial class SurgeryWorld
    {
        // What the cable of the held instrument lies on: the drape and, beside the wound, the pad and the spleen on it.
        Func<float,float,float> drawnDrape; // as of the last HeldCableExit
        float HeldCableSupport(float x,float z)
        {
            float y=procedureVisuals.ClothHeight(x,z-(existing.Available?existing.FieldZ:0),(px,pz,cloth)=>cloth);if(drawnDrape!=null)y=Mathf.Max(y,drawnDrape(x,z));
            void Over(GameObject thing){if(thing==null||!thing.activeInHierarchy)return;var r=thing.GetComponent<Renderer>();if(r==null)return;var b=r.bounds;if(x>b.min.x&&x<b.max.x&&z>b.min.z&&z<b.max.z)y=Mathf.Max(y,b.max.y);}
            Over(supportPad);if(!SpleenRemoved)Over(spleen);return y;
        }
        // The cable leaves the drape at its hem, level with the middle of the wound: the point on the -x side and the one on the +x side.
        // Self-test: a cable from over the wound to either hem lies on what carries it all the way, without a sharp turn, and ends on the floor. Empty when it does.
        internal string HeldCableFaultForTest()
        {
            procedureVisuals.CatchUpFullDrape();var (left,right,floor)=HeldCableExit(); // no frame has passed since the stage changed
            foreach(float side in new[]{-1f,1f})
            {
                var back=new Vector3(side*.65f,.4f,.65f).normalized;var start=focus+Vector3.up*.1f;var hem=side<0?left:right;var path=HeldToolCable.Route(start,back,hem,floor,HeldCableSupport);
                for(int i=2;i<path.Count;i++)
                {
                    var p=path[i];bool on=side*(hem.x-p.x)>.001f&&p.y>hem.y-.02f;if(on&&p.y<HeldCableSupport(p.x,p.z))return "cable through the cloth at "+p.ToString("F3");
                    if(i<path.Count-1&&Vector3.Angle(p-path[i-1],path[i+1]-p)>60)return "sharp turn of the cable at "+p.ToString("F3");
                }
                if(Mathf.Abs(path[path.Count-1].y-floor)>.01f)return "cable ends "+path[path.Count-1].ToString("F3")+" above the floor";
            }
            return "";
        }
        (Vector3,Vector3,float) HeldCableExit(){float z=existing.Available?existing.FieldZ:0;drawnDrape=procedureVisuals.FullDrapeDrawn(z,.7f,.35f);return (procedureVisuals.FullDrapeHem(-1,z,.02f),procedureVisuals.FullDrapeHem(1,z,.02f),existing.FloorY);}
        public float PressHoldSeconds => F("hemostasis.press_hold", "s");
        public float SealBandLength => F("hilar.seal_band_length", "m");
        bool StumpReady(int branch) => stage == 10 && !home && !complete && branch >= 0 && branch < vesselPaths.Count && vesselPaths[branch].Length > 1;
        Vector3 StumpPoint(int branch) { var path = vesselPaths[branch]; return path[path.Length - 1]; }
        public Vector2 StumpScreenPoint(int branch) => StumpReady(branch) ? (Vector2)cameraView.WorldToScreenPoint(StumpPoint(branch)) : new Vector2(float.NaN, float.NaN);
        public bool NearStump(int branch, Vector2 screen) => StumpReady(branch) && Vector2.Distance(screen, StumpScreenPoint(branch)) <= F("target.acquire_radius", "px");
        internal Vector2 StumpDirectionForTest(int branch) { var path = vesselPaths[branch]; return ((Vector2)cameraView.WorldToScreenPoint(path[path.Length - 1]) - (Vector2)cameraView.WorldToScreenPoint(path[path.Length - 2])).normalized; }
        // User 2026-12-14 "위치·각도 고치기" (#241 follow-up): the ligated ends lie on the surgeon's half of the opening, so from the
        // surgeon's side the near wound edge hid most of them (screen check of the in-cavity position, 2026-12-14). The stage-10 close view looks
        // horizontally across the line through the first and last stump ends, from the far side of the wound centre line, so the
        // stumps lie under the far edge facing the camera. Elevation and distance are unchanged (camera.exploration_elevation,
        // camera.hilar_detail_distance); other views and stages keep camera.operative_yaw.
        void StumpViewYaw()
        {
            int last = vesselPaths.Count - 1; while (last > 0 && !StumpReady(last)) last--;
            var line = StumpPoint(last) - StumpPoint(0); line.y = 0; if (line.sqrMagnitude <= 0 || focus.x == 0) return;
            // Horizontal view direction across the line, pointing from the wound centre line (x = 0) toward the stumps' side (focus is their mean).
            var across = Vector3.Cross(Vector3.up, line).normalized; if (across.x * focus.x < 0) across = -across;
            yaw = Mathf.Atan2(across.x, across.z) * Mathf.Rad2Deg;
        }
        // Same rule as the stage 8 clamp (hilar.clamp_angle_tolerance), against the stump's last segment on screen.
        public bool StumpPerpendicular(int branch, Vector2 start, Vector2 end)
        {
            if (!StumpReady(branch) || (end - start).sqrMagnitude <= 0) return false;
            var direction = StumpDirectionForTest(branch); if (direction.sqrMagnitude <= 0) return false;
            return Mathf.Abs(90 - Vector2.Angle(direction, end - start)) <= F("hilar.clamp_angle_tolerance", "deg");
        }

        // Post-seal close view (user 2026-11-30): the band lies under the exteriorized spleen, so for camera.seal_close_seconds the camera
        // centres on it at the hilar close-up distance and a translucent copy of the spleen replaces the opaque one; then the learner's view returns.
        GameObject spleenGhost; float sealCloseLeft; Vector3 sealSavedOrbit, sealSavedFocus; string sealSavedView; int sealSavedHilar = -1;
        public bool SealCloseActive => sealCloseLeft > 0;
        public void ShowSealClose(int branch)
        {
            var band = clamps.Find(g => g != null && g.name == "Vessel seal band " + branch);
            if (band == null || cameraView == null) return;
            var line = band.GetComponent<LineRenderer>(); var centre = (line.GetPosition(0) + line.GetPosition(line.positionCount - 1)) / 2;
            if (!SealCloseActive) { sealSavedOrbit = CameraOrbit + orbitShift; sealSavedFocus = focus + closureFocusShift; sealSavedView = currentView; sealSavedHilar = hilarFocusBranch; }
            sealCloseLeft = F("camera.seal_close_seconds", "s"); closureFocusShift = orbitShift = Vector3.zero; hilarFocusBranch = -1;
            focus = centre; distance = F("camera.hilar_detail_distance", "m"); GhostSpleen(true); GhostFat(true); UpdateCamera();
            FitGhostLeftOfConsole();
        }
        // Windows review 2026-12-02: after branch 4 the ghost's right end sat under the side console. Slide the view (focus along the
        // camera's right) so the whole ghost clears the console; back the camera off only when the ghost is wider than the free width.
        void FitGhostLeftOfConsole()
        {
            float left = GuideMarkerRadius, right = SurgeryUI.ConsoleScreenLeft - GuideMarkerRadius;
            var centre = spleenGhost.GetComponent<Renderer>().bounds.center;
            for (int pass = 0; pass < 6; pass++)
            {
                if (!GhostScreenSpan(out float min, out float max) || (min >= left - 0.5f && max <= right + 0.5f)) return;
                if (max - min > right - left) { distance *= (max - min) / (right - left); UpdateCamera(); continue; }
                // Pixels the image must move left (positive) or right (negative), scaled at the spleen's depth, not the band's.
                float move = max > right ? max - right : min - left;
                focus += cameraView.transform.right * (move * MetresPerPixelAt(centre)); UpdateCamera();
            }
        }
        bool GhostScreenSpan(out float min, out float max)
        {
            min = float.PositiveInfinity; max = float.NegativeInfinity;
            var mesh = spleenGhost != null ? spleenGhost.GetComponent<MeshFilter>().sharedMesh : null; if (mesh == null || cameraView == null) return false;
            var toWorld = spleenGhost.transform.localToWorldMatrix;
            foreach (var v in mesh.vertices) { var p = cameraView.WorldToScreenPoint(toWorld.MultiplyPoint3x4(v)); if (p.z <= 0) continue; min = Mathf.Min(min, p.x); max = Mathf.Max(max, p.x); }
            return max >= min;
        }
        internal float GhostScreenRightForTest => GhostScreenSpan(out _, out float max) ? max : float.PositiveInfinity;
        internal float GhostScreenLeftForTest => GhostScreenSpan(out float min, out _) ? min : float.NegativeInfinity;
        void EndSealClose(bool restore)
        {
            sealCloseLeft = 0; GhostSpleen(false); GhostFat(false);
            if (!restore) return;
            currentView = sealSavedView; hilarFocusBranch = sealSavedHilar; focus = sealSavedFocus; CameraOrbit = sealSavedOrbit;
            FollowClosureStitch();
        }
        // A rebuild hitch right after the seal must not use up the hold in one frame.
        void TickSealClose(float step) { if (SealCloseActive && (sealCloseLeft -= Mathf.Min(step, Time.maximumDeltaTime)) <= 0) EndSealClose(true); }
        void GhostSpleen(bool on)
        {
            var renderer = spleen.GetComponent<Renderer>();
            if (on && spleenGhost == null)
            {
                spleenGhost = new GameObject("Spleen ghost (seal close view)"); spleenGhost.transform.SetParent(spleen.transform, false);
                spleenGhost.AddComponent<MeshFilter>();
                // Registry colours are linear; SetColor converts from sRGB in the linear project, so pass the sRGB form.
                var material = WetTissue(C("spleen.color").gamma, F("camera.seal_close_spleen_alpha", "ratio"), F("spleen.smoothness", "ratio"));
                material.SetFloat("_VeinStrength", 0); material.SetFloat("_LobuleStrength", 0);
                var ghostRenderer = spleenGhost.AddComponent<MeshRenderer>(); ghostRenderer.sharedMaterial = material; ghostRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if (spleenGhost == null) return;
            var filter = spleenGhost.GetComponent<MeshFilter>(); if (filter.sharedMesh != null) Destroy(filter.sharedMesh); filter.sharedMesh = null;
            if (on)
            {
                // WetTissue multiplies opacity by vertex alpha, where the capsule stores smoothness: a copy of the current pose with alpha 1.
                var copy = Instantiate(spleen.GetComponent<MeshFilter>().sharedMesh); var colours = copy.colors;
                for (int i = 0; i < colours.Length; i++) colours[i].a = 1; copy.colors = colours; filter.sharedMesh = copy;
            }
            spleenGhost.SetActive(on); renderer.enabled = !on;
        }
        // User 2026-12-04 (option A): the ligament fat and the perivascular fat pads lie over the band and tinted it their colour, so
        // during the close view they turn translucent like the spleen ghost (camera.seal_close_fat_alpha) and the vessel-course tint
        // over the fat is hidden; the band then shows its own colour. Pads rebuilt during the hold take the ghost too (SealCloseActive).
        Material fatGhostMat;
        Material FatGhost()
        {
            if (fatGhostMat == null)
            {
                // At 25 % opacity the peach hilar fat washes out over the drape and the spleen ghost, so the ghost takes the yellow
                // subcutaneous fat colour (layer.fat_color) and draws after the spleen ghost, where it would otherwise take its grey. Lobule shading stays on so the pads read as fat lobules.
                var tinted = C("layer.fat_color");
                fatGhostMat = WetTissue(tinted, F("camera.seal_close_fat_alpha", "ratio"), F("hilar.fat_smoothness", "ratio")); fatGhostMat.SetFloat("_VeinStrength", 0);
                fatGhostMat.renderQueue = (int)RenderQueue.Transparent + 1;
            }
            return fatGhostMat;
        }
        // Perivascular pads use copies of the fat and ghost materials with the WetTissue depth prepass on; the ligament sheet keeps its folds.
        Material fatPadMat, fatPadGhostMat;
        Material FatPad(bool ghost)
        {
            ref Material m = ref ghost ? ref fatPadGhostMat : ref fatPadMat;
            if (m == null)
            {
                var src = ghost ? FatGhost() : fatMat; m = new Material(src); m.renderQueue = src.renderQueue; m.SetFloat("_PrepassZWrite", 1);
                // At the hilar lobule scale one noise cell covers a whole pad, so the pads looked flat-shaded: pads take lobules 3x finer
                // and, in the close view, fine capillaries at 0.6 of the hilar strength (the ghost turns veins off for the ligament sheet).
                m.SetFloat("_LobuleScale", F("hilar.lobule_scale", "count") * 3); m.SetFloat("_LobuleStrength", F("hilar.lobule_strength", "ratio"));
                if (ghost) m.SetFloat("_VeinStrength", F("hilar.capillary_strength", "ratio") * 0.6f);
                // Translucent fat (Windows SCREEN-308 memo): warm light wrapped past the terminator and a thinner rim than core. The
                // pads sit under the spleen in the operative and side views, so the close-view ghost is where this reads.
                m.SetVector("_ScatterColor", (Vector4)C("hilar.fat_scatter_tint")); m.SetFloat("_ScatterWrap", F("hilar.fat_scatter_wrap", "ratio"));
                m.SetFloat("_EdgeThin", F("hilar.fat_edge_thin", "ratio"));
            }
            return m;
        }
        // A lump whose middle lies inside the spleen came through its underside as a yellow speck; only the see-through close view draws it (#225).
        bool FatPadShown(Renderer pad, bool ghost) => ghost || !InsideSpleenSection(pad.bounds.center);
        // The ghost casts no shadow, so it does not shade the band (Windows memo on #158, user 2026-12-04 "은은한 노란빛").
        static void FatShadow(Renderer r, bool on) => r.shadowCastingMode = on ? ShadowCastingMode.Off : ShadowCastingMode.On;
        void GhostFat(bool on)
        {
            if (ligament != null)
            {
                ligament.GetComponent<Renderer>().sharedMaterial = on ? FatGhost() : ligamentMat; FatShadow(ligament.GetComponent<Renderer>(), on);
                var course = ligament.transform.Find("Ligament vessel course"); if (course != null) course.GetComponent<Renderer>().enabled = !on;
                var back = ligament.transform.Find(FatBackName); if (back != null) back.GetComponent<Renderer>().enabled = !on;
            }
            foreach (var g in clamps) if (g != null && g.name.StartsWith("Perivascular fat ", StringComparison.Ordinal)) { var pad = g.GetComponent<Renderer>(); pad.sharedMaterial = FatPad(on); pad.enabled = FatPadShown(pad, on); FatShadow(pad, on); }
        }
        internal bool FatGhostShownForTest
        {
            get
            {
                if (ligament == null || fatGhostMat == null || ligament.GetComponent<Renderer>().sharedMaterial != fatGhostMat || ligament.GetComponent<Renderer>().shadowCastingMode != ShadowCastingMode.Off || fatGhostMat.renderQueue <= (int)RenderQueue.Transparent) return false;
                var course = ligament.transform.Find("Ligament vessel course"); if (course != null && course.GetComponent<Renderer>().enabled) return false;
                var back = ligament.transform.Find(FatBackName); if (back != null && back.GetComponent<Renderer>().enabled) return false;
                return clamps.TrueForAll(g => g == null || !g.name.StartsWith("Perivascular fat ", StringComparison.Ordinal) || g.GetComponent<Renderer>().sharedMaterial == fatPadGhostMat && g.GetComponent<Renderer>().shadowCastingMode == ShadowCastingMode.Off);
            }
        }
        internal int PerivascularFatPadsForTest => clamps.FindAll(g => g != null && g.name.StartsWith("Perivascular fat ", StringComparison.Ordinal)).Count;
        internal bool SpleenGhostShownForTest => spleenGhost != null && spleenGhost.activeInHierarchy && !spleen.GetComponent<Renderer>().enabled;
        internal Vector3 SealBandScreenForTest(int branch) { var band = clamps.Find(g => g != null && g.name == "Vessel seal band " + branch); if (band == null || cameraView == null) return new Vector3(float.NaN, float.NaN, -1); var l = band.GetComponent<LineRenderer>(); return cameraView.WorldToScreenPoint((l.GetPosition(0) + l.GetPosition(l.positionCount - 1)) / 2); }

        // Pooled blood on bleeding stumps; a hemostat left closed across clamped stumps until it is coagulated.
        readonly List<GameObject> hemostasisMarks = new List<GameObject>(); int hemostasisShown = -1;
        public int VisibleHemostasisBleeds { get; private set; }
        public int VisibleHemostasisClamps { get; private set; }
        public void ShowHemostasis(int bleedingMask, int clampedMask)
        {
            int key = bleedingMask | clampedMask << 8; if (stage != 10 || home || complete) key = 0;
            if (key == hemostasisShown) return; hemostasisShown = key;
            foreach (var g in hemostasisMarks) Destroy(g); hemostasisMarks.Clear(); VisibleHemostasisBleeds = VisibleHemostasisClamps = 0;
            if (key == 0) return;
            float size = F("hilar.bleed_diameter", "m");
            for (int b = 0; b < vesselPaths.Count; b++)
            {
                if (!StumpReady(b)) continue;
                if ((bleedingMask >> b & 1) != 0) { hemostasisMarks.Add(BloodPool(b, StumpPoint(b), size)); VisibleHemostasisBleeds++; }
                if ((clampedMask >> b & 1) != 0) { hemostasisMarks.Add(PlaceStumpClamp(b)); VisibleHemostasisClamps++; }
            }
        }
        // Blood welling from a cut end: thick at the end, with an uneven border that runs further to one side. The plain flattened ball read as a
        // red button (N93).
        GameObject BloodPool(int branch, Vector3 at, float size)
        {
            var pool = Shape("Bleeding stump " + branch, PrimitiveType.Sphere, at, new Vector3(size, size / 4, size), bloodMat);
            var mesh = pool.GetComponent<MeshFilter>().mesh; var v = mesh.vertices;
            for (int i = 0; i < v.Length; i++)
            {
                var way = new Vector2(v[i].x, v[i].z).normalized; float reach = .75f + .5f * Mathf.PerlinNoise(way.x * 1.6f + branch * 5.3f + 9, way.y * 1.6f + 9);
                v[i].x *= reach; v[i].z *= reach;
            }
            mesh.vertices = v; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return pool;
        }
        // Blood running from an open end that stands clear of what lies under it: over the lip of the cut, down, and on along the surface the way
        // it falls, into an uneven pool. A pool drawn at the end itself hung in the air as a red lump. Display only.
        // reach: how many times longer the run is. Of one short length it was a leaf at the end of a thread, the same for an open vessel and for a loose tie.
        Material runMat; // as red as the pool it feeds
        Material FreshBlood() { var m = Mat(C("blood.film"), F("blood.run_smoothness", "ratio")); m.name = "Fresh blood"; m.SetTexture("_OcclusionMap", Texture2D.blackTexture); m.SetFloat("_OcclusionStrength", F("blood.run_shade", "ratio")); return m; }
        GameObject BloodRun(int branch, Vector3 end, Vector3 way, float size, bool inside, float reach = 1)
        {
            int steps = reach > 1 ? 40 : 14; bool sinks = reach > 3 && inside; int most = sinks ? 100 : steps; const int across = 14; float stride = size * .16f * 14 / steps * reach; var ground = PedicleSupport(); float thin = reach > 1 ? Mathf.Min(size, .004f) : size, lift = thin * .06f; way.y = 0; way = way.normalized;
            float Under(Vector3 p) { float y = inside && omentumTop != null ? omentumTop(p.x, p.z) : ground(p); return float.IsFinite(y) ? Mathf.Min(y, end.y) : end.y - size; }
            var line = new Vector3[most + 1]; line[0] = end; var at = end + way * size * .25f; at.y = Under(at) + lift; line[1] = Vector3.Lerp(end, at, .3f) + way * size * .12f; line[2] = Vector3.Lerp(end, at, .75f) + way * size * .08f; line[3] = at;
            // From an open vessel in the abdomen it runs on as long as the way leads down, into the gap where the blood collects: at a set length it stopped on the back of a loop, short of the pool (N882).
            for (int i = 4; i <= most; i++)
            {
                float e = size * .3f; var fall = new Vector3(Under(at - Vector3.right * e) - Under(at + Vector3.right * e), 0, Under(at - Vector3.forward * e) - Under(at + Vector3.forward * e)) / (2 * e);
                way = (way * .6f + Vector3.ClampMagnitude(fall, 1)).normalized; if (reach > 1) way = Quaternion.Euler(0, 14 * (2 * Mathf.PerlinNoise(i * .23f, branch * 7.7f) - 1), 0) * way;
                // In a hollow the slope sent it round in a loop. Blood fills a hollow and runs on over its rim, so it keeps within 60 degrees of its course so far.
                if (sinks && i > 8) { var course = at - line[3]; course.y = 0; if (course.sqrMagnitude > 1e-8f) way = Vector3.RotateTowards(course.normalized, way, Mathf.PI / 3, 0); }
                at += way * stride; at.y = Under(at) + lift; line[i] = at; if (sinks) { steps = i; if (i >= 40 && line[i - 8].y - at.y < .0004f) break; }
            }
            // Blood turns in a bow: where the slope under it changed at once, the stream had a corner.
            if (reach > 1) for (int pass = 0; pass < 12; pass++) for (int i = 3; i < steps; i++) { var p = (line[i - 1] + 2 * line[i] + line[i + 1]) / 4; if (pass == 11) p.y = Under(p) + lift; line[i] = p; } // the height does not steer the bow, so it is looked up once, at the end (N899)
            // The same way in finer, rounded steps: at the coarse ones its outline had corners (N578).
            const int fine = 3; var coarse = line; line = new Vector3[steps * fine + 1];
            for (int i = 0; i < line.Length; i++)
            {
                int k = Mathf.Min(i / fine, steps - 1); float u = i / (float)fine - k; Vector3 a = coarse[Mathf.Max(k - 1, 0)], b = coarse[k], c = coarse[k + 1], d = coarse[Mathf.Min(k + 2, steps)];
                line[i] = .5f * (2 * b + (c - a) * u + (2 * a - 5 * b + 4 * c - d) * u * u + (3 * b - a - 3 * c + d) * u * u * u);
            }
            int lies = 3 * fine; steps *= fine;
            var v = new Vector3[(steps + 1) * (across + 1)]; var t = new List<int>(); var under = new float[v.Length];
            // The height under a long stream is looked up at every third row and other column and set evenly between: looked up at each point it held up the frame of the cut (N899).
            bool Read(int i, int j) => !sinks || (i % fine == 0 || i < lies + fine) && j % 2 == 0;
            for (int i = 0; i <= steps; i++)
            {
                var along = (line[Mathf.Min(i + 1, steps)] - line[Mathf.Max(i - 1, 0)]).normalized; var flat = new Vector3(along.x, 0, along.z); var side = Vector3.Cross(Vector3.up, flat.sqrMagnitude > 1e-8f ? flat.normalized : way).normalized; var up = Vector3.Cross(along, side);
                // Narrow where it falls, wide where it lies, rounded off at the far end. A long run stays a round stream and spreads only near its end: as a broad flat band it bent over every fold like a strip of cloth (N578).
                // In the abdomen it does not spread at all: it runs in between the loops, where the blood already stands, and a broad end was cut off square by the loop over it (N823). There it thins out over its last third (N882).
                float f = i / (float)steps, wide = sinks ? 0 : Mathf.SmoothStep(0, 1, reach > 3 ? (f - .55f) / .35f : reach > 1 ? (f - .15f) / .45f : (f - .2f) / .5f), half = size * Mathf.Lerp(reach > 1 ? .16f : .13f, .5f, wide) * (sinks ? Mathf.Sqrt(Mathf.Clamp01((1 - f) / .35f)) : Mathf.Sqrt(Mathf.Max(0, 1 - Mathf.Pow(Mathf.Clamp01((f - 1 + .4f / reach) / (.4f / reach)), 2))));
                for (int j = 0; j <= across; j++)
                {
                    float s = j / (float)across * 2 - 1, edge = half * (.75f + .5f * Mathf.PerlinNoise(f * (sinks ? steps / 120f : 1) * 1.6f * reach + branch * 5.3f, s > 0 ? 3.1f : 8.7f)); var p = line[i] + side * (s * edge);
                    // Its rim lies on the tissue, not in it: sunk in, the outline was where the facets of the tissue cut it, angular like torn cloth (N578).
                    if (i > lies) p.y = under[i * (across + 1) + j] = Read(i, j) ? Under(p) + lift : 0; p += up * ((i > lies ? Mathf.Lerp(reach > 1 ? half * .7f : thin * .2f, thin * .2f, wide) : edge) * Mathf.Sqrt(Mathf.Max(0, 1 - s * s)));
                    v[i * (across + 1) + j] = transform.InverseTransformPoint(p);
                    if (i < steps && j < across) { int a = i * (across + 1) + j, b = a + across + 1; t.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 }); }
                }
            }
            if (sinks)
            {
                int row = across + 1; void Set(int a, float y) { under[a] = y; v[a] += transform.InverseTransformVector(Vector3.up * y); }
                for (int i = lies + 1; i <= steps; i++) if (Read(i, 0)) for (int j = 1; j < row; j += 2) Set(i * row + j, (under[i * row + j - 1] + under[i * row + j + 1]) / 2);
                for (int i = lies + 1; i < steps; i++) if (!Read(i, 0)) for (int j = 0; j < row; j++) { int a = i / fine * fine * row + j; Set(i * row + j, Mathf.Lerp(under[a], under[a + fine * row], i % fine / (float)fine)); }
            }
            // Blood fills the small hollows under it: laid into each of them, a long run was as knobbly as a clot.
            if (reach > 1)
            {
                var level = (float[])under.Clone(); int row = across + 1;
                for (int pass = 0; pass < 6000 * fine / steps; pass++) for (int i = lies + 2; i < steps; i++) for (int j = 0; j < row; j++) { int a = i * row + j; level[a] = Mathf.Max(under[a], (level[a - row] + level[a + row]) * .4f + (level[j > 0 ? a - 1 : a] + level[j < across ? a + 1 : a]) * .1f); }
                for (int a = (lies + 2) * row; a < steps * row; a++) v[a] += transform.InverseTransformVector(Vector3.up * (level[a] - under[a]));
            }
            var mesh = new Mesh { name = "Blood run" }; mesh.vertices = v; mesh.triangles = t.ToArray(); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var run = new GameObject("Bleeding stump " + branch); run.transform.SetParent(transform, false); run.AddComponent<MeshFilter>().sharedMesh = mesh; run.AddComponent<MeshRenderer>().sharedMaterial = runMat ??= FreshBlood(); return run;
        }
        // The hemostat model imports white and with its jaws apart: give it the hand instruments' steel and close the jaws. Everything but the two jaws stays put.
        Material hemostatSteel, hemostatSeam, hemostatRatchet;
        GameObject ClosedHemostat(string name)
        {
            var source = Resources.Load<GameObject>("ProcedureTools/hemostat");
            if (source == null) throw new System.InvalidOperationException("Missing operative tool: ProcedureTools/hemostat");
            if (hemostatSteel == null) hemostatSteel = Mat(C("hand.steel_color"), F("hand.steel_smoothness", "ratio"), F("hand.steel_metallic", "ratio"));
            // Cut teeth and their arms are satin: as polished flats they threw the lamp back in single white dots (N513).
            if (hemostatRatchet == null) hemostatRatchet = Mat(C("hand.dark_steel_color"), F("hand.steel_smoothness", "ratio") * F("hand.ratchet_gloss", "ratio"), F("hand.steel_metallic", "ratio"));
            if (hemostatSeam == null) hemostatSeam = Mat(Color.Lerp(Color.black, C("hand.steel_color"), F("hand.seam_shade", "ratio")), 0, 0);
            var clamp = Instantiate(source, transform, false); clamp.name = name; clamp.transform.localScale *= F("hand.tool_scale", "ratio");
            foreach (var c in clamp.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in clamp.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = r.name.StartsWith("BoxLockSeam", StringComparison.Ordinal) ? hemostatSeam : r.name.StartsWith("RatchetArm", StringComparison.Ordinal) ? hemostatRatchet : hemostatSteel; // a gap, not a wire (N512)
                if (r.name.IndexOf("Jaw", StringComparison.Ordinal) < 0) continue;
                var jaw = r.transform.parent; if (jaw == null || !jaw.name.StartsWith("Jaw", StringComparison.Ordinal)) continue;
                float side = Vector3.Dot(r.bounds.center - jaw.position, clamp.transform.right);
                r.transform.RotateAround(jaw.position, clamp.transform.up, Mathf.Sign(side) * F("hilar.clamp_close", "deg"));
            }
            return clamp;
        }
        // Where the ring end of a placed hemostat lies: straight along direction from the jaws, raised until the shanks and both rings clear the
        // skin, cloth and pad from fraction start of the length outwards (the ring pair is about two fifths of the length wide).
        Vector3 RestHandles(Vector3 jaws, Vector3 direction, float length, float start)
        {
            var end = jaws + direction * length; var across = new Vector3(-direction.z, 0, direction.x) * (length / 5); end.y = float.NegativeInfinity;
            for (int i = 0; i <= 2; i++) for (int j = -1; j <= 1; j++)
            {
                float f = Mathf.Lerp(start, 1, i / 2f); var under = Vector3.Lerp(jaws, new Vector3(end.x, jaws.y, end.z), f) + across * j;
                float floor = PedicleSupportHeight(under), skin = existing.Available ? existing.PatientHeight(under.x, under.z) : float.NaN; if (float.IsFinite(skin)) floor = Mathf.Max(floor, skin);
                end.y = Mathf.Max(end.y, jaws.y + (floor - jaws.y) / f);
            }
            return end;
        }
        // Hemostat closed on the organ side of a clamped branch while the spleen is still attached (it was drawn as a plain green line).
        // Display only. The jaws lie across the branch at the hilum; the handles leave to both sides of the spleen, clear of each other and of the
        // hand that steadies it (hilar.organ_clamp_inner, then hilar.organ_clamp_fan further for each branch outwards).
        GameObject PlaceOrganClamp(int branch, Vector3 hilum, float lift = float.NaN)
        {
            var clamp = ClosedHemostat("Clamped organ-side branch " + branch);
            var tip = V("hand.clamp.tip", "m"); float length = 2 * clamp.transform.TransformVector(tip).magnitude;
            // The side comes from the hilum: once the branch is divided its path ends back at the splenic bed, which turned the clamp round.
            float side = Mathf.Sign(hilum.x), from = branch - (vesselPaths.Count - 1) / 2f;
            float away = Mathf.Sign(from) * (F("hilar.organ_clamp_inner", "deg") + (Mathf.Abs(from) - .5f) * F("hilar.organ_clamp_fan", "deg"));
            // The jaw end lies no more than the vessel's own half height above the hilum, so the jaws grip the vessel. At a full width the closed
            // jaws hung above it.
            float clear = F("pedicle.width", "m"); if (float.IsNaN(lift)) lift = Mathf.Min(clear / 2, VesselSectionAt(branch, 1).y);
            void Place(float degrees)
            {
                float turn = degrees * Mathf.Deg2Rad; var handle = new Vector3(side * Mathf.Cos(turn), 0, Mathf.Sin(turn));
                var end = RestHandles(hilum, handle, length, .3f);
                // The shanks lie over the spleen: raise the rings until the line from the hilum clears its section, and lay the ring end a branch
                // width higher, so the steel rests on the capsule instead of running through it.
                for (float d = clear; d < length; d += clear)
                    for (int k = 0; k < 200 && InsideSpleenSection(Vector3.Lerp(hilum, end, d / length)); k++) end.y += clear / 4 * length / d;
                // The model's long axis is local Z with the jaws at -Z.
                clamp.transform.rotation = Quaternion.LookRotation(end + Vector3.up * (clear - lift) - hilum, Vector3.up);
                // The jaws reach past the branch, which leaves the hilum towards the wound. They reach along their own axis: moved back level, a
                // steep clamp passed several millimetres above its vessel.
                clamp.transform.position += hilum + Vector3.up * lift + Vector3.left * (side * clear / 2) - clamp.transform.forward * F("ligation.loop_spacing", "m") - clamp.transform.TransformPoint(tip);
            }
            Place(away);
            // The outer handles lay across the retractor's arm (N73). Turn such a clamp towards its neighbour, at most half way, until a ring's own
            // radius is free between them, seen from above.
            float room = F("hilar.organ_clamp_fan", "deg") / 2;
            // Every redraw of stages 8 to 10 comes here, and up to 40 turns cost 20 ms each time on Windows (N511). The turn is kept as long as the clamp
            // stands at the same place and the first try leaves the same gap: a moved spleen, drape or retractor changes that gap.
            float first = RetractorGap(clamp, out float ring); if (!(first < ring) || room < 1) return clamp;
            if (organClampTurns.TryGetValue(branch, out var kept) && kept.hilum == hilum && kept.lift == lift && kept.gap == first) { Place(away - Mathf.Sign(away) * kept.turn); return clamp; }
            int turn = 0; do { turn++; Place(away - Mathf.Sign(away) * turn); } while (turn + 1 <= room && RetractorGap(clamp, out ring) < ring);
            organClampTurns[branch] = (hilum, lift, first, turn);
            return clamp;
        }
        readonly Dictionary<int, (Vector3 hilum, float lift, float gap, int turn)> organClampTurns = new Dictionary<int, (Vector3, float, float, int)>();
        // Free distance, seen from above, between a placed hemostat's rings and shanks and the retractor; negative where they overlap.
        float RetractorGap(GameObject clamp, out float ring)
        {
            float gap = float.PositiveInfinity; ring = 0;
            foreach (var r in clamp.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.name.StartsWith("FingerRing", StringComparison.Ordinal)) continue;
                var e = Vector3.Scale(r.GetComponent<MeshFilter>().sharedMesh.bounds.extents, r.transform.lossyScale); ring = Mathf.Max(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z));
                gap = Mathf.Min(gap, retractor.LevelGap(r.bounds.center, r.bounds.center) - ring, retractor.LevelGap(clamp.transform.position, r.bounds.center));
            }
            return gap;
        }
        internal float OrganClampRetractorGapForTest(out string report)
        {
            float least = float.PositiveInfinity; report = "";
            for (int branch = 0; branch < vesselPaths.Count; branch++)
            {
                var placed = clamps.Find(g => g != null && g.name == "Clamped organ-side branch " + branch); if (placed == null) continue;
                float gap = RetractorGap(placed, out _); least = Mathf.Min(least, gap); report += $" branch={branch} mm={gap * 1000:F1}";
            }
            return least;
        }
        // Fit of the organ-side clamps in place: how far the jaws' centre line passes from the vessel's centre line, the vessel's half width at the hilum,
        // and the smallest height of that line above the spleen beyond the first branch width (negative inside it). True when every jaw line runs
        // within its vessel and clear of the spleen. lifted measures the same clamps laid a full branch width above the hilum, as they were until
        // #225: the check must refuse those.
        internal bool OrganClampFitForTest(bool lifted, out int count, out string report)
        {
            count = 0; report = ""; bool fits = true; var tipLocal = V("hand.clamp.tip", "m"); float width = F("pedicle.width", "m"), step = width / 4;
            for (int branch = 0; branch < vesselPaths.Count; branch++)
            {
                var placed = clamps.Find(g => g != null && g.name == "Clamped organ-side branch " + branch); if (placed == null) continue;
                var hilum = PedicleHilum(branch); var clamp = lifted ? PlaceOrganClamp(branch, hilum, width) : placed;
                count++; var tip = clamp.transform.TransformPoint(tipLocal); var axis = clamp.transform.forward; float length = 2 * clamp.transform.TransformVector(tipLocal).magnitude;
                float along = Vector3.Dot(hilum - tip, axis), gap = float.PositiveInfinity, half = VesselSectionAt(branch, 1).x, clear = float.PositiveInfinity;
                var line = HilarVesselLine(branch);
                for (float d = 0; d < along + width; d += step / 4)
                    for (int i = 1; i < line.Length; i++)
                    {
                        var p = tip + axis * d; var run = line[i] - line[i - 1]; float t = run == Vector3.zero ? 0 : Mathf.Clamp01(Vector3.Dot(p - line[i - 1], run) / run.sqrMagnitude);
                        gap = Mathf.Min(gap, Vector3.Distance(p, line[i - 1] + run * t));
                    }
                for (float d = along + width; d < length; d += step)
                {
                    var p = tip + axis * d; float h = 0; bool inside = InsideSpleenSection(p);
                    while (h < length && InsideSpleenSection(p + Vector3.up * (inside ? h : -h)) == inside) h += step / 4;
                    if (inside) clear = Mathf.Min(clear, -h); else if (h < length) clear = Mathf.Min(clear, h);
                }
                fits &= gap <= half && clear >= 0;
                report += " branch" + branch + "=(vessel-gap-m=" + gap.ToString("F5") + ",vessel-half-m=" + half.ToString("F5") + ",spleen-clear-m=" + clear.ToString("F5") + ")";
                if (lifted) DestroyImmediate(clamp);
            }
            return fits;
        }
        // at: place on a whole vessel, below 0 for the cut end.
        GameObject PlaceStumpClamp(int branch, float at = -1)
        {
            var clamp = ClosedHemostat("Stump hemostat " + branch);
            var path = vesselPaths[branch]; Vector3 point = StumpPoint(branch), along = path[path.Length - 1] - path[path.Length - 2]; if (at >= 0) VesselFrameAt(branch, at, out point, out along); along.y = 0;
            // The jaws close across the vessel: seen from above, the instrument is perpendicular to the stump.
            var across = Vector3.Cross(Vector3.up, along.sqrMagnitude > 0 ? along.normalized : Vector3.forward);
            // Ring handles toward the surgeon's camera, jaws away from it.
            var toCamera = cameraView.transform.position - point; toCamera.y = 0; if (Vector3.Dot(across, toCamera) > 0) across = -across;
            // In stages 8 and 9 the other vessels and their fat are still there: the handles leave to the side away from them.
            if (stage < 10)
            {
                var others = Vector3.zero; int n = 0; for (int b = 0; b < vesselPaths.Count; b++) if (b != branch && !BranchCut(b) && HilarBranchReady(b)) { others += HilarBranchCentre(b); n++; }
                if (n > 0 && Vector3.Dot(across, point - others / n) > 0) across = -across;
            }
            // The hemostat's WorkingTip locator imports flattened to the origin; the hand uses the registry tip (hand.clamp.tip) the same way.
            // Rings outside the wound: held level, the shanks ran through the body wall and the drape.
            var tipLocal = V("hand.clamp.tip", "m"); float length = 2 * clamp.transform.TransformVector(tipLocal).magnitude;
            clamp.transform.rotation = Quaternion.LookRotation(RestHandles(point, -across, length, .3f) - point, Vector3.up);
            clamp.transform.position += point - clamp.transform.TransformPoint(tipLocal);
            return clamp;
        }
    }
}
