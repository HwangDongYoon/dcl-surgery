using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // shortcut: vertex witnesses against static neighbour snapshots cannot prove triangle-level or continuous collision safety.
    internal sealed class SpleenNeighbourContact
    {
        internal readonly struct Surface
        {
            internal readonly string id;internal readonly MeshFilter filter;internal readonly Mesh mesh;internal readonly Matrix4x4 frame;internal readonly SignedMeshDistance distance;
            internal Surface(string id,MeshFilter filter,Mesh mesh,Matrix4x4 frame,SignedMeshDistance distance){this.id=id;this.filter=filter;this.mesh=mesh;this.frame=frame;this.distance=distance;}
        }
        readonly Surface[] surfaces;readonly BaselinePenetrationGuard[] guards;readonly float[][] scratch;readonly Bounds[] surfaceBounds,forbidden;readonly int vertexCount;readonly float tolerance;
        internal int SurfaceCount=>surfaces.Length;
        internal int ForbiddenCount=>forbidden.Length;
        internal string[] Excluded {get;}
        // True when the shape at engagement was already deeper than the in-situ rest shape; that depth may persist or shrink, never grow.
        internal bool Floored {get;}
        internal string Engaged {get{var names=new string[surfaces.Length];for(int i=0;i<names.Length;i++)names[i]=surfaces[i].id;return string.Join(",",names);}}
        SpleenNeighbourContact(Surface[] surfaces,BaselinePenetrationGuard[] guards,Bounds[] forbidden,int vertexCount,float tolerance,string[] excluded,bool floored)
        {
            this.surfaces=surfaces;this.guards=guards;this.forbidden=forbidden;this.vertexCount=vertexCount;this.tolerance=tolerance;Excluded=excluded;Floored=floored;
            scratch=new float[surfaces.Length][];for(int i=0;i<scratch.Length;i++)scratch[i]=new float[vertexCount];
            surfaceBounds=new Bounds[surfaces.Length];for(int i=0;i<surfaces.Length;i++)surfaceBounds[i]=WorldBounds(surfaces[i].mesh,surfaces[i].frame);
        }
        internal static Bounds WorldBounds(Mesh mesh,Matrix4x4 frame)
        {
            var local=mesh.bounds;var lo=local.min;var hi=local.max;var result=new Bounds(frame.MultiplyPoint3x4(lo),Vector3.zero);
            for(int i=1;i<8;i++)result.Encapsulate(frame.MultiplyPoint3x4(new Vector3((i&1)!=0?hi.x:lo.x,(i&2)!=0?hi.y:lo.y,(i&4)!=0?hi.z:lo.z)));
            return result;
        }
        static bool Finite(Bounds bounds)=>float.IsFinite(bounds.min.x)&&float.IsFinite(bounds.min.y)&&float.IsFinite(bounds.min.z)&&float.IsFinite(bounds.max.x)&&float.IsFinite(bounds.max.y)&&float.IsFinite(bounds.max.z);
        // The guard floor is the undeformed in-situ capsule, lowered per witness to the shape at engagement when that shape is already deeper.
        // Surfaces without a signed distance are kept as forbidden boxes instead of being trusted or ignored.
        internal static SpleenNeighbourContact Create(Vector3[] restVertices,Matrix4x4 restFrame,IList<Surface> candidates,IList<Bounds> uncheckedBounds,float tolerance,List<string> excluded,IReadOnlyList<Vector3> currentVertices,Matrix4x4 currentFrame)
        {
            if(restVertices==null||restVertices.Length==0||candidates==null||uncheckedBounds==null||excluded==null||currentVertices==null||currentVertices.Count!=restVertices.Length||!float.IsFinite(tolerance)||tolerance<=0)throw new ArgumentException("Invalid spleen contact inputs");
            var rest=new Vector3[restVertices.Length];var current=new Vector3[restVertices.Length];
            for(int i=0;i<rest.Length;i++)
            {
                rest[i]=restFrame.MultiplyPoint3x4(restVertices[i]);current[i]=currentFrame.MultiplyPoint3x4(currentVertices[i]);
                if(!float.IsFinite(rest[i].x)||!float.IsFinite(rest[i].y)||!float.IsFinite(rest[i].z)||!float.IsFinite(current[i].x)||!float.IsFinite(current[i].y)||!float.IsFinite(current[i].z))throw new ArgumentException("Nonfinite spleen witness");
            }
            var kept=new List<Surface>();var baselines=new List<BaselinePenetrationGuard>();var forbidden=new List<Bounds>();bool floored=false;
            foreach(var bounds in uncheckedBounds){if(!Finite(bounds))throw new ArgumentException("Unbounded unchecked neighbour");forbidden.Add(bounds);}
            foreach(var surface in candidates)
            {
                if(surface.distance==null||surface.filter==null||surface.mesh==null)throw new ArgumentException("Incomplete neighbour surface");
                var distances=new float[rest.Length];bool known=true,deeper=false;
                for(int i=0;i<rest.Length&&known;i++)
                {
                    float now=0;known=surface.distance.TryBaselineDistance(rest[i],out distances[i])&&float.IsFinite(distances[i])&&surface.distance.TryBaselineDistance(current[i],out now)&&float.IsFinite(now);
                    if(known&&now<distances[i]){if((double)now<Math.Min(0,distances[i])-(double)tolerance)deeper=true;distances[i]=now;}
                }
                if(!known)
                {
                    var bounds=WorldBounds(surface.mesh,surface.frame);if(!Finite(bounds))throw new ArgumentException("Unbounded unchecked neighbour");
                    excluded.Add(surface.id+":"+surface.filter.name+":unknown-baseline");forbidden.Add(bounds);continue;
                }
                kept.Add(surface);baselines.Add(new BaselinePenetrationGuard(distances,tolerance));floored|=deeper;
            }
            return new SpleenNeighbourContact(kept.ToArray(),baselines.ToArray(),forbidden.ToArray(),rest.Length,tolerance,excluded.ToArray(),floored);
        }
        // Static neighbour snapshot; a mesh swap, transform change or in-place edit that moves the mesh bounds invalidates it.
        // shortcut: bounds are a cheap content proxy; an in-place edit that keeps the bounds is caught only through the idle-organ check.
        internal bool SourcesMatch()
        {
            for(int i=0;i<surfaces.Length;i++)
            {
                var surface=surfaces[i];
                if(surface.filter==null||surface.filter.sharedMesh!=surface.mesh||!surface.filter.transform.localToWorldMatrix.Equals(surface.frame)||!WorldBounds(surface.mesh,surface.frame).Equals(surfaceBounds[i]))return false;
            }
            return true;
        }
        internal bool Uses(MeshFilter filter){foreach(var surface in surfaces)if(surface.filter==filter)return true;return false;}
        // Conservative box test against every neighbour, checked or not; used for corridors that leave the vertex guard.
        internal bool Intersects(Bounds region)
        {
            foreach(var bounds in surfaceBounds)if(bounds.Intersects(region))return true;
            foreach(var bounds in forbidden)if(bounds.Intersects(region))return true;
            return false;
        }
        internal bool ClearOfForbidden(IReadOnlyList<Vector3> localVertices,Matrix4x4 frame)
        {
            if(localVertices==null||localVertices.Count!=vertexCount)return false;if(forbidden.Length==0)return true;
            var box=new Bounds(frame.MultiplyPoint3x4(localVertices[0]),Vector3.zero);for(int i=1;i<vertexCount;i++)box.Encapsulate(frame.MultiplyPoint3x4(localVertices[i]));
            if(!Finite(box))return false;box.Expand(2*tolerance);foreach(var bounds in forbidden)if(bounds.Intersects(box))return false;return true;
        }
        // Overlap already present in the guard floor, per neighbour: witnesses inside and the deepest one.
        internal string FloorOverlap()
        {
            var parts=new List<string>();
            for(int k=0;k<surfaces.Length;k++){int inside=0;float deepest=0;for(int i=0;i<vertexCount;i++){float floor=guards[k].Limit(i)+tolerance;if(floor<0){inside++;deepest=Mathf.Min(deepest,floor);}}parts.Add(surfaces[k].id+":inside="+inside+",deepestM="+deepest.ToString("R"));}
            return string.Join(";",parts);
        }
        // Rejection reason for logs: per neighbour, witnesses with an unknown distance and witnesses past the guard floor.
        internal string Diagnose(IReadOnlyList<Vector3> localVertices,Matrix4x4 frame)
        {
            if(localVertices==null||localVertices.Count!=vertexCount)return "witness-count";if(!ClearOfForbidden(localVertices,frame))return "unchecked-box";
            var parts=new List<string>();
            for(int k=0;k<surfaces.Length;k++)
            {
                int unknown=0,deeper=0;float worst=float.PositiveInfinity;
                for(int i=0;i<vertexCount;i++)
                {
                    var p=frame.MultiplyPoint3x4(localVertices[i]);
                    if(!surfaces[k].distance.TryDistance(p,out float d)){unknown++;continue;}
                    float margin=(float)(d-guards[k].Limit(i));worst=Mathf.Min(worst,margin);if(margin<0)deeper++;
                }
                if(unknown>0||deeper>0)parts.Add(surfaces[k].id+":unknown="+unknown+",deeper="+deeper+",worstMarginM="+worst.ToString("R"));
            }
            return parts.Count==0?"none":string.Join(";",parts);
        }
        // Unknown distances fail closed; unchecked neighbours are refused by box.
        internal bool Accepts(IReadOnlyList<Vector3> localVertices,Matrix4x4 frame)
        {
            if(!ClearOfForbidden(localVertices,frame))return false;
            for(int k=0;k<surfaces.Length;k++)
            {
                var distances=scratch[k];
                for(int i=0;i<vertexCount;i++)
                {
                    var p=frame.MultiplyPoint3x4(localVertices[i]);if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z))return false;
                    if(!surfaces[k].distance.TryDistance(p,out distances[i]))return false;
                }
                if(!guards[k].Accepts(distances))return false;
            }
            return true;
        }
    }
}
