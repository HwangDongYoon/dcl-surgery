using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Rendering
{
    // Coat fibres under an active drape lie flat just below its lowest cloth layer. Display only; no coat or cloth mechanics.
    [DisallowMultipleComponent]
    public sealed class DrapeFibreSupport:MonoBehaviour
    {
        const int Resolution=1024; // ponytail: about 1.4 mm texels over the current drape union; raise if fibre tips show at cloth folds
        internal const float Empty=10000;
        // Coat within about Reach of any cloth is not drawn (V59Fibre FlattenUnderDrape): long strands rooted at the fenestration rim otherwise
        // stand over the cloth edge (issue #125 golden 4 cm coat, PR #244 review). The test is one bilinear read of a map mip whose texel is about
        // Reach, so any cloth within 0.5-1.5 such texels lowers the mean below Empty (one read per point instead of a ring of taps).
        const float Reach=0.008f; // ponytail: one margin for every coat; make it a profile key if a coat needs its own
        static readonly int MapId=Shader.PropertyToID("_DrapeFibreMap"),RectId=Shader.PropertyToID("_DrapeFibreRect"),GapId=Shader.PropertyToID("_DrapeFibreGap"),EnabledId=Shader.PropertyToID("_DrapeFibreEnabled"),ReachId=Shader.PropertyToID("_DrapeFibreReach");
        Renderer[] cloth=Array.Empty<Renderer>();Material height;RenderTexture map;CommandBuffer commands;
        internal RenderTexture Map=>map;
        internal Vector4 Rect{get;private set;}
        internal bool Covering{get;private set;}
        internal float Gap{get;private set;}
        public void Configure(Renderer[] drapes,float gapBelowCloth)
        {
            if(drapes==null||drapes.Length==0||!float.IsFinite(gapBelowCloth)||gapBelowCloth<=0)throw new ArgumentException("Invalid drape fibre support");
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryDrapeFibreOff")>=0){enabled=false;return;}
            var shader=Resources.Load<Shader>("DrapeFibre/DrapeFibreHeight");if(!shader||!shader.isSupported)throw new InvalidOperationException("Drape fibre height shader missing");
            cloth=(Renderer[])drapes.Clone();height=new Material(shader);Gap=gapBelowCloth;
            map=new RenderTexture(Resolution,Resolution,0,RenderTextureFormat.RHalf){name="Drape fibre height",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,useMipMap=true,autoGenerateMips=false};map.Create();
            commands=new CommandBuffer{name="Drape fibre height"};
            // Drapes are built visible and hidden later; LateUpdate maps the state each frame renders.
            Shader.SetGlobalTexture(MapId,map);Shader.SetGlobalFloat(GapId,gapBelowCloth);Shader.SetGlobalFloat(EnabledId,0);
        }
        void LateUpdate(){if(map)Refresh();}
        internal void Refresh()
        {
            var union=new Bounds();bool any=false;
            foreach(var r in cloth)if(r&&r.enabled&&r.gameObject.activeInHierarchy){if(any)union.Encapsulate(r.bounds);else{union=r.bounds;any=true;}}
            Covering=any;Shader.SetGlobalFloat(EnabledId,any?1:0);if(!any)return;
            union.Expand(new Vector3(2*Reach,0,2*Reach));float minX=union.min.x,minZ=union.min.z,sizeX=Mathf.Max(union.size.x,1e-4f),sizeZ=Mathf.Max(union.size.z,1e-4f);
            Rect=new Vector4(minX,minZ,1/sizeX,1/sizeZ);Shader.SetGlobalVector(RectId,Rect);Shader.SetGlobalFloat(ReachId,Mathf.Max(0,Mathf.Log(Reach*Resolution/Mathf.Max(sizeX,sizeZ),2)));
            // Top-down orthographic map: clip x/y come from world x/z, depth is unused.
            var projection=new Matrix4x4(new Vector4(2/sizeX,0,0,0),Vector4.zero,new Vector4(0,2/sizeZ,0,0),new Vector4(-1-2*minX/sizeX,-1-2*minZ/sizeZ,0.5f,1));
            commands.Clear();commands.SetRenderTarget(map);commands.ClearRenderTarget(false,true,new Color(Empty,0,0,0));commands.SetViewProjectionMatrices(Matrix4x4.identity,projection);
            foreach(var r in cloth)if(r&&r.enabled&&r.gameObject.activeInHierarchy)commands.DrawRenderer(r,height);
            commands.GenerateMips(map);Graphics.ExecuteCommandBuffer(commands);
        }
        void OnDisable()=>Shader.SetGlobalFloat(EnabledId,0);
        void OnDestroy(){commands?.Release();if(map){map.Release();Free(map);}if(height)Free(height);}
        static void Free(UnityEngine.Object o){if(Application.isPlaying)Destroy(o);else DestroyImmediate(o);}
    }
}
