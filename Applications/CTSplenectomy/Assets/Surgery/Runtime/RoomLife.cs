using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // What moves by itself in the furnished room: the hands of the wall clock (N317), the fluid in the suction jar (N316) and the fluid left in the bag on the drip stand (N388). Display only.
    sealed class RoomLife : MonoBehaviour
    {
        const float FullBag = 1000; // mL in the bag at the start: a common size, a display choice; the dose itself comes from the profile
        const float FullJar = 3.4f, OnePool = .9f; // height of the fluid as a multiple of its mesh (4 cm): the jar is full at 13.6 cm, one belly of saline gives 3.6 cm. Display choices.
        readonly List<(Transform hand, float degreesPerSecond)> hands = new List<(Transform, float)>(); Renderer fluid; Mesh bag; Vector3[] bagFull; Bounds bagSize; readonly List<Vector3> bagRows = new List<Vector3>(); float bagShown = 1, fixedBag = -1; float fluidBase, drawn, shown = -1; Vector3 centre; bool still; int second = -1; float fixedJar = -1; SurgeryWorld world;

        internal static void Create(GameObject room, float[] clockCentre)
        {
            if (clockCentre == null || clockCentre.Length != 3) return;
            var life = room.AddComponent<RoomLife>(); life.centre = new Vector3(clockCentre[0], clockCentre[1], clockCentre[2]); life.world = FindAnyObjectByType<SurgeryWorld>();
            // Tests and pictures show ten past ten, so that two pictures of the same place stay comparable.
            life.still = Application.isBatchMode || Array.Exists(Environment.GetCommandLineArgs(), a => a.StartsWith("-surgery", StringComparison.Ordinal));
            var args = Environment.GetCommandLineArgs(); int jar = Array.IndexOf(args, "-surgeryJar"); // picture of the jar after this many bellies of saline
            if (jar >= 0 && jar + 1 < args.Length) float.TryParse(args[jar + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out life.fixedJar);
            int bag = Array.IndexOf(args, "-surgeryBag"); // picture of the bag after this many mL
            if (bag >= 0 && bag + 1 < args.Length) float.TryParse(args[bag + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out life.fixedBag);
            foreach (var r in room.GetComponentsInChildren<Renderer>(true))
                if (r.name.StartsWith("Room clock ", StringComparison.Ordinal)) life.hands.Add((r.transform, 360f / (r.name.Contains(" hour ") ? 43200 : r.name.Contains(" minute ") ? 3600 : 60)));
                else if (r.name.StartsWith("Room drip saline", StringComparison.Ordinal)) life.Bag(r);
                else if (r.name.StartsWith("Room trolley fluid ", StringComparison.Ordinal)) { life.fluid = r; life.fluidBase = r.bounds.min.y; r.forceRenderingOff = true; }
        }

        void Bag(Renderer r)
        {
            bag = r.GetComponent<MeshFilter>().sharedMesh; bagFull = bag.vertices; bagSize = bag.bounds; var c = bagSize.center;
            foreach (var p in bagFull) // half width (x) and half depth (z) at every height of the body
            {
                int k = bagRows.FindIndex(q => Mathf.Abs(q.y - p.y) < 1e-5f); if (k < 0) { k = bagRows.Count; bagRows.Add(new Vector3(0, p.y, 0)); }
                bagRows[k] = new Vector3(Mathf.Max(bagRows[k].x, Mathf.Abs(p.x - c.x)), bagRows[k].y, Mathf.Max(bagRows[k].z, Mathf.Abs(p.z - c.z)));
            }
            bagRows.Sort((a, b) => a.y.CompareTo(b.y));
        }

        // What lies above the level is laid on it, in the outline the bag has there. Pressed flat as a whole, the last 100 mL stood out of the round corners (N651).
        void LowerBag(float level)
        {
            int k = 1; while (k < bagRows.Count - 1 && bagRows[k].y < level) k++;
            Vector3 at = Vector3.Lerp(bagRows[k - 1], bagRows[k], Mathf.InverseLerp(bagRows[k - 1].y, bagRows[k].y, level)), c = bagSize.center; var v = (Vector3[])bagFull.Clone();
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i].y <= level) continue; var row = bagRows.Find(q => Mathf.Abs(q.y - bagFull[i].y) < 1e-5f);
                v[i] = new Vector3(c.x + (v[i].x - c.x) * at.x / Mathf.Max(row.x, 1e-5f), level, c.z + (v[i].z - c.z) * at.z / Mathf.Max(row.z, 1e-5f));
            }
            bag.vertices = v; bag.RecalculateBounds();
        }

        void Update()
        {
            var time = still ? new TimeSpan(10, 10, 35) : DateTime.Now.TimeOfDay;
            if (time.Seconds != second)
            {
                second = time.Seconds; float s = Mathf.Floor((float)(time.TotalSeconds % 43200));
                // The clock hangs on the far wall and is seen along +x: its hands turn from up towards -z.
                foreach (var (hand, degreesPerSecond) in hands) { var turn = Quaternion.AngleAxis(-s * degreesPerSecond % 360, Vector3.right); hand.SetPositionAndRotation(centre - turn * centre, turn); }
            }
            if (bag != null)
            {
                float given = fixedBag >= 0 ? fixedBag : SurgerySession.Instance != null ? SurgerySession.Instance.Vitals.FluidGivenMl : 0, left = Mathf.Round(Mathf.Clamp(1 - given / FullBag, .03f, 1) * 500) / 500; // steps of 2 mL: the mesh is not sent again every frame
                if (left != bagShown) { bagShown = left; LowerBag(bagSize.min.y + left * bagSize.size.y); }
            }
            if (fluid == null || world == null) return;
            drawn = fixedJar >= 0 ? fixedJar : world.DrawnOff(drawn); float height = Mathf.Min(FullJar, OnePool * drawn); if (height == shown) return; shown = height;
            fluid.forceRenderingOff = height < .02f; if (height < .02f) return;
            fluid.transform.localScale = new Vector3(1, height, 1); fluid.transform.localPosition = Vector3.up * (fluidBase * (1 - height));
        }
    }
    public sealed partial class SurgeryWorld
    {
        // Bellies of saline drawn into the jar so far; empty again before stage 10. Not saved: after a resume the jar starts empty.
        internal float DrawnOff(float before) => stage < 10 || home ? 0 : lavageAct < 0 && lavageFill > 0 && LavageReaches(lavagePointer) ? before + Time.deltaTime / F("lavage.drain_time", "s") : before;
    }
}
