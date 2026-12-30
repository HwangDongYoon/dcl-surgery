using System;
using System.Collections;
using System.Linq;
using System.Text;
using UnityEngine;

namespace DCL.Surgery
{
    // Review-only probe, inactive unless -surgeryWindowProbe is given. For a grid over the operative field it logs which patient
    // exterior renderer is topmost (first letter of its name, '.' for none), so a V59 build shows whether the prepared skin or the
    // non-operative exterior covers the drape window. Reads the posed mesh copies; changes nothing.
    sealed class PatientWindowProbe:MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryWindowProbe")<0)return;
            var host=new GameObject("Patient window probe");DontDestroyOnLoad(host);host.AddComponent<PatientWindowProbe>();
        }
        IEnumerator Start()
        {
            for(int i=0;i<90;i++)yield return null;
            var world=FindAnyObjectByType<SurgeryWorld>();
            var bridge=FindAnyObjectByType<PatientVisualBridge>();
            if(!world||!bridge){Debug.Log("DCL_WINDOW_PROBE no V59 patient");yield break;}
            var existing=typeof(SurgeryWorld).GetField("existing",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)?.GetValue(world);
            float fieldZ=existing==null?0:(float)existing.GetType().GetProperty("FieldZ").GetValue(existing);
            var filters=bridge.SurfaceFilters().Where(f=>f.GetComponent<Renderer>()&&f.GetComponent<Renderer>().enabled).ToArray();
            const int nx=24,nz=40;const float hx=0.12f,hz=0.25f;
            var top=new float[nx,nz];var who=new char[nx,nz];var topP=new float[nx,nz];var topE=new float[nx,nz];
            for(int a=0;a<nx;a++)for(int b=0;b<nz;b++){top[a,b]=topP[a,b]=topE[a,b]=float.NegativeInfinity;who[a,b]='.';}
            foreach(var f in filters)
            {
                var mesh=f.sharedMesh;var v=mesh.vertices;var m=f.transform.localToWorldMatrix;
                char tag=f.name.StartsWith("Prepared")?'P':f.name.StartsWith("Exterior")?'E':'o';
                for(int i=0;i<v.Length;i++)
                {
                    var p=m.MultiplyPoint3x4(v[i]);
                    int a=Mathf.FloorToInt((p.x+hx)/(2*hx)*nx),b=Mathf.FloorToInt((p.z-fieldZ+hz)/(2*hz)*nz);
                    if(a<0||a>=nx||b<0||b>=nz)continue;
                    if(tag=='P')topP[a,b]=Mathf.Max(topP[a,b],p.y);else if(tag=='E')topE[a,b]=Mathf.Max(topE[a,b],p.y);
                    if(p.y<=top[a,b])continue;
                    top[a,b]=p.y;who[a,b]=tag;
                }
            }
            var text=new StringBuilder("DCL_WINDOW_PROBE fieldZ="+fieldZ.ToString("F3")+" rows=z from -"+hz+" to +"+hz+" m, cols=x from -"+hx+" to +"+hx+" m; P prepared, E exterior\n");
            for(int b=0;b<nz;b++){for(int a=0;a<nx;a++)text.Append(who[a,b]);text.Append(' ').Append(((b+0.5f)/nz*2*hz-hz).ToString("F3")).Append('\n');}
            // Midline columns: highest prepared and exterior vertex per row (world y in m), to size the seam step.
            text.Append("DCL_WINDOW_PROBE_HEIGHTS row z, prepared y, exterior y (m), columns x=-0.01..+0.01\n");
            for(int b=0;b<nz;b++){float py=float.NegativeInfinity,ey=float.NegativeInfinity;for(int a=nx/2-1;a<=nx/2;a++){py=Mathf.Max(py,topP[a,b]);ey=Mathf.Max(ey,topE[a,b]);}
                text.Append(((b+0.5f)/nz*2*hz-hz).ToString("F3")).Append(' ').Append(float.IsInfinity(py)?"-":py.ToString("F4")).Append(' ').Append(float.IsInfinity(ey)?"-":ey.ToString("F4")).Append('\n');}
            Debug.Log(text.ToString());
        }
    }
}
