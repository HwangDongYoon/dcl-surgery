using System;
using UnityEngine;
namespace DCL.Surgery
{
    // Experimental bounded material-point witnesses; unsampled interiors and between-frame motion remain unchecked.
    public sealed class FaceInteriorWitnessProbe
    {
        readonly SignedMeshDistance surface;readonly int a,b,c,divisions,vertexCount;readonly BaselinePenetrationGuard guard;
        public int WitnessCount=>(divisions+1)*(divisions+2)/2;
        public FaceInteriorWitnessProbe(SignedMeshDistance originalSurface,Vector3[] originalVertices,int[] face,int subdivisions,float tolerance)
        {
            if(originalSurface==null||originalVertices==null||face==null||face.Length!=3||subdivisions<1||subdivisions>8||!float.IsFinite(tolerance)||tolerance<0)throw new ArgumentException("Invalid face witness inputs");
            vertexCount=originalVertices.Length;a=face[0];b=face[1];c=face[2];if(a<0||b<0||c<0||a>=vertexCount||b>=vertexCount||c>=vertexCount||a==b||b==c||c==a)throw new ArgumentException("Invalid face topology");
            surface=originalSurface;divisions=subdivisions;if(!TrySample(originalVertices,out var baseline))throw new ArgumentException("Unknown original face witness");guard=new BaselinePenetrationGuard(baseline,tolerance);
        }
        bool TrySample(Vector3[] vertices,out float[] values)
        {
            values=null;if(vertices==null||vertices.Length!=vertexCount)return false;return TrySample(vertices[a],vertices[b],vertices[c],out values);
        }
        bool TrySample(Vector3 p,Vector3 q,Vector3 r,out float[] values)
        {
            values=null;if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)||!float.IsFinite(q.x)||!float.IsFinite(q.y)||!float.IsFinite(q.z)||!float.IsFinite(r.x)||!float.IsFinite(r.y)||!float.IsFinite(r.z))return false;
            float area=Vector3.Cross(q-p,r-p).sqrMagnitude;if(!float.IsFinite(area)||area<=0)return false;
            var result=new float[WitnessCount];int index=0;
            for(int i=0;i<=divisions;i++)for(int j=0;j<=divisions-i;j++)
            {float u=(float)i/divisions,v=(float)j/divisions;var point=p*(1-u-v)+q*u+r*v;if(!surface.TryDistance(point,out result[index++]))return false;}
            values=result;return true;
        }
        internal bool AppendCorrections(Vector3[] candidate,System.Collections.Generic.List<(int index,Vector3 delta)> corrections)
        {
            if(candidate==null||candidate.Length!=vertexCount||corrections==null)return false;int index=0;
            for(int i=0;i<=divisions;i++)for(int j=0;j<=divisions-i;j++)
            {
                float u=(float)i/divisions,v=(float)j/divisions,w=1-u-v;var point=candidate[a]*w+candidate[b]*u+candidate[c]*v;if(!surface.TryDistance(point,out float distance,out var nearest,out _))return false;float deficit=guard.Limit(index++)-distance;if(deficit<=0)continue;
                var direction=nearest-point;float length=direction.magnitude,denominator=w*w+u*u+v*v;if(distance>=0||!float.IsFinite(length)||length<=0||denominator<=0)return false;var correction=direction*(deficit/(length*denominator));if(w>0)corrections.Add((a,correction*w));if(u>0)corrections.Add((b,correction*u));if(v>0)corrections.Add((c,correction*v));
            }
            return true;
        }
        public bool Accepts(Vector3[] candidate)=>TrySample(candidate,out var distances)&&guard.Accepts(distances);
        // shortcut: a midpoint alone misses crossings between sampled times and a moving reference surface.
        public bool AcceptsMidpoint(Vector3[] before,Vector3[] after)
        {
            if(before==null||after==null||before.Length!=vertexCount||after.Length!=vertexCount)return false;
            return TrySample(Vector3.Lerp(before[a],after[a],.5f),Vector3.Lerp(before[b],after[b],.5f),Vector3.Lerp(before[c],after[c],.5f),out var distances)&&guard.Accepts(distances);
        }
    }
}
