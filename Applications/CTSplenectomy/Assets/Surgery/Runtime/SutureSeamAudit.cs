using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace DCL.Surgery
{
    // Opt-in programmed diagnostic; no OS input, learner records or source mesh writes.
    public sealed class SutureSeamAudit : MonoBehaviour
    {
        static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,Private).GetValue(owner);
        static string R(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
        static void Need(bool value,string label){if(!value)throw new InvalidOperationException(label);}
        static string Argument(string[] args,string name)
        {int i=Array.IndexOf(args,name);if(i<0||i!=Array.LastIndexOf(args,name)||i>=args.Length-1||!Path.IsPathRooted(args[i+1]))throw new ArgumentException("Explicit single absolute "+name);return Path.GetFullPath(args[i+1]);}
        IEnumerator Start()
        {
            yield return new WaitForEndOfFrame();
            int code=0;
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryAnimationAudit")>=0)
            {
                var sequence=Animation();
                try { while(true) { bool more;try{more=sequence.MoveNext();}catch(Exception e){Debug.LogException(e);code=1;break;}if(!more)break;yield return sequence.Current; } }
                finally{(sequence as IDisposable)?.Dispose();}
            }
            else try{Run();}catch(Exception e){Debug.LogException(e);code=1;}
            Application.Quit(code);
        }
        void Run()
        {
            var args=Environment.GetCommandLineArgs();string fixture=Argument(args,"-surgerySeamFixture"),folder=Argument(args,"-surgerySeamOutput");
            Need(!Directory.Exists(folder)&&!File.Exists(folder),"New private diagnostic output required");Directory.CreateDirectory(folder);
            var session=GetComponent<SurgerySession>();var world=GetComponent<SurgeryWorld>();
            var restore=typeof(SurgerySession).GetMethod("RestoreProgress",Private);var capture=typeof(SurgerySession).GetMethod("CaptureProgress",Private);
            var saved=JsonUtility.FromJson<SurgerySession.SavedPractice>(File.ReadAllText(fixture));Need((bool)restore.Invoke(session,new[]{saved}),"Qualified derived fixture rejected");
            typeof(SurgerySession).GetMethod("Refresh",Private).Invoke(session,null);
            Need(session.StageIndex==13&&!session.IsComplete&&session.CompletedActions==SurgerySession.Steps[13].count&&session.SkinSuture.method==SutureMethod.Intradermal,"Six-bite intradermal pre-results fixture required");
            world.SetView("detail");world.HideInstrument();string state=JsonUtility.ToJson(capture.Invoke(session,null));
            var camera=Field<Camera>(world,"cameraView");var view=Field<SutureClosureView>(world,"skinClosure");var skin=Field<SutureSkinBridge>(view,"skin");var scene=Field<ExistingSurgicalScene>(world,"existing");
            Need(Field<int>(world,"stage")==13&&!Field<bool>(world,"home")&&!Field<bool>(world,"complete")&&Field<bool>(view,"visible")&&Field<int>(view,"done")==session.CompletedActions&&Field<SutureClosureState>(view,"state").method==SutureMethod.Intradermal,"Session/world/view closure pose differs");
            var profile=SurgeryProfile.Load();float halfLength=profile.Get("cut.half_length","m"),halfWidth=profile.Get("cut.half_width","m")*profile.Get("closure.skin_initial","ratio");
            var mask=Field<Texture2D>(world,"closureMask");var gpu=ReadGPU(mask);
            try {
                float error=0;var cpu=mask.GetPixels();var actual=gpu.GetPixels();for(int i=0;i<cpu.Length;i++)error=Mathf.Max(error,Mathf.Abs(cpu[i].r-actual[i].r));
                Need(actual.All(v=>float.IsFinite(v.r))&&cpu.Select(v=>Mathf.RoundToInt(v.r*byte.MaxValue)).SequenceEqual(actual.Select(v=>Mathf.RoundToInt(v.r*byte.MaxValue))),"CPU/GPU stored RGBA32 red codes differ");
                var skinMaterial=Field<Material>(world,"skin");float open=skinMaterial.GetFloat("_Open");Need(open==profile.Get("closure.skin_initial","ratio"),"Pre-results patient opening state differs");var limits=skinMaterial.GetVector("_CutLimits");
                var incision=Field<Texture2D>(world,"incisionMask");int stations=(int)profile.Get("layer.stations","count");
                var rows=new StringBuilder("station,z_field_m,opening_actual_bary_ratio,cpu_mask_red,gpu_mask_red,incision_depth,analytic_half_width_m,left_actual_x_m,right_actual_x_m,left_actual_y_m,right_actual_y_m,skin_at_analytic_left_y_m,skin_at_analytic_right_y_m\n");
                for(int i=0;i<=stations;i++) {
                    float z=Mathf.Lerp(-halfLength,halfLength,(float)i/stations),outline=WoundOutline.HalfWidth(z,1,halfLength),w=halfWidth*outline,uv=(z/limits.w+1)/2;
                    float cr=SurgeryWorld.SampleShaderMask(mask,uv),gr=SurgeryWorld.SampleShaderMask(gpu,uv),depth=SurgeryWorld.SampleShaderMask(incision,uv),shader=limits.z*open*gr*depth*outline;
                    var a=skin.Position(skin.Bind(-w,z+scene.FieldZ));var b=skin.Position(skin.Bind(w,z+scene.FieldZ));
                    rows.AppendLine(string.Join(",",new[]{i.ToString(),R(z),R(view.Opening(z)),R(cr),R(gr),R(depth),R(shader),R(a.x),R(b.x),R(a.y),R(b.y),R(scene.PatientHeight(-shader,z+scene.FieldZ)),R(scene.PatientHeight(shader,z+scene.FieldZ))}));
                }
                File.WriteAllText(Path.Combine(folder,"boundary-mask-stations.csv"),rows.ToString());
                var materials=new StringBuilder();foreach(var renderer in world.GetComponentsInChildren<Renderer>(true))foreach(var material in renderer.sharedMaterials)
                    if(material!=null&&material.HasProperty("_ClosureMask"))materials.AppendLine(renderer.name+" active="+renderer.gameObject.activeInHierarchy+" materialId="+material.GetEntityId()+" shader="+material.shader.name+" open="+material.GetFloat("_Open")+" maskId="+material.GetTexture("_ClosureMask")?.GetEntityId()+" expectedMaskId="+mask.GetEntityId()+" fieldZ="+material.GetFloat("_FieldZ")+" cutLimits="+material.GetVector("_CutLimits").ToString("R"));
                File.WriteAllText(Path.Combine(folder,"materials.txt"),materials.ToString());
                var meshMap=new StringBuilder();
                foreach(var filter in scene.PatientFilters()) {
                    var mesh=filter.sharedMesh;var material=filter.GetComponent<Renderer>().sharedMaterial;Need(material.GetTexture("_ClosureMask")==mask&&material.GetFloat("_Open")==open,"Actual patient material differs from closure state");meshMap.AppendLine("filterId="+filter.GetEntityId()+" name="+filter.name+" mesh="+mesh.name+" vertexCount="+mesh.vertexCount+" matrix="+filter.transform.localToWorldMatrix.ToString("R"));using(var writer=new BinaryWriter(new FileStream(Path.Combine(folder,"uploaded-"+filter.GetEntityId()+".mesh"),FileMode.CreateNew))) {
                        var vertices=mesh.vertices;var triangles=mesh.triangles;writer.Write(vertices.Length);writer.Write(triangles.Length);
                        foreach(var v in vertices){var p=filter.transform.TransformPoint(v);writer.Write(p.x);writer.Write(p.y);writer.Write(p.z);}foreach(int index in triangles)writer.Write(index);
                    }
                }
                File.WriteAllText(Path.Combine(folder,"uploaded-mesh-map.txt"),meshMap.ToString());
                var walls=world.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("Connected wound wall ",StringComparison.Ordinal)).ToArray();Need(walls.Length==4,"Four actual wall meshes required");
                float maximumAboveSkin=float.NegativeInfinity,maximumJoinError=0;
                var wallRows=new StringBuilder("name,vertex,world_x_m,world_y_m,world_z_m,patient_y_at_vertex_m,wall_minus_patient_m,screen_x_px,screen_y_px\n");
                foreach(var wall in walls) {
                    var mesh=wall.sharedMesh;File.WriteAllText(Path.Combine(folder,wall.name.Replace(' ','-')+"-triangles.txt"),string.Join(",",mesh.triangles));
                    for(int i=0;i<mesh.vertexCount;i++){var p=wall.transform.TransformPoint(mesh.vertices[i]);float y=scene.PatientHeight(p.x,p.z);var pixel=camera.WorldToScreenPoint(p);Need(float.IsFinite(y),"Wall has no actual patient support");maximumAboveSkin=Mathf.Max(maximumAboveSkin,p.y-y);if(wall.name=="Connected wound wall 0"&&i%2==0)maximumJoinError=Mathf.Max(maximumJoinError,Mathf.Abs(p.y-y));wallRows.AppendLine(string.Join(",",new[]{wall.name,i.ToString(),R(p.x),R(p.y),R(p.z),R(y),R(p.y-y),R(pixel.x),R(pixel.y)}));}
                }
                File.WriteAllText(Path.Combine(folder,"wall-vertices.csv"),wallRows.ToString());
                Need(maximumJoinError<=profile.Get("needle.float_tolerance","m")&&maximumAboveSkin<=profile.Get("needle.float_tolerance","m"),"Tissue walls float above actual patient or miss their skin join");
                Debug.Log("DCL_WOUND_SURFACE_JOIN PASS maximumAboveSkinM="+R(maximumAboveSkin)+" maximumTopJoinErrorM="+R(maximumJoinError)+" wallsRemainEnabled=true");
                Capture(camera,Path.Combine(folder,"normal.png"));
                var renderers=walls.Select(w=>w.GetComponent<Renderer>()).ToArray();var enabled=renderers.Select(r=>r.enabled).ToArray();
                try{foreach(var r in renderers)r.enabled=false;Capture(camera,Path.Combine(folder,"diagnostic-walls-disabled.png"));}finally{for(int i=0;i<renderers.Length;i++)renderers[i].enabled=enabled[i];}
                Need(state==JsonUtility.ToJson(capture.Invoke(session,null)),"Diagnostic changed earned phase/session state");
                File.WriteAllText(Path.Combine(folder,"pose.txt"),"Programmed derived actual246 method2 six-bite pre-results fixture; OSInput=false clinicalValidation=false\nview=detail handsHidden=true\ncamera="+camera.transform.position.ToString("R")+" rotation="+camera.transform.rotation.ToString("R")+" fov="+R(camera.fieldOfView)+" aspect="+R(camera.aspect)+" projection="+camera.projectionMatrix.ToString("R")+"\nfieldZ="+R(scene.FieldZ)+" _Open="+R(open)+" _CutLimits="+limits.ToString("R")+" mask="+mask.width+"x"+mask.height+" CPU_GPU_red_max_error="+R(error)+" centre_actual_ratio="+R(view.Opening(0))+"\n");
                Debug.Log("DCL_SUTURE_SEAM_AUDIT PASS programmedFixture=true OSInput=false clinicalValidation=false cpuGpuRedMaxError="+R(error)+" centreActualRatio="+R(view.Opening(0))+" acceptedSkinRevision="+view.AcceptedSkinRevision);
            }finally{Destroy(gpu);}
        }
        // Opt-in bounded rendered-frame evidence; no synthetic input or earned state changes.
        public static IEnumerator ObserveMotion(SurgerySession session,SurgeryWorld world,string folder)
        {
            int captured=0;
            while(captured<60)
            {
                yield return new WaitForEndOfFrame();
                if(session.IsHome||session.StageIndex!=13||UnityEngine.InputSystem.Mouse.current==null||!UnityEngine.InputSystem.Mouse.current.leftButton.isPressed)continue;
                var phase=session.ActiveSuture.phase;if(phase==SuturePhase.Contact||phase==SuturePhase.Locked)continue;
                Texture2D pixels=null;bool failed=false;
                try
                {
                    string file=Path.Combine(folder,"motion-"+captured.ToString("D3")+"-"+phase+"-frame"+Time.frameCount+".png");
                    pixels=ScreenCapture.CaptureScreenshotAsTexture();byte[] raw=pixels.EncodeToPNG();using(var stream=new FileStream(file,FileMode.CreateNew))stream.Write(raw,0,raw.Length);
                    Debug.Log("DCL_SUTURE_MOTION frame="+Time.frameCount+" time="+Time.realtimeSinceStartupAsDouble.ToString("R",CultureInfo.InvariantCulture)+" phase="+phase+" progress="+world.SkinSutureProgress.ToString("R")+" held=true unityFramebuffer=true OSDesktopCapture=false file="+file+" "+world.SutureHandPoseAudit());captured++;
                }
                catch(Exception e){Debug.LogWarning("DCL_SUTURE_MOTION_FAILED "+e);failed=true;}
                finally{if(pixels!=null)Destroy(pixels);}
                if(failed)yield break;
            }
        }
        public static IEnumerator ObserveTissue(SurgerySession session,SurgeryWorld world,string folder)
        {
            int captured=0,startedStage=-1;
            while(captured<60)
            {
                yield return new WaitForEndOfFrame();
                if(startedStage<0){if(session.IsHome||!(SurgerySession.IsTissueAuditStage(session.StageIndex,false)&&world.SpleenMotionActive||SurgerySession.IsTissueAuditStage(session.StageIndex,true)&&world.SkinPullActive))continue;startedStage=session.StageIndex;}
                if(session.IsHome||session.StageIndex!=startedStage)yield break;
                Texture2D pixels=null;bool failed=false;
                try
                {
                    string file=Path.Combine(folder,"tissue-"+captured.ToString("D3")+"-frame"+Time.frameCount+".png");
                    pixels=ScreenCapture.CaptureScreenshotAsTexture();byte[] raw=pixels.EncodeToPNG();using(var stream=new FileStream(file,FileMode.CreateNew))stream.Write(raw,0,raw.Length);
                    Debug.Log("DCL_TISSUE_RENDER frame="+Time.frameCount+" time="+Time.realtimeSinceStartupAsDouble.ToString("R",CultureInfo.InvariantCulture)+" stage="+session.StageIndex+" unityFramebuffer=true OSDesktopCapture=false file="+file);captured++;
                }
                catch(Exception e){Debug.LogWarning("DCL_TISSUE_RENDER_FAILED "+e);failed=true;}
                finally{if(pixels!=null)Destroy(pixels);}
                if(failed)yield break;
                yield return new WaitForSecondsRealtime(5*Time.fixedDeltaTime);
            }
        }
        static readonly Dictionary<Mesh,Mesh> readbackMeshes=new Dictionary<Mesh,Mesh>();
        static Mesh ReadableMesh(Mesh source)
        {
            if(source.isReadable||Application.isEditor)return source;if(readbackMeshes.TryGetValue(source,out var copy))return copy;
            Need(source.GetVertexAttributeFormat(UnityEngine.Rendering.VertexAttribute.Position)==UnityEngine.Rendering.VertexAttributeFormat.Float32&&source.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.Position)==3,"QA expects exact Float32x3 positions");
            byte[] Read(GraphicsBuffer buffer){using(buffer){var request=UnityEngine.Rendering.AsyncGPUReadback.Request(buffer);request.WaitForCompletion();Need(!request.hasError,"Exact uploaded mesh readback failed");return request.GetData<byte>().ToArray();}}
            int stream=source.GetVertexAttributeStream(UnityEngine.Rendering.VertexAttribute.Position),offset=source.GetVertexAttributeOffset(UnityEngine.Rendering.VertexAttribute.Position),stride=source.GetVertexBufferStride(stream);
            var raw=Read(source.GetVertexBuffer(stream));var vertices=new Vector3[source.vertexCount];for(int i=0;i<vertices.Length;i++){int at=i*stride+offset;vertices[i]=new Vector3(BitConverter.ToSingle(raw,at),BitConverter.ToSingle(raw,at+4),BitConverter.ToSingle(raw,at+8));}
            var indices=Read(source.GetIndexBuffer());var triangles=new List<int>();bool wide=source.indexFormat==UnityEngine.Rendering.IndexFormat.UInt32;
            for(int i=0;i<source.subMeshCount;i++){var sub=source.GetSubMesh(i);Need(sub.topology==MeshTopology.Triangles,"QA expects original triangle submeshes");for(int j=0;j<sub.indexCount;j++){int index=sub.indexStart+j;triangles.Add(checked((int)(wide?BitConverter.ToUInt32(indices,index*4):BitConverter.ToUInt16(indices,index*2)))+sub.baseVertex);}}
            copy=new Mesh{name=source.name+" exact uploaded QA readback",indexFormat=source.indexFormat,vertices=vertices,triangles=triangles.ToArray()};copy.RecalculateBounds();readbackMeshes.Add(source,copy);
            Debug.Log("DCL_ANIMATION_MESH_READBACK source="+source.name+" vertices="+vertices.Length+" indices="+triangles.Count+" originalAssetUnchanged=true");return copy;
        }
        public static int Crossings(MeshFilter source,MeshFilter[] targets)=>Crossings(new[]{source},targets);
        public static int Crossings(MeshFilter[] sources,MeshFilter[] targets)
        {
            // Query the exact separate target colliders together, retaining endpoint/any-target semantics.
            var nodes=new List<GameObject>();var targetsOwned=new HashSet<Collider>();int hits=0;
            try
            {
                foreach(var filter in targets){var node=new GameObject("Temporary exact diagnostic surface");nodes.Add(node);node.transform.SetPositionAndRotation(filter.transform.position,filter.transform.rotation);node.transform.localScale=filter.transform.lossyScale;var collider=node.AddComponent<MeshCollider>();collider.sharedMesh=ReadableMesh(filter.sharedMesh);targetsOwned.Add(collider);}
                Physics.SyncTransforms();
                foreach(var source in sources)
                {
                    var mesh=ReadableMesh(source.sharedMesh);var vertices=mesh.vertices.Select(source.transform.TransformPoint).ToArray();var triangles=mesh.triangles;var edges=new HashSet<ulong>();
                    for(int t=0;t<triangles.Length;t+=3)for(int e=0;e<3;e++)
                    {
                        int a=triangles[t+e],b=triangles[t+(e+1)%3];ulong key=((ulong)(uint)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);if(!edges.Add(key))continue;
                        var direction=vertices[b]-vertices[a];float length=direction.magnitude;if(length==0)continue;
                        foreach(var hit in Physics.RaycastAll(new Ray(vertices[a],direction/length),length))if(targetsOwned.Contains(hit.collider)&&hit.distance>0&&hit.distance<length){hits++;break;}
                    }
                }
                return hits;
            }
            finally{foreach(var node in nodes)DestroyImmediate(node);}
        }
        // QA fixtures only: ordered Player EOF samples, never OS input or earned learner actions.
        IEnumerator Animation()
        {
            var args=Environment.GetCommandLineArgs();string folder=Argument(args,"-surgerySeamOutput");
            Need(!Directory.Exists(folder)&&!File.Exists(folder),"New animation output required");Directory.CreateDirectory(folder);
            var session=GetComponent<SurgerySession>();var world=GetComponent<SurgeryWorld>();session.enabled=false;
            var profile=SurgeryProfile.Load();var camera=Field<Camera>(world,"cameraView");var scene=Field<ExistingSurgicalScene>(world,"existing");
            var left=Field<OperativeToolHand>(world,"supportHand");var right=Field<OperativeToolHand>(world,"operativeHand");
            var render=typeof(SurgeryWorld).GetMethod("RenderState",Private);var pose=typeof(SurgeryWorld).GetMethod("PoseSupportHand",Private);
            void Set(string name,object value)=>typeof(SurgerySession).GetProperty(name).SetValue(session,value);
            var phases=new[]{SuturePhase.Contact,SuturePhase.Drive,SuturePhase.PullThrough,SuturePhase.Approximate,SuturePhase.Knot,SuturePhase.Cut};
            bool threadOnly=Array.IndexOf(args,"-surgeryAnimationThreadOnly")>=0;
            var cases=new List<(int layer,SutureMethod method,bool free,bool poor,int stitch,bool boundary)>();
            foreach(int layer in new[]{11,12,13})foreach(var method in layer==13?new[]{SutureMethod.Interrupted,SutureMethod.Continuous,SutureMethod.Intradermal}:new[]{SutureMethod.Interrupted})cases.Add((layer,method,false,false,0,false));
            foreach(bool poor in new[]{false,true})cases.Add((13,SutureMethod.Interrupted,true,poor,0,false));
            foreach(int stitch in new[]{0,5})cases.Add((13,SutureMethod.Intradermal,true,false,stitch,false));
            foreach(int stitch in new[]{0,5})cases.Add((13,SutureMethod.Intradermal,true,false,stitch,true));
            if(threadOnly){cases.Add((11,SutureMethod.Interrupted,true,false,0,false));cases.Add((12,SutureMethod.Interrupted,true,false,0,false));}
            HashSet<int> selected=null;int selectAt=Array.IndexOf(args,"-surgeryAnimationCases");
            if(selectAt>=0){Need(selectAt==Array.LastIndexOf(args,"-surgeryAnimationCases")&&selectAt<args.Length-1,"One explicit QA case list");selected=new HashSet<int>();foreach(string token in args[selectAt+1].Split(',')){Need(int.TryParse(token,out int value)&&value>=0&&value<cases.Count&&selected.Add(value),"Invalid or duplicate QA case");}}
            int expectedFrames=0;
            var rows=new StringBuilder("case,layer,method,free,poor,stitch,phase,step,progress,view,yaw_offset_deg,unity_frame,realtime_s,left_min_m,right_min_m,hand_cross_edges,tool_left_cross_edges,working_target_error_m,tip_view_x,tip_view_y,support_view_x,support_view_y,actual_fov_deg,lens_shift_y,camera_x,camera_y,camera_z,camera_qx,camera_qy,camera_qz,camera_qw,file,classification\n");
            bool backfaces=Physics.queriesHitBackfaces;Physics.queriesHitBackfaces=true;int frames=0,failures=0;
            try
            {
                Set("IsHome",false);Set("IsComplete",false);world.Interaction.FillStage(5);
                for(int ci=0;ci<cases.Count;ci++)
                {
                    if(selected!=null&&!selected.Contains(ci))continue;expectedFrames+=threadOnly?32:ci<7?96:48;
                    var c=cases[ci];Set("IsPractice",!c.free);Set("StageIndex",c.layer);
                    var records=Field<HashSet<int>[]>(session,"records");foreach(var r in records)r.Clear();records[5].UnionWith(Enumerable.Range(0,SurgerySession.Steps[5].count));records[c.layer].UnionWith(Enumerable.Range(0,c.stitch));
                    foreach(var state in new[]{session.SkinSuture,session.FascialSuture,session.SubcutaneousSuture}){state.free=false;state.bites=Array.Empty<FreeSutureBite>();state.legacyBites=0;state.phase=SuturePhase.Contact;state.revision++;}
                    var active=session.ActiveSuture;active.method=c.method;
                    world.SetStage(c.layer,new HashSet<int>(records[c.layer]),false,false,false);
                    var view=Field<SutureClosureView>(world,c.layer==11?"fasciaClosure":c.layer==12?"subcutisClosure":"skinClosure");view.EndStroke();
                    if(c.free)
                    {
                        // Geometry fixtures use the existing anchor/depth/pull contracts; no safe-depth assertion.
                        var bites=new FreeSutureBite[c.stitch+1];
                        for(int i=0;i<bites.Length;i++){var a=view.Anchor(i,false);var b=view.Anchor(i,true);bites[i]=new FreeSutureBite{entry=a,exit=b,tip=b,actualExit=c.poor?a:b,direction=(b-a).normalized,tail=b,depth=0,maximumDepth=world.ExamDepthDefault,driven=true,exitObserved=true,emerged=!c.poor,pull=i<c.stitch?1:0,approximation=i<c.stitch?1:0,cut=i<c.stitch};}
                        active.free=true;active.bites=bites;active.revision++;
                    }
                    foreach(var phase in (c.free&&c.method==SutureMethod.Intradermal?new[]{SuturePhase.Drive,SuturePhase.Knot,SuturePhase.Cut}:phases).Where(p=>!threadOnly||p==SuturePhase.Knot||p==SuturePhase.Cut))
                    foreach(string viewName in new[]{"operative","detail"})
                    {
                        view.EndStroke();active.phase=phase;active.revision++;Set("SelectedTool",phase==SuturePhase.Cut?7:8);
                        world.SetView(c.boundary?"operative":viewName);float yaw=c.boundary?(viewName=="operative"?-15:15):0;if(yaw!=0)world.Orbit(yaw/profile.Get("camera.orbit_x","deg_per_px"),0);
                        typeof(SurgeryWorld).GetField("skinSutureProgress",Private).SetValue(world,0f);render.Invoke(world,null);right.Select(phase==SuturePhase.Cut?7:8);
                        var bite=c.free?active.Bite(c.stitch):null;Vector3 origin=bite==null?Vector3.zero:phase==SuturePhase.Contact||phase==SuturePhase.Drive?bite.entry:phase==SuturePhase.Cut?bite.tail:bite.actualExit;
                        if(c.free)view.BeginFree(origin);
                        for(int step=0;step<8;step++)
                        {
                            float amount=step/7f;
                            if(c.free)
                            {
                                float depth=phase==SuturePhase.Drive?world.ExamDepthDefault*(c.poor?1:1-amount):0;
                                Vector3 point=phase==SuturePhase.Contact?Vector3.Lerp(bite.entry,bite.exit,amount):phase==SuturePhase.Drive?Vector3.Lerp(bite.entry,bite.exit,amount)-Vector3.up*depth:phase==SuturePhase.Cut?origin:origin+Vector3.right*(profile.Get("needle.pull_travel","m")*amount);
                                view.MoveFree(point,depth);
                            }
                            typeof(SurgeryWorld).GetField("skinSutureProgress",Private).SetValue(world,amount);render.Invoke(world,null);pose.Invoke(world,new object[]{true,true});
                            yield return new WaitForEndOfFrame();
                            var lm=Field<VetLabXR.Redesign.Spatial.FullInfluenceHandSkin>(left,"sourceSkin").OutputTransform.GetComponent<MeshFilter>();var rm=Field<VetLabXR.Redesign.Spatial.FullInfluenceHandSkin>(right,"sourceSkin").OutputTransform.GetComponent<MeshFilter>();
                            var tools=right.GetComponentsInChildren<MeshFilter>().Where(f=>f!=rm&&f.GetComponent<Renderer>()?.enabled==true).ToArray();
                            int cross=Crossings(lm,new[]{rm})+Crossings(rm,new[]{lm}),toolCross=Crossings(lm,tools)+Crossings(tools,new[]{lm});
                            float Min(MeshFilter f){float min=float.PositiveInfinity;float width=profile.Get("cut.half_width","m")*(c.layer==13?profile.Get("closure.skin_initial","ratio"):1),length=profile.Get("cut.half_length","m");foreach(var v in f.sharedMesh.vertices){var p=f.transform.TransformPoint(v);float z=p.z-scene.FieldZ;float aperture=WoundOutline.HalfWidth(z,width*(c.layer==13?view.Opening(z):(float)typeof(SurgeryWorld).GetMethod("DeepOpening",Private).Invoke(world,new object[]{c.layer})),length);if(Mathf.Abs(p.x)<aperture)continue;float y=scene.PatientHeight(p.x,p.z);if(float.IsFinite(y))min=Mathf.Min(min,p.y-y);}return min;}
                            float targetError=0;
                            if(c.free){var expected=phase==SuturePhase.Cut?Field<FreeSutureBite>(view,"freeStroke").tip:phase==SuturePhase.Knot?(Vector3)typeof(SutureClosureView).GetMethod("ThreadTail",Private).Invoke(view,new object[]{false}):(Vector3)typeof(SutureClosureView).GetMethod("FreeNeedle",Private).Invoke(view,new object[]{profile.Get("needle.grip_fraction","ratio")});targetError=Vector3.Distance(right.WorkingTip,expected);Need(targetError<=profile.Get("needle.float_tolerance","m"),"Pose moved authored jaw off free working target case="+ci+" layer="+c.layer+" phase="+phase+" step="+step+" actual="+right.WorkingTip.ToString("R")+" expected="+expected.ToString("R")+" error="+R(targetError));}
                            var tipView=camera.WorldToViewportPoint(right.WorkingTip);var supportView=camera.WorldToViewportPoint(left.SupportWitness);
                            float lmin=Min(lm),rmin=Min(rm);bool failed=cross!=0||toolCross!=0||lmin<-profile.Get("needle.float_tolerance","m")||rmin<-profile.Get("needle.float_tolerance","m");if(failed)failures++;
                            string name=frames.ToString("D4")+"-c"+ci+"-"+phase+"-"+viewName+"-"+step+".png";Capture(camera,Path.Combine(folder,name));var pcam=camera.transform.position;var rot=camera.transform.rotation;
                            rows.AppendLine(string.Join(",",new[]{ci.ToString(),c.layer.ToString(),c.method.ToString(),c.free.ToString(),c.poor.ToString(),c.stitch.ToString(),phase.ToString(),step.ToString(),R(amount),c.boundary?"operative-boundary":viewName,R(yaw),Time.frameCount.ToString(),Time.realtimeSinceStartupAsDouble.ToString("R",CultureInfo.InvariantCulture),float.IsFinite(lmin)?R(lmin):"NA",float.IsFinite(rmin)?R(rmin):"NA",cross.ToString(),toolCross.ToString(),c.free?R(targetError):"NA",R(tipView.x),R(tipView.y),R(supportView.x),R(supportView.y),R(camera.fieldOfView),R(camera.lensShift.y),R(pcam.x),R(pcam.y),R(pcam.z),R(rot.x),R(rot.y),R(rot.z),R(rot.w),name,failed?"solid-contact-review-required":!float.IsFinite(lmin)||!float.IsFinite(rmin)?"surface-uncovered-crossings-clear":"sampled-clear"}));frames++;File.WriteAllText(Path.Combine(folder,"frames.csv"),rows.ToString());
                        }
                        if(c.free){var result=view.FinishFree(Field<FreeSutureBite>(view,"freeStroke").tip,phase==SuturePhase.Drive&&c.poor?world.ExamDepthDefault:0);File.WriteAllText(Path.Combine(folder,"release-c"+ci+"-"+phase+"-"+viewName+".json"),JsonUtility.ToJson(result));}
                        view.EndStroke();
                    }
                }
                Need(frames==expectedFrames&&frames>0,"Finite matrix coverage differs");
                File.WriteAllText(Path.Combine(folder,"classification.txt"),"programmedTrajectory=true OSInput=false earnedActions=false clinicalValidation=false\n"+frames+" ordered Player EOF samples; cuts have static pre-release blades, not invented blade animation. Exact edge/triangle crossings exclude no glove/tool geometry. Signed ventral skin sampling excludes current aperture and does not prove whole closed-volume collision. Bad free paths and intended contact require interpretation; failures preserved, not hidden.\nmodule="+typeof(SurgerySession).Module.ModuleVersionId+"\n");
                Debug.Log("DCL_SUTURE_ANIMATION frames="+frames+" contactReviewFrames="+failures+" programmedTrajectory=true OSInput=false earnedActions=false");
            }
            finally{File.WriteAllText(Path.Combine(folder,"frames.csv"),rows.ToString());Physics.queriesHitBackfaces=backfaces;foreach(var mesh in readbackMeshes.Values)Destroy(mesh);readbackMeshes.Clear();}
        }

        static Texture2D ReadGPU(Texture2D source)
        {
            var prior=RenderTexture.active;var target=RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);Texture2D pixels=null;
            try{Graphics.Blit(source,target);RenderTexture.active=target;pixels=new Texture2D(source.width,source.height,TextureFormat.RGBAFloat,false,true){wrapMode=source.wrapMode,filterMode=source.filterMode};pixels.ReadPixels(new Rect(0,0,source.width,source.height),0,0);pixels.Apply();return pixels;}
            catch{if(pixels!=null)Destroy(pixels);throw;}finally{RenderTexture.active=prior;RenderTexture.ReleaseTemporary(target);}
        }
        static void Capture(Camera camera,string path)
        {
            var previous=RenderTexture.active;var previousTarget=camera.targetTexture;RenderTexture target=null;Texture2D pixels=null;
            try{target=new RenderTexture(Screen.width,Screen.height,24);pixels=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);camera.targetTexture=target;camera.Render();RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);pixels.Apply();var raw=pixels.EncodeToPNG();using(var file=new FileStream(path,FileMode.CreateNew))file.Write(raw,0,raw.Length);}
            finally{camera.targetTexture=previousTarget;RenderTexture.active=previous;if(target!=null){target.Release();Destroy(target);}if(pixels!=null)Destroy(pixels);}
            Need(camera.targetTexture==previousTarget&&RenderTexture.active==previous,"Diagnostic camera targets not restored");
        }
    }
}
