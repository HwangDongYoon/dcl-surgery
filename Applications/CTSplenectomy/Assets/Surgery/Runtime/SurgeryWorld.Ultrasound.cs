using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Read-only views of the home-scene anatomy for the ultrasound guide (UltrasoundGuide); nothing here changes the surgical state.
    public sealed partial class SurgeryWorld
    {
        internal IEnumerable<(string id, MeshFilter filter)> UltrasoundSources()
        {
            foreach (var pair in referenceOrgans) if (pair.Key != "candidate50") yield return (pair.Key, pair.Value.GetComponent<MeshFilter>());
            if (spleen != null) yield return ("spleen", spleen.GetComponent<MeshFilter>());
            if (tumor != null) yield return ("lesion", tumor.GetComponent<MeshFilter>());
            if (bones != null) yield return ("bone", bones.GetComponent<MeshFilter>());
            // CT body surface: the existing scene's CT skin parts (inactive behind the V59 exterior), or the plain CT body without it.
            if (existing != null && existing.Available) { foreach (var f in existing.PatientFilters()) if (f != null && f.name.StartsWith("CT patient body")) yield return ("body", f); }
            else if (body != null) yield return ("body", body.GetComponent<MeshFilter>());
        }
        // Organ mesh frame back to the CT frame: the meshes were loaded through profile.OrganPoint (uniform scale and the #225 pitch about the fit pivot).
        internal Matrix4x4 UltrasoundCtUnfit() => profile != null ? profile.OrganFit.inverse : Matrix4x4.identity;
        internal float UltrasoundSkinHeight(float x, float z) => ultrasoundSurface != null ? ultrasoundSurface.Height(x, z) : existing != null && existing.Available ? existing.PatientHeight(x, z) : float.NegativeInfinity;

        // Ultrasound positions (user 2026-12-12: no tied limbs while scanning; dorsal or lateral recumbency, chosen in the guide).
        // 0 = as installed for surgery (tied dorsal), 1 = dorsal untied, 2 = right side down, 3 = left side down.
        // The limbs are re-posed on the pose rig and, for the lateral positions, the whole exterior turns about the body axis onto the
        // table. The CT organs, the scan and the probe stay in the installed frame; the returned matrix maps that frame to where the
        // exterior is shown. Position 0 restores the installed pose, patch recess and frame. The Pharaoh has no rig: only its ties hide.
        // Limb chords (x away from the midline, y ventral, z cranial) and mid-joint flexion (deg, half of it on the upper segment):
        // display choices judged on renders of the V59 stand-in, not measured positioning data. The joint blend bands are wider than
        // the tied pose's (9/12 cm at the trunk, 4.5/6 cm at the mid joint, 20 cm of free skin) because these limbs close toward the
        // trunk and fold the axilla and groin skin otherwise (folded triangles, dorsal: 7 426 with the tied bands, 1 099 with these; lateral 1 030; tied pose 1 246).
        static readonly (Vector3 toward, float flexion)[] UltrasoundLimbs = {
            (new Vector3(0.15f, 0.75f, 0.65f), 45),   // dorsal, fore: up beside the head
            (new Vector3(0.55f, 0.55f, -0.63f), 50),  // dorsal, hind: fallen outward
            (new Vector3(0.05f, 0.78f, 0.62f), 20),   // lateral, fore on the table side
            (new Vector3(-0.15f, 0.78f, 0.60f), 25),  // lateral, fore on the upper side: dropped toward the lower one
            (new Vector3(0.05f, 0.55f, -0.83f), 25),  // lateral, hind on the table side: extended caudally, near the rig's rest (drawn forward, the groin folded: 19 000 triangles)
            (new Vector3(-0.10f, 0.55f, -0.83f), 30) }; // lateral, hind on the upper side
        // With its left side down the patient faces the operating lamp, and the camera with it: the coat washed out and the fill light mirrored
        // off the steel table. The lamps then turn about the vertical, as a lamp arm is swung, halfway to the mirror image of position 2.
        Light keyLight, fillLight;
        void UltrasoundLamps(int position)
        {
            var turn = new Vector3(0, position == 3 ? F("light.ultrasound_left_down_turn", "deg") : 0, 0);
            keyLight.transform.eulerAngles = V("light.key_rotation", "deg") + turn; fillLight.transform.eulerAngles = V("light.fill_rotation", "deg") + turn;
        }
        // What the probe cable falls on: the patient as it is shown and its bead bag, the table, the floor. edge: outer side of the table and its rails.
        SurfaceProjection ultrasoundShown, ultrasoundBag; // the patient and the bag under it, as shown
        // The bag carries the cable as the table does. Counted as part of the patient it let the cable run through it (Pharaoh on its side, 2026-12-27).
        internal float UltrasoundBagHeight(float x, float z) => ultrasoundBag != null ? ultrasoundBag.Height(x, z) : float.NegativeInfinity;
        // table: height of what carries a cable beside the patient at x: the table top or, past its edge, the rail that hangs lower.
        internal void UltrasoundLanding(float x, float z, float side, out float patient, out float table, out float edge, out float floor)
        {
            var b = existing.WorkingTableBounds; float top = side > 0 ? b.max.x : -b.min.x, outer = top, lip = b.max.y; foreach (var rail in existing.TableRailBounds) { float at = side > 0 ? rail.max.x : -rail.min.x; if (at > outer) { outer = at; lip = Mathf.Min(b.max.y, rail.max.y); } }
            patient = ultrasoundShown != null ? ultrasoundShown.Height(x, z) : existing.PatientHeight(x, z); table = side * x > top ? lip : b.max.y; edge = side * outer; floor = existing.FloorY;
        }
        // Pieces of a cable that pass through the skin that is shown. The cable may start below an overhanging flank; once it is out in
        // the open it has to stay above everything, for a limb met from the side would be entered below its widest part, where no upper surface is hit.
        internal int UltrasoundCrossings(List<Vector3> path)
        {
            int count = 0; bool open = false; UltrasoundLanding(0, 0, 1, out _, out float table, out _, out _);
            for (int i = 0; i < path.Count; i++)
            {
                bool below = ultrasoundShown != null && path[i].y > table && ultrasoundShown.Height(path[i].x, path[i].z) > path[i].y; // under the table it is below the patient
                if (open ? below : i > 0 && UltrasoundCrossesSkin(path[i - 1], path[i])) count++; open |= !below;
            }
            return count;
        }
        // Whether the straight handle, from the probe's face to where the cable leaves it, stands clear of the patient, the bag and the table.
        internal bool UltrasoundHandleFree(Vector3 from, Vector3 to)
        {
            if (ultrasoundShown == null) return true;
            const float radius = 0.014f, lift = 0.005f, body = 0.03f, step = 0.02f, any = 10; // m: thickness of the handle, start above the skin, start of its thick part; any: every surface counts, not only the uppermost
            var dir = (to - from).normalized; float length = Vector3.Distance(from, to); var a = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized; var b = Vector3.Cross(dir, a);
            foreach (var (side, start) in new[] { (Vector3.zero, lift), (a, body), (-a, body), (b, body), (-b, body) })
                if (ultrasoundShown.TryRaycast(new Ray(from + side * radius + dir * start, dir), any, out var hit) && Vector3.Distance(from + side * radius, hit.Point) < length) return false;
            var table = existing.WorkingTableBounds;
            for (float t = body; ; t = Mathf.Min(t + step, length)) // the end itself as well
            {
                var p = from + dir * t; float low = UltrasoundBagHeight(p.x, p.z); if (p.x > table.min.x && p.x < table.max.x && p.z > table.min.z && p.z < table.max.z) low = Mathf.Max(low, table.max.y);
                if (p.y < low + radius) return false; if (t >= length) return true;
            }
        }
        // Self-test: points of the cable inside the patient or the bag. UltrasoundCrossings sees only the uppermost skin, so a stretch under a limb is
        // measured with the winding number as well. A cable that starts in the bag, because the handle's end does, counts from where it has left it.
        internal int UltrasoundCableFaults(List<Vector3> path)
        {
            int count = UltrasoundCrossings(path); bool open = false;
            foreach (var p in path) { bool low = UltrasoundBagHeight(p.x, p.z) > p.y && p.y > existing.WorkingTableBounds.max.y; if (open && low) count++; open |= !low; if (UltrasoundInsideSkin(p, p) > 0) count++; }
            return count;
        }
        // Self-test: how many centimetres of the straight handle lie inside the patient. The rays above see only the uppermost surface, so they
        // cannot tell inside from outside; this takes the winding number of the whole skin round each point. A point with no skin above it is outside.
        internal float UltrasoundInsideSkin(Vector3 from, Vector3 to)
        {
            const float step = 0.01f; int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / step)), inside = 0; // m
            for (int i = 0; i <= (from == to ? 0 : n); i++)
            {
                var p = Vector3.Lerp(from, to, (float)i / n); if (ultrasoundShown == null || !(ultrasoundShown.Height(p.x, p.z) > p.y)) continue;
                double turn = 0;
                foreach (var filter in patientAsset.GetComponent<PatientVisualBridge>().SurfaceFilters())
                {
                    if (ultrasoundSkin == null || !ultrasoundSkin.TryGetValue(filter, out var mesh)) { ultrasoundSkin ??= new Dictionary<MeshFilter, (Vector3[], int[])>(); ultrasoundSkin[filter] = mesh = (filter.sharedMesh.vertices, filter.sharedMesh.triangles); }
                    var q = filter.transform.InverseTransformPoint(p); var (v, t) = mesh;
                    for (int k = 0; k < t.Length; k += 3)
                    {
                        Vector3 a = v[t[k]] - q, b = v[t[k + 1]] - q, c = v[t[k + 2]] - q; float la = a.magnitude, lb = b.magnitude, lc = c.magnitude;
                        turn += System.Math.Atan2(Vector3.Dot(a, Vector3.Cross(b, c)), la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(b, c) * la + Vector3.Dot(c, a) * lb);
                    }
                }
                if (System.Math.Abs(turn) > System.Math.PI) inside++; // half of the full 2 pi of this half-angle sum
            }
            return inside * step * 100;
        }
        internal void UltrasoundSkinForget() => ultrasoundSkin = null; // another position brings other meshes
        Dictionary<MeshFilter, (Vector3[], int[])> ultrasoundSkin;
        bool UltrasoundCrossesSkin(Vector3 a, Vector3 b) => ultrasoundShown != null && (b - a).sqrMagnitude > 1e-10f && ultrasoundShown.TryRaycast(new Ray(a, (b - a).normalized), F("needle.float_tolerance", "m"), out var hit) && Vector3.Distance(a, hit.Point) < Vector3.Distance(a, b);
        void ShowUltrasoundLanding(PatientVisualBridge bridge)
        {
            ultrasoundShown = new SurfaceProjection(F("projection.bin_size", "m")); foreach (var f in bridge.SurfaceFilters()) ultrasoundShown.Add(f);
            var bag = sideBag != null ? sideBag : vacuumBag; ultrasoundBag = null; if (bag != null) { ultrasoundBag = new SurfaceProjection(F("projection.bin_size", "m")); ultrasoundBag.Add(bag.GetComponent<MeshFilter>()); }
        }
        SurfaceProjection ultrasoundSurface; bool ultrasoundTurned; Vector3 ultrasoundHomePosition; Quaternion ultrasoundHomeRotation;
        // Pharaoh: the tied meshes set aside while a pose export is shown (PharaohPatient.PoseFilters order).
        List<Mesh> ultrasoundTiedMeshes;
        // Shot-run check: digest of the exterior skin vertices and the patient frame, equal before the guide opens and after it closes.
        internal string UltrasoundExteriorDigest()
        {
            if (patientAsset == null) return "none"; ulong h = 1469598103934665603;
            foreach (var f in patientAsset.GetComponent<PatientVisualBridge>().SurfaceFilters()) foreach (var v in f.sharedMesh.vertices) { h = (h ^ (uint)v.x.GetHashCode()) * 1099511628211; h = (h ^ (uint)v.y.GetHashCode()) * 1099511628211; h = (h ^ (uint)v.z.GetHashCode()) * 1099511628211; }
            return h.ToString("x") + "/" + patientAsset.transform.localToWorldMatrix.GetHashCode().ToString("x") + "/ties=" + (limbTies != null && limbTies.Shown);
        }
        // The golden re-poses on its rig; the Pharaoh needs its pose exports in the build.
        internal bool UltrasoundCanPosition => patientAsset != null && (patientAsset.GetComponent<PatientPose>() != null || ExteriorShown && PharaohPatient.HasPose("lateral"));
        GameObject sideBag; // the bead bag moulded to the patient on its side
        // Self-test: in a side position the patient lies on the table and its bag. No skin is deeper than sink in them, and the skin within
        // contact of the lowest point reaches along at least span of the body, so an ear or a paw alone does not carry the dog.
        internal string UltrasoundRestAudit()
        {
            const float sink = 0.01f, contact = 0.01f, span = 0.2f; // m; test limits
            var support = new SurfaceProjection(F("projection.bin_size", "m")); var bag = sideBag != null ? sideBag : vacuumBag; if (bag != null) support.Add(bag.GetComponent<MeshFilter>());
            var table = existing.WorkingTableBounds; float low = float.PositiveInfinity, deepest = 0, from = float.PositiveInfinity, to = float.NegativeInfinity; var where = Vector3.zero; var points = new List<Vector3>();
            foreach (var f in patientAsset.GetComponent<PatientVisualBridge>().SurfaceFilters()) { var m = f.transform.localToWorldMatrix; foreach (var v in f.sharedMesh.vertices) points.Add(m.MultiplyPoint3x4(v)); }
            foreach (var q in points)
            {
                low = Mathf.Min(low, q.y); if (q.x < table.min.x || q.x > table.max.x || q.z < table.min.z || q.z > table.max.z) continue;
                float top = bag != null ? support.Height(q.x, q.z) : table.max.y; top = float.IsFinite(top) ? Mathf.Max(top, table.max.y) : table.max.y;
                if (top - q.y > deepest) { deepest = top - q.y; where = q; }
            }
            foreach (var q in points) if (q.y < low + contact) { from = Mathf.Min(from, q.z); to = Mathf.Max(to, q.z); }
            var text = $"deepest={deepest:F4} at={where:F3} contact-span={to - from:F3} bag={(bag == null ? "none" : sideBag != null ? "moulded" : "as-on-its-back")}";
            if (deepest > sink) throw new System.Exception("Patient on its side lies inside its support: " + text);
            if (to - from < span) throw new System.Exception("Patient on its side is held up by one small part: " + text);
            return text;
        }
        void MarkNose(Mesh tied) { Shader.SetGlobalFloat("_DCLHairGlint", F("patient.hair_glint_tint", "ratio")); Shader.SetGlobalFloat("_DCLStrandFill", F("patient.strand_shade_fill", "ratio")); PharaohPatient.MarkNose(patientAsset, tied, F("patient.nose_leather_reach", "m"), new Vector4(F("patient.nose_bump_size", "m"), F("patient.nose_bump_relief", "ratio"), F("patient.nose_groove_tone", "ratio"), F("patient.nose_groove_tone_pale", "ratio"))); }
        internal Matrix4x4 UltrasoundPosition(int position)
        {
            limbTies?.Apply(position == 0 && LimbTiesUncovered); UltrasoundLamps(position);
            if (patientAsset == null) return Matrix4x4.identity;
            var t = patientAsset.transform; var pose = patientAsset.GetComponent<PatientPose>(); var bridge = patientAsset.GetComponent<PatientVisualBridge>();
            if (ultrasoundTurned) { t.SetPositionAndRotation(ultrasoundHomePosition, ultrasoundHomeRotation); ultrasoundTurned = false; }
            UltrasoundShift(Matrix4x4.identity); ultrasoundSurface = ultrasoundShown = ultrasoundBag = null;
            if (sideBag != null) { foreach (var filter in sideBag.GetComponentsInChildren<MeshFilter>()) Destroy(filter.sharedMesh); Destroy(sideBag.GetComponent<Renderer>().sharedMaterial); sideBag.SetActive(false); Destroy(sideBag); sideBag = null; vacuumBag.SetActive(true); }
            if (ultrasoundTiedMeshes != null)
            {
                var filters = PharaohPatient.PoseFilters(patientAsset);
                for (int i = 0; i < filters.Count; i++) { Destroy(filters[i].sharedMesh); filters[i].sharedMesh = ultrasoundTiedMeshes[i]; }
                PharaohPatient.SeatEyes(patientAsset, ultrasoundTiedMeshes[0]); MarkNose(ultrasoundTiedMeshes[0]);
                ultrasoundTiedMeshes = null;
            }
            // The patient's left is the spleen's side of the midline; the table side is the right in position 2 and the left in position 3.
            float left = spleen != null && spleen.GetComponent<Renderer>().bounds.center.x < t.position.x ? -1 : 1, down = position == 2 ? -left : left;
            float bin = F("projection.bin_size", "m");
            if (pose != null)
            {
                var preset = LimbPosePreset.FromProfile(profile, PatientPoseName);
                if (position != 0)
                {
                    preset.name = position == 1 ? "ultrasound-dorsal" : "ultrasound-lateral"; preset.ties = false; preset.wristExtension = 0; preset.sagittalFlexion = true; preset.freeReach = 0.20f;
                    preset.limbs = new LimbPosePreset.Limb[4];
                    for (int k = 0; k < 4; k++)
                    {
                        bool fore = k < 2; float side = k % 2 == 0 ? 1 : -1; // LimbPoseSolver.LimbNames: fore+x, fore-x, hind+x, hind-x
                        var c = UltrasoundLimbs[position == 1 ? (fore ? 0 : 1) : (fore ? 2 : 4) + (side == down ? 0 : 1)];
                        var l = preset.limbs[k] = (fore ? preset.fore : preset.hind).Toward(c.toward, c.flexion, 0.5f); l.band = fore ? 0.09f : 0.12f; l.midBand = fore ? 0.045f : 0.06f;
                    }
                }
                pose.Apply(preset); RecessPatientField(bridge, bin); pose.RoundTrunk(preset); // as at install, after the recess
            }
            else if (position != 0 && ExteriorShown && PharaohPatient.HasPose(position == 1 ? "dorsal_relaxed" : "lateral"))
            {
                var filters = PharaohPatient.PoseFilters(patientAsset); var posed = PharaohPatient.PoseMeshes(position == 1 ? "dorsal_relaxed" : "lateral", F("patient.pharaoh.fibre_roughness", "ratio"));
                if (posed.Count != filters.Count || posed[0].vertexCount != filters[0].sharedMesh.vertexCount) { foreach (var m in posed) Destroy(m); Debug.LogWarning("DCL_US Pharaoh pose export does not match the tied export"); return Matrix4x4.identity; }
                ultrasoundTiedMeshes = new List<Mesh>(); for (int i = 0; i < filters.Count; i++) { ultrasoundTiedMeshes.Add(filters[i].sharedMesh); filters[i].sharedMesh = posed[i]; }
                PharaohPatient.SeatEyes(patientAsset, ultrasoundTiedMeshes[0]); MarkNose(ultrasoundTiedMeshes[0]);
            }
            else if (position > 1) return Matrix4x4.identity; // no pose for this patient: it stays on its back, ties hidden
            if (position == 0) return Matrix4x4.identity;
            // Probe contact follows the re-posed exterior; the surgical projection built at install is left as it is.
            ultrasoundSurface = new SurfaceProjection(bin); foreach (var f in bridge.SurfaceFilters()) ultrasoundSurface.Add(f);
            if (position == 1) { ShowUltrasoundLanding(bridge); return Matrix4x4.identity; }
            // Quarter turn about the body axis, then set down where the dorsal patient's lowest point was and centred across the table.
            var home = t.localToWorldMatrix; ultrasoundHomePosition = t.position; ultrasoundHomeRotation = t.rotation; ultrasoundTurned = true;
            var turn = Quaternion.AngleAxis(-90 * down, Vector3.forward); float floor = float.PositiveInfinity, low = float.PositiveInfinity, minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            foreach (var f in bridge.SurfaceFilters())
            {
                var m = f.transform.localToWorldMatrix;
                foreach (var v in f.sharedMesh.vertices) { var w = m.MultiplyPoint3x4(v); floor = Mathf.Min(floor, w.y); var r = turn * w; low = Mathf.Min(low, r.y); minX = Mathf.Min(minX, r.x); maxX = Mathf.Max(maxX, r.x); }
            }
            float centreX = existing != null && existing.Available ? existing.WorkingTableBounds.center.x : t.position.x;
            t.SetPositionAndRotation(turn * t.position + new Vector3(centreX - (minX + maxX) / 2, floor - low, 0), turn * t.rotation);
            var frame = t.localToWorldMatrix * home.inverse; UltrasoundShift(frame);
            // The bag is moulded again to the patient on its side; in the hollow of its back the lower forelimb sank out of sight.
            if (vacuumBag != null) { vacuumBag.SetActive(false); sideBag = MouldPositioner(bridge); }
            ShowUltrasoundLanding(bridge);
            Debug.Log("DCL_US position=" + position + " down=" + down + " left=" + left + " width=" + (maxX - minX).ToString("F3") + " lift=" + (floor - low).ToString("F3"));
            return frame;
        }
        // Ultrasound clip (user 2026-12-12: the skin under the probe must be clipped). While the guide is open the clipped field widens
        // from the surgical ellipse to the abdomen from the xiphoid to the pubis and down the flanks, and the probe stays inside it.
        // Half-widths across and along the body (m), then the ellipse fade and the height band (m) where the clip ends on the flank:
        // display choices for an abdominal scan, not a measured clip. Surgery gets its own field back when the guide closes.
        static readonly Vector4 UltrasoundField = new Vector4(0.20f, 0.27f, 0.8f, 1.1f), UltrasoundFlank = new Vector4(0.06f, 0.09f, 0, 0);
        // The surgical field is centred on the incision (FieldZ); the scan clip is centred on the abdomen, 5 cm cranial of the frame origin.
        const float UltrasoundFieldCentreZ = 0.05f; bool ultrasoundClip;
        float SurgicalFieldZ => existing != null && existing.Available ? existing.FieldZ : 0;
        // Shader frame for field-anchored effects: shown-world back to the installed frame, minus identity (DCLLit.hlsl), and while the
        // scan clip is on, moved along the body so the shaders' field centre falls on the scan clip's centre.
        void UltrasoundShift(Matrix4x4 frame)
        {
            var shift = frame.inverse; for (int i = 0; i < 4; i++) shift[i, i] -= 1;
            if (ultrasoundClip) shift[2, 3] += SurgicalFieldZ - UltrasoundFieldCentreZ;
            Shader.SetGlobalMatrix("_DCLPatientShift", shift);
            Shader.SetGlobalFloat("_DCLClipShift", ultrasoundClip ? SurgicalFieldZ - UltrasoundFieldCentreZ : 0); // nipples and navel stay on the body, not on the clip
        }
        internal void UltrasoundClip(bool on)
        {
            if (patientAsset == null) return; ultrasoundClip = on; UltrasoundShift(Matrix4x4.identity);
            foreach (var r in patientAsset.GetComponentsInChildren<Renderer>(true)) foreach (var m in r.sharedMaterials)
                if (m != null && m.shader.name == "DCL/PatientCutaway") { m.SetVector("_FieldExtent", on ? UltrasoundField : skin.GetVector("_FieldExtent")); m.SetVector("_VentralFade", on ? UltrasoundFlank : skin.GetVector("_VentralFade")); }
        }
        // Same test as the shaders' prepared field, in the installed frame: inside the ellipse and above the flank band.
        internal bool UltrasoundClipped(Vector3 p)
        {
            float x = p.x / UltrasoundField.x, z = (p.z - UltrasoundFieldCentreZ) / UltrasoundField.y;
            return x * x + z * z < (UltrasoundField.z + UltrasoundField.w) / 2 && p.y > (UltrasoundFlank.x + UltrasoundFlank.y) / 2;
        }
        internal Camera UltrasoundCamera => cameraView;
        // While the guide is open the camera looks straight at its focus (no home-screen sideways shift for the start card).
        internal static bool UltrasoundFraming;
        // The guide scans the bare patient, so drapes and cloth that cover it on the home screen are hidden while it is open. So is the instrument
        // stand: with the patient on its left side its plate stood in front of the scanned belly.
        // ponytail: matched by renderer name (drape/cloth/towel, not the patient's own "under drape" torso); a covers list kept by the
        // scene would be exact if a new cover ever escapes the names.
        internal List<Renderer> UltrasoundHideCovers()
        {
            var hidden = new List<Renderer>();
            foreach (var r in GetComponentsInChildren<Renderer>(false))
            {
                var n = r.name.ToLowerInvariant(); if (!r.enabled || n.Contains("torso") || n.Contains("patient")) continue;
                if (n.Contains("drape") || n.Contains("cloth") || n.Contains("towel") || n.StartsWith("mayo ")) { r.enabled = false; hidden.Add(r); }
            }
            return hidden;
        }
    }
}
