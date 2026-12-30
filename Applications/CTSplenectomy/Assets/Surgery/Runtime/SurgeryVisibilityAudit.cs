using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;

namespace DCL.Surgery
{
    // Passive, opt-in evidence only. Eligibility/projection never proves pixel visibility.
    internal sealed class SurgeryVisibilityAudit : IDisposable
    {
        internal static readonly string[] Labels={"resume9complete","next10-operative","public-overview","public-detail"};
        readonly Camera camera;
        readonly Func<RequestState> readRequest;
        readonly Func<Snapshot> readRender;
        readonly string output,key;
        int captured;
        bool stopped,subscribed;
        Record pending;
        ReadFailure readFailure;
        ReadbackInfo readback;
        string baseline,requestedState,preparedSnapshot;
        const int MaxJsonBytes=16*1024*1024,MaxPixels=16*1024*1024,MaxRenderers=2048;

        [Serializable] internal sealed class State
        {
            public int stage,done,required,errors,historyCount;
            public bool home,complete,anatomy;
            public string historySha256;
            public Stage[] stages;
        }
        [Serializable] internal sealed class Stage { public int index;public int[] actions;public bool assisted; }
        [Serializable] internal sealed class Metric
        { public string name,unit,space,reason;public bool available;public string[] values; }
        [Serializable] internal sealed class MaterialInfo
        { public bool available;public string reason,name,shader,id;public int renderQueue;public Metric[] uniforms;public TextureInfo incisionMask; }
        [Serializable] internal sealed class TextureInfo
        {public string id,name,format,rawCpuSha256,reason;public bool available,rawCpuAvailable;public Metric dimensions;}
        [Serializable] internal sealed class RendererInfo
        {
            public string path,role,id;public int layer;public bool activeSelf,activeInHierarchy,enabled;
            public Metric[] geometry;public MaterialInfo[] sharedMaterials;
        }
        [Serializable] internal sealed class CameraInfo
        {
            public string path,id;public int cullingMask,targetDisplay;public bool enabled,active,orthographic;
            public Metric[] geometry;
        }
        [Serializable] internal sealed class RequestState
        {
            public State state;public int worldStage;public int[] worldDone;public bool worldHome,worldComplete,worldAnatomy,spleenSupported,spleenRemoved,existingAvailable;public Metric[] fieldAndSurfaces;
            public CameraInfo camera;public CameraInfo[] otherCameras;
        }
        [Serializable] internal sealed class Snapshot
        {public RequestState requestState;public RendererInfo[] renderers;}
        [Serializable] sealed class Record
        {
            public string label,key,requestUtc,requestMonotonic,preRenderUtc,preRenderMonotonic,renderUtc,renderMonotonic,png,pngSha256,scope;
            public string cameraId;public int requestFrame,preRenderFrame,renderFrame,width,height;public RequestState requestState;public Snapshot snapshot;public ReadbackInfo readback;
        }
        [Serializable] sealed class Run
        {
            public string key,sourceRevision,assemblyPath,assemblyDiskSha256,loadedModuleMvid,utc,monotonic;
            public int pid;public string scope="Exact completed camera framebuffer only; excludes later cameras, GUI and OS presentation. External loaded-assembly/window evidence remains required.";
        }
        [Serializable] sealed class End
        { public string key,status,reason,utc,monotonic,pendingLabel;public int captured;public bool actualVisibilityVerified=false;public ReadFailure readFailure;public ReadbackInfo readback; }
        [Serializable] sealed class ReadbackInfo
        {
            public string key,label,sourceId,cameraTemporaryId,ownedId,outputFormat,resolveUtc,resolveMonotonic,requestUtc,requestMonotonic,completionUtc,completionMonotonic,cleanupError;
            public int resolveCalls,requestCalls,waitCalls,releaseCalls,resolveFrame,requestFrame,completionFrame;
            public bool requestSubmitted,requestDone,requestHasError,cleanupPending,releaseCompleted,destroyScheduled,originalBindingUnchanged;
            public RenderTargetInfo source;
        }
        [Serializable] sealed class ReadFailure
        {
            public string utc,monotonic,cameraId,error;public int frame,requestFrame,preRenderFrame,targetDisplay;
            public bool operandsAvailable,targetTexturePresent,allowDynamicResolution,activeRenderTexturePresent;
            public Metric pixelRect,screen;public RenderTargetInfo targetTexture,activeRenderTexture;
        }
        [Serializable] sealed class RenderTargetInfo
        {public bool present,available;public string name,format,error;public int width,height,samples;}

        SurgeryVisibilityAudit(Camera camera,Func<RequestState> readRequest,Func<Snapshot> readRender,string output,string key)
        {this.camera=camera;this.readRequest=readRequest;this.readRender=readRender;this.output=output;this.key=key;}
        internal static SurgeryVisibilityAudit TryCreate(Camera camera,Func<RequestState> readRequest,Func<Snapshot> readRender,string[] args=null)
        {
            args=args??Environment.GetCommandLineArgs();
            if(Array.IndexOf(args,"-surgeryTrayRenderWitness")<0)return null;
            SurgeryVisibilityAudit audit=null;
            try
            {
                if(Array.FindAll(args,a=>a=="-surgeryTrayRenderWitness").Length!=1)throw new ArgumentException("Duplicate opt-in flag");
                string key=Argument(args,"-surgeryTrayWitnessKey"),dir=Argument(args,"-surgeryTrayWitnessOutput"),source=Argument(args,"-surgeryTrayWitnessSource");
                if(!Guid.TryParseExact(key,"N",out _))throw new ArgumentException("Fresh UUID key in N format required");
                if(source.Length!=40||!Array.TrueForAll(source.ToCharArray(),Uri.IsHexDigit))throw new ArgumentException("Full source revision required");
                if(!Path.IsPathRooted(dir)||Directory.Exists(dir)||File.Exists(dir))throw new IOException("Fresh absolute output directory required");
                if(camera==null||readRequest==null||readRender==null)throw new ArgumentException("Actual camera/state provider unavailable");
                Directory.CreateDirectory(dir);
                using(var claim=new FileStream(Path.Combine(dir,"claim"),FileMode.CreateNew,FileAccess.Write))claim.WriteByte(1);
                if(Directory.GetFileSystemEntries(dir).Length!=1)throw new IOException("Output directory was not exclusive");
                audit=new SurgeryVisibilityAudit(camera,readRequest,readRender,dir,key);
                var assembly=typeof(SurgeryVisibilityAudit).Assembly;
                audit.Json("run.json",new Run{key=key,sourceRevision=source,assemblyPath=assembly.Location,
                    assemblyDiskSha256=Digest(File.ReadAllBytes(assembly.Location)),loadedModuleMvid=typeof(SurgeryVisibilityAudit).Module.ModuleVersionId.ToString(),
                    utc=Utc(),monotonic=Mono(),pid=System.Diagnostics.Process.GetCurrentProcess().Id});
                return audit;
            }
            catch(Exception e){if(audit!=null)audit.Fail("Initialization: "+e.Message);else Debug.LogWarning("DCL_TRAY_WITNESS_REJECTED "+e.Message);return null;}
        }
        static string Argument(string[] args,string name)
        {int i=Array.IndexOf(args,name);if(i<0||i+1>=args.Length||args[i+1].StartsWith("-",StringComparison.Ordinal)||Array.LastIndexOf(args,name)!=i)throw new ArgumentException("Missing/duplicate "+name);return args[i+1];}
        internal void Request(string label)
        {
            if(stopped)return;
            try
            {
                if(pending!=null)throw new InvalidOperationException("Another public callback replaced pending "+pending.label);
                if(captured>=Labels.Length||label!=Labels[captured])throw new InvalidOperationException("Unexpected/duplicate public callback: "+label);
                var snapshot=readRequest();var state=snapshot.state;
                if(state.home||state.complete||state.anatomy||state.stage!=(captured==0?9:10)||state.done!=(captured==0?state.required:0))throw new InvalidOperationException("Callback state is outside the admitted path");
                if(captured==0)
                {
                    int total=0;var assisted=new List<int>();
                    foreach(var stage in state.stages){total+=stage.actions.Length;if(stage.assisted)assisted.Add(stage.index);}
                    if(state.required!=6||state.historyCount!=73||state.errors!=0||total!=48||assisted.Count!=2||assisted[0]!=5||assisted[1]!=7)throw new InvalidOperationException("Not the exact admitted earned B checkpoint");
                }
                if(snapshot.worldStage!=state.stage||snapshot.worldDone.Length!=state.done||string.Join(",",snapshot.worldDone)!=string.Join(",",state.stages[state.stage].actions)||snapshot.worldHome!=state.home||snapshot.worldComplete!=state.complete||snapshot.worldAnatomy!=state.anatomy)throw new InvalidOperationException("Session and actual World state differ");
                string retained=Retained(state);
                if(captured==0)baseline=retained;else if(retained!=baseline)throw new InvalidOperationException("Retained actions/history/errors/assistance changed");
                requestedState=JsonUtility.ToJson(snapshot);
                pending=new Record{label=label,key=key,requestUtc=Utc(),requestMonotonic=Mono(),requestFrame=Time.frameCount,cameraId=camera.GetEntityId().ToString(),requestState=snapshot};
                // URP camera callbacks: the built-in onPreRender/onPostRender do not fire under a render pipeline.
                RenderPipelineManager.beginCameraRendering+=PreparingSrp;
                RenderPipelineManager.endCameraRendering+=RenderedSrp;subscribed=true;
            }
            catch(Exception e){Fail(e.Message);}
        }
        internal void Invalidate(string callback)
        {if(!stopped&&pending!=null)Fail("Intervening "+callback+" after "+pending.label);}
        void Unsubscribe(){if(subscribed){RenderPipelineManager.beginCameraRendering-=PreparingSrp;RenderPipelineManager.endCameraRendering-=RenderedSrp;subscribed=false;}}
        void PreparingSrp(ScriptableRenderContext context,Camera rendered)=>Preparing(rendered);
        void RenderedSrp(ScriptableRenderContext context,Camera rendered)=>Rendered(rendered);
        void Preparing(Camera rendered)
        {
            if(rendered!=camera||stopped||pending==null)return;
            try
            {
                if(Camera.current!=camera||preparedSnapshot!=null)throw new InvalidOperationException("Missing/duplicate pre-render camera boundary");
                if(JsonUtility.ToJson(readRequest())!=requestedState)throw new InvalidOperationException("Request state/camera changed before pre-render");
                // Destroy completes before rendering; freeze every renderer identity here, not in the UI callback.
                var snapshot=readRender();
                if(JsonUtility.ToJson(snapshot.requestState)!=requestedState)throw new InvalidOperationException("Request state/camera changed while preparing render");
                preparedSnapshot=JsonUtility.ToJson(snapshot);
                pending.preRenderFrame=Time.frameCount;pending.preRenderUtc=Utc();pending.preRenderMonotonic=Mono();
            }
            catch(Exception e){Fail(e.Message);}
        }
        void Rendered(Camera rendered)
        {
            if(rendered!=camera||stopped||pending==null)return;
            Unsubscribe();
            Texture2D pixels=null;
            try
            {
                if(Camera.current!=camera||preparedSnapshot==null||Time.frameCount!=pending.preRenderFrame)throw new InvalidOperationException("Pre/completed-render camera/frame correlation failed");
                if(camera.targetTexture!=null||camera.targetDisplay!=0||camera.allowDynamicResolution)
                {
                    CaptureReadFailure();
                    throw new NotSupportedException("Unsupported read target/display/dynamic-resolution state; no target is changed");
                }
                Rect rect=camera.pixelRect;
                if(!Integral(rect.x)||!Integral(rect.y)||!Integral(rect.width)||!Integral(rect.height)||rect.x<0||rect.y<0||rect.width<=0||rect.height<=0||rect.xMax>Screen.width||rect.yMax>Screen.height||rect.width*rect.height>MaxPixels)throw new NotSupportedException("Invalid, non-integral or oversized camera pixel rectangle");
                var source=RenderTexture.active;var cameraTemporary=camera.activeTexture;readback=null;
                if(source!=null)
                {
                    readback=new ReadbackInfo{key=key,label=pending.label,sourceId=source.GetEntityId().ToString(),cameraTemporaryId=cameraTemporary!=null?cameraTemporary.GetEntityId().ToString():null,source=ReadTarget(source),outputFormat="R8G8B8A8_UNorm; HDR preview, not final display/tone-map"};
                    if(cameraTemporary!=source||!source.IsCreated()||source.dimension!=TextureDimension.Tex2D||source.volumeDepth!=1||source.format!=RenderTextureFormat.ARGBHalf||source.antiAliasing!=4||rect.x!=0||rect.y!=0||source.width!=rect.width||source.height!=rect.height||source.width!=Screen.width||source.height!=Screen.height||!SystemInfo.supportsAsyncGPUReadback||!SystemInfo.IsFormatSupported(GraphicsFormat.R8G8B8A8_UNorm,GraphicsFormatUsage.ReadPixels))
                    {CaptureReadFailure();throw new NotSupportedException("Unsupported temporary target identity/shape/format/samples/readback capability; no target is changed");}
                }
                var snapshot=readRender();
                if(JsonUtility.ToJson(snapshot)!=preparedSnapshot)throw new InvalidOperationException("Full state/camera/renderer snapshot changed during render");
                var record=pending;record.renderFrame=Time.frameCount;record.renderUtc=Utc();record.renderMonotonic=Mono();record.snapshot=snapshot;
                record.width=(int)rect.width;record.height=(int)rect.height;
                pixels=source==null?new Texture2D(record.width,record.height,TextureFormat.RGB24,false):new Texture2D(record.width,record.height,TextureFormat.RGBA32,false,true);
                string readError=null;
                Application.LogCallback log=(message,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)if(readError==null)readError=message;};
                Application.logMessageReceived+=log;
                try{if(source==null)pixels.ReadPixels(rect,0,0,false);else ReadResolved(source,pixels,record);pixels.Apply(false,false);}
                finally{Application.logMessageReceived-=log;}
                if(readError!=null)throw new InvalidOperationException("Camera readback: "+readError);
                if(stopped)throw new InvalidOperationException("Audit invalidated during readback");
                if(RenderTexture.active!=source||camera.activeTexture!=cameraTemporary||JsonUtility.ToJson(readRender())!=preparedSnapshot)throw new InvalidOperationException("Original target/camera/full snapshot changed during readback");
                if(readback!=null){readback.originalBindingUnchanged=true;if(!string.IsNullOrEmpty(readback.cleanupError))throw new InvalidOperationException("Owned readback cleanup: "+readback.cleanupError);}
                byte[] png=pixels.EncodeToPNG();
                if(png==null||png.Length==0||Time.frameCount!=record.renderFrame||Camera.current!=camera)throw new InvalidOperationException("Pixel/frame/camera correlation failed");
                record.readback=readback;
                record.scope=source==null?"Original RGB24 camera pixelRect at built-in onPostRender, bottom-left origin; no replay/target change. Final display/GUI and actual object visibility NOT verified.":"Same onPostRender camera.activeTexture, resolved into an owned matching ARGBHalf target then read as linear R8G8B8A8_UNorm preview. HDR range is reduced; no final-display/tone-map/color equality or actual visibility claim. No replay or original binding change.";
                record.png=record.label+".png";record.pngSha256=Digest(png);
                // Validate the bounded summary before publishing either output; partial I/O is retained on failure.
                byte[] json=JsonBytes(record);
                Bytes(record.png,png);Bytes(record.label+".json",json);
                captured++;pending=null;requestedState=null;preparedSnapshot=null;
                if(captured==Labels.Length)Finish("captured","Four camera witnesses saved; pixel inspection and external correlation remain required");
            }
            catch(Exception e){Fail(e.Message);}
            finally{if(pixels!=null)UnityEngine.Object.Destroy(pixels);}
        }
        static bool Integral(float value)=>float.IsFinite(value)&&value==Mathf.Floor(value);
        void ReadResolved(RenderTexture source,Texture2D pixels,Record record)
        {
            var info=readback;RenderTexture owned=null;int released=0,readEnded=0,cleanupFinished=0,terminalWritten=0;bool submitted=false,wasInFlight=false;AsyncGPUReadbackRequest request=default;
            void TerminalIfReady()
            {
                if(!stopped||System.Threading.Volatile.Read(ref readEnded)==0||System.Threading.Volatile.Read(ref cleanupFinished)==0||System.Threading.Interlocked.Exchange(ref terminalWritten,1)!=0)return;
                try{Debug.Log("DCL_TRAY_READBACK_TERMINAL "+Encoding.UTF8.GetString(JsonBytes(info)));}
                catch(Exception e){Debug.LogWarning("DCL_TRAY_TERMINAL_LOG_FAILURE "+info.key+" "+info.label+" "+BoundedDiagnostic(e.Message));}
            }
            void ReleaseOwned(AsyncGPUReadbackRequest? completion=null)
            {
                if(owned==null||System.Threading.Interlocked.Exchange(ref released,1)!=0)return;
                if(completion.HasValue){info.requestDone=completion.Value.done;info.requestHasError=completion.Value.hasError;info.completionUtc=Utc();info.completionMonotonic=Mono();info.completionFrame=Time.frameCount;}
                info.releaseCalls++;
                try{owned.Release();info.releaseCompleted=true;}catch(Exception e){info.cleanupError=BoundedDiagnostic(e.Message);}
                try{UnityEngine.Object.Destroy(owned);info.destroyScheduled=true;}catch(Exception e){info.cleanupError=BoundedDiagnostic(e.Message);}
                info.cleanupPending=false;
                if(wasInFlight)try{Debug.Log("DCL_TRAY_DEFERRED_READBACK_CLEANUP "+JsonUtility.ToJson(info));}catch(Exception e){Debug.LogWarning("DCL_TRAY_CLEANUP_LOG_FAILURE "+e.Message);}
                System.Threading.Volatile.Write(ref cleanupFinished,1);TerminalIfReady();
            }
            try
            {
                var descriptor=new RenderTextureDescriptor(source.width,source.height,source.graphicsFormat,0){msaaSamples=1,dimension=TextureDimension.Tex2D,volumeDepth=1,useMipMap=false,autoGenerateMips=false,bindMS=false,useDynamicScale=false,memoryless=RenderTextureMemoryless.None};
                owned=new RenderTexture(descriptor);if(!owned.Create())throw new InvalidOperationException("Owned resolve target creation failed");info.ownedId=owned.GetEntityId().ToString();
                if(owned==source||owned.width!=source.width||owned.height!=source.height||owned.graphicsFormat!=source.graphicsFormat||owned.antiAliasing!=1)throw new InvalidOperationException("Owned resolve target differs from requested dimensions/format/samples");
                info.resolveUtc=Utc();info.resolveMonotonic=Mono();info.resolveFrame=Time.frameCount;info.resolveCalls++;
                source.ResolveAntiAliasedSurface(owned);
                info.requestUtc=Utc();info.requestMonotonic=Mono();info.requestFrame=Time.frameCount;info.requestCalls++;
                info.cleanupPending=true;request=AsyncGPUReadback.Request(owned,0,GraphicsFormat.R8G8B8A8_UNorm,completed=>ReleaseOwned(completed));submitted=true;info.requestSubmitted=true;
                info.waitCalls++;request.WaitForCompletion();info.requestDone=request.done;info.requestHasError=request.hasError;
                info.completionUtc=Utc();info.completionMonotonic=Mono();info.completionFrame=Time.frameCount;
                if(!request.done||request.hasError||Time.frameCount!=record.renderFrame)throw new InvalidOperationException("Resolved GPU readback failed or left the completed camera frame");
                var bytes=request.GetData<byte>();if(bytes.Length!=checked(record.width*record.height*4))throw new InvalidDataException("Resolved RGBA8 readback byte count differs");
                pixels.LoadRawTextureData(bytes);
            }
            finally
            {
                // A failed wait must not release a texture still owned by an in-flight GPU request.
                if(submitted&&!request.done)wasInFlight=true;
                System.Threading.Volatile.Write(ref readEnded,1);
                if(!submitted||request.done)ReleaseOwned();TerminalIfReady();
            }
        }
        void CaptureReadFailure()
        {
            readFailure=new ReadFailure();
            // Auxiliary queries must not replace the original unsupported-state failure.
            try
            {
                var target=camera.targetTexture;var active=RenderTexture.active;
                readFailure.targetTexturePresent=target!=null;readFailure.targetDisplay=camera.targetDisplay;
                readFailure.allowDynamicResolution=camera.allowDynamicResolution;readFailure.activeRenderTexturePresent=active!=null;readFailure.operandsAvailable=true;
                readFailure.utc=Utc();readFailure.monotonic=Mono();readFailure.frame=Time.frameCount;
                readFailure.cameraId=pending.cameraId;readFailure.requestFrame=pending.requestFrame;readFailure.preRenderFrame=pending.preRenderFrame;
                readFailure.targetTexture=ReadTarget(target);readFailure.activeRenderTexture=ReadTarget(active);
                var rect=camera.pixelRect;readFailure.pixelRect=Number("pixelRect","px","backbuffer bottom-left",rect.x,rect.y,rect.width,rect.height);
                readFailure.screen=Number("screen","px","backbuffer",Screen.width,Screen.height);
            }
            catch(Exception e){readFailure.error=BoundedDiagnostic(e.GetType().Name+": "+e.Message);}
        }
        static string BoundedDiagnostic(string value)=>value!=null&&value.Length>4096?value.Substring(0,4096):value;
        static RenderTargetInfo ReadTarget(RenderTexture target)
        {
            var info=new RenderTargetInfo{present=target!=null};if(!info.present)return info;
            try{info.name=BoundedDiagnostic(target.name);info.width=target.width;info.height=target.height;info.samples=target.antiAliasing;info.format=target.format.ToString();info.available=true;}
            catch(Exception e){info.error=BoundedDiagnostic(e.GetType().Name+": "+e.Message);}
            return info;
        }
        internal static string Retained(State state)
        {return JsonUtility.ToJson(new State{errors=state.errors,historyCount=state.historyCount,historySha256=state.historySha256,stages=state.stages});}
        void Fail(string reason){if(!stopped)Finish("failed",reason);}
        void Finish(string status,string reason)
        {
            if(stopped)return;stopped=true;Unsubscribe();
            try{Json("summary.json",new End{key=key,status=status,reason=reason,utc=Utc(),monotonic=Mono(),pendingLabel=pending?.label,captured=captured,readFailure=readFailure,readback=pending!=null&&readback?.label==pending.label?readback:null});}
            catch(Exception e){Debug.LogWarning("DCL_TRAY_WITNESS_OUTPUT_FAILURE "+e.Message);}
            if(status=="failed")Debug.LogWarning("DCL_TRAY_WITNESS_FAILED "+reason);
        }
        public void Dispose(){if(!stopped)Finish("failed",pending!=null?"Quit/destroy before pending camera rendered":"Quit/destroy before all four admitted callbacks");}
        void Json(string file,object value)=>Bytes(file,JsonBytes(value));
        static byte[] JsonBytes(object value){byte[] bytes=Encoding.UTF8.GetBytes(JsonUtility.ToJson(value,true));if(bytes.Length>MaxJsonBytes)throw new InvalidDataException("Diagnostic JSON size limit");return bytes;}
        void Bytes(string file,byte[] value){using(var stream=new FileStream(Path.Combine(output,file),FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(value,0,value.Length);}
        static string Utc()=>DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture);
        static string Mono()=>System.Diagnostics.Stopwatch.GetTimestamp().ToString(CultureInfo.InvariantCulture)+"/"+System.Diagnostics.Stopwatch.Frequency.ToString(CultureInfo.InvariantCulture);
        internal static string Digest(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        internal static Metric Number(string name,string unit,string space,params float[] values)
        {
            bool finite=values!=null&&values.Length>0&&Array.TrueForAll(values,float.IsFinite);
            return new Metric{name=name,unit=unit,space=space,available=finite,reason=finite?null:"unavailable or nonfinite source query",values=finite?Array.ConvertAll(values,v=>v.ToString("R",CultureInfo.InvariantCulture)):null};
        }
        internal static Metric Vector(string name,string unit,string space,Vector3 v)=>Number(name,unit,space,v.x,v.y,v.z);
        static Metric Matrix(string name,Matrix4x4 m){var values=new float[16];for(int i=0;i<values.Length;i++)values[i]=m[i];return Number(name,"dimensionless","Unity column-major",values);}
        internal static CameraInfo ReadCamera(Camera c)
        {
            var r=c.pixelRect;var v=c.rect;var t=c.transform;var q=t.rotation;
            return new CameraInfo{path=PathOf(t),id=c.GetEntityId().ToString(),enabled=c.enabled,active=c.gameObject.activeInHierarchy,cullingMask=c.cullingMask,targetDisplay=c.targetDisplay,orthographic=c.orthographic,
                geometry=new[]{Vector("position","m","world",t.position),Vector("forward","ratio","world",t.forward),Number("rotation","quaternion","world",q.x,q.y,q.z,q.w),
                    Number("clip","m","camera depth",c.nearClipPlane,c.farClipPlane),Number("fieldOfView","deg","vertical",c.fieldOfView),Number("aspect","ratio","camera",c.aspect),
                    Number("orthographicSize","m","camera",c.orthographicSize),Number("depth","order","camera",c.depth),Number("pixelRect","px","backbuffer bottom-left",r.x,r.y,r.width,r.height),Number("viewport","ratio","backbuffer bottom-left",v.x,v.y,v.width,v.height),
                    Matrix("view",c.worldToCameraMatrix),Matrix("projection",c.projectionMatrix),Number("screen","px","backbuffer",Screen.width,Screen.height)}};
        }
        internal static RendererInfo[] ReadRenderers(Transform root,Camera camera,GameObject tray,GameObject capsule,GameObject support)
        {
            var renderers=root.GetComponentsInChildren<Renderer>(true);
            if(renderers.Length>MaxRenderers)throw new InvalidDataException("Renderer count exceeds bounded witness");
            var result=new RendererInfo[renderers.Length];
            var shared=new Dictionary<Material,MaterialInfo>();
            MaterialInfo ReadShared(Material m){if(m==null)return ReadMaterial(null);if(!shared.TryGetValue(m,out var info)){info=ReadMaterial(m);shared.Add(m,info);}return info;}
            for(int i=0;i<result.Length;i++)
            {
                var renderer=renderers[i];var obj=renderer.gameObject;var t=obj.transform;var b=renderer.bounds;
                var geometry=new List<Metric>{Vector("position","m","world",t.position),Vector("scale","ratio","world lossy",t.lossyScale),Matrix("localToWorld",t.localToWorldMatrix),Vector("boundsCentre","m","world AABB",b.center),Vector("boundsExtents","m","world AABB",b.extents)};
                for(int corner=0;corner<8;corner++){var p=b.center+Vector3.Scale(b.extents,new Vector3((corner&1)==0?-1:1,(corner&2)==0?-1:1,(corner&4)==0?-1:1));geometry.Add(Vector("boundsCorner"+corner,"x/y ratio; z m","camera viewport; negative z retained",camera.WorldToViewportPoint(p)));}
                var materials=renderer.sharedMaterials;if(materials.Length>32)throw new InvalidDataException("Material count exceeds bounded witness");
                result[i]=new RendererInfo{path=PathOf(t),role=obj==tray?"tray":obj==capsule||(capsule!=null&&t.IsChildOf(capsule.transform))?"capsule":obj==support?"support":"patient/drape/other world renderer (identify by path)",id=renderer.GetEntityId().ToString(),layer=obj.layer,activeSelf=obj.activeSelf,activeInHierarchy=obj.activeInHierarchy,enabled=renderer.enabled,geometry=geometry.ToArray(),sharedMaterials=Array.ConvertAll(materials,ReadShared)};
            }
            return result;
        }
        static MaterialInfo ReadMaterial(Material material)
        {
            if(material==null)return new MaterialInfo{available=false,reason="missing shared material"};
            var values=new List<Metric>();
            foreach(string property in new[]{"_InSitu","_Anatomy","_Open","_Prepared","_Layer","_IsOrgan","_FieldZ","_UseTextures","_UseAuthoredUV","_Glossiness","_Metallic"})
                values.Add(material.HasProperty(property)?Number(property,property=="_FieldZ"?"m":"ratio","shared material",material.GetFloat(property)):new Metric{name=property,available=false,reason="shader property absent"});
            foreach(string property in new[]{"_Window","_ClipA","_ClipB","_PrepA","_PrepB","_CutLimits","_FieldExtent","_VentralFade","_SweepExtent","_Color"})
            {if(!material.HasProperty(property)){values.Add(new Metric{name=property,available=false,reason="shader property absent"});continue;}var v=material.GetVector(property);values.Add(Number(property,"shader tuple; see shader source","shared material",v.x,v.y,v.z,v.w));}
            if(material.shader!=null&&material.shader.name=="DCL/PatientCutaway")foreach(string property in new[]{"_ClipPoints","_PrepPoints"})
            {var array=material.GetVectorArray(property);if(array==null||array.Length==0){values.Add(new Metric{name=property,available=false,reason="shader vector array unavailable"});continue;}if(array.Length>32)throw new InvalidDataException("Shader vector array exceeds bounded witness");for(int i=0;i<array.Length;i++){var v=array[i];values.Add(Number(property+"["+i+"]","shader tuple; see PatientCutaway.shader","shared material",v.x,v.y,v.z,v.w));}}
            return new MaterialInfo{available=true,name=material.name,id=material.GetEntityId().ToString(),shader=material.shader!=null?material.shader.name:"unavailable",renderQueue=material.renderQueue,uniforms=values.ToArray(),incisionMask=ReadMask(material)};
        }
        static TextureInfo ReadMask(Material material)
        {
            if(!material.HasProperty("_IncisionMask"))return new TextureInfo{available=false,reason="shader has no incision mask"};
            var texture=material.GetTexture("_IncisionMask");
            if(texture==null)return new TextureInfo{available=false,reason="incision mask unavailable"};
            var info=new TextureInfo{available=true,id=texture.GetEntityId().ToString(),name=texture.name,dimensions=Number("dimensions","px","texture",texture.width,texture.height)};
            if(!(texture is Texture2D t)||!t.isReadable){info.reason="raw CPU mask unavailable; no GPU readback attempted";return info;}
            info.format=t.format.ToString();
            if((long)t.width*t.height*16>MaxJsonBytes){info.reason="raw CPU mask exceeds diagnostic read budget";return info;}
            try{info.rawCpuSha256=Digest(t.GetRawTextureData());info.rawCpuAvailable=true;}
            catch(Exception e){info.reason="raw CPU mask unavailable: "+e.Message;}
            return info;
        }
        static string PathOf(Transform t)
        {string path=t.name;int depth=0;while(t.parent!=null){if(++depth>64)throw new InvalidDataException("Hierarchy exceeds bounded witness");t=t.parent;path=t.name+"/"+path;}if(path.Length>4096)throw new InvalidDataException("Hierarchy path exceeds bounded witness");return path;}
    }
}
