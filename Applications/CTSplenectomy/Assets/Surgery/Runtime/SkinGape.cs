using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    // Skin gape preview (soft-tissue loop G3, option A), behind -surgerySkinGape together with -surgeryCTFit. The membrane model's incision
    // displacement for the tied dorsal pose (precomputed by SkinPatchChecks.E5b, Resources/SkinGape)
    // opens the displayed V59 skin in the shader (uv3 offsets scaled by _GapeAmount) during stages 6-10, and the wound walls follow the
    // model's edge profile. Render-only: CPU picking, projections and suture targets still use the closed skin. clinicalValidation=false.
    public sealed class SkinGape
    {
        public static readonly bool Requested=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySkinGape")>=0&&SurgeryProfile.CTFitRequested;
        readonly Dictionary<(int,int,int),Vector3> displacement=new Dictionary<(int,int,int),Vector3>();readonly float[] z;readonly Vector3[] left,right;
        public static SkinGape TryLoad(string pose){var asset=Resources.Load<TextAsset>("SkinGape/"+pose);return asset==null?null:new SkinGape(asset.bytes);}
        SkinGape(byte[] bytes)
        {
            using var r=new BinaryReader(new MemoryStream(bytes));if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="DCLGAPE1")throw new InvalidDataException("Skin gape signature");
            int n=r.ReadInt32();for(int i=0;i<n;i++){var key=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());var d=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());displacement[Key(key)]=d;}
            int m=r.ReadInt32();if(m<2)throw new InvalidDataException("Skin gape edge profile");z=new float[m];left=new Vector3[m];right=new Vector3[m];
            for(int i=0;i<m;i++){z[i]=r.ReadSingle();left[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());right[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());}
        }
        // Same 0.1 mm grid the export welded on; the runtime pose reproduces the exported positions.
        static (int,int,int) Key(Vector3 p)=>((int)Mathf.Round(p.x*1e4f),(int)Mathf.Round(p.y*1e4f),(int)Mathf.Round(p.z*1e4f));
        Vector3 Lookup(Vector3 p)
        {
            if(displacement.TryGetValue(Key(p),out var d))return d;var k=Key(p);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int w=-1;w<=1;w++)if(displacement.TryGetValue((k.Item1+x,k.Item2+y,k.Item3+w),out d))return d;
            return Vector3.zero;
        }
        // Writes the offsets (object space) into uv3 of the displayed skin meshes; returns how many vertices matched the exported patch.
        public int Attach(IEnumerable<MeshFilter> filters)
        {
            int matched=0;
            foreach(var filter in filters)
            {
                var mesh=filter.sharedMesh;if(mesh==null)continue;var v=mesh.vertices;var offsets=new List<Vector3>(v.Length);
                for(int i=0;i<v.Length;i++){var d=Lookup(filter.transform.TransformPoint(v[i]));if(d!=Vector3.zero)matched++;offsets.Add(filter.transform.InverseTransformVector(d));}
                mesh.SetUVs(3,offsets);
            }
            return matched;
        }
        // Wound edge after the gape at an absolute z: the left edge for x < 0, the right one otherwise; null outside the incision.
        public Vector3? Edge(float x,float atZ)
        {
            if(atZ<z[0]||atZ>z[z.Length-1])return null;int lo=0,hi=z.Length-1;while(hi-lo>1){int mid=(lo+hi)/2;if(z[mid]<=atZ)lo=mid;else hi=mid;}
            float t=z[hi]>z[lo]?(atZ-z[lo])/(z[hi]-z[lo]):0;return x<0?Vector3.Lerp(left[lo],left[hi],t):Vector3.Lerp(right[lo],right[hi],t);
        }
    }
}
