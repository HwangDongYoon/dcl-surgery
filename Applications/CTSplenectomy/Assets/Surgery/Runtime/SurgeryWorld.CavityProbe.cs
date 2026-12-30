using System;
using System.Text;
using UnityEngine;

namespace DCL.Surgery
{
    // Issue #235 diagnostic (-surgeryCavityProbe): heights along the retracted window of the skin, the cavity backdrop, its floor and
    // ceiling limits and each organ's top, so the backdrop covering the Pharaoh viscera can be traced. Log only; changes nothing.
    public sealed partial class SurgeryWorld
    {
        void CavityProbe(float halfWidth,float halfLength,float fieldZ)
        {
            var floor=CavityFloor(-halfWidth,halfWidth,fieldZ-halfLength,fieldZ+halfLength,bowelLoops?.Host.GetComponent<MeshFilter>(),referenceOrgans["bowel"].GetComponent<MeshFilter>(),referenceOrgans["stomach"].GetComponent<MeshFilter>(),referenceOrgans["liver"].GetComponent<MeshFilter>());
            var ceiling=CavityCeiling(-halfWidth,halfWidth,fieldZ-halfLength,fieldZ+halfLength,referenceOrgans["vein"].GetComponent<MeshFilter>(),referenceOrgans["artery"].GetComponent<MeshFilter>());
            var dish=procedureVisuals.CavityMeshForProbe;var dishV=dish.vertices;var ids=new[]{"bowel","stomach","liver","kidneys","vein","artery"};
            float Top(MeshFilter f,float x,float z){if(f==null||f.sharedMesh==null)return float.NaN;float best=float.NegativeInfinity;var m=f.transform.localToWorldMatrix;foreach(var v in f.sharedMesh.vertices){var p=m.MultiplyPoint3x4(v);if((p.x-x)*(p.x-x)+(p.z-z)*(p.z-z)<0.006f*0.006f)best=Mathf.Max(best,p.y);}return best;}
            var text=new StringBuilder("DCL_CAVITY_PROBE patient="+(profile.PharaohFit?"pharaoh":"golden")+" columns: x z skin dish floor ceiling loops "+string.Join(" ",ids)+"\n");
            foreach(float u in new[]{-0.6f,0,0.6f})for(int k=0;k<=8;k++)
            {
                float x=u*halfWidth,z=fieldZ+Mathf.Lerp(-halfLength,halfLength,k/8f),d=float.NaN,dd=float.PositiveInfinity;
                foreach(var v in dishV){float e=(v.x-x)*(v.x-x)+(v.z-z)*(v.z-z);if(e<dd){dd=e;d=v.y;}}
                text.Append(x.ToString("F3")+" "+z.ToString("F3")+" "+existing.PatientHeight(x,z).ToString("F3")+" "+d.ToString("F3")+" "+floor(x,z).ToString("F3")+" "+ceiling(x,z).ToString("F3")+" "+Top(bowelLoops?.Host.GetComponent<MeshFilter>(),x,z).ToString("F3"));
                foreach(var id in ids)text.Append(" "+Top(referenceOrgans[id].GetComponent<MeshFilter>(),x,z).ToString("F3"));text.Append("\n");
            }
            // Shallowest organ vertex under the unretracted cut and the retracted window: skin height minus vertex height (negative = through the skin).
            foreach(float half in new[]{F("cut.half_width","m"),halfWidth})
            {
                float least=float.PositiveInfinity;string where="none";
                foreach(var id in ids){var f=referenceOrgans[id].GetComponent<MeshFilter>();var m=f.transform.localToWorldMatrix;foreach(var v in f.sharedMesh.vertices){var p=m.MultiplyPoint3x4(v);if(Mathf.Abs(p.x)>half||Mathf.Abs(p.z-fieldZ)>halfLength)continue;float gap=existing.PatientHeight(p.x,p.z)-p.y;if(gap<least){least=gap;where=id+" "+p.x.ToString("F3")+","+p.z.ToString("F3");}}}
                text.Append("shallowest halfWidth="+half.ToString("F3")+" depth="+least.ToString("F4")+" at "+where+"\n");
            }
            Debug.Log(text.ToString());
            PitchSweep(halfWidth,halfLength,fieldZ);
        }
        // #225 far wall (2026-12-15): the CT block's extra pitch that brings the organ tops to the #178/#237 depth (10-12 mm under the
        // skin) along the whole cut. For each trial pitch (degrees, + raises the cranial end) the organ vertices are turned about the x axis
        // through a pivot: "fit" = profile.FitPivot, "caudal" = the cut's caudal end on the midline 0.011 m under the skin (that point keeps
        // its depth, so the organ line turns onto the skin line instead of also sliding along it), "pitch" = profile.PitchPivot (the extra
        // pitch then adds to ct.fit.<patient>_pitch; its 0 row is the current state). The chosen pitch and pivot come from an offline
        // search over the -surgeryPitchDump data (tools/pharaoh_patient/pitch_search.py). Per band of the cut (8 along z, within
        // the retracted half-width) the shallowest organ gap under the skin is logged, then over the ventral trunk around the cut (|x| <=
        // 0.05 m, 0.08 m beyond each cut end; the skin grid reaches 0.2 m) the shallowest organ gap and the shallowest CT bone gap (ribs, sternum, xiphoid; negative =
        // through the skin). Skin heights come from a 2 mm grid of the patient surface.
        void PitchSweep(float halfWidth,float halfLength,float fieldZ)
        {
            const int bands=8;const float cell=0.002f,margin=0.2f,reach=0.08f,ventral=0.05f;
            float x0=-ventral,z0=fieldZ-halfLength-margin;int nx=Mathf.CeilToInt(2*ventral/cell)+1,nz=Mathf.CeilToInt((2*halfLength+2*margin)/cell)+1;var skin=new float[nx,nz];
            for(int i=0;i<nx;i++)for(int k=0;k<nz;k++)skin[i,k]=existing.PatientHeight(x0+i*cell,z0+k*cell);
            bool Near(float z)=>Mathf.Abs(z-fieldZ)<=halfLength+reach;
            float Look(float x,float z){int i=Mathf.RoundToInt((x-x0)/cell),k=Mathf.RoundToInt((z-z0)/cell);return i<0||k<0||i>=nx||k>=nz?float.NaN:skin[i,k];}
            var organ=new System.Collections.Generic.List<Vector3>();
            void Add(MeshFilter f,System.Collections.Generic.List<Vector3> into){if(f==null||f.sharedMesh==null)return;var m=f.transform.localToWorldMatrix;foreach(var v in f.sharedMesh.vertices)into.Add(m.MultiplyPoint3x4(v));}
            foreach(var id in new[]{"bowel","stomach","liver","kidneys","vein","artery"})Add(referenceOrgans[id].GetComponent<MeshFilter>(),organ);Add(bowelLoops?.Host.GetComponent<MeshFilter>(),organ);
            var bone=new System.Collections.Generic.List<Vector3>();Add(bones!=null?bones.GetComponent<MeshFilter>():null,bone);
            float caudalZ=fieldZ-halfLength;var pivots=new[]{("fit",profile.FitPivot),("caudal",new Vector3(0,existing.PatientHeight(0,caudalZ)-0.011f,caudalZ)),("pitch",profile.PitchPivot)};
            var text=new StringBuilder("DCL_PITCH_SWEEP patient="+(profile.PharaohFit?"pharaoh":"golden")+" pitch="+profile.FitPitch.ToString("F2")+" organVerts="+organ.Count+" boneVerts="+bone.Count+" columns: pivot extraDeg band0(caudal)..band7(cranial) bandMin bandMax ventralOrganMin ventralBoneMin (m)\n");
            foreach(var (name,pivot) in pivots)
            {
                text.Append("pivot "+name+" "+pivot.ToString("F4")+"\n");
                for(float deg=-4;deg<=36.01f;deg+=1)
                {
                    float a=deg*Mathf.Deg2Rad,c=Mathf.Cos(a),s=Mathf.Sin(a);Vector3 Turn(Vector3 p){float dy=p.y-pivot.y,dz=p.z-pivot.z;return new Vector3(p.x,pivot.y+dy*c+dz*s,pivot.z-dy*s+dz*c);}
                    var band=new float[bands];for(int b=0;b<bands;b++)band[b]=float.PositiveInfinity;float organMin=float.PositiveInfinity,boneMin=float.PositiveInfinity;
                    foreach(var v in organ){var p=Turn(v);float h=Look(p.x,p.z);if(!float.IsFinite(h))continue;if(Near(p.z))organMin=Mathf.Min(organMin,h-p.y);
                        if(Mathf.Abs(p.x)>halfWidth||Mathf.Abs(p.z-fieldZ)>halfLength)continue;int k=Mathf.Clamp((int)((p.z-caudalZ)/(2*halfLength)*bands),0,bands-1);band[k]=Mathf.Min(band[k],h-p.y);}
                    foreach(var v in bone){var p=Turn(v);float h=Look(p.x,p.z);if(float.IsFinite(h)&&Near(p.z))boneMin=Mathf.Min(boneMin,h-p.y);}
                    float lo=float.PositiveInfinity,hi=float.NegativeInfinity;foreach(var g in band){lo=Mathf.Min(lo,g);hi=Mathf.Max(hi,g);}
                    text.Append(name+" "+deg.ToString("F0"));foreach(var g in band)text.Append(" "+g.ToString("F4"));text.Append(" "+lo.ToString("F4")+" "+hi.ToString("F4")+" "+organMin.ToString("F4")+" "+boneMin.ToString("F4")+"\n");
                }
            }
            Debug.Log(text.ToString());
            // Raw dump for an offline pitch/pivot search: skin grid, then midline-strip organ and bone vertices (world metres).
            int dump=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryPitchDump");
            if(dump>=0&&dump<Environment.GetCommandLineArgs().Length-1)
            {
                using var w=new System.IO.BinaryWriter(System.IO.File.Create(Environment.GetCommandLineArgs()[dump+1]));
                w.Write(fieldZ);w.Write(halfWidth);w.Write(halfLength);w.Write(x0);w.Write(z0);w.Write(cell);w.Write(nx);w.Write(nz);for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)w.Write(skin[i,k]);
                foreach(var list in new[]{organ,bone}){int n=0;foreach(var v in list)if(Mathf.Abs(v.x)<=ventral)n++;w.Write(n);foreach(var v in list)if(Mathf.Abs(v.x)<=ventral){w.Write(v.x);w.Write(v.y);w.Write(v.z);}}
                Debug.Log("DCL_PITCH_DUMP "+Environment.GetCommandLineArgs()[dump+1]);
            }
        }
    }
}
