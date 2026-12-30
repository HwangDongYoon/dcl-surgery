using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DCL.Surgery
{
    // Stage 10, once no vessel bleeds: the learner may pour saline into the opened abdomen from a bowl and take it out again with a Poole suction tip
    // (surgery lecture, instrument lecture 35:09-36:59: its many holes still draw when the omentum covers some). Neither required nor judged, nothing is saved.
    // Display only: one level sheet between the loops, hidden by whatever stands out of it. Its top stays below the tied ends, so every tie and tail
    // is seen; a real lavage covers more. Heights and speeds are engineering choices (lavage.*).
    public sealed partial class SurgeryWorld
    {
        int lavageAct; Vector2 lavagePointer; float lavageFill, bowlTilt; Mesh lavageMesh; GameObject lavageSheet, bowl, bowlWater; LineRenderer lavageStream; Material lavageMat, salineMat;
        const float BowlRadius = .05f, BowlHeight = .038f, LipHeight = .03f, BowlClear = .012f, PourTilt = 55; // m, degrees: display choices
        public float LavageFill => lavageFill;
        /// <summary>1 pours, -1 draws off, 0 stops.</summary>
        public void Lavage(int act, Vector2 pointer) { lavageAct = act; lavagePointer = pointer; }
        float LavageTop { get { float y = float.PositiveInfinity; for (int b = 0; b < vesselPaths.Count; b++) if (StumpReady(b)) y = Mathf.Min(y, StumpPoint(b).y); return y - F("lavage.clearance", "m"); } }
        float LavageLevel => LavageTop - F("lavage.depth", "m") * (1 - lavageFill);
        bool OverOpening(Vector2 screen, float height, out Vector3 p) => PointerAtHeight(screen, height, out p) && Mathf.Abs(p.x) < procedureVisuals.OpenHalfWidth(p.z - (existing.Available ? existing.FieldZ : 0), StageRetraction);
        internal bool LavageReaches(Vector2 screen) => StumpReady(0) && OverOpening(screen, LavageTop, out _);

        internal void TickLavage(float step)
        {
            bool here = stage == 10 && !home && !complete && !anatomy && StumpReady(0);
            if (!here) { lavageFill = 0; lavageAct = 0; }
            else if (VisibleHemostasisBleeds > 0) { lavageAct = 0; lavageFill = Mathf.Max(0, lavageFill - step); } // a new bleed: gone within a second
            else if (lavageAct != 0 && LavageReaches(lavagePointer))
                lavageFill = Mathf.Clamp01(lavageFill + (lavageAct > 0 ? step / F("lavage.fill_time", "s") : -step / F("lavage.drain_time", "s")));
            bool wet = lavageFill > 0, bowlHeld = here && session.SelectedTool == SurgerySession.SalineBowl && operativeHand != null && operativeHand.isActiveAndEnabled && operativeHand.Shown;
            if (!wet && lavageMesh != null) { Destroy(lavageMesh); lavageMesh = null; } // the opening may differ next time
            if (lavageSheet == null && (wet || bowlHeld)) BuildLavage();
            if (lavageSheet == null) return;
            if (wet && lavageMesh == null) lavageSheet.GetComponent<MeshFilter>().sharedMesh = lavageMesh = LavageMesh(LavageTop);
            if (lavageSheet.activeSelf != wet) { lavageSheet.SetActive(wet); cameraView.GetUniversalAdditionalCameraData().requiresDepthTexture = wet || bloodSheet != null && bloodSheet.activeSelf; } // the water reads how deep it is; no cost when dry
            if (wet) { lavageSheet.transform.position = Vector3.up * LavageLevel; lavageMat.SetFloat("_Ripple", F(lavageAct != 0 ? "lavage.ripple_poured" : "lavage.ripple", "ratio")); }
            if (bowl.activeSelf != bowlHeld) bowl.SetActive(bowlHeld);
            if (!bowlHeld) { bowlTilt = 0; if (lavageStream.enabled) lavageStream.enabled = false; return; }
            // The hand pinches the rim; the lip is across from it. Pouring lifts the hand's side about the lip (MoveInstrument).
            bowlTilt = Mathf.MoveTowards(bowlTilt, lavageAct > 0 ? PourTilt : 0, 4 * PourTilt * step);
            var hand = operativeHand.WorkingTip; var back = BowlBack(hand); float turn = bowlTilt * Mathf.Deg2Rad;
            var lip = hand - (back * Mathf.Cos(turn) + Vector3.up * Mathf.Sin(turn)) * (2 * BowlRadius);
            bowl.transform.SetPositionAndRotation((hand + lip) / 2, Quaternion.AngleAxis(-bowlTilt, Vector3.Cross(Vector3.up, back)));
            // The water in the bowl stays level: just under the rim, or at the lip when tilted. The shader cuts it off at the wall.
            bowlWater.transform.SetPositionAndRotation(bowl.transform.position + Vector3.up * (Mathf.Min(0, lip.y - bowl.transform.position.y) - Mathf.Lerp(.007f, .001f, bowlTilt / PourTilt)), Quaternion.identity);
            salineMat.SetMatrix("_ToBowl", bowl.transform.worldToLocalMatrix);
            bool runs = lavageAct > 0 && bowlTilt > PourTilt * .6f; if (lavageStream.enabled != runs) lavageStream.enabled = runs;
            if (!runs) return;
            // Where the stream lands: the fluid, or the tissue it still has to rise from. It is hidden there by what lies in front.
            float fall = lip.y - LavageLevel;
            for (int i = 0; i < lavageStream.positionCount; i++) { float t = (float)i / (lavageStream.positionCount - 1); lavageStream.SetPosition(i, lip - back * (.012f * Mathf.Sqrt(t)) + Vector3.down * (fall * t)); }
        }
        Vector3 BowlBack(Vector3 at) { var back = cameraView.transform.position - at; back.y = 0; return (cameraView.transform.right - .4f * back.normalized).normalized; } // the hand holds the far right of the rim, so the lip and the stream face the learner
        // Least height of the lip at which the whole bowl stays above the body, the cloth and the stand with the tray: with only its lip above them, the bowl sank
        // through the stand and the retractor came up through its floor (N984).
        float BowlClears(Vector3 lip, Vector3 back, float turn)
        {
            float least = float.NegativeInfinity; var side = Vector3.Cross(Vector3.up, back); var tray = specimenTray.GetComponent<Renderer>().bounds; var plate = existing.Available ? existing.MayoPlate : tray;
            for (int i = 0; i <= 4; i++) for (int k = -1; k <= 1; k++)
            {
                float along = i * BowlRadius / 2; var p = lip + back * along + side * (k * BowlRadius * (i % 4 == 0 ? .3f : .8f)); float top = HandSurface(p).y;
                if (p.x > plate.min.x && p.x < plate.max.x && p.z > plate.min.z && p.z < plate.max.z) top = Mathf.Max(top, tray.max.y);
                least = Mathf.Max(least, top + BowlClear + (i % 4 == 0 ? .3f : 1) * BowlHeight * Mathf.Cos(turn) - along * Mathf.Sin(turn));
            }
            return least;
        }
        // Where the hand goes with the bowl or the suction tip under the pointer.
        bool LavagePointer(Vector2 screen, int selected, out Vector3 point)
        {
            point = default; if (stage != 10 || selected < SurgerySession.SalineBowl || !StumpReady(0)) return false;
            if (selected == SurgerySession.SuctionTip) return OverOpening(screen, LavageLevel, out point);
            // The lip stands straight above the place under the pointer, so the stream lands there.
            if (!PointerAtHeight(screen, LavageTop, out point)) return false; point.y = HandSurface(point).y + LipHeight;
            var back = BowlBack(point); float turn = bowlTilt * Mathf.Deg2Rad; point.y = Mathf.Max(point.y, BowlClears(point, back, turn)); point += (back * Mathf.Cos(turn) + Vector3.up * Mathf.Sin(turn)) * (2 * BowlRadius); return true;
        }

        internal Renderer BloodSheetForTest=>bloodSheet.GetComponent<Renderer>();
        Material Water(Color tint, float opacity, string ripple, float pale)
        {
            var shader = Shader.Find("DCL/StillWater"); if (shader == null) throw new System.InvalidOperationException("DCL/StillWater shader missing from the build");
            tint.a = opacity; var m = new Material(shader) { color = tint, renderQueue = (int)RenderQueue.Transparent + 1 }; // after the omentum, which writes depth
            m.SetFloat("_Ripple", F(ripple, "ratio")); m.SetFloat("_Shine", F("lavage.shine", "ratio")); m.SetFloat("_Pale", pale); m.SetTexture("_LampCube", LampImages("liver.glint_lamps", "liver.glint_size")); return m;
        }
        // Two small lamps worked out in the shader, where LampImages puts them.
        void TwoLamps(Material m, string size)
        {
            for (int i = 0, count = (int)F("blood.glint_lamps", "count"); i < count; i++)
            {
                float polar = F("spleen.glint_cone", "deg") * Mathf.Deg2Rad * Mathf.Sqrt((i + .5f) / count), azimuth = i * Mathf.PI * (3 - Mathf.Sqrt(5));
                m.SetVector(i == 0 ? "_LampA" : "_LampB", new Vector4(Mathf.Sin(polar) * Mathf.Cos(azimuth), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(azimuth), F(size, "deg") * Mathf.Deg2Rad));
            }
        }
        void BuildLavage()
        {
            lavageMat = Water(C("lavage.color"), F("lavage.opacity", "ratio"), "lavage.ripple", 0); lavageMat.SetFloat("_Clear", F("lavage.clear_depth", "m")); TwoLamps(lavageMat, "lavage.glint_size"); lavageMat.SetFloat("_Shine", F("lavage.glow", "ratio")); lavageMat.SetFloat("_Soft", .4f); lavageMat.SetFloat("_Break", 0); salineMat = Water(C("lavage.saline"), F("lavage.saline_opacity", "ratio"), "lavage.ripple_poured", 0); salineMat.SetVector("_Bowl", new Vector4(BowlRadius, BowlHeight)); salineMat.SetFloat("_Shine", F("lavage.shine", "ratio") / 2); var falling = Water(Color.white, F("lavage.opacity", "ratio") / 4, "lavage.ripple_poured", F("lavage.stream_pale", "ratio"));
            GameObject Piece(string name, Mesh mesh, Material material) { var g = new GameObject(name); g.transform.SetParent(transform, false); g.AddComponent<MeshFilter>().sharedMesh = mesh; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = material; if (material == lavageMat || material == salineMat) r.shadowCastingMode = ShadowCastingMode.Off; g.SetActive(false); return g; }
            lavageSheet = Piece("Lavage fluid", null, lavageMat);
            // Darker than the instruments: the hollow gathers the light of the lamps, and in their steel its floor was one burnt-out white spot.
            var steel = Mat(C("hand.steel_color") * F("lavage.bowl_shade", "ratio"), F("hand.steel_smoothness", "ratio"), F("hand.steel_metallic", "ratio"));
            // Outside up, over the rolled rim, inside down. The rim lies in the object's level plane.
            float r0 = BowlRadius, h = BowlHeight, w = .0012f;
            bowl = Piece("Saline bowl", Lathe("Saline bowl", 48, new Vector2(0, -h), new Vector2(r0 * .5f, -h), new Vector2(r0 * .62f, -h * .94f), new Vector2(r0 * .72f, -h * .84f), new Vector2(r0 * .8f, -h * .7f), new Vector2(r0 * .88f, -h * .52f), new Vector2(r0 * .93f, -h * .35f), new Vector2(r0 * .97f, -w * 2),
                new Vector2(r0 + w, -w), new Vector2(r0 + w * 1.4f, 0), new Vector2(r0 + w * .5f, w), new Vector2(r0 - w, w * .4f), new Vector2(r0 * .97f - w, -w * 2), new Vector2(r0 * .93f - w, -h * .35f), new Vector2(r0 * .88f - w, -h * .52f), new Vector2(r0 * .8f - w, -h * .7f), new Vector2(r0 * .72f - w, -h * .84f), new Vector2(r0 * .62f - w, -h * .94f + w), new Vector2(r0 * .5f, -h + w), new Vector2(0, -h + w)), steel);
            bowlWater = Piece("Saline in the bowl", Lathe("Saline surface", 40, new Vector2(2 * BowlRadius, 0), new Vector2(0, 0)), salineMat); bowlWater.transform.SetParent(bowl.transform, false); bowlWater.SetActive(true);
            var stream = new GameObject("Saline stream"); stream.transform.SetParent(transform, false); lavageStream = stream.AddComponent<LineRenderer>(); lavageStream.useWorldSpace = true; lavageStream.positionCount = 12; lavageStream.numCapVertices = 3;
            lavageStream.widthCurve = new AnimationCurve(new Keyframe(0, .011f), new Keyframe(.25f, .006f), new Keyframe(1, .0045f)); lavageStream.sharedMaterial = falling; lavageStream.generateLightingData = true; lavageStream.shadowCastingMode = ShadowCastingMode.Off; lavageStream.enabled = false;
        }
        // Points (radius, height) turned about y, from the outside below to the middle.
        static Mesh Lathe(string name, int around, params Vector2[] line)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            foreach (var p in line) for (int k = 0; k <= around; k++) { float a = 2 * Mathf.PI * (k % around) / around; v.Add(new Vector3(p.x * Mathf.Cos(a), p.y, p.x * Mathf.Sin(a))); }
            for (int i = 0; i + 1 < line.Length; i++) for (int k = 0; k < around; k++) { int a = i * (around + 1) + k, b = a + around + 1; t.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 }); }
            var m = new Mesh { name = name }; m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals();
            var n = m.normals; for (int i = 0; i < line.Length; i++) { int a = i * (around + 1), b = a + around; n[a] = n[b] = (n[a] + n[b]).normalized; } m.normals = n; m.RecalculateBounds(); return m;
        }
        // Blood that ran out of a cut vessel in stages 8 and 9 gathers between the loops: one level sheet, which rises with the volume lost (PatientVitals)
        // and stays when the vessel is tied. Display only. Its top stays below the open ends. Gone with stage 10, where the haemostasis has its own blood, unless a vessel was left open when the spleen came out (exam):
        // then it stands there and under the closure of the fascia too, until it is washed out.
        // How high it stands follows from the volume and the hollows between the organs as they lie when the scissors are first taken up (N869): a height measured from the
        // rim of the wound drowned the bowel of the golden, which lies deep, in 58 mL. What the gauze has taken up is not in the pool.
        // ponytail: hollows as seen from above, at that moment; room hidden under the loops is not counted, so the pool stands a little too high rather than too low.
        const float HollowCell = .004f, HollowStep = .001f; // m
        float[] hollowTops, hollowVolumes; float hollowFloor; // highest organ point over each cell; mL under each millimetre of height
        Mesh bloodMesh; GameObject bloodSheet; float bloodTop, bloodRim, bloodOutline; int bloodStage;
        bool PoolInSight => session != null && !home && !complete && !anatomy && (stage == 8 || stage == 9 || (stage == 10 || stage == 11) && session.LeftOpen && markWashed == 0 && lavageFill == 0);
        internal float BloodLevelForTest => bloodSheet != null && bloodSheet.activeSelf ? bloodSheet.transform.position.y : float.NaN;
        internal void TickBloodForTest() => TickBloodLevel();
        internal void WashForTest(float fill) => lavageFill = fill;
        // What blood has washed over stays red after it, a little higher than it stands now: loops slide and are handled in it (N544). The lavage takes
        // most of it away again. Display only; nothing is saved, so after a restart in stage 10 the mark is gone.
        float markTop = float.NegativeInfinity, markWashed; static readonly int markId = Shader.PropertyToID("_DCLBloodMark"), markTintId = Shader.PropertyToID("_DCLBloodMarkTint");
        // Blood in the gauze that presses a vessel (N822): it starts where the pad lies on the open end and creeps along the threads, as far as the blood given so far
        // fills the cloth. The spread follows from the volume and the pad's thickness; the share of the pad that is air and the shape of the edge are display choices.
        // ponytail: both faces of the pad share their UVs, so the blood shows above as soon as below; a second set of UVs if that is ever seen.
        const int SoakSide = 160; const float SoakWidth = .075f, SoakAir = .8f, SoakReach = .017f; // texels, m, share, m: the rim of the pad stays pale
        // Fresh blood in white cotton is bright red, and pink where it is only creeping in: darker, and with the threads far ahead of the front, it was brown stripes with a cut edge (N871).
        static readonly Color SoakRed = new Color(.62f, .035f, .03f), SoakPink = new Color(.93f, .45f, .4f); const float SoakFront = .007f; // m from the first pink to the full red
        Texture2D gauzeSoak; Material soakedCloth; static readonly int soakFormId = Shader.PropertyToID("_DetailForm"); float[] soakArrives; Color32[] soakTexels; float soakShown;
        void GauzeSoakPicture(Material gauze, out float shrink)
        {
            soakedCloth = gauze; var size = V("hand.gauze.size", "m"); shrink = 2 * F("hand.gauze.weave_period", "m") / SoakWidth; // UVs of the pad are metres over two threads
            gauzeSoak = new Texture2D(SoakSide, SoakSide, TextureFormat.RGBA32, false) { name = "Blood in the held gauze", wrapMode = TextureWrapMode.Clamp }; soakArrives = new float[SoakSide * SoakSide]; soakTexels = new Color32[SoakSide * SoakSide];
            for (int j = 0; j < SoakSide; j++) for (int i = 0; i < SoakSide; i++)
            {
                // The working point lies on the underside, three quarters of the half width behind the front, which itself takes one half width to climb.
                float x = ((i + .5f) / SoakSide - .5f) * SoakWidth, y = (j + .5f) / SoakSide * SoakWidth - 1.75f * size.x, across = Mathf.Pow(Mathf.Pow(Mathf.Abs(x), 1.7f) + Mathf.Pow(Mathf.Abs(y), 1.7f), 1 / 1.7f);
                float blot = Mathf.PerlinNoise(x / .007f + 31.7f, y / .007f + 12.3f) - .5f, thread = Mathf.Max(Mathf.PerlinNoise(x / .0011f + 71.3f, y / .009f + 5.1f), Mathf.PerlinNoise(x / .009f + 3.9f, y / .0011f + 47.7f)) - .6f;
                soakArrives[j * SoakSide + i] = across * (1 + .7f * blot) - .0015f * thread;
            }
            soakShown = -1; SoakGauze(0); gauze.mainTexture = gauzeSoak; gauze.mainTextureScale = Vector2.one * shrink; gauze.mainTextureOffset = new Vector2(.5f, 0);
        }
        void SoakGauze(float millilitres)
        {
            float reach = Mathf.Min(SoakReach, Mathf.Sqrt(millilitres * 1e-6f / (Mathf.PI * 2 * F("hand.gauze.size.y", "m") * SoakAir))); if (soakArrives == null || reach == soakShown || reach > 0 && Mathf.Abs(reach - soakShown) < .0002f) return;
            soakShown = reach;
            for (int i = 0; i < soakTexels.Length; i++)
            {
                float inside = reach > 0 ? Mathf.Clamp01((reach - soakArrives[i]) / SoakFront) : 0; // share of the way from the front of the blood to the soaked middle
                var red = Color.Lerp(Color.Lerp(Color.white, SoakPink, Mathf.SmoothStep(0, 1, inside * 2.5f)), SoakRed, Mathf.SmoothStep(0, 1, (inside - .25f) / .75f)); red.a = 1; soakTexels[i] = red;
            }
            gauzeSoak.SetPixels32(soakTexels); gauzeSoak.Apply(false);
            // Blood fills the hollows between the threads. Each thread shining white by itself, as on dry cotton, was a herringbone on the red (N881).
            // ponytail: one relief for the whole pad; its dry part, bright white under the lamps, shows no difference. A mask if that is ever seen.
            // The hand draws copies of its materials, made anew with each tool it takes up; the one given to it stays dry.
            if (operativeHand == null) return; var form = soakedCloth.GetVector(soakFormId); form.x *= 1 - .85f * Mathf.Clamp01(reach / SoakFront);
            foreach (var part in operativeHand.GetComponentsInChildren<MeshRenderer>(true)) if (part.sharedMaterial != null && part.sharedMaterial != soakedCloth && part.sharedMaterial.HasProperty(soakFormId) && part.sharedMaterial.mainTexture == gauzeSoak) part.sharedMaterial.SetVector(soakFormId, form);
        }
        void TickBloodLevel()
        {
            SoakGauze(session != null ? session.GauzeBlood : 0); TickBloodSheet(); bool stands = bloodMesh != null;
            if (stands) { markTop = bloodSheet.transform.position.y + F("blood.mark_rise", "m"); markWashed = 0; }
            else if (!anatomy && (stage != 10 || home || complete)) markTop = float.NegativeInfinity;
            else markWashed = Mathf.Max(markWashed, lavageFill);
            bool marked = !anatomy && !float.IsInfinity(markTop); if (marked) Shader.SetGlobalVector(markTintId, C("blood.mark_color"));
            Shader.SetGlobalVector(markId, marked ? new Vector4(markTop, markTop - F("blood.mark_rise", "m"), F("blood.mark_strength", "ratio") * Mathf.Lerp(1, F("blood.mark_left", "ratio"), markWashed), F("blood.mark_edge", "m")) : Vector4.zero);
        }
        void TickBloodSheet()
        {
            float lost = 0, top = float.PositiveInfinity;
            // The spleen is out in stage 10, and in stage 11 the retractor: other hollows, another rim.
            if (bloodStage != stage) { bloodStage = stage; if (stage == 10 || stage == 11) { hollowTops = null; if (bloodMesh != null) { Destroy(bloodMesh); bloodMesh = null; } } }
            if (PoolInSight)
                for (int b = 0; b < vesselPaths.Count; b++) if (vesselPaths[b].Length > 1 && BranchCut(b) && session.Vitals.LostFrom(b) > 0) { lost += session.Vitals.LostFrom(b); top = Mathf.Min(top, StumpPoint(b).y); }
            bool wet = lost > 0;
            // Measured while the scissors are taken up: it takes some 60 ms, and in the frame of the cut the hand was seen to stop. A vessel that is open already is measured at once.
            if (!PoolInSight) hollowTops = null;
            else if (hollowTops == null && (wet || session.SelectedTool == 7)) MeasureHollows(LowestRim());
            if (!wet) { if (bloodMesh == null) return; Destroy(bloodMesh); bloodMesh = null; }
            else if (bloodMesh == null || Mathf.Abs(Mathf.Min(top - F("lavage.clearance", "m"), bloodRim) - bloodTop) > .003f)
            {
                if (bloodMesh == null) { bloodRim = LowestRim(); Debug.Log("DCL_BLOOD_SHEET ends=" + top.ToString("F4") + " rim=" + bloodRim.ToString("F4")); }
                if (bloodSheet == null)
                {
                    var m = Water(C("blood.film"), 1, "blood.ripple", 0); m.SetFloat("_Shine", F("blood.shine", "ratio")); m.SetFloat("_Clear", F("blood.film_depth", "m")); m.SetColor("_Deep", C("blood.deep")); m.SetFloat("_DeepAt", F("blood.dark_depth", "m")); m.SetFloat("_Scatter", F("blood.scatter", "m")); m.SetFloat("_Climb", F("blood.film_climb", "m"));
                    // Drawn before the clear omentum and hiding what is deeper: drawn after it like the lavage, the pool was missing under every fold of the omentum that stands out of it, and the bowel showed there dry, cut like a chip (N791).
                    m.renderQueue = (int)RenderQueue.Transparent - 2; m.SetFloat("_ZWrite", 1); m.SetFloat("_Soft", F("blood.glint_soft", "ratio")); 
                    TwoLamps(m, "blood.glint_size"); m.SetFloat("_Break", F("blood.glint_break", "ratio")); m.SetFloat("_Rim", 0); bloodSheet = new GameObject("Blood between the loops"); bloodSheet.transform.SetParent(transform, false);
                    bloodSheet.AddComponent<MeshFilter>(); var r = bloodSheet.AddComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = ShadowCastingMode.Off; bloodSheet.SetActive(false);
                }
                bloodTop = Mathf.Min(top - F("lavage.clearance", "m"), bloodRim);
            }
            // The outline belongs to the level that stands now. Made once for the top, where the skin is near and holds it back, it ended short of the
            // wall while the pool was still low, and its edge showed there as a black line with corners (N821).
            float level = Mathf.Min(bloodTop, HollowLevel(Mathf.Max(0, lost - session.Vitals.InGauzeMl)));
            if (wet && (bloodMesh == null || Mathf.Abs(level - bloodOutline) > .003f)) { if (bloodMesh != null) Destroy(bloodMesh); bloodOutline = level; bloodSheet.GetComponent<MeshFilter>().sharedMesh = bloodMesh = LavageMesh(level); }
            if (bloodSheet.activeSelf != wet) { bloodSheet.SetActive(wet); cameraView.GetUniversalAdditionalCameraData().requiresDepthTexture = wet || lavageSheet != null && lavageSheet.activeSelf; }
            if (wet) bloodSheet.transform.position = Vector3.up * level;
        }
        // Blood cannot stand above the edge of the wound: where the belly falls off towards an end, a higher sheet was drawn over the wall and the skin (N392).
        // The narrow ends, under a centimetre each side, are left out.
        float LowestRim()
        {
            const int rows = 48; float field = existing.Available ? existing.FieldZ : 0, half = F("cut.half_length", "m"), least = float.PositiveInfinity;
            for (int i = 0; i <= rows; i++)
            {
                float z = Mathf.Lerp(-half, half, (float)i / rows), open = procedureVisuals.OpenHalfWidth(z, StageRetraction); if (open < .01f) continue;
                foreach (float x in new[] { -open, open }) { float y = existing.PatientHeight(x, z + field); if (float.IsFinite(y)) least = Mathf.Min(least, y); }
            }
            return least - F("layer.depth_step", "m") * 2;
        }
        void MeasureHollows(float upTo)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); const float c = HollowCell; float field = existing.Available ? existing.FieldZ : 0, half = F("cut.half_length", "m"), under = F("lavage.under_wall", "m"), zMin = field - half - under;
            float xMax = under; for (int i = 0; i <= 16; i++) xMax = Mathf.Max(xMax, procedureVisuals.OpenHalfWidth(Mathf.Lerp(-half, half, i / 16f), StageRetraction) + under);
            int nx = Mathf.CeilToInt(2 * xMax / c), nz = Mathf.CeilToInt(2 * (half + under) / c); var tops = new float[nx * nz]; for (int i = 0; i < tops.Length; i++) tops[i] = float.NegativeInfinity;
            var v = new List<Vector3>(); var t = new List<int>(); int organs = 0;
            var drawn = new List<MeshFilter>(); foreach (var id in referenceOrgans.Keys) if (id != "candidate50") drawn.AddRange(organDisplay.SelectedFilters(id)); if (bowelLoops != null) drawn.Add(bowelLoops.Host.GetComponent<MeshFilter>());
            if (cavityFill != null) drawn.AddRange(cavityFill.GetComponentsInChildren<MeshFilter>()); drawn.Add(procedureVisuals.CavityFilter); // the bowel that fills the rest of the opening, and the floor behind all
            foreach (var filter in drawn)
            {
                var r = filter != null && filter.gameObject.activeInHierarchy ? filter.GetComponent<Renderer>() : null; if (r == null || !r.enabled || r.forceRenderingOff || filter.sharedMesh == null || !filter.sharedMesh.isReadable) continue;
                organs++; var shape = filter.sharedMesh == cavityBed ? cavityBedLevel : filter.sharedMesh; shape.GetVertices(v); var frame = filter.transform.localToWorldMatrix; for (int i = 0; i < v.Count; i++) { var p = frame.MultiplyPoint3x4(v[i]); v[i] = new Vector3((p.x + xMax) / c - .5f, p.y, (p.z - zMin) / c - .5f); }
                for (int m = 0; m < shape.subMeshCount; m++)
                {
                    shape.GetTriangles(t, m);
                    for (int k = 0; k + 2 < t.Count; k += 3)
                    {
                        Vector3 a = v[t[k]], b = v[t[k + 1]], d = v[t[k + 2]]; float left = Mathf.Min(a.x, Mathf.Min(b.x, d.x)), right = Mathf.Max(a.x, Mathf.Max(b.x, d.x)), low = Mathf.Min(a.z, Mathf.Min(b.z, d.z)), high = Mathf.Max(a.z, Mathf.Max(b.z, d.z));
                        if (right < 0 || high < 0 || left > nx - 1 || low > nz - 1) continue; float area = (b.x - a.x) * (d.z - a.z) - (d.x - a.x) * (b.z - a.z); if (Mathf.Abs(area) < 1e-9f) continue;
                        for (int z = Mathf.Max(0, Mathf.CeilToInt(low)); z <= Mathf.Min(nz - 1, Mathf.FloorToInt(high)); z++) for (int x = Mathf.Max(0, Mathf.CeilToInt(left)); x <= Mathf.Min(nx - 1, Mathf.FloorToInt(right)); x++)
                        {
                            float w = ((b.x - x) * (d.z - z) - (d.x - x) * (b.z - z)) / area, u = ((d.x - x) * (a.z - z) - (a.x - x) * (d.z - z)) / area; if (w < 0 || u < 0 || w + u > 1) continue;
                            float y = w * a.y + u * b.y + (1 - w - u) * d.y; if (y > tops[z * nx + x]) tops[z * nx + x] = y;
                        }
                    }
                }
            }
            // Only what the sheet covers counts, and only where something is drawn under it: beneath the wall, past the last organ, there is no room to speak of.
            var inside = new List<float>(); int gaps = 0; float floor = float.PositiveInfinity;
            for (int z = 0; z < nz; z++)
            {
                float at = zMin + (z + .5f) * c - field, past = Mathf.Max(0, Mathf.Abs(at) - half) / under, wide = (past > 0 ? 0 : procedureVisuals.OpenHalfWidth(at, StageRetraction)) + under * Mathf.Sqrt(Mathf.Max(0, 1 - past * past));
                for (int x = 0; x < nx; x++) if (Mathf.Abs((x + .5f) * c - xMax) < wide) { float y = tops[z * nx + x]; if (float.IsInfinity(y)) gaps++; else { floor = Mathf.Min(floor, y); inside.Add(y); } }
            }
            hollowFloor = float.IsInfinity(floor) ? upTo - .05f : Mathf.Min(floor, upTo - HollowStep);
            hollowTops = inside.ToArray(); hollowVolumes = new float[Mathf.CeilToInt((upTo - hollowFloor) / HollowStep) + 1]; for (int k = 0; k < hollowVolumes.Length; k++) hollowVolumes[k] = HollowMillilitres(hollowFloor + k * HollowStep);
            Debug.Log($"DCL_BLOOD_HOLLOWS organs={organs} cells={inside.Count} gaps={gaps} floor={hollowFloor:F4} top={upTo:F4} mL={hollowVolumes[hollowVolumes.Length - 1]:F0} ms={clock.Elapsed.TotalMilliseconds:F1}");
        }
        // What fits under this height, counted cell by cell; the table holds it for every millimetre.
        internal float HollowMillilitres(float level) { float sum = 0; if (hollowTops != null) foreach (var y in hollowTops) if (y < level) sum += level - y; return sum * HollowCell * HollowCell * 1e6f; }
        // The volume under the sheet as it stands, counted back, is the blood that is out and not in a gauze; or the pool has reached its top.
        internal bool PoolMatchesForTest(out string told)
        {
            float held = HollowMillilitres(BloodLevelForTest), lost = session.Vitals.LostMl - session.Vitals.InGauzeMl; bool full = BloodLevelForTest >= bloodTop - 1e-5f;
            told = FormattableString.Invariant($"lost={lost:F1} pool={held:F1} mL level={BloodLevelForTest:F4} top={bloodTop:F4}"); return hollowTops != null && (full ? held <= lost + 1 : Mathf.Abs(held - lost) <= Mathf.Max(1, lost * .02f));
        }
        // How far the pool would stand elsewhere if the hollows were measured now, in m.
        internal float HollowShiftForTest() { float ml = Mathf.Max(1, session.Vitals.LostMl - session.Vitals.InGauzeMl), was = HollowLevel(ml); MeasureHollows(LowestRim()); return HollowLevel(ml) - was; }
        float HollowLevel(float millilitres)
        {
            int k = 1; while (k < hollowVolumes.Length && hollowVolumes[k] < millilitres) k++; if (k == hollowVolumes.Length) return hollowFloor + (k - 1) * HollowStep;
            return hollowFloor + (k - 1 + Mathf.InverseLerp(hollowVolumes[k - 1], hollowVolumes[k], millilitres)) * HollowStep;
        }
        // The outline of the opening, wider under the wall, which hides it there; never so wide that it would come out through the skin.
        // Reaches on under the wall all round, past the ends of the cut too: the lining trims it where the two meet. Drawn in towards the ends, its own edge showed as a ruled line with a step (N750).
        Mesh LavageMesh(float top)
        {
            const int rows = 64; float field = existing.Available ? existing.FieldZ : 0, half = F("cut.half_length", "m"), under = F("lavage.under_wall", "m"), clear = .004f;
            var v = new List<Vector3>(); var across = new List<Vector4>(); var t = new List<int>(); // x: 1 at the edge of the opening, more under the wall; y: 1 at the ends of the cut
            for (int i = 0; i <= rows; i++)
            {
                float z = Mathf.Lerp(-half - under, half + under, (float)i / rows), past = Mathf.Max(0, Mathf.Abs(z) - half) / under;
                float open = past > 0 ? 0 : procedureVisuals.OpenHalfWidth(z, StageRetraction), wide = open + under * Mathf.Sqrt(Mathf.Max(0, 1 - past * past));
                for (int side = -1; side <= 1; side += 2)
                {
                    bool Under(float at) => existing.PatientHeight(side * at, z + field) > top + clear;
                    float x = wide; while (x > open && !Under(x)) x = Mathf.Max(open, x - clear);
                    if (x < wide && Under(x)) for (float step = clear / 2; step > clear / 20; step /= 2) if (Under(x + step)) x += step; // whole steps alone left corners in the outline
                    v.Add(new Vector3(side * x, 0, z + field)); across.Add(new Vector4(side * x / Mathf.Max(open, clear), z / half, side * x, x)); // w - |z|: how far inside the outline, in m
                }
                if (i > 0) { int a = 2 * i - 2; t.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 }); }
            }
            var m = new Mesh { name = "Lavage fluid" }; m.SetVertices(v); m.SetUVs(0, across); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds(); return m;
        }
    }
}
