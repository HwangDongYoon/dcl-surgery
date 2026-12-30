using System;
using UnityEngine;

namespace VetLabXR.Redesign.Spatial
{
    // Contact and UI projection read the same complete output mesh as rendering.
    // Vertex indices must come from an audited binding to this exact original mesh.
    public sealed class FullInfluenceHandSurface
    {
        private readonly FullInfluenceHandSkin skin;
        private readonly Mesh original;
        private readonly int[] triangles;
        public FullInfluenceHandSurface(FullInfluenceHandSkin skin, Mesh expectedOriginalMesh)
        {
            if (skin == null || expectedOriginalMesh == null) throw new ArgumentException("Explicit full-influence skin and original mesh binding required.");
            var renderer = skin.GetComponent<SkinnedMeshRenderer>();
            if (renderer == null || renderer.sharedMesh != expectedOriginalMesh) throw new ArgumentException("Surface binding belongs to a different source mesh.");
            this.skin = skin; original = expectedOriginalMesh; triangles = original.triangles;
        }

        // Call after all hand input for the interaction step, before contact and HUD queries.
        // A snapshot keeps those queries at one pose even if the next input changes the hand.
        public static double CaptureMs;public static int Captures;
        public HandSurfaceSnapshot CaptureAfterInput()
        {
            long started=System.Diagnostics.Stopwatch.GetTimestamp();try{Captures++;return CaptureTimed();}finally{CaptureMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
        }
        HandSurfaceSnapshot CaptureTimed()
        {
            if (skin == null || !skin.isActiveAndEnabled) throw new InvalidOperationException("Cannot sample an inactive or released hand.");
            var source = skin.GetComponent<SkinnedMeshRenderer>();
            if (source == null || source.sharedMesh != original) throw new InvalidOperationException("Pinned source mesh binding changed.");
            skin.Evaluate();
            if (skin.OutputMesh == null || skin.OutputTransform == null || !skin.OutputTransform.gameObject.activeInHierarchy || !source.enabled)
                throw new InvalidOperationException("Active original renderer and baked output required.");
            if (skin.VertexCount != original.vertexCount) throw new InvalidOperationException("Exact original surface vertex correspondence required.");
            var points = new Vector3[original.vertexCount]; skin.CopyWorldVertices(points); // ponytail: one 360 KB copy per capture; pool when GC shows
            return new HandSurfaceSnapshot(points, triangles);
        }
    }

    public sealed class HandSurfaceSnapshot
    {
        private readonly Vector3[] world;
        private readonly int[] triangles;
        internal HandSurfaceSnapshot(Vector3[] world, int[] triangles) { this.world = world; this.triangles = triangles; }
        public int VertexCount => world.Length;
        // Direct read access for per-vertex loops; callers must not write to it.
        internal Vector3[] WorldPositions => world;
        public Vector3 WorldPosition(int sourceVertexIndex)
        {
            if (sourceVertexIndex < 0 || sourceVertexIndex >= world.Length) throw new ArgumentOutOfRangeException(nameof(sourceVertexIndex));
            return world[sourceVertexIndex];
        }
        // Top-left UI coordinates in the caller's actual viewport dimensions.
        // Triangle intersections use the actual camera near plane, not an inflated world AABB.
        public bool TryProject(Camera camera, Vector2Int viewportSize, out Rect rect)
        {
            if (camera == null || viewportSize.x <= 0 || viewportSize.y <= 0) throw new ArgumentException("Camera and positive actual viewport dimensions required.");
            var projected = new Vector3[world.Length];
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity); var max = -min; bool visible = false;
            float near = camera.nearClipPlane;
            for (int i = 0; i < world.Length; i++)
            {
                projected[i] = camera.WorldToViewportPoint(world[i]);
                if (projected[i].z >= near) Include(projected[i], viewportSize, ref min, ref max, ref visible);
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Edge(triangles[i], triangles[i + 1], projected, camera, viewportSize, near, ref min, ref max, ref visible);
                Edge(triangles[i + 1], triangles[i + 2], projected, camera, viewportSize, near, ref min, ref max, ref visible);
                Edge(triangles[i + 2], triangles[i], projected, camera, viewportSize, near, ref min, ref max, ref visible);
            }
            visible = visible && max.x >= 0 && max.y >= 0 && min.x <= viewportSize.x && min.y <= viewportSize.y;
            rect = visible ? Rect.MinMaxRect(Mathf.Max(0, min.x), Mathf.Max(0, min.y), Mathf.Min(viewportSize.x, max.x), Mathf.Min(viewportSize.y, max.y)) : default;
            return visible;
        }
        private void Edge(int a, int b, Vector3[] projected, Camera camera, Vector2Int size, float near, ref Vector2 min, ref Vector2 max, ref bool visible)
        {
            float az = projected[a].z, bz = projected[b].z;
            if ((az < near) == (bz < near)) return;
            var point = Vector3.LerpUnclamped(world[a], world[b], (near - az) / (bz - az));
            Include(camera.WorldToViewportPoint(point), size, ref min, ref max, ref visible);
        }
        private static void Include(Vector3 viewport, Vector2Int size, ref Vector2 min, ref Vector2 max, ref bool visible)
        {
            var point = new Vector2(viewport.x * size.x, (1 - viewport.y) * size.y);
            if (float.IsNaN(point.x) || float.IsInfinity(point.x) || float.IsNaN(point.y) || float.IsInfinity(point.y)) throw new InvalidOperationException("Finite projected surface required.");
            min = Vector2.Min(min, point); max = Vector2.Max(max, point); visible = true;
        }
    }
}
