using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace DCL.Surgery
{
    // Pharaoh Hound exterior (issue #178), built at run time from Resources/PatientVisualsPharaoh, as the CT meshes are.
    // Source: original parameterised Blender work (~/dcl-iso/pharaoh, real.py + export_unity.py) on the MIT musculoskeletal-dog skin; see
    // PatientVisualsPharaoh/export.json for hashes, pose, shape and coat inputs. Files are in the patient-local Unity frame (metres, +Y ventral, +Z cranial).
    // skin.bytes / eyes.bytes: int nv, int ni, nv x (pos3, normal3, uv2) float, ni int. fibres.bytes: int strands, int points, strands x points x pos3,
    // strands x rgb3, points x radius (m). The coat is drawn by DCL/V59SourceFibre as camera-facing ribbons; every coat mesh is named "Fur" so the
    // bridge does not treat it as skin (PatientVisualBridge.SurfaceFilters).
    public static class PharaohPatient
    {
        public const string RootName="ExteriorPatient";
        static string Folder=>PatientChoice.Folder;  // issue #125: the golden is exported the same way into PatientVisualsGolden
        const int ChunkVertices=1<<20;
        public static GameObject BuildTemplate(Material skinTemplate,float fibreRoughness,float eyeSmoothness,Color clippedTint,Transform parent)
        {
            var root=new GameObject(RootName);root.SetActive(false);root.transform.SetParent(parent,false);
            var exterior=new GameObject("Exterior");exterior.transform.SetParent(root.transform,false);
            var prepared=new GameObject("PreparedSkin");prepared.transform.SetParent(root.transform,false);
            var body=new Material(skinTemplate){name="PharaohBody",mainTexture=Texture("skin_albedo")};body.color=Color.white;body.SetFloat("_PreparedByField",1);body.SetColor("_ClippedTint",clippedTint);
            Part(prepared.transform,"PreparedSkin-0",Surface("skin","PreparedSkin-0"),body);
            // Eyes are not skin: their mesh takes the excluded name so they stay out of the height projection and the suture surface.
            // The skin shader reads a material's own picture only with _UseAuthoredUV, which PatientVisualBridge sets on skin alone: without it the
            // eye was drawn in the pale coat pattern (2026-12-25). _PreparedByField keeps the prepared skin's wet look inside the field.
            var eye=new Material(skinTemplate){name="PharaohEye",mainTexture=Texture("eye_albedo")};eye.color=Color.white;
            eye.SetFloat("_UseAuthoredUV",1);eye.SetFloat("_AuthoredField",1);eye.SetFloat("_PreparedByField",1);
            eye.SetTexture("_MetallicGlossMap",Texture("eye_gloss"));eye.SetFloat("_HasAuthoredGlossMap",1);eye.SetFloat("_GlossMapScale",eyeSmoothness);
            Part(exterior.transform,"Eyes",Surface("eyes","Fur"),eye);
            var fibre=Resources.Load<Material>(Folder+"Fibre");if(fibre==null)throw new InvalidDataException("Pharaoh fibre material missing");
            int chunk=0;var coat=new Coat();foreach(var mesh in Fibres(fibreRoughness,coat:coat))Part(exterior.transform,"Coat-"+chunk++,mesh,fibre);
            var bridge=root.AddComponent<PatientVisualBridge>();bridge.fur=exterior;bridge.preparedSkin=prepared;
            var sync=root.AddComponent<PatientFibreWoundSync>();sync.roots=coat.roots.ToArray();sync.segment=coat.segment;
            return root;
        }
        // Ultrasound guide poses (user 2026-12-12): Poses/<name>/skin.bytes and fibres.bytes hold the same skin and coat with only the limbs
        // moved (same vertex order and strand count as the tied export). The guide swaps these meshes in and puts the tied ones back.
        public static bool HasPose(string pose){var a=Resources.Load<TextAsset>(Folder+"Poses/"+pose+"/skin");bool found=a!=null;if(found)Resources.UnloadAsset(a);return found;}
        // Skin first, then the coat chunks: the order of PoseFilters.
        public static System.Collections.Generic.List<Mesh> PoseMeshes(string pose,float fibreRoughness){var list=new System.Collections.Generic.List<Mesh>{Surface("Poses/"+pose+"/skin","PreparedSkin-0")};list.AddRange(Fibres(fibreRoughness,"Poses/"+pose+"/fibres"));return list;}
        public static System.Collections.Generic.List<MeshFilter> PoseFilters(GameObject root)
        {
            var list=new System.Collections.Generic.List<MeshFilter>{root.transform.Find("PreparedSkin/PreparedSkin-0").GetComponent<MeshFilter>()};
            for(int k=0;;k++){var coat=root.transform.Find("Exterior/Coat-"+k);if(coat==null)break;list.Add(coat.GetComponent<MeshFilter>());}
            return list;
        }
        // eyes.bytes is exported once, for the tied pose, while the Pharaoh's ultrasound exports stand the whole patient 4.7 mm lower (each export
        // sets its own lowest point on the table). The eyes follow the skin nearest to the middle between them; with the tied skin back that is zero.
        public static void SeatEyes(GameObject root,Mesh tied)
        {
            var eyes=root.transform.Find("Exterior/Eyes");Vector3 middle=eyes.GetComponent<MeshFilter>().sharedMesh.bounds.center;
            var from=tied.vertices;int best=0;for(int i=1;i<from.Length;i++)if((from[i]-middle).sqrMagnitude<(from[best]-middle).sqrMagnitude)best=i;
            eyes.localPosition=PoseFilters(root)[0].sharedMesh.vertices[best]-from[best];
        }
        // Tip of the nose for the leather of the skin shader: the point of the tied skin farthest toward the head, near the middle. The posed meshes keep the order of the points.
        public static void MarkNose(GameObject root,Mesh tied,float reach,Vector4 form)
        {
            var from=tied.vertices;int tip=0;float far=float.NegativeInfinity;for(int i=0;i<from.Length;i++)if(Mathf.Abs(from[i].x)<0.03f&&from[i].z>far){far=from[i].z;tip=i;}
            var skin=PoseFilters(root)[0];var at=skin.transform.TransformPoint(skin.sharedMesh==tied?from[tip]:skin.sharedMesh.vertices[tip]);
            Shader.SetGlobalVector("_DCLNoseAt",new Vector4(at.x,at.y,at.z,reach));Shader.SetGlobalVector("_DCLNoseForm",form);
        }
        // Limb tie anchors (ties.json, export_unity.ties) for LimbTies, in patient-local metres like the skin.
        [Serializable] class TieFile{public TieEntry[] ties;}
        [Serializable] class TieEntry{public string name;public float[] centre,axis,ring;public float radius;public bool fore;}
        public static LimbPoseSolver.Tie[] Ties()
        {
            var a=Resources.Load<TextAsset>(Folder+"ties");if(a==null)throw new InvalidDataException("Pharaoh ties missing");
            var file=JsonUtility.FromJson<TieFile>(a.text);if(file?.ties==null||file.ties.Length!=4)throw new InvalidDataException("Pharaoh ties need 4 limbs");
            var result=new LimbPoseSolver.Tie[4];
            for(int i=0;i<4;i++)
            {
                var e=file.ties[i];if(e.centre==null||e.centre.Length!=3||e.axis==null||e.axis.Length!=3||!(e.radius>0))throw new InvalidDataException("Pharaoh tie malformed: "+e.name);
                result[i]=new LimbPoseSolver.Tie{name=e.name,centre=new Vector3(e.centre[0],e.centre[1],e.centre[2]),axis=new Vector3(e.axis[0],e.axis[1],e.axis[2]).normalized,radius=e.radius,fore=e.fore,ring=Points(e.ring,e.name)};
            }
            return result;
        }
        // Outline of the limb under the two wraps of a tie: x, y, z of each point; a file without one gives null (round ties).
        static Vector3[] Points(float[] a,string name)
        {
            if(a==null||a.Length==0)return null;if(a.Length%3!=0)throw new InvalidDataException("Pharaoh tie outline malformed: "+name);
            var p=new Vector3[a.Length/3];for(int i=0;i<p.Length;i++){p[i]=new Vector3(a[3*i],a[3*i+1],a[3*i+2]);if(!float.IsFinite(p[i].sqrMagnitude))throw new InvalidDataException("Pharaoh tie outline malformed: "+name);}
            return p;
        }
        static Texture2D Texture(string name){var t=Resources.Load<Texture2D>(Folder+name);if(t==null)throw new InvalidDataException("Pharaoh texture missing: "+name);return t;}
        static void Part(Transform parent,string name,Mesh mesh,Material material)
        {var g=new GameObject(name);g.transform.SetParent(parent,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;var r=g.AddComponent<MeshRenderer>();r.sharedMaterial=material;}
        static byte[] Bytes(string name){var a=Resources.Load<TextAsset>(Folder+name);if(a==null)throw new InvalidDataException("Pharaoh mesh missing: "+name);return a.bytes;}
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct SurfaceRecord{public Vector3 p,n;public Vector2 uv;}
        static Mesh Surface(string file,string meshName)
        {
            var data=Bytes(file);
            using var r=new BinaryReader(new MemoryStream(data));int nv=r.ReadInt32(),ni=r.ReadInt32();
            if(nv<=0||ni<=0||ni%3!=0||data.Length!=8L+nv*32L+ni*4L)throw new InvalidDataException("Pharaoh mesh dimensions: "+file);
            // Start-up opt3: the interleaved records (position, normal, uv) are read in one copy and split.
            var records=new SurfaceRecord[nv];StartupCache.ReadInto(r,records);var p=new Vector3[nv];var n=new Vector3[nv];var uv=new Vector2[nv];
            for(int i=0;i<nv;i++){p[i]=records[i].p;n[i]=records[i].n;uv[i]=records[i].uv;}
            var t=new int[ni];StartupCache.ReadInto(r,t);for(int i=0;i<ni;i++){if((uint)t[i]>=(uint)nv)throw new InvalidDataException("Pharaoh mesh index: "+file);}
            var m=new Mesh{name=meshName,indexFormat=IndexFormat.UInt32};m.vertices=p;m.normals=n;m.uv=uv;m.triangles=t;m.RecalculateBounds();return m;
        }
        // What the coat shader needs besides the meshes: strand roots and longest strand segment (m).
        sealed class Coat{public readonly System.Collections.Generic.List<Vector4> roots=new System.Collections.Generic.List<Vector4>();public float segment;}
        // Ribbon layout of the V59 coat (V59Fibre.shader): each strand point twice (side -1/+1 in uv0.x), uv0.y = root-to-tip parameter,
        // normal = unit direction along the strand, colour = albedo + roughness in alpha, uv1 = (radius m, root id).
        static System.Collections.Generic.IEnumerable<Mesh> Fibres(float roughness,string file="fibres",Coat coat=null)
        {
            var data=Bytes(file);
            int strands=BitConverter.ToInt32(data,0),points=BitConverter.ToInt32(data,4);
            if(strands<=0||points<2||data.Length!=8L+strands*points*12L+strands*12L+points*4L)throw new InvalidDataException("Pharaoh fibre dimensions");
            var f=new float[(data.Length-8)/4];Buffer.BlockCopy(data,8,f,0,data.Length-8);
            int colours=strands*points*3,radii=colours+strands*3;
            int perChunk=Math.Max(1,ChunkVertices/(2*points));
            for(int first=0;first<strands;first+=perChunk)
            {
                int count=Math.Min(perChunk,strands-first),nv=count*points*2;
                var pos=new Vector3[nv];var along=new Vector3[nv];var col=new Color[nv];var uv0=new Vector2[nv];var uv1=new Vector2[nv];var tri=new int[count*(points-1)*6];int ti=0;
                for(int s=0;s<count;s++)
                {
                    int strand=first+s,b=strand*points*3;coat?.roots.Add(new Vector4(f[b],f[b+1],f[b+2],1));var c=new Color(f[colours+strand*3],f[colours+strand*3+1],f[colours+strand*3+2],roughness);
                    for(int k=0;k<points;k++)
                    {
                        var q=new Vector3(f[b+k*3],f[b+k*3+1],f[b+k*3+2]);int k0=Math.Min(k,points-2);
                        var d=new Vector3(f[b+k0*3+3]-f[b+k0*3],f[b+k0*3+4]-f[b+k0*3+1],f[b+k0*3+5]-f[b+k0*3+2]);if(coat!=null)coat.segment=Mathf.Max(coat.segment,d.magnitude);d.Normalize();
                        float t=k/(float)(points-1);int v=(s*points+k)*2;
                        for(int side=0;side<2;side++){pos[v+side]=q;along[v+side]=d;col[v+side]=c;uv0[v+side]=new Vector2(side==0?-1:1,t);uv1[v+side]=new Vector2(f[radii+k],strand);}
                        if(k<points-1){tri[ti++]=v;tri[ti++]=v+2;tri[ti++]=v+1;tri[ti++]=v+1;tri[ti++]=v+2;tri[ti++]=v+3;}
                    }
                }
                var m=new Mesh{name="Fur",indexFormat=IndexFormat.UInt32};m.vertices=pos;m.normals=along;m.colors=col;m.SetUVs(0,uv0);m.SetUVs(1,uv1);m.triangles=tri;m.RecalculateBounds();
                yield return m;
            }
        }
    }
    // The V59 coat gets its incision, closure and prepared-field state from PatientFibreMotion, which is bound to the V59 roots. This copies the
    // same state from the operative skin to any other patient's coat each frame, without root motion.
    // The shader still declares the root buffers; D3D12 skips a draw whose structured buffer is unbound ("requires a buffer (SRV) _RootDelta",
    // Windows PR #184 review: the Pharaoh coat never drew on Windows), while Metal tolerates it. So each coat renderer gets one zero element in
    // the motion buffers, which the shader never reads with _RootMotionEnabled 0. _RootPivot holds the strand roots in the coat's own space, by
    // strand id: the shader hides whole strands rooted under a drape (_RootCount strands).
    [DisallowMultipleComponent] public sealed class PatientFibreWoundSync:MonoBehaviour
    {
        static readonly string[] motionBuffers={"_RootDelta","_RootRotation"};
        [HideInInspector] public Vector4[] roots;[HideInInspector] public float segment; // V59Fibre.shader _CoatSegment
        MeshRenderer[] fibres;Material wound;MaterialPropertyBlock block;GraphicsBuffer noRoots,rootPoints;internal GraphicsBuffer RootPoints=>rootPoints;
        void LateUpdate()
        {
            if(fibres==null)
            {
                if(!SystemInfo.supportsComputeShaders){enabled=false;return;}  // -nographics players: no structured buffers (issue #125: the golden default self-test hit this)
                var bridge=GetComponent<PatientVisualBridge>();var skin=bridge&&bridge.preparedSkin?bridge.preparedSkin.GetComponentInChildren<MeshRenderer>(true):null;if(!skin)return;
                wound=skin.sharedMaterial;block=new MaterialPropertyBlock();
                fibres=Array.FindAll(GetComponentsInChildren<MeshRenderer>(true),r=>r.sharedMaterial&&r.sharedMaterial.shader.name=="DCL/V59SourceFibre");foreach(var r in fibres)CoatPass.Coat(r);
                noRoots=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,16);noRoots.SetData(new[]{Vector4.zero});
                MarkUnderside();rootPoints=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,roots.Length),16);if(roots.Length>0)rootPoints.SetData(roots);
            }
            bool woundState=wound!=null&&wound.HasProperty("_CutLimits");
            foreach(var r in fibres)
            {
                r.GetPropertyBlock(block);foreach(var name in motionBuffers)block.SetBuffer(name,noRoots);block.SetBuffer("_RootPivot",rootPoints);block.SetFloat("_RootMotionEnabled",0);block.SetInt("_RootCount",roots.Length);block.SetFloat("_CoatSegment",segment);
                if(woundState)PatientFibreMotion.CopyWound(wound,block);r.SetPropertyBlock(block);
            }
        }
        // Roots on the underside of the lying patient get w 0: more than Under_m below the highest root of their Cell_m column. Once the drape is laid
        // (DrapeFibreCull) the skin above hides them in the window from every side; the cloth hides the rest.
        const float Cell_m=0.01f,Under_m=0.03f;
        void MarkUnderside()
        {
            var up=transform.InverseTransformDirection(Vector3.up);var top=new System.Collections.Generic.Dictionary<Vector2Int,float>();
            Vector2Int Cell(Vector3 p)=>new Vector2Int(Mathf.FloorToInt(p.x/Cell_m),Mathf.FloorToInt(p.z/Cell_m));
            if(up.y<0.999f)return; // not lying as modelled: leave every root
            foreach(var r in roots){var c=Cell(r);if(!top.TryGetValue(c,out float y)||r.y>y)top[c]=r.y;}
            for(int i=0;i<roots.Length;i++)if(roots[i].y<top[Cell(roots[i])]-Under_m)roots[i].w=0;
        }
        void OnDestroy(){noRoots?.Release();rootPoints?.Release();noRoots=rootPoints=null;}
    }
}
