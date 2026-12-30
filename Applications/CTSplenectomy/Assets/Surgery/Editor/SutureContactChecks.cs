using System;
using System.IO;
using System.Linq;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;

// Focused sampled surface diagnostic; no earned-action, asset, camera-preset or save writes.
public static class SutureContactChecks
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,Private).GetValue(owner);
    public static void CheckAndBuild(){SutureClosureChecks.CheckClosureBundle();Check();BuildMac.Build();}
    public static void Check()
    {
        var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryContactOutput");
        if(at<0||at!=Array.LastIndexOf(args,"-surgeryContactOutput")||at>=args.Length-1||!Path.IsPathRooted(args[at+1]))throw new ArgumentException("Explicit contact output required");
        bool cutOnly=Array.IndexOf(args,"-surgeryContactCutOnly")>=0;
        string folder=args[at+1];if(Directory.Exists(folder))throw new IOException("New diagnostic directory required");Directory.CreateDirectory(folder);
        var root=new GameObject("Original rendered bilateral contact diagnostic274");
        bool backfaces=Physics.queriesHitBackfaces;Physics.queriesHitBackfaces=true;
        try
        {
            var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();world.Initialize(session);
            var render=typeof(SurgeryWorld).GetMethod("RenderState",Private);var pose=typeof(SurgeryWorld).GetMethod("PoseSupportHand",Private);
            var scene=Field<ExistingSurgicalScene>(world,"existing");var left=Field<OperativeToolHand>(world,"supportHand");var right=Field<OperativeToolHand>(world,"operativeHand");
            int failures=0;
            var rows=new System.Text.StringBuilder("method,stitch,phase,progress,pressed,left_alpha,right_alpha,left_skin_min_m,right_skin_min_m,hand_crossing_edges,tool_left_crossing_edges\n");
            typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,13);
            var profile=SurgeryProfile.Load();float width=profile.Get("cut.half_width","m")*profile.Get("closure.skin_initial","ratio"),length=profile.Get("cut.half_length","m");
            float tyingAlpha=profile.Get("hand.tying_alpha","ratio");
            foreach(var method in new[]{SutureMethod.Interrupted,SutureMethod.Intradermal})
            for(int stitch=0;stitch<6;stitch++)
            foreach(var phase in new[]{SuturePhase.Drive,SuturePhase.PullThrough,SuturePhase.Approximate,SuturePhase.Knot,SuturePhase.Cut})
                for(int step=0;step<=4;step+=2)
                foreach(bool pressed in cutOnly?new[]{false,true}:new[]{true})
                {
                    if(cutOnly&&(phase!=SuturePhase.Cut||step!=0||stitch!=0&&stitch!=5))continue;
                    if(stitch!=0&&stitch!=5&&(step==2||(phase!=SuturePhase.PullThrough&&phase!=SuturePhase.Approximate)))continue;
                    var records=Field<System.Collections.Generic.HashSet<int>[]>(session,"records");records[13].Clear();records[13].UnionWith(Enumerable.Range(0,stitch));
                    typeof(SurgerySession).GetProperty("SelectedTool").SetValue(session,phase==SuturePhase.Cut?7:8);
                    session.SkinSuture.method=method;session.SkinSuture.phase=phase;
                    world.SetStage(13,new System.Collections.Generic.HashSet<int>(Enumerable.Range(0,stitch)),false,false,false);
                    typeof(SurgeryWorld).GetField("skinSutureProgress",Private).SetValue(world,step/4f);render.Invoke(world,null);
                    right.Select(phase==SuturePhase.Cut?7:8);pose.Invoke(world,new object[]{pressed,true});
                    var lm=Field<VetLabXR.Redesign.Spatial.FullInfluenceHandSkin>(left,"sourceSkin").OutputTransform.GetComponent<MeshFilter>();
                    var rm=Field<VetLabXR.Redesign.Spatial.FullInfluenceHandSkin>(right,"sourceSkin").OutputTransform.GetComponent<MeshFilter>();
                    var view=Field<SutureClosureView>(world,"skinClosure");
                    Vector3 minAt=default;int minVertex=-1;float Min(MeshFilter f){float min=float.PositiveInfinity;var vs=f.sharedMesh.vertices;for(int vi=0;vi<vs.Length;vi++){var local=vs[vi];var p=f.transform.TransformPoint(local);float z=p.z-scene.FieldZ;float aperture=WoundOutline.HalfWidth(z,width*view.Opening(z),length);if(Mathf.Abs(p.x)<aperture)continue;float y=scene.PatientHeight(p.x,p.z);if(float.IsFinite(y)&&p.y-y<min){min=p.y-y;minAt=p;minVertex=vi;}}return min;}
                    if(method==SutureMethod.Intradermal&&stitch==0&&phase==SuturePhase.PullThrough&&step==0){foreach(var f in new[]{lm,rm}){using(var writer=new BinaryWriter(File.Create(Path.Combine(folder,f==lm?"left.mesh":"right.mesh")))){var vertices=f.sharedMesh.vertices;var tris=f.sharedMesh.triangles;writer.Write(vertices.Length);writer.Write(tris.Length);foreach(var v in vertices){var q=f.transform.TransformPoint(v);writer.Write(q.x);writer.Write(q.y);writer.Write(q.z);}foreach(int t in tris)writer.Write(t);}}var original=Field<Mesh>(left,"originalMesh");using(var writer=new BinaryWriter(File.Create(Path.Combine(folder,"weights.bin")))){using(var counts=original.GetBonesPerVertex())using(var weights=original.GetAllBoneWeights()){int offset=0;for(int k=0;k<counts.Length;k++){var dominant=weights[offset];for(int j=0;j<counts[k];j++){var q=weights[offset++];if(q.weight>dominant.weight)dominant=q;}writer.Write(dominant.boneIndex);}}}
                    File.WriteAllText(Path.Combine(folder,"support.txt"),"target="+left.SupportWitness.ToString("R")+" wrist="+left.Wrist.ToString("R")+" forearm="+left.Forearm.ToString("R")+" dorsal="+left.SupportDorsal.ToString("R"));}
                    int cross=Crossings(lm,new[]{rm})+Crossings(rm,new[]{lm});
                    var tools=right.GetComponentsInChildren<MeshFilter>().Where(f=>f!=rm&&f.GetComponent<Renderer>()?.enabled==true).ToArray();
                    int toolCross=Crossings(lm,tools)+tools.Sum(f=>Crossings(f,new[]{lm}));
                    float leftMin=Min(lm),rightMin=Min(rm);var rightMinAt=minAt;int rightMinVertex=minVertex;
                    // Knot/Cut: both hands hold the thread at the tying fade (hand.tying_alpha), in every suture method.
                    bool tying=phase==SuturePhase.Knot||phase==SuturePhase.Cut;
                    if(tying&&(left.Opacity!=tyingAlpha||right.Opacity!=tyingAlpha)){failures++;Debug.LogWarning("DCL_CONTACT274_ALPHA_FAIL "+method+" stitch="+stitch+" "+phase+" p="+(step/4f)+" left="+left.Opacity+" right="+right.Opacity);}
                    if(cross!=0||toolCross!=0||leftMin<-profile.Get("needle.float_tolerance","m")||rightMin<-profile.Get("needle.float_tolerance","m")){failures++;Debug.LogWarning("DCL_CONTACT274_FAIL "+method+" stitch="+stitch+" "+phase+" p="+(step/4f));}
                    rows.AppendLine(method+","+stitch+","+phase+","+(step/4f).ToString("R")+","+pressed+","+left.Opacity.ToString("R")+","+right.Opacity.ToString("R")+","+leftMin.ToString("R")+","+rightMin.ToString("R")+","+cross+","+toolCross);
                    Debug.Log("DCL_CONTACT274 "+method+" stitch="+stitch+" phase="+phase+" p="+(step/4f)+" pressed="+pressed+" leftAlpha="+left.Opacity+" rightAlpha="+right.Opacity+" leftTying="+left.Tying+" leftMin="+leftMin+" rightMin="+rightMin+" handCross="+cross+" toolLeftCross="+toolCross+" leftWrist="+left.Wrist.ToString("F3")+" leftForearm="+left.Forearm.ToString("F3")+" leftTarget="+left.SupportWitness.ToString("F3")+" rightWrist="+right.Wrist.ToString("F3")+" rightForearm="+right.Forearm.ToString("F3")+" rightTip="+right.WorkingTip.ToString("F3")+" rightLiftDeg="+right.LastLiftDegrees.ToString("F2")+" rightMinAt="+rightMinAt.ToString("F3")+" rightMinVertex="+rightMinVertex);
                }
            File.WriteAllText(Path.Combine(folder,"contacts.csv"),rows.ToString());
            if(failures!=0)throw new InvalidOperationException("Original glove contact failures="+failures);
            Debug.Log("DCL_CONTACT274 PASS original meshes, both-direction edge/triangle crossings and actual patient surface and Knot/Cut tying fade, six interrupted and six intradermal stitches");
        }
        finally{Physics.queriesHitBackfaces=backfaces;UnityEngine.Object.DestroyImmediate(root);}
    }
    static int Crossings(MeshFilter source,MeshFilter[] targets)=>SutureSeamAudit.Crossings(source,targets);
} 
