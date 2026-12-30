using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Poole suction tip, after the drawing and the description in the surgery lecture's instrument lecture (35:09-36:59): a straight steel tube in a sleeve whose
    // front part has rows of small holes and a round end, a collar behind the sleeve and a hose drawn over its end; the steel stops soon inside, before the hose bends (N985). z runs from the tip to the hand. Sizes are display choices.
    static class PooleTip
    {
        internal const string Hose = "Suction Cable"; // HeldToolCable follows the renderer with this name
        internal const float HoseRadius = .0042f, Grip = .115f;
        const float Sleeve = .0046f, Tube = .0030f, SleeveEnd = .100f, Back = .172f;
        const int Around = 24, Rows = 6, Rings = 11;
        internal static void Build(Transform parent, Material steel, Material dark, Material hose, List<Object> owned)
        {
            GameObject Piece(string name, Mesh mesh, Material material) { var g = new GameObject(name); g.transform.SetParent(parent, false); g.AddComponent<MeshFilter>().sharedMesh = mesh; g.AddComponent<MeshRenderer>().sharedMaterial = material; owned.Add(mesh); return g; }
            var line = new List<Vector2>(); for (int i = 0; i <= 6; i++) { float a = i * Mathf.PI / 12; line.Add(new Vector2(Sleeve * Mathf.Sin(a), Sleeve * (1 - Mathf.Cos(a)))); }
            foreach (var p in new[] { new Vector2(Sleeve, SleeveEnd), new Vector2(Sleeve * 1.35f, SleeveEnd + .0006f), new Vector2(Sleeve * 1.45f, SleeveEnd + .002f), new Vector2(Sleeve * 1.45f, SleeveEnd + .010f), new Vector2(Sleeve * 1.35f, SleeveEnd + .0114f), new Vector2(Tube, SleeveEnd + .012f), new Vector2(Tube, Back - .014f), new Vector2(Tube * 1.5f, Back - .012f), new Vector2(Tube * 1.1f, Back - .0115f), new Vector2(Tube * .9f, Back - .008f), new Vector2(0, Back - .008f) }) line.Add(p);
            Piece("Poole tip", Turned("Poole tip", line), steel);
            var v = new List<Vector3>(); var t = new List<int>(); const int n = 10; const float hole = .00085f;
            for (int row = 0; row < Rows; row++) for (int ring = 0; ring < Rings; ring++)
            {
                float a = 2 * Mathf.PI * (row + (ring & 1) * .5f) / Rows, z = .007f + ring * .0052f; Vector3 outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0), across = new Vector3(-outward.y, outward.x, 0), c = outward * (Sleeve + .00008f) + Vector3.forward * z;
                int mid = v.Count; v.Add(c); for (int k = 0; k < n; k++) { float b = 2 * Mathf.PI * k / n; v.Add(c + across * (hole * Mathf.Cos(b)) + Vector3.forward * (hole * Mathf.Sin(b))); }
                for (int k = 0; k < n; k++) t.AddRange(new[] { mid, mid + 1 + k, mid + 1 + (k + 1) % n });
            }
            var holes = new Mesh { name = "Poole tip holes" }; holes.SetVertices(v); holes.SetTriangles(t, 0); holes.RecalculateNormals(); holes.RecalculateBounds(); Piece("Poole tip holes", holes, dark);
            Piece(Hose, Turned("Suction hose start", new List<Vector2> { new Vector2(HoseRadius, Back - .011f), new Vector2(HoseRadius, Back + .01f) }), hose);
        }
        // Points (radius, z) turned about z, from the tip backwards.
        static Mesh Turned(string name, List<Vector2> line)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            foreach (var p in line) for (int k = 0; k <= Around; k++) { float a = 2 * Mathf.PI * (k % Around) / Around; v.Add(new Vector3(p.x * Mathf.Cos(a), p.x * Mathf.Sin(a), p.y)); }
            for (int i = 0; i + 1 < line.Count; i++) for (int k = 0; k < Around; k++) { int a = i * (Around + 1) + k, b = a + Around + 1; t.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b }); }
            var m = new Mesh { name = name }; m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals();
            var n = m.normals; for (int i = 0; i < line.Count; i++) { int a = i * (Around + 1), b = a + Around; n[a] = n[b] = (n[a] + n[b]).normalized; } m.normals = n; m.RecalculateBounds(); return m;
        }
    }
}
