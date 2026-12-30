using UnityEngine;
namespace DCL.Surgery
{
    public sealed class PatientVisualBridge : MonoBehaviour
    {
        public GameObject fur,preparedSkin,drape,incisionEdges,spleenProxy,tumor,vesselPedicles,sutures;
        readonly System.Collections.Generic.List<Material> ownedMaterials=new System.Collections.Generic.List<Material>();
        static void RequireFinite(Vector4 value,string property)
        {for(int i=0;i<4;i++)if(!float.IsFinite(value[i]))throw new System.InvalidOperationException("Nonfinite patient material property: "+property);}
        public bool HasOperativeSurface()
        {
            if(!preparedSkin)return false;
            var renderers=preparedSkin.GetComponentsInChildren<Renderer>(true);if(renderers.Length==0)return false;
            foreach(var renderer in renderers)
            {
                var filter=renderer.GetComponent<MeshFilter>();var mesh=filter?filter.sharedMesh:null;
                if(!(renderer is MeshRenderer)||mesh==null||!mesh.isReadable||mesh.vertexCount==0||TriangleIndexCount(mesh)==0||!mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal)||!mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0))return false;
                var materials=renderer.sharedMaterials;if(materials.Length==0)return false;foreach(var material in materials)if(material==null)return false;
            }
            bool any=false;foreach(var filter in SurfaceFilters()){var mesh=filter.sharedMesh;if(!mesh.isReadable||mesh.vertexCount==0||TriangleIndexCount(mesh)==0||!mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal))return false;any=true;}
            return any;
        }
        // Start-up opt5 (2026-12-23): the counts the former checks read from copied arrays. mesh.triangles held the indices of the triangle
        // submeshes; a normal or uv0 array is either absent (length 0) or one per vertex, so "length == vertexCount" is "attribute present".
        static long TriangleIndexCount(Mesh mesh){long n=0;for(int s=0;s<mesh.subMeshCount;s++)if(mesh.GetTopology(s)==MeshTopology.Triangles)n+=mesh.GetIndexCount(s);return n;}
        // Operative materials are runtime clones. Preserve the asset's mesh, UVs, transforms and maps.
        readonly System.Collections.Generic.List<Renderer> operativeRenderers=new System.Collections.Generic.List<Renderer>();
        // The prepared patch plus every exterior renderer that shares its authored body material: the asset's baked clip patch
        // stops at the operative field centre, so the exterior must take the same cut, prepared-field clip and wound masks.
        System.Collections.Generic.List<Renderer> OperativeRenderers()
        {
            var result=new System.Collections.Generic.List<Renderer>(preparedSkin.GetComponentsInChildren<Renderer>(true));
            var body=new System.Collections.Generic.HashSet<Material>();foreach(var renderer in result)foreach(var material in renderer.sharedMaterials)body.Add(material);
            if(fur)foreach(var renderer in fur.GetComponentsInChildren<MeshRenderer>(true))
            {
                var materials=renderer.sharedMaterials;bool same=materials.Length>0;
                foreach(var material in materials)if(!body.Contains(material))same=false;
                if(same&&!result.Contains(renderer))result.Add(renderer);
            }
            return result;
        }
        public void BindOperativeSkin(Material template,float useAuthoredUV)
        {
            if(!preparedSkin)return;
            operativeRenderers.Clear();operativeRenderers.AddRange(OperativeRenderers());
            var clippedSkin=template.mainTexture;
            foreach(var renderer in operativeRenderers)
            {
                var materials=renderer.sharedMaterials;
                for(int i=0;i<materials.Length;i++)
                {
                    var source=materials[i];var material=new Material(template);ownedMaterials.Add(material);
                    material.SetTexture("_MainTex",source.mainTexture);
                    RequireFinite(new Vector4(source.mainTextureScale.x,source.mainTextureScale.y,source.mainTextureOffset.x,source.mainTextureOffset.y),"_MainTex_ST");
                    material.mainTextureScale=source.mainTextureScale;
                    material.mainTextureOffset=source.mainTextureOffset;
                    if(useAuthoredUV>0.5f&&source.HasProperty("_Color")){RequireFinite(source.color,"_Color");material.color=source.color;}
                    foreach(var property in new[]{"_BumpMap","_MetallicGlossMap"})
                        if(source.HasProperty(property)&&material.HasProperty(property))
                        {
                            var scale=source.GetTextureScale(property);var offset=source.GetTextureOffset(property);RequireFinite(new Vector4(scale.x,scale.y,offset.x,offset.y),property+"_ST");
                            material.SetTexture(property,source.GetTexture(property));
                            material.SetTextureScale(property,source.GetTextureScale(property));
                            material.SetTextureOffset(property,source.GetTextureOffset(property));
                        }
                    foreach(var property in new[]{"_BumpScale","_GlossMapScale","_PreparedByField"})
                        if(source.HasProperty(property)&&material.HasProperty(property)){float value=source.GetFloat(property);RequireFinite(new Vector4(value,0,0,0),property);material.SetFloat(property,value);}
                    if(source.HasProperty("_ClippedTint")&&material.HasProperty("_ClippedTint"))material.SetColor("_ClippedTint",source.GetColor("_ClippedTint"));
                    if(material.HasProperty("_HasAuthoredGlossMap"))material.SetFloat("_HasAuthoredGlossMap",source.HasProperty("_MetallicGlossMap")&&source.GetTexture("_MetallicGlossMap")!=null&&source.IsKeywordEnabled("_METALLICGLOSSMAP")?1:0);
                    material.SetFloat("_UseAuthoredUV",useAuthoredUV);material.SetFloat("_AuthoredField",useAuthoredUV);material.SetTexture("_ClippedSkinTex",clippedSkin);materials[i]=material;
                }
                renderer.sharedMaterials=materials;
            }
        }
        // The asset's clipped patch (PreparedSkin) lies a coat depth below the Exterior, which covers the cranial half of the operative
        // field (2026-11-19 window probe), and its rim ramps up to meet the Exterior, so the wound edge stepped mid-window. Inside the
        // prepared-field ellipse (same weight as PatientCutaway) the patch is raised to the Exterior level; the Exterior and the seam stay
        // where they are, so nothing opens. The step is measured, not set: per grid column the patch interior is fitted with a line over
        // fitBins rows that end fitBins rows before the patch's last row (clear of the rim ramp) and compared with the first Exterior row
        // beyond the patch; each column lifts by its own step (the median is logged). Rim points near the seam rise only by what their ramp has not covered.
        // Runs after the pose on its mesh copies, before the projection.
        public float RecessPreparedField(float fieldZ,Vector2 half,Vector2 fade,float bin,int fitBins)
        {
            if(!preparedSkin||operativeRenderers.Count==0||bin<=0||fitBins<2)return 0;
            float Weight(Vector3 w){float x=w.x,z=w.z-fieldZ;return 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(fade.x,fade.y,x*x/(half.x*half.x)+z*z/(half.y*half.y)));}
            float reachX=half.x*Mathf.Sqrt(fade.y),reachZ=half.y*Mathf.Sqrt(fade.y);
            int nx=Mathf.CeilToInt(2*reachX/bin),nz=Mathf.CeilToInt(2*reachZ/bin);
            var patch=new System.Collections.Generic.HashSet<Renderer>(preparedSkin.GetComponentsInChildren<Renderer>(true));
            var top=new float[2,nx,nz];for(int k=0;k<2;k++)for(int a=0;a<nx;a++)for(int b=0;b<nz;b++)top[k,a,b]=float.NegativeInfinity;
            var parts=new System.Collections.Generic.List<(MeshFilter filter,bool isPatch,Vector3[] world,Vector3[] normal)>();
            foreach(var renderer in operativeRenderers)
            {
                var filter=renderer.GetComponent<MeshFilter>();if(!filter||!filter.sharedMesh)continue;
                var m=filter.transform.localToWorldMatrix;var v=filter.sharedMesh.vertices;var n=filter.sharedMesh.normals;if(n.Length!=v.Length)continue;
                var world=new Vector3[v.Length];var normal=new Vector3[v.Length];bool isPatch=patch.Contains(renderer);
                for(int i=0;i<v.Length;i++)
                {
                    world[i]=m.MultiplyPoint3x4(v[i]);normal[i]=m.MultiplyVector(n[i]).normalized;
                    if(normal[i].y<=0||Weight(world[i])<=0)continue;
                    int a=Mathf.FloorToInt((world[i].x+reachX)/bin),b=Mathf.FloorToInt((world[i].z-fieldZ+reachZ)/bin);
                    if(a<0||a>=nx||b<0||b>=nz)continue;int k=isPatch?0:1;top[k,a,b]=Mathf.Max(top[k,a,b],world[i].y);
                }
                parts.Add((filter,isPatch,world,normal));
            }
            float Z(int b)=>(b+0.5f)*bin-reachZ+fieldZ;
            var last=new int[nx];var slope=new float[nx];var intercept=new float[nx];var columnStep=new float[nx];var fitted=new bool[nx];var steps=new System.Collections.Generic.List<float>();
            for(int a=0;a<nx;a++)
            {
                last[a]=-1;for(int b=0;b<nz;b++)if(!float.IsInfinity(top[0,a,b]))last[a]=b;
                int edge=last[a];if(edge<2*fitBins||edge+1>=nz||float.IsInfinity(top[1,a,edge+1]))continue;
                float sz=0,sy=0,szz=0,szy=0;int count=0;
                for(int b=edge-2*fitBins;b<edge-fitBins;b++){if(float.IsInfinity(top[0,a,b]))continue;float z=Z(b),y=top[0,a,b];sz+=z;sy+=y;szz+=z*z;szy+=z*y;count++;}
                if(count<2)continue;float den=count*szz-sz*sz;if(Mathf.Abs(den)<1e-12f)continue;
                slope[a]=(count*szy-sz*sy)/den;intercept[a]=(sy-slope[a]*sz)/count;
                float step=top[1,a,edge+1]-(intercept[a]+slope[a]*Z(edge+1));if(step<=0)continue;
                fitted[a]=true;columnStep[a]=step;steps.Add(step);
            }
            if(steps.Count==0){Debug.LogWarning("DCL_V59_FIELD_RECESS no patch edge with Exterior beyond it; surface unchanged");return 0;}
            steps.Sort();float depth=steps[steps.Count/2];
            // Columns without their own fit (no Exterior row beyond the patch there) borrow the nearest fitted column's line and edge.
            var source=new int[nx];
            for(int a=0;a<nx;a++){source[a]=-1;for(int r=0;r<nx&&source[a]<0;r++){if(a-r>=0&&fitted[a-r])source[a]=a-r;else if(a+r<nx&&fitted[a+r])source[a]=a+r;}}
            // Seam weld: the lift fades to zero over the rim width (the fitBins rows kept out of the fit) towards the patch's open mesh edge,
            // so the welded seam points never move and the seam cannot open.
            float rim=fitBins*bin;var edgeCells=new System.Collections.Generic.Dictionary<long,System.Collections.Generic.List<Vector2>>(MixedKey.Instance);
            long Cell(Vector2 q)=>((long)Mathf.FloorToInt(q.x/rim)<<32)^(uint)Mathf.FloorToInt(q.y/rim);
            foreach(var (filter,isPatch,world,normal) in parts)
            {
                if(!isPatch)continue;var triangles=filter.sharedMesh.triangles;
                var weld=new System.Collections.Generic.Dictionary<Vector3Int,int>(MixedKey.Instance);var id=new int[world.Length];
                for(int i=0;i<world.Length;i++){var key=Vector3Int.RoundToInt(world[i]/1e-5f);if(!weld.TryGetValue(key,out id[i])){id[i]=i;weld[key]=i;}}
                var edges=new System.Collections.Generic.Dictionary<long,int>(MixedKey.Instance);
                for(int t=0;t<triangles.Length;t+=3)for(int e=0;e<3;e++){int a=id[triangles[t+e]],b=id[triangles[t+(e+1)%3]];long key=a<b?((long)a<<32)|(uint)b:((long)b<<32)|(uint)a;edges[key]=edges.TryGetValue(key,out int n)?n+1:1;}
                foreach(var pair in edges)if(pair.Value==1)foreach(int k in new[]{(int)(pair.Key>>32),(int)(pair.Key&0xffffffff)})
                {var q=new Vector2(world[k].x,world[k].z);long c=Cell(q);if(!edgeCells.TryGetValue(c,out var list))edgeCells[c]=list=new System.Collections.Generic.List<Vector2>();list.Add(q);}
            }
            float EdgeDistance(Vector3 p)
            {
                var q=new Vector2(p.x,p.z);int cx=Mathf.FloorToInt(q.x/rim),cz=Mathf.FloorToInt(q.y/rim);float best=rim;
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++)if(edgeCells.TryGetValue(((long)(cx+dx)<<32)^(uint)(cz+dz),out var list))foreach(var e in list)best=Mathf.Min(best,Vector2.Distance(q,e));
                return best;
            }
            foreach(var (filter,isPatch,world,normal) in parts)
            {
                if(!isPatch)continue;
                var mesh=filter.sharedMesh;var v=mesh.vertices;var inverse=filter.transform.worldToLocalMatrix;bool changed=false;
                for(int i=0;i<v.Length;i++)
                {
                    float w=Weight(world[i]);if(w<=0||normal[i].y<=0)continue;
                    int a=Mathf.FloorToInt((world[i].x+reachX)/bin),b=Mathf.FloorToInt((world[i].z-fieldZ+reachZ)/bin);int c=a>=0&&a<nx?source[a]:-1;if(c<0)continue;
                    float ramp=b>=last[c]-2*fitBins?Mathf.Max(0,world[i].y-(intercept[c]+slope[c]*world[i].z)):0;
                    // Each column rises by its own measured step less the rim's existing rise, and not at all on the open edge.
                    float lift=Mathf.Max(0,columnStep[c]-ramp)*w*Mathf.SmoothStep(0,1,EdgeDistance(world[i])/rim);
                    if(lift>0){v[i]+=inverse.MultiplyVector(Vector3.up*lift);changed=true;}
                }
                if(changed){mesh.vertices=v;mesh.RecalculateBounds();}
            }
            Debug.Log("DCL_V59_FIELD_RECESS lift="+depth.ToString("F4")+" columns="+steps.Count+"/"+nx);
            return depth;
        }
        // Startup (2026-12-12): the default hashes of the edge keys (long: low ^ high word, i.e. a ^ b of two nearby vertex ids) and of
        // Vector3Int collide heavily, so the recess took ~6 s. A mixed hash changes only bucket placement: lookups, insertion-order
        // enumeration and so the result are unchanged.
        sealed class MixedKey:System.Collections.Generic.IEqualityComparer<long>,System.Collections.Generic.IEqualityComparer<Vector3Int>
        {
            internal static readonly MixedKey Instance=new MixedKey();
            static int Mix(ulong k){k^=k>>33;k*=0xff51afd7ed558ccdUL;k^=k>>33;return (int)k^(int)(k>>32);}
            public bool Equals(long a,long b)=>a==b;
            public int GetHashCode(long k)=>Mix((ulong)k);
            public bool Equals(Vector3Int a,Vector3Int b)=>a==b;
            public int GetHashCode(Vector3Int v)=>Mix((ulong)(uint)v.x*0x9e3779b97f4a7c15UL^(ulong)(uint)v.y*0xc2b2ae3d27d4eb4fUL^(ulong)(uint)v.z);
        }
        public System.Collections.Generic.IEnumerable<MeshFilter> SurfaceFilters()
        {
            // Only the patient exterior can supply the surgical height and suture surface.
            var seen=new System.Collections.Generic.HashSet<MeshFilter>();
            foreach(var root in new[]{fur,preparedSkin})
                if(root)foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    if(filter.sharedMesh!=null&&filter.sharedMesh.name!="Fur"&&seen.Add(filter))yield return filter;
        }
        public void ApplySurface(Material state)
        {
            if(!preparedSkin)return;
            foreach(var renderer in operativeRenderers)
            foreach(var material in renderer.sharedMaterials){material.SetFloat("_Open",state.GetFloat("_Open"));material.SetFloat("_Lining",state.GetFloat("_Lining"));material.SetFloat("_Prepared",state.GetFloat("_Prepared"));material.SetFloat("_DriedPrep",state.GetFloat("_DriedPrep"));material.SetVector("_ClipA",state.GetVector("_ClipA"));material.SetVector("_ClipB",state.GetVector("_ClipB"));}
        }
        public void Apply(int stage,int count,int total,bool home,bool anatomy,bool complete)
        {if(fur)fur.SetActive(!anatomy||home||complete);if(preparedSkin)preparedSkin.SetActive(!anatomy||home||complete);if(drape)drape.SetActive(!home&&(stage>4||stage==4&&count==total));if(incisionEdges)incisionEdges.SetActive(!home&&(stage>5||stage==5&&count>0)&&stage<13);if(spleenProxy)spleenProxy.SetActive(!home&&(stage>6||stage==6&&count>=2)&&stage<10);if(tumor)tumor.SetActive(!home&&(stage>6||stage==6&&count>=2)&&stage<10);if(vesselPedicles)vesselPedicles.SetActive(!home&&stage>=7&&stage<10);if(sutures)sutures.SetActive(complete||(!home&&stage>=11));}
        // Optional finished assets can bind the same continuous mask without using point-count scenes.
        public void ApplyMask(Texture incision,Texture preparation)
        {foreach(var renderer in GetComponentsInChildren<Renderer>(true)){var materials=renderer.sharedMaterials;bool changed=false;for(int i=0;i<materials.Length;i++){var material=materials[i];if(material==null||!material.HasProperty("_IncisionMask")&&!material.HasProperty("_SweptPrep"))continue;if(!ownedMaterials.Contains(material)){material=new Material(material);ownedMaterials.Add(material);materials[i]=material;changed=true;}if(material.HasProperty("_IncisionMask"))material.SetTexture("_IncisionMask",incision);if(material.HasProperty("_SweptPrep"))material.SetTexture("_SweptPrep",preparation);}if(changed)renderer.sharedMaterials=materials;}}
        internal void DisposeMaterials(){foreach(var material in ownedMaterials)if(material!=null){if(Application.isPlaying)Destroy(material);else DestroyImmediate(material);}ownedMaterials.Clear();}
        void OnDestroy()=>DisposeMaterials();
    }
}
