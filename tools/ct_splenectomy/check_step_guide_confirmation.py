#!/usr/bin/env python3
"""Execute the real guide methods/properties with pure CLR projection stubs.
No Unity launch, actual input, UI, or save-file claim. Output prefix must be new.
"""
import argparse
import pathlib
import subprocess

p=argparse.ArgumentParser()
p.add_argument('--world',type=pathlib.Path,required=True)
p.add_argument('--session',type=pathlib.Path,required=True)
p.add_argument('--readiness',type=pathlib.Path,required=True)
p.add_argument('--sdk',type=pathlib.Path,required=True)
p.add_argument('--output',type=pathlib.Path,required=True)
a=p.parse_args()
world=a.world.read_text(encoding='utf-8');session=a.session.read_text(encoding='utf-8')
methods=world[world.index('        public Vector2[] StepGuidePath('):world.index('        public void MoveInstrument(')]
drape=world[world.index('        public Vector2 DrapeEndScreenPoint('):world.index('        public int VisibleTieCount')]
release_start=session.index('                    if(index==DrapeNames.Length-1 && !selfTesting){')
release_end=session.index('                }else{if(index>=0',release_start)
release=session[release_start:release_end]
first_side=next((line for line in session.splitlines() if 'internal float FullDrapeFirstSide=>' in line),'internal float FullDrapeFirstSide=>fullDrapeFirstSide;')
properties='\n'.join(next(line for line in session.splitlines() if line.strip().startswith('public '+kind+' '+name+' =>') or line.strip().startswith('public '+kind+' '+name+'=>')) for kind,name in [('bool','CanAdvance'),('string','PreparationConfirmation')])
fixture=r'''
using System;
using System.Linq;
using System.Text.Json;
using DCL.Surgery;
struct Vector2 {
 public float x,y; public Vector2(float x,float y){this.x=x;this.y=y;}
 public static Vector2 up=>new Vector2(0,1); public static Vector2 down=>new Vector2(0,-1); public static Vector2 left=>new Vector2(-1,0); public static Vector2 right=>new Vector2(1,0);
 public static Vector2 operator+(Vector2 a,Vector2 b)=>new Vector2(a.x+b.x,a.y+b.y);
 public static Vector2 operator-(Vector2 a,Vector2 b)=>new Vector2(a.x-b.x,a.y-b.y);
 public static Vector2 operator*(Vector2 a,float b)=>new Vector2(a.x*b,a.y*b);
 public static bool operator==(Vector2 a,Vector2 b)=>a.x==b.x&&a.y==b.y;
 public static bool operator!=(Vector2 a,Vector2 b)=>!(a==b);
 public override bool Equals(object o)=>o is Vector2 b&&this==b;public override int GetHashCode()=>HashCode.Combine(x,y);
 public static float Distance(Vector2 a,Vector2 b)=>(float)Math.Sqrt((a.x-b.x)*(a.x-b.x)+(a.y-b.y)*(a.y-b.y));
}
struct Vector3 {
 public float magnitude=>(float)Math.Sqrt(x*x+y*y+z*z);
 public float x,y,z;public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
 public static Vector3 operator-(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
}
static class Mathf {public static float Sign(float value)=>Math.Sign(value);}
class ExistingFixture {public bool Available;public float FieldZ=7;}
class ClothFixture {public float ClothHeight(float x,float z)=>0;}
class CameraFixture {public Vector2 WorldToScreenPoint(Vector3 p)=>new Vector2(p.x,p.z);}
enum SuturePhase {Contact,Drive,PullThrough,Approximate,Knot,Cut,Locked}
class SutureFixture {public SuturePhase phase;}
class ClosureFixture {public string Label=>"phase";public Vector3[] Guide()=>Array.Empty<Vector3>();}
class Session {
 public SutureFixture SkinSuture=new SutureFixture();
 public bool IsHome=false,IsComplete=false,IsReviewOpen=false,ShowGuides=true,IsChecklistStage=false;
 public int StageIndex=3,CompletedActions=0,RequiredActions=4,ExpectedTool=2;
 public PreparationReadiness Preparation=new PreparationReadiness();
 public SurgeryWorld world;public float fullDrapeFirstSide;public string StatusMessage;public event Action Changed;
 public string[] DrapeNames=>new[]{"right","left","cranial","caudal","full"};
 public string FullDrapeDirectionLabel=>Preparation.fullDrapeDirection.ToString();
 bool selfTesting=false;public void SaveProgress(){} public void TryAction(int index,int tool){CompletedActions++;}
 __FIRST_SIDE__
 public void ReleaseFull(float x,float z){
  int index=DrapeNames.Length-1;var position=new Vector2(x,z);var strokeOrigin=new Vector2(0,0);
  float drapeBaseline=world.Interaction.Drapes[index];world.Interaction.Drapes[index]=1;
__RELEASE__
 }

__PROPERTIES__
}
class PathFixture {public Vector2[] Points={new Vector2(0,0),new Vector2(1,1),new Vector2(2,2)};}
class InteractionFixture {public float[] Drapes=new float[5];public PathFixture[] Prep=Enumerable.Range(0,4).Select(_=>new PathFixture()).ToArray(),Incision=Enumerable.Range(0,4).Select(_=>new PathFixture()).ToArray();}
class SurgeryWorld {
 public ClosureFixture skinClosure=null;
 public bool home=false,complete=false; public int stage=3; public Session session=new Session(); public InteractionFixture Interaction=new InteractionFixture();
 public float DrapeUnfoldDistance=>unfoldDistance;public float DrapeCompletionRatio=>1;
 // An unbounded finite projection fixture; actual patient/cloth field bounds require the native checks.
 public bool PointerInField(Vector2 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y);
 public float StrokeTravelPixels=1;public float F(string key,string unit)=>3;
 public Vector2 SweepScreenPoint(bool prep,int i)=>new Vector2(i,prep?1:2);
 public Vector2 SutureScreenPoint(int i,bool opposite)=>new Vector2(i,opposite?1:0);
 public Vector2 TargetScreenPoint(int i)=>new Vector2(i,0);
 public ExistingFixture existing=new ExistingFixture();ClothFixture procedureVisuals=new ClothFixture();CameraFixture cameraView=new CameraFixture();
 float unfoldDistance=2;public void RefreshInteraction(){}
 public Vector3 ScreenFieldPoint(Vector2 point)=>new Vector3(point.x,0,point.y-(existing.Available?existing.FieldZ:0));
__DRAPE__
 public Vector2 SupportScreenPoint=>new Vector2(8,8);
 public bool CanReleaseVascular(Vector2 p,int i)=>true; public bool CanReleaseForceps(Vector2 p,int i)=>true;
__METHODS__
}
class Saved {public PreparationReadiness preparation;public float fullDrapeFirstSide,amount;}
class Checks {
 static int count;static void Need(bool ok,string why){count++;if(!ok)throw new Exception(why);}
 static void Before(PreparationReadiness p){while(p.BeforeScrub!=null){var k=p.BeforeScrub;if(k=="bladder"||k=="prepuce")p.Choose(k,"not-needed");if(k=="performer")p.Choose(k,"same");if(k=="scrub")p.Choose(k,"rub");if(k=="gloves")p.Choose(k,"closed");if(!p.Confirm(k,false))throw new Exception("fixture prerequisite "+k);}}
 static JsonSerializerOptions json=new JsonSerializerOptions{IncludeFields=true,IgnoreReadOnlyProperties=true};
 static string Snapshot(PreparationReadiness p)=>JsonSerializer.Serialize(p,json);
 static int Main(){try{
  var w=new SurgeryWorld();Before(w.session.Preparation);
  for(int i=0;i<4;i++){w.session.CompletedActions=i;var path=w.StepGuidePath(out var start,out var end);Need(path.Length==3&&path[0]==w.SweepScreenPoint(true,0)&&path[2]==w.SweepScreenPoint(true,2),"scrub path "+i);Need(start.Contains("중앙")&&end.Contains("바깥"),"scrub captions "+i);w.VerifyStepGuide();}
  w.session.CompletedActions=4;Need(!w.session.CanAdvance&&w.session.PreparationConfirmation=="final-application","actual139 completed4/pending state");
  var state=Snapshot(w.session.Preparation);var pending=w.StepGuidePath(out var first,out var last);w.VerifyStepGuide();
  Need(pending.Length==1&&first.Contains("확인")&&last=="","pending is confirmation marker, not fifth scrub");Need(w.session.CompletedActions==4&&!w.session.CanAdvance&&Snapshot(w.session.Preparation)==state,"guide never confirms or advances");
  Need(!w.session.Preparation.Confirm("contact",true),"reverse final contact blocked");
  w.session.ShowGuides=false;Need(w.StepGuidePath(out _,out _).Length==0,"H hides pending guide");w.VerifyStepGuide();w.session.ShowGuides=true;
  while(w.session.PreparationConfirmation!=null){
   var key=w.session.PreparationConfirmation;state=Snapshot(w.session.Preparation);
   var restored=new SurgeryWorld();restored.session.CompletedActions=4;restored.session.Preparation=JsonSerializer.Deserialize<PreparationReadiness>(state,json);
   var rp=restored.StepGuidePath(out var rs,out var re);restored.VerifyStepGuide();Need(rp.Length==1&&rs==first&&re==""&&!restored.session.CanAdvance,"resumed pending marker "+key);Need(Snapshot(restored.session.Preparation)==state,"no fabricated resume confirmation "+key);
   Need(w.session.Preparation.Confirm(key,true),"explicit in-order final confirmation "+key);
  }
  Need(w.session.CanAdvance&&w.session.CompletedActions==4,"advance only after all final confirmations");Need(w.StepGuidePath(out _,out _).Length==0,"completed guide hidden");w.VerifyStepGuide();
  w.stage=4;w.session.StageIndex=4;w.session.CompletedActions=0;w.session.RequiredActions=5;var drape=w.StepGuidePath(out _,out _);w.VerifyStepGuide();Need(drape.Length==2&&drape[1]==w.DrapeEndScreenPoint(0),"next stage retains direct drape guide");
  w.stage=5;w.session.StageIndex=5;w.session.RequiredActions=4;for(int i=0;i<4;i++){w.session.CompletedActions=i;w.VerifyStepGuide();Need(w.StepGuidePath(out _,out _).Length==3,"incision path unchanged "+i);}
  w.stage=4;w.session.StageIndex=4;w.session.RequiredActions=5;w.session.CompletedActions=4;w.session.world=w;
  for(int i=0;i<4;i++){var delta=w.DrapeEndScreenPoint(i)-w.TargetScreenPoint(i);Need((i==1?delta.x<0:delta.x>0)&&delta.y==0,"quarter direction unchanged "+i);}
  foreach(bool offset in new[]{false,true})foreach(float side in new[]{-1f,1f}){
   w.existing.Available=offset;w.session.Preparation.fullDrapeDirection=0;w.session.fullDrapeFirstSide=0;w.Interaction.Drapes[4]=0;w.session.CompletedActions=4;
   for(int phase=0;phase<4;phase++){
    if(phase>0){
     // JSON represents the existing saved fields, not an invocation of production disk I/O/Resume.
     string saved=JsonSerializer.Serialize(new Saved{preparation=w.session.Preparation,fullDrapeFirstSide=w.session.fullDrapeFirstSide,amount=w.Interaction.Drapes[4]},json);
     var data=JsonSerializer.Deserialize<Saved>(saved,json);
     Need(PreparationReadiness.ValidSavedFullDrape(data.preparation,data.amount,false),"partial saved amount "+phase);
     w.session.Preparation=data.preparation.Copy();w.session.fullDrapeFirstSide=data.fullDrapeFirstSide;w.Interaction.Drapes[4]=data.amount;
    }
    w.VerifyStepGuide();var guide=w.StepGuidePath(out _,out _);var delta=w.ScreenFieldPoint(guide[1])-w.ScreenFieldPoint(guide[0]);
    Need(PreparationReadiness.AcceptFullDirection(phase,delta.x,delta.z,w.session.FullDrapeFirstSide),"actual guide accepted phase="+phase+" first="+side);
    var before=Snapshot(w.session.Preparation);float amount=w.Interaction.Drapes[4];
    // A vertical drag is wrong for phase0; all later phases reject the reverse of their guide.
    w.session.ReleaseFull(phase==0?0:-delta.x,phase==0?2:-delta.z);
    Need(Snapshot(w.session.Preparation)==before&&w.Interaction.Drapes[4]==amount&&w.session.CompletedActions==4,"wrong direction leaves earned progress "+phase);
    w.session.ReleaseFull(phase==0?side*2:delta.x,phase==0?0:delta.z);
    Need(w.session.Preparation.fullDrapeDirection==phase+1&&w.Interaction.Drapes[4]==(phase+1)/4f,"real non-selfTesting release phase "+phase);
    Need(w.session.FullDrapeFirstSide==side,"stored first side unchanged "+phase);
   }
   Need(w.session.CompletedActions==5,"full drape completes only after four directions");
  }
  Console.WriteLine("STEP_GUIDE_CONFIRMATION_SEAM PASS assertions="+count+" actual-extracted-methods=true projection-stubs=true engineLaunches=0 clinicalValidation=false");return 0;
 }catch(Exception e){Console.Error.WriteLine("STEP_GUIDE_CONFIRMATION_SEAM FAIL "+e);return 1;}}
}
'''.replace('__METHODS__',methods).replace('__PROPERTIES__',properties).replace('__DRAPE__',drape).replace('__FIRST_SIDE__',first_side).replace('__RELEASE__',release)
source=a.output.with_suffix('.cs');dll=a.output.with_suffix('.dll');rsp=a.output.with_suffix('.rsp');config=a.output.with_suffix('.runtimeconfig.json')
for path in [source,dll,rsp,config]:
    if path.exists():raise FileExistsError(path)
source.write_text(fixture,encoding='utf-8')
refs=sorted((a.sdk/'packs/Microsoft.NETCore.App.Ref').glob('*/ref/net8.0/*.dll'))
if not refs:raise RuntimeError('Installed net8 reference pack missing')
args=['-nologo','-target:exe','-out:'+str(dll)]+['-r:'+str(x) for x in refs]+[str(source),str(a.readiness)]
rsp.write_text('\n'.join('"'+x+'"' for x in args)+'\n',encoding='utf-8')
compiler=next((a.sdk/'sdk').glob('*/Roslyn/bincore/csc.dll'))
subprocess.run([str(a.sdk/'dotnet'),str(compiler),'@'+str(rsp)],check=True)
config.write_text('{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.21"}}}\n')
raise SystemExit(subprocess.run([str(a.sdk/'dotnet'),str(dll)]).returncode)
