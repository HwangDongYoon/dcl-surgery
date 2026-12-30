using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    /// <summary>The power cable of the held cautery pencil or vessel sealer: from the back of the handle down to the drape and over it to its hem, then to the floor and under the table.
    /// The model's own cable ends in the air after a few centimetres; it is hidden, not removed, because the hand measures the handle's length with it.
    /// Display only. Lengths are display choices.</summary>
    [DefaultExecutionOrder(1000)] // after the hand has its pose and sway
    sealed class HeldToolCable : MonoBehaviour
    {
        const float Radius = 0.0021f, Clear = 0.0034f, Step = 0.015f, Launch = 0.09f, Back = 0.10f, Aside = 0.07f, Under = 0.35f, Moved = 0.0002f; // m; Radius as in the models
        const int Arc = 16, Hang = 30, Round = 10; // points of the falling part; passes
        OperativeToolHand hand; Func<float, float, float> support; Func<(Vector3 left, Vector3 right, float floor)> exit; Mesh mesh; MeshRenderer shown; Renderer model; Vector3 lastStart, lastBack, left, right; float floor, radius = Radius;
        internal List<Vector3> Path { get; private set; } = new List<Vector3>();

        internal static HeldToolCable Create(Transform parent, OperativeToolHand hand, Func<float, float, float> support, Func<(Vector3 left, Vector3 right, float floor)> exit)
        {
            var host = new GameObject("Held tool cable"); host.transform.SetParent(parent, false); host.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var cable = host.AddComponent<HeldToolCable>(); cable.hand = hand; cable.support = support; cable.exit = exit; cable.mesh = new Mesh { name = "Held tool cable" };
            host.AddComponent<MeshFilter>().sharedMesh = cable.mesh; cable.shown = host.AddComponent<MeshRenderer>(); cable.shown.sharedMaterials = Array.Empty<Material>(); cable.shown.enabled = false; return cable;
        }
        void OnDestroy() { if (mesh != null) Destroy(mesh); }
        void LateUpdate()
        {
            var now = hand == null ? null : hand.CableModel;
            if (now != model) { model = now; lastStart = Vector3.positiveInfinity; if (model != null) { radius = model.name == PooleTip.Hose ? PooleTip.HoseRadius : Radius; shown.sharedMaterials = model.sharedMaterials; model.enabled = false; (left, right, floor) = exit(); } }
            shown.enabled = model != null && model.gameObject.activeInHierarchy; if (!shown.enabled) return;
            hand.CableStart(model, radius, out var start, out var back);
            if ((start - lastStart).sqrMagnitude < Moved * Moved && (back - lastBack).sqrMagnitude < 1e-6f) return;
            lastStart = start; lastBack = back; var hem = back.x < 0 ? left : right; // to the side the handle points to, where the surgeon stands
            Path = Route(start, back, hem, floor, (x, z) => support(x, z) + radius - Radius); UltrasoundProbeModel.Cable(mesh, transform, Path, radius);
        }
        /// <summary>start and back: where the cable leaves the handle and which way. hem: its last point on the cloth; support: height of what carries it.</summary>
        internal static List<Vector3> Route(Vector3 start, Vector3 back, Vector3 hem, float floor, Func<float, float, float> support)
        {
            float side = Mathf.Sign(hem.x - start.x); var flat = new Vector3(back.x, 0, back.z);
            var land = start + flat * Back + new Vector3(side * Aside, 0, 0); float Rest(Vector3 p) => support(p.x, p.z) + Clear; land.y = Rest(land);
            var run = new Vector3(hem.x - land.x, 0, hem.z - land.z); int n = Mathf.Max(2, Mathf.CeilToInt(run.magnitude / Step)); var way = run.normalized;
            Vector3 c1 = start + back * Launch, c2 = land - way * (Launch / 2) + Vector3.up * (Launch / 4); var path = new List<Vector3>();
            for (int i = 0; i < Arc; i++) { float t = (float)i / Arc, u = 1 - t; path.Add(u * u * u * start + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * land); }
            for (int i = 0; i <= n; i++) { var p = land + run * ((float)i / n); p.y = Rest(p); path.Add(p); }
            int over = path.Count; float low = floor + Radius, top = path[over - 1].y; int down = Mathf.Max(1, Mathf.CeilToInt((top - low) / Step)), under = Mathf.CeilToInt(Under / Step);
            for (int i = 1; i <= down; i++) path.Add(new Vector3(hem.x, Mathf.Lerp(top, low, (float)i / down), hem.z));
            for (int i = 1; i <= under; i++) path.Add(new Vector3(hem.x - side * Step * i, low, hem.z));
            var rest = new float[path.Count]; for (int i = 0; i < rest.Length; i++) rest[i] = i < 2 ? float.NegativeInfinity : i < over ? Rest(path[i]) : low; // the first points lie in the handle's line
            // A stiff cable hangs between the places that carry it and has no sharp corner. The part behind the handle is a smooth arc already.
            for (int pass = 0; pass < Hang; pass++) for (int i = Arc; i < over - 1; i++) { var p = path[i]; p.y = Mathf.Max(rest[i], (path[i - 1].y + path[i + 1].y) / 2); path[i] = p; }
            for (int pass = 0; pass < Round; pass++) for (int i = Arc / 2; i < path.Count - 1; i++) { var p = path[i] / 2 + (path[i - 1] + path[i + 1]) / 4; p.y = Mathf.Max(p.y, rest[i]); if (i >= over && i < over + down / 2) p.x = hem.x; path[i] = p; }
            // Rounding moved the points along the cloth, which is steep near its hem; the upper half of the falling part stays outside the hem.
            for (int i = 2; i < over; i++) { var p = path[i]; p.y = Mathf.Max(p.y, Rest(p)); path[i] = p; }
            return path;
        }
    }
}
