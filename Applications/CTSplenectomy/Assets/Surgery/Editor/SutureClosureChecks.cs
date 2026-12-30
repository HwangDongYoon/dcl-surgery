using System;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Reflection.Metadata;
using DCL.Surgery;
using UnityEngine;

public static class SutureClosureChecks
{
    static void CheckCompiledSource()
    {
        var assembly=typeof(SutureClosure).Assembly;string path=Path.GetFullPath("Library/ScriptAssemblies/Assembly-CSharp.dll");
        var evidence=LoadedModuleAudit.Capture(assembly,AssemblyExtension.GetLoadedAssemblyPath(assembly),path);
        Debug.Log("DCL_SUTURE_MODULE "+JsonUtility.ToJson(evidence));Need(evidence.status=="MATCH","Loaded source-check module differs from physical original");
        var expected=new System.Collections.Generic.HashSet<string>{"SutureClosure.cs","SutureClosureView.cs","SutureSkinBridge.cs","SutureSkinResponse.cs","SurfaceProjection.cs","SurgerySession.cs","SurgeryWorld.cs","OperativeToolHand.cs","SurgeryUI.cs","SutureSeamAudit.cs","ProcedureVisuals.cs"};
        using(var stream=File.OpenRead(Path.ChangeExtension(path,"pdb")))using(var provider=MetadataReaderProvider.FromPortablePdbStream(stream))
        {
            var reader=provider.GetMetadataReader();
            foreach(var handle in reader.Documents)
            {
                var document=reader.GetDocument(handle);string name=reader.GetString(document.Name);string file=Path.GetFileName(name);
                if(!expected.Remove(file))continue;
                var raw=File.ReadAllBytes(Path.GetFullPath(name));byte[] computed;
                var algorithm=reader.GetGuid(document.HashAlgorithm);
                Need(algorithm==new Guid("8829d00f-11b8-4213-878b-770e8597ac16")||algorithm==new Guid("ff1816ec-aa5e-4d10-87f7-6f4963833460"),"Unknown source checksum algorithm");
                using(HashAlgorithm hash=algorithm==new Guid("8829d00f-11b8-4213-878b-770e8597ac16")?(HashAlgorithm)SHA256.Create():SHA1.Create())computed=hash.ComputeHash(raw);
                Need(computed.SequenceEqual(reader.GetBlobBytes(document.Hash)),"Compiled PDB/source document differs: "+name);
                using(var hash=SHA256.Create())Debug.Log("DCL_SUTURE_COMPILED_SOURCE "+name+" bytes="+raw.Length+" sha256="+BitConverter.ToString(hash.ComputeHash(raw)).Replace("-","").ToLowerInvariant());
            }
        }
        Need(expected.Count==0,"Required compiled source document missing from PDB");
    }
    static int checks;
    static void Need(bool ok,string label){checks++;if(!ok)throw new InvalidOperationException(label);}
    public static void CheckAndBuild(){Check();BuildMac.Build();}
    public static void CheckSupportAndBuild()
    {
        CheckCompiledSource();
        var root=new GameObject("Focused original support contact check263");
        try{var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();world.Initialize(session);world.SetStage(3,new System.Collections.Generic.HashSet<int>(),false,false,false);world.VerifyHandPresentation();}
        finally{UnityEngine.Object.DestroyImmediate(root);}
        BuildMac.Build();
    }
    public static void CheckCutAndBuild(){CheckClosureBundle();BuildMac.Build();}
    public static void CheckClosureAndBuildWindows(){if(Application.platform!=RuntimePlatform.WindowsEditor)throw new InvalidOperationException("Windows Editor required");CheckClosureBundle();BuildMac.BuildWindows();}
    public static void CheckClosureBundle()
    {
        CheckCompiledSource();var p=SurgeryProfile.Load();float tolerance=p.Get("needle.float_tolerance","m");
        var root=new GameObject("Focused actual cut presentation");var material=new Material(Shader.Find("DCL/PatientCutaway"));
        try
        {
            var scene=root.AddComponent<ExistingSurgicalScene>();scene.Load(material);Need(scene.Available,"Original patient source required");
            int count=SurgerySession.Steps[13].count;
            using(var view=new SutureClosureView(root.transform,scene.PatientFilters(),p,scene.FieldZ,count,material,material,_=>{}))
                foreach(SutureMethod method in Enum.GetValues(typeof(SutureMethod)))
                {
                    int done=method==SutureMethod.Interrupted?0:count-1;
                    var state=new SutureClosureState{method=method,phase=SuturePhase.Knot};view.SetTool(8);
                    Vector3 firstRight=default,left=default;
                    foreach(float amount in new[]{0f,.5f,1f})
                    {
                        view.Apply(state,done,true,amount);
                        var work=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Thread supported between both hands");
                        Need(!root.GetComponentsInChildren<LineRenderer>().Any(l=>l.name=="Rigid curved needle driven through skin"),"Tying holder cannot retain a disconnected needle");
                        Need(view.TrySupportTarget(out var support,out _,out _,out var attachment)&&Vector3.Distance(support,work.GetPosition(0))<=tolerance&&attachment.StartsWith("thread-tail/"),"Left hand supports the displayed free tail");
                        if(amount==0){left=support;firstRight=work.GetPosition(2);}
                        else Need(Vector3.Distance(left,support)<=tolerance,"Left thread support stays registered while right tail moves");
                        if(amount==1)Need(Vector3.Distance(firstRight,work.GetPosition(2))>tolerance,"Right knot tail follows tying progress");
                    }
                    state.phase=SuturePhase.Cut;view.Apply(state,done,true);
                    Need(!root.GetComponentsInChildren<LineRenderer>().Any(l=>l.name=="Rigid curved needle driven through skin"),"Parked tying needle cannot reappear before scissors selection");
                    var target=view.Guide()[0]+Vector3.up*p.Get("needle.thread_lift","m");
                    view.SetTool(-1);
                    Need(!root.GetComponentsInChildren<LineRenderer>().Any(l=>l.name=="Rigid curved needle driven through skin"||l.name=="Eye to tissue holes and free thread"),"Resume without holder parks needle and working strand");
                    view.SetTool(7);var lines=root.GetComponentsInChildren<LineRenderer>();
                    Need(!lines.Any(l=>l.name=="Rigid curved needle driven through skin"||l.name=="Eye to tissue holes and free thread"),"Scissors handoff removes parked needle and working strand");
                    var tails=lines.Single(l=>l.name=="Pending cut thread tails");
                    Need(tails.positionCount==3&&Vector3.Distance(tails.GetPosition(1),target)<=tolerance,"Visible tails match existing scissors working point");
                    state.NextStitch();view.Apply(state,done+1,true);
                    Need(!root.GetComponentsInChildren<LineRenderer>().Any(l=>l.name=="Pending cut thread tails"),"Accepted Cut removes pending geometry");
                    if(method!=SutureMethod.Interrupted)
                        Need(Vector3.Distance(root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Continuous cut thread tails").GetPosition(1),target)<=tolerance,"Terminal tails retain same cut point");
                    view.Apply(state,count,true);
                    foreach(float z in new[]{p.Get("suture.z_start","m"),0,p.Get("suture.z_end","m")})
                    {
                        float o=view.Opening(z);Debug.Log("DCL_CLOSURE_BUNDLE_RESIDUAL method="+method+" z="+z.ToString("R")+" opening="+o.ToString("R")+" gapM="+(2*o*view.RestOpeningHalfWidth(z)).ToString("R"));
                        Need(o==view.MeasuredOpening(z)&&o<1,"Completed cutaway shows the measured narrowed skin across the sutured span");
                    }
                }
            using(var view=new SutureClosureView(root.transform,scene.PatientFilters(),p,scene.FieldZ,count,material,material,_=>{}))
            {
                var a=view.Anchor(0,false);var b=view.Anchor(0,true);
                var state=new SutureClosureState{free=true,phase=SuturePhase.Knot,bites=new[]{new FreeSutureBite{entry=a,exit=b,tip=b,actualExit=b,emerged=true}}};
                view.SetTool(8);view.Apply(state,0,true);var origin=view.Guide()[0];
                Vector3 learner=origin+Vector3.up*p.Get("hand.tie_lift","m");view.SetFreePointer(learner);
                foreach(var right in new[]{Vector3.right,Vector3.forward,Vector3.back})
                {
                    view.SetSurgeonFrame(right);
                    var line=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Thread supported between both hands");
                    Need(view.TrySupportTarget(out var support,out _,out _,out _)&&Vector3.Distance(support,line.GetPosition(0))<=tolerance,"Free support follows the rendered strand");
                    Need(Vector3.Distance(line.GetPosition(2),learner)<=tolerance,"Surgeon frame cannot move the learner's end");
                    Need(Vector3.Distance(line.GetPosition(0)-line.GetPosition(1),-right*p.Get("hand.tie_span","m")+Vector3.up*p.Get("hand.tie_lift","m"))<=tolerance,"Free support uses surgeon lateral frame");
                }
                state.phase=SuturePhase.Cut;view.Apply(state,0,true);view.SetTool(7);
                var tail=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Supported free tail before cut");
                Need(view.TrySupportTarget(out var held,out _,out _,out _)&&Vector3.Distance(held,tail.GetPosition(0))<=tolerance,"Cut support stays on its displayed strand endpoint");
            }
            Debug.Log("DCL_CLOSURE_BUNDLE_VIEW PASS methods=3 bilateralThreadTails=true needleParked=true terminalApertureMeasured=true clinicalValidation=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(material);}
    }
    public static void Check()
    {
        CheckCompiledSource();
        var p=SurgeryProfile.Load();float F(string id)=>p.Get(id,"m");var model=new SutureClosure(p);float tolerance=F("needle.float_tolerance");
        var entry=new Vector3(-F("suture.right_x"),F("suture.surface_y"),F("suture.z_start"));
        var exit=new Vector3(F("suture.right_x"),entry.y+F("needle.bite_depth"),entry.z);
        Need(Vector3.Distance(model.NeedlePoint(entry,exit,0,0),entry)<tolerance,"Exact tilted entry attachment");
        Need(Vector3.Distance(model.NeedlePoint(entry,exit,1,1),exit)<tolerance,"Exact tilted exit attachment");
        float length=0;for(int i=1;i<model.Samples;i++)length+=Vector3.Distance(model.NeedlePoint(entry,exit,0,(float)i/(model.Samples-1)),model.NeedlePoint(entry,exit,0,(float)(i-1)/(model.Samples-1)));
        float drivenLength=0;for(int i=1;i<model.Samples;i++)drivenLength+=Vector3.Distance(model.NeedlePoint(entry,exit,1,(float)i/(model.Samples-1)),model.NeedlePoint(entry,exit,1,(float)(i-1)/(model.Samples-1)));
        Need(Mathf.Abs(length-drivenLength)<tolerance,"Rigid needle arc length conserved");
        var state=new SutureClosureState();Need(state.Valid()&&!state.Accept(false)&&state.phase==SuturePhase.Contact,"Rejected phase unchanged");
        for(int i=0;i<(int)SuturePhase.Locked;i++)Need(state.Accept(true),"Direct accepted phase "+i);
        Need(!state.Valid()&&!state.Accept(true),"Transient locked cannot serialize or advance");state.NextStitch();Need(state.Valid(),"Next stitch reset");
        var root=new GameObject("Suture actual source check");var material=new Material(Shader.Find("DCL/PatientCutaway"));
        try
        {
            var scene=root.AddComponent<ExistingSurgicalScene>();scene.Load(material);Need(scene.Available,"Original exported patient source required");
            var filters=scene.PatientFilters().ToArray();var original=filters.Select(f=>f.sharedMesh).ToArray();var rest=original.Select(m=>m.vertices).ToArray();
            using(var bridge=new SutureSkinBridge(filters,p,scene.FieldZ,SurgerySession.Steps[13].count*2+2))
            {
                var a=bridge.Bind(-F("suture.right_x"),scene.FieldZ);var b=bridge.Bind(F("suture.right_x"),scene.FieldZ);
                var before=bridge.Position(a);Need(Vector3.Distance(before,a.Rest)<tolerance,"Actual rest triangle attachment");
                var pull=new SutureSkinBridge.Driver("actual-contact",a,b,Vector3.down*F("needle.contact_indent"),Vector3.zero,F("needle.influence_z"),1,false);
                bridge.Apply(new[]{pull});var after=bridge.Position(a);Need(after.y<before.y,"Uploaded actual patient follows local contact");
                Need(Vector3.Distance(bridge.Position(b),b.Rest)<F("needle.contact_indent"),"Neighbour response finite and bounded");
                bridge.Apply(Array.Empty<SutureSkinBridge.Driver>());Need(bridge.Position(a).Equals(before),"Cancel exact uploaded rest anchor");
                for(int i=0;i<original.Length;i++)Need(original[i].vertices.SequenceEqual(rest[i]),"Source vertices immutable "+i);
            }
            for(int i=0;i<filters.Length;i++)Need(filters[i].sharedMesh==original[i],"Dispose original binding restored "+i);
            var thread=new Material(Shader.Find("DCL/StandardLit"));
            try
            {
                using(var view=new SutureClosureView(root.transform,filters,p,scene.FieldZ,SurgerySession.Steps[13].count,thread,thread,_=>{}))
                {
                    var value=new SutureClosureState();view.Apply(value,0,true);var anchor=view.Anchor(0,false);
                    view.SetTool(8);Need(root.GetComponentsInChildren<LineRenderer>().Any(l=>l.name=="Rigid curved needle driven through skin"),"Selected holder shows active needle");
                    view.SetTool(7);Need(!root.GetComponentsInChildren<LineRenderer>().Any(l=>l.name=="Rigid curved needle driven through skin"),"Pending bite cannot show phantom needle with scissors selected");view.SetTool(8);
                    foreach(SuturePhase phase in Enum.GetValues(typeof(SuturePhase)))
                    {value.phase=phase;view.Apply(value,0,true,1);Need(float.IsFinite(view.Anchor(0,false).y),"Actual skin phase finite "+phase);}
                    value.phase=SuturePhase.Contact;view.Apply(value,0,true);Need(view.Anchor(0,false).Equals(anchor),"In-flight reset exact skin");
                    float priorOpening=view.Opening(0);
                    for(int i=0;i<=SurgerySession.Steps[13].count;i++)
                    {
                        view.Apply(value,i,true);float current=view.Opening(0);
                        Need(float.IsFinite(current)&&current<=priorOpening,"Retained stitches cannot reopen the centre "+i);priorOpening=current;
                        if(i==1){Need(view.Opening(F("suture.z_start"))<1,"First stitch changes its local gap");Need(Mathf.Abs(view.Opening(F("suture.z_end"))-1)<tolerance,"Unsutured far end remains open");}
                        if(i==SurgerySession.Steps[13].count)foreach(float z in new[]{F("suture.z_start"),0,F("suture.z_end")})Need(view.Opening(z)==view.MeasuredOpening(z)&&view.Opening(z)<1,"Completed skin cutaway shows the measured narrowed skin across the sutured span");
                        Debug.Log("DCL_SUTURE_FIELD retained="+i+" openingCentre="+current);
                    }
                    view.Apply(value,0,false);Need(view.Anchor(0,false).Equals(anchor),"New case rest restored");
                    foreach(var method in new[]{SutureMethod.Continuous,SutureMethod.Intradermal})
                    {
                        view.SetTool(8);var boundary=new SutureClosureState{method=method,phase=SuturePhase.Contact};view.Apply(boundary,1,true);
                        var active=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Eye to tissue holes and free thread");
                        var carried=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="One retained continuous strand");
                        Need(active.GetPosition(0)==carried.GetPosition(carried.positionCount-1),"Active strand joins actual previous exit "+method);
                        boundary.phase=SuturePhase.Drive;view.Apply(boundary,1,true,1);var beforeEntry=view.Anchor(1,false);var beforeExit=view.Anchor(1,true);
                        boundary.phase=SuturePhase.PullThrough;view.Apply(boundary,1,true,0);
                        Need(view.Anchor(1,false)==beforeEntry&&view.Anchor(1,true)==beforeExit,"Drive to pull retains contact surface "+method);
                        view.Apply(boundary,1,true,1);beforeEntry=view.Anchor(1,false);beforeExit=view.Anchor(1,true);
                        boundary.phase=SuturePhase.Approximate;view.Apply(boundary,1,true,0);
                        Need(view.Anchor(1,false)==beforeEntry&&view.Anchor(1,true)==beforeExit,"Pull to approximation retains released surface "+method);
                        int last=SurgerySession.Steps[13].count-1;var terminal=new SutureClosureState{method=method,phase=SuturePhase.Cut};
                        view.Apply(terminal,last,true);var expected=view.Anchor(last,true);
                        Need(Vector3.Distance(view.Guide()[0],expected)<tolerance,"Terminal cut uses actual exit anchor "+method);
                        var currentKnot=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Current knot loop reduction").GetPosition(0);
                        Need(Vector3.Distance(currentKnot,expected+new Vector3(F("suture.width"),model.ThreadLift,0))<tolerance,"Current terminal knot follows actual cut anchor "+method);
                        terminal.phase=SuturePhase.Contact;view.Apply(terminal,last+1,true);
                        var retained=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Continuous terminal knot").GetPosition(0);
                        Need(Vector3.Distance(currentKnot,retained)<tolerance,"Terminal cut-to-retained anchor cannot jump "+method);
                    }
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(thread);}
            Debug.Log("DCL_SUTURE_CLOSURE PASS checks="+checks+" actualSourceTriangles=true floatUploadReadback=true clinicalValidation=false");
        }
        finally
        {
            foreach(var f in root.GetComponentsInChildren<MeshFilter>(true))UnityEngine.Object.DestroyImmediate(f.sharedMesh);
            UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(material);
        }
    }
}
