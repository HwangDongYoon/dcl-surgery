using System;
using System.Linq;
using UnityEngine;

namespace DCL.Rendering
{
    // Relative-intensity directional approximation to an authored layout, not an area-light renderer.
    // Every authored direction, position, fraction and color is supplied by the caller's versioned registry.
    public sealed class SourceDirectionalLayout : IDisposable
    {
        readonly Light[] originals;
        readonly bool[] enabled;
        Light[] owned;
        bool disposed;
        public SourceDirectionalLayout(Transform parent,Light[] replaced,Vector3[] directions,Vector3[] positions,float[] fractions,Color color)
        {
            if(!parent||replaced==null||replaced.Length==0||replaced.Any(x=>!x||x.type!=LightType.Directional))throw new ArgumentException("Valid original directional lights required");
            if(directions==null||positions==null||fractions==null||directions.Length==0||directions.Length!=positions.Length||directions.Length!=fractions.Length)throw new ArgumentException("Layout array lengths differ");
            bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
            if(directions.Any(p=>!Finite(p)||p.sqrMagnitude==0)||positions.Any(p=>!Finite(p))||fractions.Any(x=>!float.IsFinite(x)||x<0)||!Mathf.Approximately(fractions.Sum(),1))throw new ArgumentException("Invalid source layout values");
            if(!Finite(new Vector3(color.r,color.g,color.b))||color.r<0||color.g<0||color.b<0)throw new ArgumentException("Invalid linear source color");
            float total=replaced.Where(x=>x.enabled).Sum(x=>x.intensity);if(!float.IsFinite(total)||total<=0)throw new ArgumentException("Original intensity total invalid");
            originals=replaced.ToArray();enabled=originals.Select(x=>x.enabled).ToArray();owned=new Light[directions.Length];
            try
            {
                for(int i=0;i<owned.Length;i++)
                {
                    var go=new GameObject("Source directional layout "+i);go.transform.SetParent(parent,false);var light=go.AddComponent<Light>();owned[i]=light;light.enabled=false;light.type=LightType.Directional;
                    go.transform.position=positions[i];go.transform.rotation=Quaternion.LookRotation(directions[i].normalized,Vector3.up);light.color=color;light.intensity=total*fractions[i];light.renderMode=LightRenderMode.ForcePixel;
                    light.shadows=originals[0].shadows;light.shadowStrength=originals[0].shadowStrength;light.shadowBias=originals[0].shadowBias;light.shadowNormalBias=originals[0].shadowNormalBias;light.shadowResolution=originals[0].shadowResolution;
                }
                foreach(var light in originals)light.enabled=false;
                foreach(var light in owned)light.enabled=true;
            }
            catch{Dispose();throw;}
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            if(originals!=null)for(int i=0;i<originals.Length;i++)if(originals[i])originals[i].enabled=enabled[i];
            if(owned!=null)foreach(var light in owned)if(light){light.enabled=false;if(Application.isPlaying)UnityEngine.Object.Destroy(light.gameObject);else UnityEngine.Object.DestroyImmediate(light.gameObject);}
            owned=null;
        }
    }
}
