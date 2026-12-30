using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using DCL.SoftTissue;
using DCL.Surgery.Kernels;

namespace DCL.Surgery
{
    // Positions and proxy shapes are display fixtures. CT geometry has its own immutable manifest.
    public sealed partial class SurgeryWorld : MonoBehaviour
    {
        SurgerySession session;
        ExistingSurgicalScene existing;
        Camera cameraView;
        DCL.Rendering.SourceDisplayProfile59 sourceDisplayLook;
        DCL.Rendering.SourceDirectionalLayout sourceLighting;
        Vector3 removedSpleenPosition,spleenDragOrigin;bool spleenPoseReturning,spleenSettling,supportSagPrepared,supportStillLastFrame;float spleenSupportBlend;
        SurgeryVisibilityAudit visibilityAudit;
        bool spleenDiagnosticRequested;bool tissueMotionCapture,skinProfile;
        Material skin, teal, thread, targetMat, doneMat, vesselMat, veinMat, arteryWallMat, veinWallMat, bloodMat, sealMat, fatMat, ligamentMat;
        GameObject body, organs, bones, spleen, tumor, patientAsset, toolAsset;
        readonly Dictionary<string,GameObject> referenceOrgans=new Dictionary<string,GameObject>();
        DerivedOrganDisplay organDisplay;
        public ProcedureInteraction Interaction {get;private set;}
        ProcedureVisuals procedureVisuals;TowelClampSet towelClamps;LimbTies limbTies;AbdominalRetractor retractor;
        SutureClosureView skinClosure,fasciaClosure,subcutisClosure;Texture2D closureMask,movedWoundMask;int woundBoundarySamples;readonly List<Material> movedWoundMaterials=new List<Material>();float skinSutureProgress;
        TissueOrganMotion spleenMotion;
        bool spleenMotionFault,explorationMotionFault,stomachAnchorBound,bowelAnchorBound,spleenAnchorBound;Vector3 stomachGrabAnchor,bowelGrabAnchor,spleenGrabAnchor,spleenGrabWeights;Vector2 spleenPointerScreen,explorationPointerScreen;int spleenGrabA,spleenGrabB,spleenGrabC;
        readonly int[] spleenGuideTriangles={-1,-1,-1};readonly Vector3[] spleenGuideWeights=new Vector3[3];readonly Matrix4x4[] spleenGuideCameras=new Matrix4x4[3],spleenGuideProjections=new Matrix4x4[3],spleenGuideTransforms=new Matrix4x4[3];
        internal const int SpleenGuideCandidatesPerCall=8;internal int SpleenGuideLastCandidates {get;private set;}
        readonly List<(float distance,int index,Vector2 screen)>[] spleenGuidePending=new List<(float distance,int index,Vector2 screen)>[3];readonly int[] spleenGuideNext=new int[3],spleenGuideWidths=new int[3],spleenGuideHeights=new int[3];readonly Matrix4x4[] spleenSearchCameras=new Matrix4x4[3],spleenSearchProjections=new Matrix4x4[3],spleenSearchTransforms=new Matrix4x4[3];
        readonly MeshFilter[] explorationGuideFilters=new MeshFilter[2];readonly int[] explorationGuideTriangles={-1,-1};readonly Vector3[] explorationGuideWeights=new Vector3[2];readonly Matrix4x4[] explorationGuideCameras=new Matrix4x4[2],explorationGuideProjections=new Matrix4x4[2],explorationGuideTransforms=new Matrix4x4[2];
        readonly List<(float distance,int index)>[] explorationGuidePending=new List<(float distance,int index)>[2];readonly int[] explorationGuideNext=new int[2],explorationGuideWidths=new int[2],explorationGuideHeights=new int[2];readonly MeshFilter[] explorationSearchFilters=new MeshFilter[2];readonly Matrix4x4[] explorationSearchCameras=new Matrix4x4[2],explorationSearchProjections=new Matrix4x4[2],explorationSearchTransforms=new Matrix4x4[2];
        internal int ExplorationGuideLastCandidates {get;private set;}
        readonly List<TissueOrganMotion> stomachMotion=new List<TissueOrganMotion>(),bowelMotion=new List<TissueOrganMotion>(),liverMotion=new List<TissueOrganMotion>();KidneyPairMotion kidneyPair;bool[] kidneyMask;
        internal bool spleenTetherPrototype;float spleenTetherSlack,spleenTetherMaximum;
        SoftTissueExploration softTissue;bool softTissueFault;   // E6, only with -surgerySoftTissueEngine
        internal bool organOmentumPrototype;internal bool spleenOmentumFollow;internal float organOmentumReach,organOmentumFollow;bool organOmentumAttempted,organOmentumBound,companionOmentumRelease;Vector3 organOmentumAnchor;bool spleenOmentumAttempted,spleenOmentumBound,spleenOmentumPending;Vector3 spleenOmentumAnchor,spleenOmentumStart;MeshFilter pendingOmentumFilter;int pendingOmentumIndex=-1;
        MeshFilter freeOrganFilter;int freeOrganA,freeOrganB,freeOrganC;Vector3 freeOrganWeights,freeOrganAnchor;Plane freeOrganPlane;Vector3 freeOrganStart;Vector2 freeOrganScreen;
        SutureClosureView ActiveClosure=>stage==11?fasciaClosure:stage==12?subcutisClosure:skinClosure;
        internal string CheckStitchRowForTest()=>SutureStandard.CheckRow(ActiveClosure.Row(),SurgeryProfile.Load(),PatientChoice.Current+" stage "+stage+" "+session.ActiveSuture.method);
        public string SkinSutureLabel=>session.FreeSutureMode&&session.ActiveSuture.phase==SuturePhase.Contact?"바늘이 들어갈 곳에서 나올 곳까지 끌기":session.FreeSutureMode&&session.ActiveSuture.phase==SuturePhase.Drive?$"바늘 자유 이동 · 깊이 {session.ExamDepthMillimetres:F1} mm":ActiveClosure?.Label;
        public float SkinSutureProgress=>skinSutureProgress;
        public string SkinSutureAuditState=>skinClosure.AuditState();
        public void BeginSkinSuture(){skinSutureProgress=0;ActiveClosure.BeginStroke();}
        public bool FinishSkinSuture(Vector2 point)=>ActiveClosure.AtEnd(point,cameraView,AcquireRadiusPixels);

        Texture2D incisionMask,prepMask;
        readonly List<int> targetIds=new List<int>();
        readonly List<GameObject> ties=new List<GameObject>(),clamps=new List<GameObject>();
        readonly List<GameObject> distalVessels=new List<GameObject>(),hilarTwigs=new List<GameObject>();readonly List<Vector3?> dividedExits=new List<Vector3?>();GameObject ligament,omentumSheet;Texture2D ligamentRelief;
        readonly List<Vector3[]> vesselPaths=new List<Vector3[]>();
        readonly List<Vector3> spleenSectionVertices=new List<Vector3>();
        OperativeToolHand operativeHand,supportHand;
        readonly Dictionary<string,Mesh> originalMeshes=new Dictionary<string,Mesh>(),smoothMeshes=new Dictionary<string,Mesh>();
        readonly Dictionary<Mesh,Task<SignedMeshDistance>> liverDistanceTasks=new Dictionary<Mesh,Task<SignedMeshDistance>>();
        sealed class BowelContactPreparation
        {
            internal SignedMeshDistance liver;internal BowelLiverWitness bowel;internal (int[] indices,float[] distances)? stomachWitness;internal bool allNear;internal Vector3[] liverVertices,bowelVertices,stomachVertices;internal int[] bowelTriangles,stomachTriangles;internal BowelLocalCorrection local,stomachLocal;
            internal bool Matches(Vector3[] liverVertices,int[] liverTriangles,Vector3[] vertices,int[] triangles,Vector3[] stomachPoints,int[] stomachFaces)
            {
                if(!liver.MatchesReference(liverVertices,liverTriangles)||vertices.Length!=bowelVertices.Length||triangles.Length!=bowelTriangles.Length||stomachPoints.Length!=stomachVertices.Length||stomachFaces.Length!=stomachTriangles.Length)return false;
                for(int i=0;i<vertices.Length;i++)if(!vertices[i].Equals(bowelVertices[i]))return false;for(int i=0;i<triangles.Length;i++)if(triangles[i]!=bowelTriangles[i])return false;for(int i=0;i<stomachPoints.Length;i++)if(!stomachPoints[i].Equals(stomachVertices[i]))return false;for(int i=0;i<stomachFaces.Length;i++)if(stomachFaces[i]!=stomachTriangles[i])return false;return true;
            }
        }
        Task<BowelContactPreparation> bowelPreparation;System.Threading.CancellationTokenSource bowelPreparationCancellation;Mesh bowelPreparationLiver,bowelPreparationStomach,bowelPreparationSource;bool bowelPreparationAllNear;readonly List<(Mesh liver,Mesh stomach,Mesh bowel,BowelContactPreparation data)> bowelTemplates=new List<(Mesh,Mesh,Mesh,BowelContactPreparation)>();
        int bowelContactVertex=-1;BowelLocalCorrection bowelLocal,stomachLocal;AsyncTripleBufferedTransaction organTransaction;SampledOrganContact transactionGuard;readonly TissueOrganMotion[] transactionOwners=new TissueOrganMotion[3];readonly bool[] organQueued=new bool[3],organReleaseAfter=new bool[3];readonly Vector3[] organAnchors=new Vector3[3],organOffsets=new Vector3[3];
        bool organRecoveryPaused,organTestTick;int passiveStillTicks;long passiveRestRevision=-1;internal int PassiveRestSkipsForTest;const int PassiveRestTicks=3;Task<AsyncTripleBufferedTransaction.Result> organWork;AsyncTripleBufferedTransaction runningOrganTransaction;System.Threading.CancellationTokenSource organWorkCancel;long organRevision,organWorkRevision,organInputRevision,organWorkInputRevision;bool workPathCompatible;bool[] workGrabs,workReleases;Vector3[] workAnchors,workOffsets;
        void InvalidateOrganWork(){organRevision++;if(organWork!=null&&!organWork.IsCompleted)organWorkCancel?.Cancel();}
        SampledOrganContact stomachLiverContact;
        bool organCleanupFault;
        internal bool OrganCleanupFaultForAsyncTest=>organCleanupFault;
        internal string OrganContactStatus {get;private set;}
        bool smoothSurface=true;
        public bool SmoothSurface=>smoothSurface;
        public void SetSurfaceFinishing(bool value){DisposeSoftTissue();DisposeStomachMotion(value==smoothSurface&&organDisplay!=null&&!organDisplay.UseFinished);smoothSurface=value;finishedOrgans=false;ApplySurfaceFinishing();ApplyOrganVisibility();if(referenceOrgans.ContainsKey("liver"))PrepareLiverDistance();}
        void ApplySurfaceFinishing(){foreach(var pair in referenceOrgans)pair.Value.GetComponent<MeshFilter>().sharedMesh=smoothSurface?smoothMeshes[pair.Key]:originalMeshes[pair.Key];}
        public bool PracticeMayoVisible=>existing.PracticeMayoVisible;
        public bool LegacyClothVisible=>existing.LegacyClothVisible;
        public bool DrapesClearSupport=>procedureVisuals.DrapesClearSupport;
        // The ties stay on the patient until the full drape is laid: its caudal side, over the hind legs, opens last.
        // The start page shows the bare patient, tied, whatever the case left behind it has reached: the learner sees which dog is chosen.
        bool LimbTiesUncovered=>home||Interaction.Drapes[Interaction.Drapes.Length-1]<1;
        internal bool LimbTiesShownForTest=>limbTies!=null&&limbTies.Shown;
        // Random numbers for the value noise of PatientCutaway: 64 a side, repeating, always the same.
        static Texture3D skinNoise;
        static void SkinNoise()
        {
            if(skinNoise==null){
                skinNoise=new Texture3D(64,64,64,UnityEngine.Experimental.Rendering.GraphicsFormat.R8_UNorm,UnityEngine.Experimental.Rendering.TextureCreationFlags.None){name="DCL skin noise",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
                var bytes=new byte[64*64*64];new System.Random(212).NextBytes(bytes);skinNoise.SetPixelData(bytes,0);skinNoise.Apply(false,true);
            }
            Shader.SetGlobalTexture("_DCLSkinNoise",skinNoise);
        }
        internal bool FullDrapeVisible=>procedureVisuals!=null&&procedureVisuals.FullDrapeVisible;
        // The folded full drape comes down only when the last clamp closes; a pull, an undone pull, a step back and a loaded case find it lying there.
        internal string PacketArrivalFault()
        {
            var kept=(float[])Interaction.Drapes.Clone();int last=kept.Length-1;string fault=null;
            void Pose(string name,int clamps,float full,bool up)
            {
                for(int i=0;i<last;i++)Interaction.Drapes[i]=i<4+clamps?1:0;Interaction.Drapes[last]=full;RenderState();
                if(procedureVisuals.PacketHeight>0!=up||towelClamps.Visible(0)!=(up||clamps<4))fault??=name+": height "+procedureVisuals.PacketHeight.ToString("F3")+", clamps "+(towelClamps.Visible(0)?"shown":"hidden");
            }
            Pose("three clamps",3,0,false);Pose("last clamp",4,0,true);Pose("pull while it comes down",4,.02f,false);Pose("pull undone",4,0,false);
            int at=stage;stage=5;RenderState();stage=at;Pose("back from the next stage",4,0,false);
            Array.Copy(kept,Interaction.Drapes,kept.Length);RenderState();return fault;
        }
        internal string FullDrapeSideFault()=>procedureVisuals.FullDrapeSideFault();
        internal float DrapeUnfoldRise(int steps)=>procedureVisuals.UnfoldRise(steps);
        internal Vector3[] DrapeVerticesForTest=>procedureVisuals.DrapeVerticesForTest;internal void CheckDrawnDrapeForTest()=>procedureVisuals.CheckDrawnDrapeForTest();internal Vector3[] FullDrapeAsDrawnForTest=>procedureVisuals.FullDrapeAsDrawnForTest;
        internal SutureSkinBridge SutureSkinForTest=>skinClosure.SkinForTest;
        internal Vector3[] MembranesForTest=>procedureVisuals.MembranesForTest;internal Vector3[] MembranesLaidAnewForTest(int explored)=>procedureVisuals.MembranesLaidAnewForTest(explored);
        internal int DrawQuartersForTest(out double milliseconds)=>procedureVisuals.DrawQuartersForTest(out milliseconds);
        internal int JumpDrapePointsForTest()=>procedureVisuals.JumpDrapePointsForTest();
        internal float DrapeWindowEdgeStandoff=>procedureVisuals.WindowEdgeStandoff;internal float DrapeFollowStep=>procedureVisuals.DrapeFollowStep;internal float DrapeFollowStepLimit=>F("drape.surface_clearance","m");internal float DrapeWindowEdgeLimit=>F("drape.window_edge_gap","m");
        static string DrapeCacheWritePath{get{var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryWriteDrapeCache");return at>=0&&at+1<args.Length?args[at+1]:null;}}
        DCL.SoftTissue.ClothDrape.Settings DrapePhysics()=>new DCL.SoftTissue.ClothDrape.Settings{gravity=F("softtissue.gravity","m"),duration=F("drape.cloth.duration","s"),substeps=(int)F("drape.cloth.substeps","count"),iterations=(int)F("drape.cloth.iterations","count"),bend=F("drape.cloth.bend_stiffness","ratio"),shear=F("drape.cloth.shear_stiffness","ratio"),compress=F("drape.cloth.compress_stiffness","ratio"),damping=F("drape.cloth.damping","ratio"),friction=F("drape.cloth.friction","ratio"),spacing=F("drape.cloth.sim_spacing","m"),cell=F("drape.cloth.grid_cell","m"),strainLimit=F("drape.cloth.strain_limit","ratio"),ply=F("drape.cloth.ply_gap","m"),self=F("drape.cloth.self_distance","m"),tentWidth=F("drape.cloth.tent_width","m"),tentSlope=F("drape.cloth.tent_slope","ratio"),shearLock=F("drape.cloth.shear_lock_angle","deg")};
        public int VisibleWoundWalls=>procedureVisuals.VisibleWallCount;
        public float WoundWidth=>procedureVisuals.WoundWidth;
        public bool HoldingTool=>operativeHand!=null&&operativeHand.HoldingTool;
        public bool ForearmVisible=>operativeHand!=null&&operativeHand.ForearmVisible;
        public float HandClearance=>operativeHand==null?0:operativeHand.SurfaceClearance;
        public bool SupportingHandVisible=>supportHand!=null&&supportHand.HoldingTool&&supportHand.ForearmVisible&&supportHand.LeftHand;
        public float HandContactSeparation=>supportHand==null||operativeHand==null?0:Vector3.Distance(supportHand.WorkingTip,operativeHand.WorkingTip);
        internal Vector2? HeldToolScreenPoint=>operativeHand!=null&&operativeHand.Shown&&operativeHand.ToolInHand?HandTipScreenPoint:(Vector2?)null;
        public Vector2 HandTipScreenPoint=>cameraView.WorldToScreenPoint(operativeHand.WorkingTip);
        float unfoldDistance;
        public float DrapeUnfoldDistance=>unfoldDistance;
        public float DrapeCompletionRatio=>F("drape.completion_ratio","ratio");
        // Window corner where two quarter drapes overlap; corner order matches SurgerySession.DrapeNames 4-7. Field-relative z.
        Vector3 ClampCorner(int k)=>new Vector3((k<2?-1:1)*F("drape.aperture_x","m"),0,(k%2==0?1:-1)*F("drape.aperture_z","m"));
        Vector3 ClampStaging(int k){var c=ClampCorner(k);return c+new Vector3(Mathf.Sign(c.x),0,Mathf.Sign(c.z)).normalized*F("drape.clamp_staging_offset","m");}
        Vector3 FieldWorld(Vector3 p){p.z+=existing.Available?existing.FieldZ:0;return p;}
        public float ClampTravel(int action)=>F("drape.clamp_staging_offset","m");
        public Vector2 DrapeEndScreenPoint(int index)
        {
            if(SurgerySession.IsClampAction(index)){var c=FieldWorld(ClampCorner(index-4));c.y=procedureVisuals.ClothHeight(c.x,c.z-(existing.Available?existing.FieldZ:0),3);return cameraView.WorldToScreenPoint(c);}
            var p=ScreenFieldPoint(TargetScreenPoint(index));
            if(index==session.DrapeNames.Length-1)
            {
                switch(session.Preparation.fullDrapeDirection)
                {
                    case 1:p.x-=session.FullDrapeFirstSide*unfoldDistance;break;
                    case 2:p.z+=unfoldDistance;break;
                    case 3:p.z-=unfoldDistance;break;
                    default:p.x+=unfoldDistance;break;
                }
            }
            else p+=SurgerySession.DrapeOutward(index)*unfoldDistance;
            p.z+=existing.Available?existing.FieldZ:0;p.y=procedureVisuals.ClothHeight(p.x,p.z-(existing.Available?existing.FieldZ:0));
            Vector2 start=TargetScreenPoint(index),end=cameraView.WorldToScreenPoint(p);
            var origin=ScreenFieldPoint(start);
            // Surface ray iteration can shorten the projected guide; use the same travel that input accepts.
            for(int i=0;i<(int)F("projection.ray_iterations","count");i++)
            {
                float travel=(ScreenFieldPoint(end)-origin).magnitude;
                if(!float.IsFinite(travel)||travel<=0)throw new InvalidOperationException("Drape guide has no finite unfolding travel.");
                if(travel>=unfoldDistance)break;
                end=start+(end-start)*(unfoldDistance/travel);
            }
            if(!PointerInField(end))
            {
                var outside=end;float low=0,high=1;
                for(int i=0;i<(int)F("projection.ray_iterations","count");i++)
                {
                    float mid=(low+high)/2;var candidate=Vector2.Lerp(start,outside,mid);
                    if(!PointerInField(candidate))high=mid;
                    else if((ScreenFieldPoint(candidate)-origin).magnitude<unfoldDistance*DrapeCompletionRatio)low=mid;
                    else return candidate;
                }
            }
            return end;
        }
        public int VisibleTieCount=>ties.Count;
        public int VisiblePatientStumpCount{get{int count=0;for(int i=0;i<vessels.Count;i++)if(vessels[i].activeInHierarchy&&BranchCut(i))count++;return count;}}
        public bool GuidesVisible=>StepGuidePath(out _,out _).Length>0;
        public float GuideScreenWidth=>F("guide.screen_width","px");
        public float GuideMarkerRadius=>F("guide.marker_radius","px");
        public bool SupportHandHoldingSpleen=>stage==8&&!home&&!anatomy&&exposureOffset!=Vector3.zero&&HilarBranchReady(ActiveHilarBranch)&&supportHand!=null&&!HandTieKnot(out _,out _);
        public bool PreciseGuideStart=>!home&&(stage==8||stage==9);
        public float GuideOutlineWidth=>F("guide.outline_width","px");
        public float GuideHighlightWidth=>F("guide.highlight_width","px");
        public float GuideEdgeAlpha=>F("guide.edge_alpha","ratio");
        public float GuideDash=>F("guide.dash","px");
        public float GuideGap=>F("guide.gap","px");
        public Color GuideColor{get{var color=C("guide.color");color.a=GuideAlpha;return color;}}
        // The antisepsis spiral is fainter so the stained skin stays visible under it.
        public float GuideAlpha=>stage==3?F("guide.prep_alpha","ratio"):F("guide.alpha","ratio");
        public Vector2 SweepScreenPoint(bool prep,int index)=>FieldScreenPoint((prep?Interaction.Prep[0]:Interaction.Incision[0]).Points[index]);
        public Vector2 FieldScreenPoint(Vector2 p){float z=p.y+(existing.Available?existing.FieldZ:0),y=existing.PatientHeight(p.x,z);return cameraView.WorldToScreenPoint(new Vector3(p.x,float.IsFinite(y)?y:F("gesture.plane_position.y","m"),z));}
        public Vector3 ScreenFieldPoint(Vector2 point){PointerOnPlane(point,out var world);world.z-=existing.Available?existing.FieldZ:0;return world;}
        public bool CanStartSweep(Vector2 screen,int step){if(!PointerInField(screen))return false;var path=step==3?Interaction.Prep[Mathf.Min(session.CompletedActions,ProcedureInteraction.PrepPasses-1)]:Interaction.Incision[Mathf.Min(session.CompletedActions,3)];var p=ScreenFieldPoint(screen);return path.Count>0||Vector2.Distance(new Vector2(p.x,p.z),path.Points[0])<= (step==3?F("sweep.swab_radius","m"):F("sweep.incision_radius","m"));}
        public bool Sweep(Vector2 a,Vector2 b,int step,int action){var from=ScreenFieldPoint(a);var to=ScreenFieldPoint(b);var path=step==3?Interaction.Prep[action]:Interaction.Incision[action];bool changed=path.Sweep(new Vector2(from.x,from.z),new Vector2(to.x,to.z));if(changed&&step!=3)SurgeryHaptics.Cut("skin","scalpel",to);if(step==3)Interaction.Paint(action,new Vector2(from.x,from.z),new Vector2(to.x,to.z));if(step==3&&inSessionUpdate)preparedSkinChanged=true;else if(changed||step==3){UpdateMasks();RenderState();}return changed;}
        public void PreviewDrape(int index,float progress){Interaction.Drapes[index]=Mathf.Clamp01(progress);RenderState();}
        public void RefreshInteraction(){UpdateMasks();RenderState();}
        bool finishedOrgans;
        public bool FinishedOrgansAvailable=>organDisplay!=null&&organDisplay.Available;
        public bool UseFinishedOrgans=>organDisplay!=null&&organDisplay.UseFinished;
        public string OrganDisplayStatus=>organDisplay?.Status;
        public string OrganDisplayCoverage=>organDisplay?.Coverage;
        public void SetOrganDisplay(bool finished){DisposeSoftTissue();DisposeStomachMotion();finishedOrgans=finished&&FinishedOrgansAvailable;if(!finished)SetSurfaceFinishing(false);ApplyOrganVisibility();}
        void ApplyOrganVisibility(){bool visible=!home&&!complete&&(anatomy||(stage==5&&Interaction.Incision[3].Count>0)||(stage>=6&&stage<=12));organs.SetActive(visible);organDisplay?.Apply(visible,finishedOrgans);if(!anatomy)referenceOrgans["candidate50"].SetActive(false);}
        public bool BonesVisible=>bones.activeInHierarchy;
        // Anatomy view: abdominal organs shown, bones and every non-abdominal renderer hidden.
        public bool AnatomyShown=>anatomy&&!home&&!complete&&organs.activeInHierarchy&&!bones.activeInHierarchy&&isolated.Count>0;
        public Vector3 CameraPosition=>cameraView.transform.position;
        public bool CameraBesidePatient=>Mathf.Abs(cameraView.transform.position.x-focus.x)>Mathf.Abs(cameraView.transform.position.z-focus.z);
        public Vector3 SpleenPosition=>spleen.transform.position;
        internal bool SpleenReturning=>spleenPoseReturning;
        internal bool SpleenGuideSearching=>spleenGuidePending[stage==6?0:SpleenSupported?2:1]!=null;
        public bool SpleenSupported=>!home&&!complete&&stage>=7&&stage<=9&&session.ActionInStage(7,0)&&!SpleenRemoved;
        public bool SpleenRemoved=>stage>=10||(stage==9&&done.Count==session.RequiredActions);
        // #225: out of the wound the spleen lies turned over about its long axis, so its hilum faces the wound and the branches, ties and cut
        // points lie in view instead of behind the organ. The removed specimen lies level on its tray (ResetSpleenPose).
        Quaternion SpleenRest=>supportSurface.rotation*Quaternion.AngleAxis(F("spleen.support_roll","deg"),Vector3.forward);
        public bool SupportVisible=>supportPad!=null&&supportPad.activeInHierarchy;
        internal bool PadStainWrong=>padStain!=null&&padStain.activeSelf!=SpleenSupported;
        public Vector3 SupportedSpleenPosition=>supportedSpleenPosition+exposureOffset;
        public Vector2 SupportScreenPoint=>cameraView.WorldToScreenPoint(SupportedSpleenPosition);
        readonly List<GameObject> drapes=new List<GameObject>(), sutures=new List<GameObject>(), targets=new List<GameObject>(), vessels=new List<GameObject>(), gauze=new List<GameObject>();
        // -surgeryFrameProfile: per-frame milliseconds of the hilar visual steps, read and cleared by the session each frame.
        public static bool FrameProfile;public static readonly double[] ProfileMs=new double[10]; // pedicles, vascular controls, spleen motion, whole render pass, suture support target, support hand pose, holder pose, suture tool select, tool drag, what follows a moved spleen
        static void Profile(int slot,long start){if(FrameProfile)ProfileMs[slot]+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
        readonly HashSet<int> done=new HashSet<int>();
        int stage; bool home, complete, anatomy;
        float yaw, elevation, distance;
        SurgeryProfile profile;
        public float AcquireRadiusPixels=>F("target.acquire_radius","px");
        public float StrokeTravelPixels=>F("gesture.min_travel","px");
        float F(string id,string unit)=>profile.Get(id,unit);
        bool ExpandedOrganContact=>Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryLegacyOrganContact")<0;
        bool CompliantOrganGrab=>Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryRigidOrganGrab")<0;
        // Opt-in engineering proxy; not measured anatomy or clinical tissue mechanics.
        static readonly bool DevelopmentPassiveOrgans=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryPassiveOrganPrototype")>=0;
        float PassiveEndSupportScale(string organ)
        {
            if(!DevelopmentPassiveOrgans||stage!=6||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryPassiveAsymmetricSupport")<0)return 1;
            switch(organ)
            {
                case "liver": return F("liver.passive_end_support_scale","ratio");
                case "stomach": return F("stomach.passive_end_support_scale","ratio");
                case "bowel": return F("bowel.passive_end_support_scale","ratio");
                default: throw new ArgumentException("Unknown passive organ support");
            }
        }
        // Dev passive path only: softens every gravity support constraint of an organ (not the grip), so organs can sag by different amounts.
        // The older asymmetric end-support experiment keeps neutral support; combining both inverted faces in a 120-tick probe.
        float PassiveSupportScale(string organ)=>DevelopmentPassiveOrgans&&stage==6&&(organ=="liver"||organ=="stomach"||organ=="bowel")&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryPassiveAsymmetricSupport")<0?F(organ+".passive_support_scale","ratio"):1;
        (float compliance,float inverseMass,float damping) OrganMotionSettings(string organ)
        {
            switch(organ)
            {
                case "liver": return (F("liver.motion.compliance","ratio"),F("liver.motion.inverse_mass","ratio"),F("liver.motion.damping","ratio"));
                case "stomach": return (F("stomach.motion.compliance","ratio"),F("stomach.motion.inverse_mass","ratio"),F("stomach.motion.damping","ratio"));
                case "bowel": return (F("bowel.motion.compliance","ratio"),F("bowel.motion.inverse_mass","ratio"),F("bowel.motion.damping","ratio"));
                case "kidney": return (F("kidney.motion.compliance","ratio"),F("kidney.motion.inverse_mass","ratio"),F("kidney.motion.damping","ratio"));
                case "peritoneum": return (F("peritoneum.motion.compliance","ratio"),F("peritoneum.motion.inverse_mass","ratio"),F("peritoneum.motion.damping","ratio"));
                case "omentum": return (F("omentum.motion.compliance","ratio"),F("omentum.motion.inverse_mass","ratio"),F("omentum.motion.damping","ratio"));
                default: throw new ArgumentException("Unknown organ motion profile");
            }
        }

        Vector3 V(string id,string unit)=>profile.Vector(id,unit);
        Color C(string id)=>profile.Color(id);
        Vector3 focus=Vector3.zero;
        GameObject gesture;
        GameObject supportPad,padStain,specimenTray;Material drapeCloth;
        MeshCollider supportPadCollider;
        Pose supportSurface;
        Vector3 supportedSpleenPosition,exposureOffset;
        // Synchronous startup (batch, tests, editor probes); the loading screen steps InitializeSteps frame by frame instead (LoadingScreen.cs).
        // Its first step (camera, MSAA, ambient, reflection probe) must run before any frame is drawn: drawn after a loading frame, the scene renders differently.
        // Batch mode never renders a realtime probe, so review captures lacked the sky reflection of the real window and came out darker and more
        // saturated (#373). There the same sky is drawn into a cube map for the probe, once the lights exist, as the sky depends on them. Not in the
        // self-tests, which run without graphics.
        void CaptureSkyReflection()
        {
            var probe=GetComponentInChildren<ReflectionProbe>();
            if(!Application.isBatchMode||SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null||probe==null)return;
            var sky=new RenderTexture(probe.resolution,probe.resolution,0,RenderTextureFormat.ARGBHalf){dimension=TextureDimension.Cube,useMipMap=true};
            var skyCamera=new GameObject("Capture sky").AddComponent<Camera>();skyCamera.enabled=false;skyCamera.cullingMask=0;skyCamera.clearFlags=CameraClearFlags.Skybox;
            Debug.Log("DCL_CAPTURE_SKY rendered="+skyCamera.RenderToCubemap(sky));Destroy(skyCamera.gameObject);
            probe.mode=ReflectionProbeMode.Custom;probe.customBakedTexture=sky;
        }
        public void Initialize(SurgerySession owner){var steps=InitializeSteps(owner);while(steps.MoveNext()){}}
        internal System.Collections.IEnumerator InitializeSteps(SurgerySession owner)
        {
            tissueMotionCapture=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTissueMotionCapture")>=0;skinProfile=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySkinProfile")>=0;
            session=owner;profile=SurgeryProfile.Load();organOmentumPrototype=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoOrganOmentumFollow")<0&&ExpandedOrganContact&&CompliantOrganGrab;spleenOmentumFollow=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSpleenOmentumFollow")<0;spleenTetherPrototype=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSpleenTether")<0;spleenTetherSlack=F("spleen.tether.slack_strain","ratio");spleenTetherMaximum=F("spleen.tether.max_strain","ratio");organOmentumReach=F("explore.omentum_follow.reach","m");organOmentumFollow=F("explore.omentum_follow.fraction","ratio");if(organOmentumPrototype&&(!ExpandedOrganContact||!CompliantOrganGrab))throw new InvalidOperationException("Omentum follow requires expanded contact and compliant grab");
            StartupPhase.Mark("profile");
            cameraView=new GameObject("Surgical camera").AddComponent<Camera>();
            cameraView.tag="MainCamera"; cameraView.clearFlags=CameraClearFlags.SolidColor;
            // Batch mode keeps a default 4:3 screen whatever -screen-width/-height say, so batch tests and captures take the requested aspect
            // from them: the stage 6-10 close view fits to the viewport (#290), and a 4:3-only batch self-test missed a wide-window failure (#292).
            if(Application.isBatchMode){var args=Environment.GetCommandLineArgs();int Arg(string flag){int i=Array.IndexOf(args,flag);return i>=0&&i+1<args.Length&&int.TryParse(args[i+1],out int v)&&v>0?v:0;}int w=Arg("-screen-width"),h=Arg("-screen-height");if(w>0&&h>0)cameraView.aspect=(float)w/h;}
            cameraView.backgroundColor=C("camera.background");cameraView.nearClipPlane=F("camera.near_clip","m");cameraView.farClipPlane=F("camera.far_clip","m");cameraView.fieldOfView=F("camera.fov","deg");
            cameraView.gameObject.AddComponent<HighlightRolloff>().Configure(F("render.highlight_knee","linear_rgb"),F("render.highlight_desaturate","ratio")); // soft shoulder instead of the hard clip at 1 (#225 Goal A, #248 item 4)
            QualitySettings.antiAliasing=(int)F("render.msaa","count");if(GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)urp.msaaSampleCount=(int)F("render.msaa","count"); // URP reads MSAA from its asset
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=C("light.ambient");
            // A code-built scene has no baked lighting data: URP then reflects UnityBlackCube, while built-in reflected the procedural skybox.
            // Render the skybox once into a scene-wide realtime probe so URP keeps the built-in environment reflection (URP stage 1, 2026-12-04).
            // The sky is seen only in reflections: the camera clears to a colour and the ambient light is flat (N26, N37).
            RenderSettings.skybox=new Material(Shader.Find("DCL/SoftHorizonSky")){name="Reflected surroundings"};
            if(GraphicsSettings.currentRenderPipeline!=null){var probe=new GameObject("Skybox reflection").AddComponent<ReflectionProbe>();probe.transform.SetParent(transform,false);probe.mode=ReflectionProbeMode.Realtime;probe.refreshMode=ReflectionProbeRefreshMode.ViaScripting;probe.timeSlicingMode=ReflectionProbeTimeSlicingMode.NoTimeSlicing;probe.cullingMask=0;probe.clearFlags=ReflectionProbeClearFlags.Skybox;probe.size=Vector3.one*1000;probe.resolution=128;probe.hdr=true;probe.RenderProbe();}
            StartupPhase.Mark("camera_lights");

            keyLight=LightAt("Operating lamp",V("light.key_rotation","deg"),F("light.key_intensity","relative_intensity"),C("light.key_color"));
            fillLight=LightAt("Soft fill",V("light.fill_rotation","deg"),F("light.fill_intensity","relative_intensity"),C("light.fill_color"));
            OperativeToolHand.IdleSwayDegrees=F("hand.idle_sway","deg");OperativeToolHand.IdleSwayHz=F("hand.idle_sway_rate","per_s");
            breathPeriod=F("breathing.period","s");breathRise=F("breathing.rise","m");breathSlide=F("breathing.slide","m");
            skin=new Material(Shader.Find("DCL/PatientCutaway"));skin.color=C("skin.fallback");
            StartupPhase.Mark("skin_shader");yield return null;
            // Set before the patient bridge copies this template onto the prepared skin.
            skin.SetColor("_LiningLitColor",Color.Lerp(C("layer.peritoneum_color"),C("layer.muscle_color"),0.25f));
            SkinNoise();
            skin.SetVector("_LiningFibre",new Vector4(1/F("skin.lining_bundle_width","m"),1/F("skin.lining_bundle_length","m"),F("skin.lining_bundle_contrast","ratio"),0));skin.SetColor("_LiningColor",Color.Lerp(C("layer.peritoneum_color"),C("layer.muscle_color"),F("skin.lining_muscle","ratio")));
            skin.SetFloat("_RimWidth",F("skin.rim_width","m"));skin.SetColor("_DermisColor",C("layer.dermis_color"));skin.SetFloat("_DermisGloss",F("layer.dermis_smoothness","ratio"));skin.SetColor("_RimColor",C("skin.rim_color"));skin.SetFloat("_RimGloss",F("skin.rim_smoothness","ratio"));skin.SetFloat("_RimStrength",F("skin.rim_strength","ratio"));skin.SetFloat("_PoreFrequency",F("skin.pore_frequency","cycles_per_m"));skin.SetFloat("_PoreContrast",F("skin.pore_contrast","ratio"));skin.SetVector("_Stubble",new Vector4(F("skin.stubble_strength","ratio"),F("skin.stubble_spacing","m"),F("skin.stubble_length","m"),F("skin.mottle_strength","ratio")));skin.SetFloat("_MottleSize",F("skin.mottle_size","m"));CloseDetail(skin,"_SkinDetail","SkinDetail","skin.detail_",F("skin.detail_size","m"));
            // Nipples and navel of the clipped belly (#212 N35): drawn by the skin shader from the cranial end of the cut, which lies on the xiphoid.
            skin.SetVector("_Nipples",new Vector4(F("skin.nipple_first","m"),F("skin.nipple_step","m"),F("skin.nipple_half_x","m"),F("skin.nipple_stagger","m")));skin.SetVector("_NippleForm",new Vector4(F("skin.nipple_radius","m"),F("skin.nipple_height","m"),F("skin.areola_radius","m"),F("skin.mark_reach","m")));var nippleTint=C("skin.nipple_tint");nippleTint.a=F("skin.nipple_variation","ratio");skin.SetVector("_NippleTint",nippleTint);skin.SetVector("_NippleSkin",new Vector4(F("skin.nipple_crease","ratio"),F("skin.nipple_tip","ratio")));skin.SetVector("_Navel",new Vector4(F("skin.navel_z","m"),F("skin.navel_length","m")/2,F("skin.navel_width","m")/2,F("skin.navel_depth","m")));
            vesselMat=Mat(C("vessel.color"),F("vessel.smoothness","ratio"));veinMat=Mat(C("hilar.vein_color"),F("vessel.smoothness","ratio"));
            // Past its ties a divided vessel is empty: the wall shows, paler, still redder on the artery and bluer on the vein.
            Material Wall(string of,string pale)=>Mat(Color.Lerp(C(of),C(pale),F("hilar.stump_pallor","ratio")),F("vessel.smoothness","ratio"));arteryWallMat=Wall("vessel.color","layer.dermis_color");veinWallMat=Wall("hilar.vein_color","hilar.fat_color");
            teal=Mat(C("cloth.color"),F("cloth.smoothness","ratio"));thread=Mat(C("thread.color"),F("thread.smoothness","ratio"));thread.SetFloat("_Rod",F("thread.light","ratio"));bloodMat=Mat(C("hilar.bleed_color"),F("vessel.smoothness","ratio"));sealMat=Mat(C("hilar.seal_color"),F("vessel.smoothness","ratio"));fatMat=WetTissue(C("hilar.fat_color"),F("hilar.fat_alpha","ratio"),F("hilar.fat_smoothness","ratio"));
            // Translucent wet fat for the ligament mass: Standard fade blending (as DevelopmentPreparationField) with depth write, so
            // the mass does not see its own far side. Colour, opacity windows and gloss come from generated tileable maps (pink-red
            // lobule creases, vessels visible only in some windows); the gloss map's G channel is also the mesh lobule relief.
            SpleenCapsule.LigamentMaps((int)F("hilar.ligament_texture_size","count"),F("hilar.ligament_tile","m"),F("hilar.ligament_lobule_wavelength","m"),F("hilar.ligament_lobule_octave_ratio","ratio"),F("hilar.ligament_lobule_octave_weight","ratio"),F("hilar.ligament_window_size","m"),F("hilar.ligament_window_threshold","ratio"),C("hilar.ligament_color"),C("hilar.ligament_tint_color"),F("hilar.ligament_tint_fraction","ratio"),F("hilar.ligament_alpha","ratio"),F("hilar.ligament_window_alpha","ratio"),F("hilar.ligament_smoothness_min","ratio"),F("hilar.ligament_smoothness","ratio"),F("hilar.ligament_glint_size","m"),F("hilar.ligament_glint_threshold","ratio"),C("hilar.ligament_membrane_color"),F("hilar.ligament_membrane_fraction","ratio"),F("hilar.ligament_membrane_threshold","ratio"),out var ligamentAlbedo,out ligamentRelief);
            StartupPhase.Mark("ligament_maps");yield return null;
            ligamentMat=Mat(Color.white,F("hilar.ligament_smoothness","ratio"));ligamentMat.mainTexture=ligamentAlbedo;ligamentMat.SetTexture("_MetallicGlossMap",ligamentRelief);ligamentMat.EnableKeyword("_METALLICGLOSSMAP");
            ligamentMat.SetFloat("_Mode",2);ligamentMat.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);ligamentMat.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);ligamentMat.SetInt("_ZWrite",1);ligamentMat.EnableKeyword("_ALPHABLEND_ON");ligamentMat.SetFloat("_GlossSpread",1);ligamentMat.renderQueue=(int)RenderQueue.Transparent;ligamentMat.EnableKeyword("DCL_VERTEX_OPACITY");
            // The sheet's triangles are large: the lamp's glint on it had their straight edges and corners, like cut paper (N530, N699). The fine relief of the
            // bowel's surface breaks it up into soft wet glints.
            CloseDetail(ligamentMat,"_Detail","SerosaDetail","bowel.detail_",.05f,F("hilar.ligament_tile","m")/.05f);ligamentMat.SetVector("_DetailForm",new Vector4(0.4f*F("bowel.detail_relief","ratio"),0,0,0)); // less of it than on the bowel and no tone: the fat keeps its grain, its colour and how far one sees through it
            targetMat=Mat(C("target.color"),F("target.smoothness","ratio"));targetMat.EnableKeyword("_EMISSION");targetMat.SetColor("_EmissionColor",C("target.emission"));
            doneMat=Mat(C("target.done_color"),F("target.done_smoothness","ratio"));
            foreach(var m in new[]{vesselMat,veinMat,arteryWallMat,veinWallMat})m.SetFloat("_TakesBlood",1); // not the clear fat sheet
            foreach(var m in new[]{vesselMat,veinMat,teal,thread,bloodMat,sealMat,ligamentMat})m.SetFloat("_Breathe",1); // cavity tissue breathes with the organs (#225)
            StartupPhase.Mark("materials");yield return null;
            // The Pharaoh's narrow keel turns vertical past its ventral surface, so its scrub spiral keeps to the half width the operative camera sees (issue #178).
            // The golden is exported on the same skeleton and pose (issue #125): at sweep.prep_half_x its outer stations (x 0.068-0.070) fall on hidden flank skin
            // and the self-test spiral misses them (PR #244 review), so both exported exteriors use the real-size half width.
            Interaction=new ProcedureInteraction((int)F("sweep.spiral_samples","count"),F("sweep.spiral_turns","count"),new Vector2(F("sweep.pharaoh_prep_half_x","m"),F("sweep.prep_half_z","m")),F("sweep.swab_radius","m"),(int)F("sweep.incision_samples","count"),F("cut.half_length","m"),F("sweep.incision_radius","m"),(int)F("sweep.mask_resolution","count"));
            StartupPhase.Mark("interaction");yield return null;
            incisionMask=new Texture2D(1,Interaction.Incision[0].Points.Length,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            prepMask=new Texture2D((int)F("sweep.mask_resolution","count"),(int)F("sweep.mask_resolution","count"),TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
            skin.SetTexture("_IncisionMask",incisionMask);skin.SetTexture("_SweptPrep",prepMask);skin.SetVector("_SweepExtent",new Vector4(Interaction.PrepExtent.x,Interaction.PrepExtent.y,0,0));
            StartupPhase.Mark("masks");yield return null;
            ConfigureSkin();existing=gameObject.AddComponent<ExistingSurgicalScene>();existing.Load(skin,profile);StartupPhase.Mark("existing_load");yield return null;if(existing.Available){float bin=F("projection.bin_size","m"),ax=F("drape.aperture_x","m")+bin,az=F("drape.aperture_z","m")+bin;Debug.Log("DCL_PROXY_SKIN_CONTINUE raised="+existing.ContinueSkinOverProxies(new Rect(-ax,existing.FieldZ-az,2*ax,2*az),existing.FieldZ,bin));}StartupPhase.Mark("proxy_skin_continue");yield return null;existing.BuildProjection(F("projection.bin_size","m"));
            StartupPhase.Mark("existing_build_projection");yield return null;
            // Overhead surgical lamp: a warm spot pooled on the operative field, no shadows (the key light already casts them).
            {var lamp=new GameObject("Surgical lamp pool").AddComponent<Light>();lamp.type=LightType.Spot;SetLightColor(lamp,C("light.lamp_color"),F("light.lamp_intensity","relative_intensity"));lamp.spotAngle=F("light.lamp_angle","deg");lamp.range=F("light.lamp_range","m");lamp.shadows=LightShadows.None;lamp.renderMode=LightRenderMode.ForceVertex; // per-pixel lamp cost ~8.6 ms p95 (extra forward pass on every lit object); vertex lighting keeps the pool without the pass
            StartupPhase.Mark("lamp");yield return null;
             
             lamp.transform.position=new Vector3(0,F("drape.top_y","m")+F("light.lamp_height","m"),existing.Available?existing.FieldZ:0);
             // Under URP the DCL shaders light it with the built-in vertex falloff (DCLVertexLighting), so no intensity scaling here.
             lamp.transform.rotation=Quaternion.LookRotation(Vector3.down,Vector3.forward);}
            if(!existing.Available){Shape("Surgical table",PrimitiveType.Cube,V("fallback.table_position","m"),V("fallback.table_scale","m"),Mat(C("table.fallback_color"),F("table.fallback_smoothness","ratio")));Shape("Positioning pad",PrimitiveType.Cube,V("fallback.pad_position","m"),V("fallback.pad_scale","m"),teal);}
            StartupPhase.Mark("fallback");yield return null;
            body=existing.Available?new GameObject("CT reference surface — authored exterior active"):CT("body",skin,transform);body.SetActive(!existing.Available);
            StartupPhase.Mark("body");yield return null;
            organs=new GameObject("CT segmented anatomy");organs.transform.SetParent(transform,false);
            CT("liver",Mat(C("liver.color"),F("liver.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_liver");yield return null;
            CT("stomach",Mat(C("stomach.color"),F("stomach.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_stomach");yield return null;
            CT("bowel",Mat(C("bowel.color"),F("bowel.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_bowel");yield return null;
            bones=CT("bone",Mat(C("bone.color"),F("bone.smoothness","ratio")),transform);
            StartupPhase.Mark("ct_bone");yield return null;
            CT("artery",Mat(C("artery.color"),F("artery.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_artery");yield return null;
            CT("vein",Mat(C("vein.color"),F("vein.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_vein");yield return null;
            CT("kidneys",Mat(C("kidney.color"),F("kidney.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_kidneys");yield return null;
            var candidate=CT("candidate50",Mat(C("candidate.color"),F("candidate.smoothness","ratio")),organs.transform);
            StartupPhase.Mark("ct_candidate50");yield return null;
            candidate.name="CT label 50 — uncertain, not confirmed spleen";
            organDisplay=new DerivedOrganDisplay(referenceOrgans);organDisplay.Load(transform,profile);
            StartupPhase.Mark("derived_organs");yield return null;
            spleen=new GameObject("Independent splenic capsule with integrated synthetic lesion");spleen.transform.SetParent(transform,false);spleen.transform.SetPositionAndRotation(V("spleen.initial_position","m"),CtBlockTurn);
            spleen.AddComponent<MeshFilter>().sharedMesh=SpleenCapsule.Create(profile);
            StartupPhase.Mark("spleen_capsule");yield return null;
            spleenMotion=new TissueOrganMotion(spleen.GetComponent<MeshFilter>(),F("spleen.motion.compliance","ratio"),F("spleen.motion.inverse_mass","ratio"),F("spleen.motion.damping","ratio"),(int)F("spleen.motion.iterations","count"),F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"),Time.fixedDeltaTime,null,true,true,null,true,F("spleen.motion.strain_stiffening","ratio"),CompliantOrganGrab);
            StartupPhase.Mark("spleen_motion");yield return null;
            bowelLoops=BowelLoopDisplay.TryCreate(referenceOrgans["bowel"].GetComponent<MeshFilter>(),profile.OrganPoint);
            StartupPhase.Mark("bowel_loops");yield return null;
            BedOrgansUnderRisenSpleen();bowelLoops?.Sync(true);
            StartupPhase.Mark("bed_organs");yield return null;
            var capsuleMaterial=new Material(Shader.Find("DCL/CapsuleSurface"));capsuleMaterial.SetTexture("_IncisionMask",incisionMask);capsuleMaterial.SetFloat("_FieldZ",existing.Available?existing.FieldZ:0);capsuleMaterial.SetVector("_Window",new Vector4(F("cut.half_width","m"),F("cut.half_length","m"),0,0));windowMaterials.Add(capsuleMaterial);SpleenCapsule.SpleenWetMaps((int)F("spleen.wet_texture_size","count"),F("spleen.wet_tile","m"),F("spleen.speckle_wavelength","m"),F("spleen.speckle_darkening","ratio"),F("spleen.film_wavelength","m"),F("spleen.film_threshold","ratio"),(int)F("spleen.film_octaves","count"),F("spleen.film_octave_ratio","ratio"),F("spleen.film_octave_weight","ratio"),C("spleen.film_tint"),F("spleen.bump_wavelength","m"),F("spleen.bump_height","m"),out var spleenWet,out var spleenRelief);capsuleMaterial.SetTexture("_WetMap",spleenWet);capsuleMaterial.SetTextureScale("_WetMap",Vector2.one/F("spleen.wet_tile","m"));capsuleMaterial.SetTexture("_WetNormal",spleenRelief);capsuleMaterial.SetFloat("_FilmSmoothness",F("spleen.film_smoothness","ratio"));capsuleMaterial.SetTexture("_GlintCube",LampImages("spleen.glint_lamps","spleen.glint_size"));capsuleMaterial.SetFloat("_GlintIntensity",F("spleen.glint_intensity","relative_intensity"));capsuleMaterial.SetFloat("_GlintFloor",F("spleen.glint_film_floor","ratio"));capsuleMaterial.SetVector("_GlintRough",new Vector4(F("spleen.lesion_smoothness","ratio"),F("spleen.smoothness_min","ratio"),0,0));capsuleMaterial.SetVector("_ScatterColor",(Vector4)C("spleen.scatter_tint"));capsuleMaterial.SetFloat("_ScatterWrap",F("spleen.scatter_wrap","ratio"));CloseDetail(capsuleMaterial,"_Detail","SerosaDetail","spleen.detail_",F("spleen.detail_size","m"),F("spleen.wet_tile","m")/F("spleen.detail_size","m"));spleen.AddComponent<MeshRenderer>().sharedMaterial=capsuleMaterial;
            StartupPhase.Mark("capsule_material");yield return null;
            tumor=Shape("Synthetic intrasplenic lesion",PrimitiveType.Sphere,V("tumor.initial_position","m"),V("tumor.scale","m"),Mat(C("tumor.color"),F("tumor.smoothness","ratio")));
            tumor.transform.SetParent(spleen.transform,true);tumor.GetComponent<Renderer>().enabled=false;
            var supportCentre=V("support.centre","m");supportCentre.z+=existing.Available?existing.FieldZ:0;
            var supportExtent=V("support.half_extent","m");var supportMaterial=Mat(C("support.color"),F("support.smoothness","ratio"));supportMaterial.SetFloat("_Breathe",1);supportMaterial.SetFloat("_ShadowEdge",F("cloth.shadow_edge","m"));supportMaterial.SetFloat("_Scatter",F("cloth.scatter","ratio"));supportMaterial.SetFloat("_LightKnee",F("support.light_knee","ratio"));supportMaterial.SetFloat("_LightCeiling",F("support.light_ceiling","ratio"));supportMaterial.renderQueue=(int)RenderQueue.Geometry-2; // before the fat behind the vessels (BackFat)
            supportCentre.x=-Mathf.Min(Mathf.Abs(supportCentre.x),F("drape.aperture_x","m")+supportExtent.x);
            for(int i=0;i<SurgerySession.HilarBranchCount;i++)vessels.Add(Line("Educational pedicle",new Vector3(F("pedicle.start_x","m"),F("pedicle.start_y","m"),F("pedicle.start_z","m")+PedicleSpread(i)*F("pedicle.start_z_step","m")+(existing.Available?existing.FieldZ:0)),new Vector3(F("pedicle.end_x","m"),F("pedicle.end_y","m"),F("pedicle.end_z","m")+PedicleSpread(i)*F("pedicle.end_z_step","m")+(existing.Available?existing.FieldZ:0)),F("pedicle.width","m"),vesselMat));
            StartupPhase.Mark("vessels");yield return null;
            drapes.Add(Shape("Drape left",PrimitiveType.Cube,V("fallback.drape_left_position","m"),V("fallback.drape_left_scale","m"),teal));
            drapes.Add(Shape("Drape right",PrimitiveType.Cube,V("fallback.drape_right_position","m"),V("fallback.drape_right_scale","m"),teal));
            drapes.Add(Shape("Drape cranial",PrimitiveType.Cube,V("fallback.drape_cranial_position","m"),V("fallback.drape_cranial_scale","m"),teal));
            drapes.Add(Shape("Drape caudal",PrimitiveType.Cube,V("fallback.drape_caudal_position","m"),V("fallback.drape_caudal_scale","m"),teal));
            var traySteel=Mat(C("tray.color"),F("tray.smoothness","ratio"),F("tray.metallic","ratio"));
            // The cloth below throws a little green light on the outside of the tray. Without it the wall under the rim was a black line (N265). By eye.
            traySteel.SetColor("_ClothLight",C("cloth.color")*0.55f);
            specimenTray=Shape("Specimen tray",PrimitiveType.Cube,V("tray.position","m"),V("tray.scale","m"),traySteel);
            StartupPhase.Mark("shapes");yield return null;
            // Exactly two patients (user decision 2026-12-12): the golden retriever by default, or the Pharaoh Hound. Both are exported exteriors
            // (tools/pharaoh_patient); the golden replaced the V59 mesh in issue #125.
            // The capsule body is never shown as a patient: a missing exterior stops the run instead of falling back to it.
            var displayOptions=owner?owner.GetComponent<SurgeryDisplayOptions>():null;
            // Pharaoh Hound (issue #178): chosen on the start screen or with -surgeryPatientPharaoh; built from Resources at run time, as is the golden.
            {
                GameObject template=null;
                try{template=PharaohPatient.BuildTemplate(skin,F("patient.pharaoh.fibre_roughness","ratio"),F("patient.pharaoh.eye_smoothness","ratio"),C("patient.pharaoh.clipped_tint"),transform);TryInstallPatient(template,F("patient.authored_uv","ratio"),F("projection.bin_size","m"),true);}
                catch(Exception error){Debug.LogWarning("DCL_PATIENT_CANDIDATE_REJECTED "+PatientChoice.Current+" "+error.GetType().Name+": "+error.Message);}
                finally{if(template!=null)DestroyImmediate(template);}  // now: later renderer sweeps this frame must not see the template (meshes stay, shared with the patient)
            }
            StartupPhase.Mark("pharaoh_patient");yield return null;
            if(patientAsset!=null)MarkNose(PharaohPatient.PoseFilters(patientAsset)[0].sharedMesh);
            if(patientAsset==null)throw new InvalidOperationException("DCL_PATIENT_MISSING "+PatientChoice.Current+": exterior rejected (see DCL_PATIENT_CANDIDATE_REJECTED)");
            if((displayOptions&&displayOptions.useSourceLighting)||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySourceLighting")>=0)
            {
                if(ExteriorShown)throw new InvalidOperationException("Source lighting was fitted to the V59 exterior, retired in issue #125");
                sourceLighting=new DCL.Rendering.SourceDirectionalLayout(transform,new[]{keyLight,fillLight},
                    new[]{V("source.layout.key_direction","ratio"),V("source.layout.fill_direction","ratio"),V("source.layout.rim_direction","ratio"),V("source.layout.close_direction","ratio")},
                    new[]{V("source.layout.key_position","m"),V("source.layout.fill_position","m"),V("source.layout.rim_position","m"),V("source.layout.close_position","m")},
                    new[]{F("source.layout.key_fraction","ratio"),F("source.layout.fill_fraction","ratio"),F("source.layout.rim_fraction","ratio"),F("source.layout.close_fraction","ratio")},C("source.layout.color"));
            }
            if((displayOptions&&displayOptions.useSourceDisplay)||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySourceLook")>=0)
            {
                if(ExteriorShown)throw new InvalidOperationException("Source look was fitted to the V59 exterior, retired in issue #125");
                var lut=Resources.Load<TextAsset>("V59SourceDisplay/SourceAgX129");var sourceShader=Resources.Load<Shader>("V59SourceDisplay/SourceAgXExposurePreview");
                if(!lut||!sourceShader)throw new InvalidOperationException("Source display assets missing");
                sourceDisplayLook=cameraView.gameObject.AddComponent<DCL.Rendering.SourceDisplayProfile59>();
                sourceDisplayLook.Configure(lut.bytes,sourceShader,Mathf.Log(sourceLighting!=null?F("source.layout_display_gain","ratio"):F("source.display_gain","ratio"),2));
            }
            if((displayOptions&&displayOptions.useSourceFibreShadows)||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySourceFibreShadows")>=0)
            {
                if(!patientAsset||ExteriorShown)throw new InvalidOperationException("Source fibre display requires the V59 exterior, retired in issue #125");
                var fibres=new List<Renderer>();
                foreach(var renderer in patientAsset.GetComponentsInChildren<Renderer>(true))
                    foreach(var material in renderer.sharedMaterials)if(material&&material.shader&&material.shader.name=="DCL/V59SourceFibre"){fibres.Add(renderer);break;}
                patientAsset.AddComponent<DCL.Rendering.SourceFibreDrawOrder59>().Configure(fibres.ToArray());
            }
            StartupPhase.Mark("source_options");yield return null;
            var tools=Resources.Load<GameObject>("InstrumentVisuals/InstrumentSet");if(tools!=null)toolAsset=Instantiate(tools,transform);
            StartupPhase.Mark("instrument_set");yield return null;
            var layerMaterial=new Material(Shader.Find("DCL/OperativeSurface"));layerMaterial.color=C("layer.color");layerMaterial.SetFloat("_Glossiness",F("layer.smoothness","ratio"));layerMaterial.SetFloat("_FieldZ",existing.Available?existing.FieldZ:0);layerMaterial.SetVector("_Window",new Vector4(F("cut.half_width","m"),F("cut.half_length","m"),F("drape.top_y","m"),0));
            StartupPhase.Mark("layer_material");yield return null;
            var drapeShader=Resources.Load<Shader>("DrapeCloth/DrapeCloth");if(!drapeShader)throw new InvalidOperationException("Drape cloth shader missing");var unfoldingCloth=new Material(drapeShader);unfoldingCloth.SetFloat("_ShadowEdge",F("cloth.shadow_edge","m"));unfoldingCloth.color=C("cloth.color");unfoldingCloth.SetFloat("_Glossiness",F("cloth.smoothness","ratio"));unfoldingCloth.SetFloat("_Scatter",F("cloth.scatter","ratio"));unfoldingCloth.SetFloat("_ShadowLift",F("cloth.shadow_lift","m"));unfoldingCloth.SetFloat("_ShadowGraze",F("cloth.shadow_graze","ratio"));unfoldingCloth.SetVector("_Window",new Vector4(F("cut.half_width","m"),F("cut.half_length","m"),F("drape.top_y","m"),0));
            // Green woven cotton (issue #225, user 2026-12-13 "녹색 면포"): same plain-weave tile as the pad, sampled in world x/z by the shader, plus creases and fine wrinkles that tilt the normal.
            unfoldingCloth.SetFloat("_WeaveMean",WeaveTile((int)F("cloth.texture_size","count"),F("cloth.weave_gap_shade","ratio"),unfoldingCloth,F("cloth.smoothness","ratio")));CloseDetail(unfoldingCloth,"_Detail","LinenDetail","cloth.detail_",F("cloth.detail_threads","count")*F("cloth.weave_period","m"));
            drapeCloth=unfoldingCloth;{var soil=C("blood.drape_stain_color");soil.a=F("blood.drape_stain_alpha","ratio");unfoldingCloth.SetColor("_SoilColor",soil);}
            unfoldingCloth.SetVector("_SoilWindow",new Vector4(F("drape.aperture_x","m"),F("drape.aperture_z","m"),existing.Available?existing.FieldZ:0,PatientChoice.IsPharaoh?F("blood.drape_stain_shift","m"):0));
            unfoldingCloth.SetVector("_SoilShape",new Vector4(F("blood.drape_stain_size","m"),F("blood.drape_stain_reach","m"),F("blood.drape_stain_share","ratio"),F("blood.drape_drop_size","m")));
            unfoldingCloth.SetVector("_SoilWet",new Vector4(F("blood.drape_wet_reach","m"),F("blood.drape_wet_dark","ratio"),0,0));
            unfoldingCloth.SetVector("_Seam",new Vector4(F("drape.hem_stitch_length","m"),F("drape.hem_width","m")-F("drape.hem_seam_inset","m"),F("drape.hem_thread_width","m"),F("drape.hem_thickness","m")));var hemLight=C("skin.prepared_color")*F("drape.hem_skin_light","ratio");hemLight.a=F("drape.hem_shade_share","ratio");unfoldingCloth.SetColor("_HemLight",hemLight);CreaseTile(unfoldingCloth,F("cloth.crease_spacing","m"),F("cloth.crease_width","m"),F("cloth.crease_height","m"));unfoldingCloth.SetFloat("_WrinkleWavelength",F("cloth.wrinkle_wavelength","m"));unfoldingCloth.SetFloat("_WrinkleHeight",F("cloth.wrinkle_height","m"));unfoldingCloth.SetFloat("_WrinkleStretch",F("cloth.wrinkle_stretch","ratio"));
            unfoldingCloth.SetVector("_Fold",new Vector4(F("cloth.fold_spacing","m"),F("cloth.fold_width","m"),F("cloth.fold_slope","ratio"),F("cloth.fold_round","m")));unfoldingCloth.SetVector("_Pucker",new Vector4(F("cloth.pucker_height","m"),F("cloth.pucker_spacing","m"),F("cloth.pucker_reach","m"),0));
            StartupPhase.Mark("drape_shader");yield return null;
            var tissues=new[]{new Material(skin),new Material(layerMaterial),new Material(layerMaterial),new Material(layerMaterial)};
            tissues[0].SetFloat("_Open",0);tissues[0].SetFloat("_Prepared",1);tissues[0].SetVector("_ClipA",Vector4.one);tissues[0].SetVector("_ClipB",Vector4.one);tissues[1].color=C("layer.fat_color");tissues[2].color=C("layer.fascia_color");tissues[3].color=C("layer.peritoneum_color");
            // Each cut layer reads as its own tissue (ASPCA closure video reference, 2026-11-08): dermis band, lobulated fat with red septa, glistening fibrous fascia.
            tissues[0].SetFloat("_CutFace",1);tissues[0].SetColor("_DermisColor",C("layer.dermis_color"));tissues[0].SetFloat("_DermisGloss",F("layer.dermis_smoothness","ratio"));
            tissues[1].SetFloat("_Tissue",1);tissues[1].SetColor("_SeptumColor",C("layer.fat_septum_color"));tissues[1].SetFloat("_LobuleSize",F("layer.fat_lobule_size","m"));tissues[1].SetFloat("_SeptumWidth",F("layer.fat_septum_width","ratio"));tissues[1].SetFloat("_Glossiness",F("layer.fat_smoothness","ratio"));
            tissues[2].SetFloat("_Tissue",2);tissues[2].SetFloat("_FibreFrequency",F("layer.fascia_fibre_frequency","cycles_per_m"));tissues[2].SetFloat("_FibreContrast",F("layer.fascia_fibre_contrast","ratio"));tissues[2].SetFloat("_Glossiness",F("layer.fascia_smoothness","ratio"));
            woundTissues=tissues;StartupPhase.Mark("tissues");yield return null;
            var clothCache=DrapeCacheWritePath!=null?DCL.SoftTissue.ClothDrape.Cache.Recording(DrapeCacheWritePath):Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoDrapeCache")>=0?null:DCL.SoftTissue.ClothDrape.Cache.Read(Resources.Load<TextAsset>("DrapeClothCache")?.bytes);
            // Limb ties from the active pose's carpus/tarsus anchors over the tabletop edge to the side rails. The drapes are laid over them.
            var tieAnchors=patientAsset==null?null:ExteriorShown?PharaohPatient.Ties():patientAsset.GetComponent<PatientPose>()?.Ties;
            var cotton=Mat(C("tie.color"),F("tie.smoothness","ratio"));cotton.SetFloat("_Fill",F("tie.room_fill","ratio"));
            if(tieAnchors!=null&&tieAnchors.Length>0&&existing.Available)limbTies=new LimbTies(transform,patientAsset.transform,tieAnchors,existing.WorkingTableBounds,existing.TableRailBounds,cotton,F("tie.band_thickness","m"),F("tie.rope_radius","m"),F("tie.sag","ratio"),F("tie.rail_inset","m"),F("tie.free_end","m"),F("tie.lay_length","m"),F("tie.groove_shade","ratio"),F("tie.sink","m"));
            procedureVisuals=new ProcedureVisuals(transform,unfoldingCloth,tissues,(int)F("drape.mesh_stations","count"),(int)F("layer.stations","count"),new Vector2(F("drape.half_x","m"),F("drape.half_z","m")),new Vector2(F("drape.central_half_x","m"),F("drape.central_half_z","m")),F("drape.top_y","m"),F("drape.wrinkle","m"),existing.Available?existing.FieldZ:0,new Vector2(F("drape.aperture_x","m"),F("drape.aperture_z","m")),F("layer.depth_step","m"),new Vector2(F("explore.omentum_retract_x","m"),F("explore.peritoneum_retract_x","m")),new Vector2(F("cut.half_width","m"),F("cut.half_length","m")),F("layer.bevel","m"),F("drape.mesh_clearance","m"),F("drape.stack_step","m"),(int)F("drape.height_iterations","count"),F("drape.fallback_surface_y","m"),F("cavity.display_depth","m"),existing.PatientHeight,existing.TableHeight,F("drape.edge_drop_slope","ratio"),F("explore.retained_membrane_width","ratio"),F("explore.retained_omentum_inset","ratio"),F("explore.retained_omentum_lift_layers","ratio")*F("layer.depth_step","m"),F("drape.sag_per_pass","m"),F("drape.quarter_fold_width","m"),DrapePhysics(),clothCache,F("cut.retraction","ratio"),F("drape.window_edge_gap","m"),F("drape.window_edge_blend","m"),limbTies?.Points(),F("drape.hem_rounding","m"));
            procedureVisuals.SetLayerRelief(F("layer.wave","ratio"),F("layer.dermis_level","ratio"),F("layer.fat_level","ratio"),F("layer.fascia_minimum","ratio"));
            StartupPhase.Mark("procedure_visuals");yield return null;
            if(DrapeCacheWritePath!=null){clothCache.Save(DrapeCacheWritePath);Application.Quit(0);}
            if(patientAsset){var drapeFibres=patientAsset.AddComponent<DCL.Rendering.DrapeFibreSupport>();drapeFibres.Configure(procedureVisuals.DrapeRenderers,F("drape.surface_clearance","m")/2);
                patientAsset.AddComponent<DCL.Rendering.DrapeFibreCull>().Configure(drapeFibres,procedureVisuals.DrapeRenderers);}
            procedureVisuals.SetDrapeDisplacementLimit(F("needle.max_displacement","m")+F("needle.float_tolerance","m"));
            procedureVisuals.SetDrapePatientProjection(()=>existing.PatientProjection);
            procedureVisuals.DrawFullDrape(new Hem(F("drape.hem_width","m"),F("drape.hem_thickness","m"),F("drape.hem_pucker","m"),F("drape.hem_pucker_spacing","m"),F("drape.hem_waver","m"),F("drape.hem_waver_spacing","m"),F("drape.hem_seam_inset","m"),F("drape.outer_hem_width","m")),F("drape.shading_rounding","m"));StartupPhase.Mark("drawn_drape");
            drapeProjection=existing.PatientProjection;drapeProjectionRevision=drapeProjection?.ChangeRevision??-1;drapeProjection?.TakeChanges();
            StartupPhase.Mark("drape_projection");yield return null;
            FitOrganCeiling(existing.Available?existing.FieldZ:0,F("cut.half_length","m"));
            // Stage 9: the stage-6 exploration omentum is the same lace omentum (vessel tree, fat bands, folds, shared material) across
            // the wound, with lower band and fold heights (omentum.veil_*) so it stays below the peritoneal veil; built before its motion.
            {
                float cutHalfWidth=F("cut.half_width","m"),cutHalfLength=F("cut.half_length","m"),fieldZ=existing.Available?existing.FieldZ:0,band=F("omentum.band_width","m"),lobule=F("omentum.band_lobule","ratio"),lobuleWave=F("omentum.lobule_wavelength","m"),veilBand=F("omentum.veil_band_height","m"),veilFold=F("omentum.veil_fold_height","m"),foldWave=F("omentum.fold_wavelength","m");
                // The stage-8 tree as is: trunks descend across the wound from -x (the greater-curvature side, like omentum.x_from)
                // and branch towards the free edge at +x; the along-the-wound tree of stage 9b crossed into a net (HILUM-CAPTURE-48/49).
                // Plus omentum.veil_twigs short twigs per trunk (stage 9d): with two branches only the veil read as parallel bands (HILUM-CAPTURE-50).
                // #225 Goal A (2026-12-21, VCA/live check): the veil trunks read as an evenly spaced row of parallel stripes; live omentum
                // shows irregular branching fat streaks. The veil trunks wander more over longer curves (omentum.veil_meander,
                // omentum.veil_meander_wavelength, as the bowel omentum) and leave their even slots (omentum.veil_trunk_jitter).
                var veilWidths=new List<Vector2>();var veilTree=SpleenCapsule.OmentumVessels(fieldZ,cutHalfLength,-cutHalfWidth,cutHalfWidth,(int)F("omentum.trunks","count"),F("omentum.vessel_span","ratio"),F("omentum.veil_meander","m"),F("omentum.veil_meander_wavelength","m"),F("omentum.branch_angle","deg")*Mathf.Deg2Rad,F("omentum.branch_first","ratio"),F("omentum.branch_second","ratio"),(int)F("omentum.vessel_stations","count"),F("omentum.band_tip_ratio","ratio"),F("omentum.branch_scale","ratio"),F("omentum.branch_jitter","ratio"),veilWidths,(int)F("omentum.veil_twigs","count"),F("omentum.veil_twig_length","m"),F("omentum.veil_trunk_jitter","ratio"),(int)F("omentum.veil_links","count"));
                float VeilLift(float x,float z){float d=SpleenCapsule.VesselDistance(x,z,veilTree,veilWidths,out float scale);return veilBand*SpleenCapsule.OmentumFat(x,z,d,band*scale,lobule,lobuleWave)+veilFold*(2*Mathf.PerlinNoise(x/foldWave,z/foldWave)-1);}
                // #274 A2 (user 2026-12-21): the veil runs omentum.veil_width_scale times the cut width (past cut.retraction), so its lateral edges lie under the
                // wound walls instead of showing as a straight edge along the far wall; the vessel tree keeps the wound span (as in #282).
                float veilHalf=cutHalfWidth*F("omentum.veil_width_scale","ratio");
                SpleenCapsule.OmentumMaps((int)F("omentum.texture_size","count"),-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength,veilTree,veilWidths,band,lobule,lobuleWave,new List<Vector3>(),F("omentum.mass_radius","m"),F("omentum.core_width","m"),C("hilar.ligament_color"),C("omentum.membrane_color"),C("omentum.vessel_color"),F("omentum.fat_alpha","ratio"),F("omentum.veil_membrane_alpha","ratio"),F("omentum.vessel_fraction","ratio"),F("omentum.membrane_smoothness","ratio"),F("omentum.fat_smoothness","ratio"),F("omentum.gloss_breakup_wavelength","m"),out var veilLace,out var veilGloss);
                StartupPhase.Mark("veil_maps");yield return null;
                // Irregular free edge cut into the lace alpha: beyond omentum.veil_edge_x +- omentum.edge_amplitude (Perlin along z) the
                // veil fades out over one band width, so it reads as a draped sheet with a free margin, not a strip across the wound.
                // #225 Goal A (2026-12-15): at the cut half-width the margin wanders near the far wall, so the lateral exploration view sees the lace.
                // The veil ran on under the liver, whose edge then cut its fat bands off square; it thins out before the liver instead.
                var veilClear=LiverClear(-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength,true);
                {float veilWas=0,veilNow=0;var px=veilLace.GetPixels();int n=veilLace.width;float edgeX=F("omentum.veil_edge_x","m"),amp=F("omentum.edge_amplitude","m"),wave=F("omentum.edge_wavelength","m");
                 for(int y=0;y<n;y++){float z=Mathf.Lerp(fieldZ-cutHalfLength,fieldZ+cutHalfLength,(y+.5f)/n),edge=edgeX+amp*(2*Mathf.PerlinNoise(z/wave,0)-1),side=WoundOutline.HalfWidth(z-fieldZ,veilHalf,cutHalfLength,Vector3.zero);/* near the wound ends the sheet narrows with the wound; it fades out before that ruled side (N833) */for(int x=0;x<n;x++){float wx=Mathf.Lerp(-veilHalf,veilHalf,(x+.5f)/n);float was=px[y*n+x].a*Mathf.SmoothStep(1,0,(wx-edge)/band)*Mathf.SmoothStep(0,1,(side-Mathf.Abs(wx))/(3*band));px[y*n+x].a=was*veilClear(wx,z);veilWas+=was;veilNow+=px[y*n+x].a;}}Debug.Log("DCL_OMENTUM_NET stage 6 veil, share taken away by the liver: "+(1-veilNow/veilWas).ToString("P1"));
                 veilLace.SetPixels(px);veilLace.Apply();}
                 StartupPhase.Mark("veil_edge");yield return null;
                // Cavity depth review A and C (SurgeryWorld.CavityCover.cs): the veil lies on the stomach and bowel and darkens with depth.
                float depthStep=F("layer.depth_step","m");var veilCover=OmentumCover((x,z)=>existing.Available?existing.PatientHeight(x,z)-depthStep*4:F("pedicle.start_y","m"),-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength);
                ShadeOmentumByDepth(veilLace,-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength,veilCover);
                StartupPhase.Mark("veil_shade");yield return null;
                procedureVisuals.LaceOmentum((int)F("omentum.veil_columns","count"),veilHalf/cutHalfWidth,VeilLift,NetMaterial(veilLace,veilGloss,F("omentum.fat_smoothness","ratio"),F("material.default_metallic","ratio"),-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength),veilCover);
                StartupPhase.Mark("veil_lace");yield return null;
                // The parietal peritoneum lies over every organ under the wound (liver included) and one depthStep over the omentum veil.
                var organCover=OmentumCover((x,z)=>existing.Available?existing.PatientHeight(x,z)-depthStep*3:F("pedicle.start_y","m"),-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength,"liver","stomach","bowel");
                // Stage-6 veil (#225 Goal A, 2026-12-15): this veil drew the opaque, unshaded access-layer material one depthStep over the lace
                // omentum across the whole cut, so the opening read as a flat tan plane and the omentum under it never showed (hide test: hiding
                // the omentum changed nothing, hiding this veil showed the viscera). Live, the parietal peritoneum is a clear wet film opened with
                // the linea, and the cream fat net and red viscera show at once (VetDojo V1 03:20, 04:10). The veil keeps its colour and its
                // retraction, but is drawn as that film: peritoneum.veil_alpha, peritoneum.film_smoothness gloss, darkened with depth like the omentum.
                Func<float,float,float> peritoneumCover=filmHeightForTest=FilmMeetsWall((x,z)=>Mathf.Max(organCover(x,z),veilCover(x,z)+depthStep),veilHalf,fieldZ);
                // Startup (2026-12-16): the film is a flat colour times the depth shade, and the shade follows peritoneumCover, a bilinear
                // field on the omentum.cover_cell grid (capped by the skin level). One texel per cover cell, sampled bilinearly, instead of
                // the omentum.texture_size lace resolution, whose 512x512 per-texel cover lookups cost about 85 ms at startup.
                float filmCell=F("omentum.cover_cell","m");int filmW=Mathf.CeilToInt(2*veilHalf/filmCell),filmH=Mathf.CeilToInt(2*cutHalfLength/filmCell);
                var film=new Texture2D(filmW,filmH,TextureFormat.RGBA32,true){name="Educational peritoneal film",wrapMode=TextureWrapMode.Clamp};var filmColour=C("layer.peritoneum_color");filmColour.a=F("peritoneum.veil_alpha","ratio");
                {var px=new Color[filmW*filmH];for(int i=0;i<px.Length;i++)px[i]=filmColour;film.SetPixels(px);film.Apply();}
                ShadeOmentumByDepth(film,-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength,peritoneumCover);
                var filmGloss=new Texture2D(1,1,TextureFormat.RGBA32,false,true){name="Educational peritoneal film gloss"};filmGloss.SetPixel(0,0,new Color(0,0,0,F("peritoneum.film_smoothness","ratio")));filmGloss.Apply();
                // Drawn after the omentum (both write depth; the sort by distance could put the film first and hide the omentum under it).
                var filmMaterial=SpleenCapsule.OmentumMaterial(film,filmGloss,F("peritoneum.film_smoothness","ratio"),F("material.default_metallic","ratio"),-veilHalf,veilHalf,fieldZ-cutHalfLength,fieldZ+cutHalfLength);filmMaterial.renderQueue+=1;filmMaterial.SetFloat("_MarkTest",(float)UnityEngine.Rendering.CompareFunction.NotEqual);
                // #274 A2 follow-up: the film spans the omentum veil's width (omentum.veil_width_scale), so its lateral edge lies under the retracted
                // walls too; the cavity backdrop keeps the cut width.
                procedureVisuals.CoverPeritoneum((int)F("peritoneum.cover_columns","count"),veilHalf/cutHalfWidth,peritoneumCover,filmMaterial);
                StartupPhase.Mark("peritoneum");yield return null;
                // Stage 16 option B (user 2026-12-04 "둘다 구현해"): from stage 7 the omentum stays draped over the bowel loops, lowered onto
                // the bowel tops only. Same vessel tree, fat bands and folds as the veil, membrane alpha omentum.bowel_membrane_alpha, and
                // its lace alpha faded to zero where the sheet does not lie on the bowel (less than one depthStep under its former depth),
                // so the stomach, liver and spleen pedicle stay uncovered.
                {
                    Func<float,float,float> former=(x,z)=>existing.Available?existing.PatientHeight(x,z)-depthStep*4:F("pedicle.start_y","m");
                    var bowelCover=OmentumCover(former,-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,"bowel");
                    // The same grids with their level 1 m up: the difference is the share of a place that has none of these organs in reach. Beside the
                    // stomach, where no bowel is, the sheet climbed back to its former depth and stood up as a thin point; it fades out where that
                    // climb starts.
                    // Laid with its own cover, which runs on past the last CT loop: at the caudal end the sheet climbed to its former depth too, and
                    // stood there as a tent with straight ridges, through which a loop came out as a ragged chip (N266).
                    var bowelLaid=OmentumCover(true,former,-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,"bowel");
                    Func<float,float,float> raised=(x,z)=>former(x,z)+1;
                    Func<float,float,float> Raised(params string[] organs)=>OmentumCover(raised,-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,organs);
                    var bowelRaised=Raised("bowel");var cranialRaised=Raised("stomach","liver");var cranialCover=OmentumCover(former,-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,"stomach","liver");
                    float Climb(float x,float z)=>Mathf.SmoothStep(0,1,5*(bowelRaised(x,z)-bowelCover(x,z)))*Mathf.SmoothStep(0,1,2*(1-cranialRaised(x,z)+cranialCover(x,z)));
                    // User 2026-12-04 "셋 다 진행해": the veil tree ran across the wound and read as wide branching noodles. The greater
                    // omentum hangs caudally from the greater curvature, so its vessels run cranial (+z) to caudal, nearly parallel, with
                    // few shallow branches (omentum.bowel_branch_angle, no twigs) and thinner fat bands (omentum.bowel_band_width).
                    // Built in (run, across) = (z, x) and swapped into (x, z).
                    var bowelWidths=new List<Vector2>();var bowelTree=SpleenCapsule.OmentumVessels(0,cutHalfWidth,fieldZ+cutHalfLength,fieldZ-cutHalfLength,(int)F("omentum.bowel_trunks","count"),F("omentum.vessel_span","ratio"),F("omentum.bowel_meander","m"),F("omentum.bowel_meander_wavelength","m"),F("omentum.bowel_branch_angle","deg")*Mathf.Deg2Rad,F("omentum.branch_first","ratio"),F("omentum.branch_second","ratio"),(int)F("omentum.vessel_stations","count"),F("omentum.band_tip_ratio","ratio"),F("omentum.branch_scale","ratio"),F("omentum.branch_jitter","ratio"),bowelWidths);
                    foreach(var line in bowelTree)for(int i=0;i<line.Length;i++)line[i]=new Vector2(line[i].y,line[i].x);
                    // Windows screen verdict 2026-12-05 (seq 557): the vessels read as long straight parallel lines with even fat bands, and the
                    // sheet ended in a hard straight edge across the bowel. The trunks wander more and over longer curves (omentum.bowel_meander, omentum.bowel_meander_wavelength) and the band width
                    // varies over longer runs (omentum.bowel_lobule_wavelength), so the fat reads as irregular streaks.
                    float bowelBand=F("omentum.bowel_band_width","m"),bowelLobuleWave=F("omentum.bowel_lobule_wavelength","m");
                    float BowelLift(float x,float z){float d=SpleenCapsule.VesselDistance(x,z,bowelTree,bowelWidths,out float scale);return veilBand*SpleenCapsule.OmentumFat(x,z,d,bowelBand*scale,lobule,bowelLobuleWave)+veilFold*(2*Mathf.PerlinNoise(x/foldWave,z/foldWave)-1);}
                    float laid=F("omentum.bowel_clearance","m");omentumTop=(x,z)=>bowelLaid(x,z)+laid+BowelLift(x,z);
                    var drawnTree=new List<Vector2[]>(bowelTree);var drawnWidths=new List<Vector2>(bowelWidths);SpleenCapsule.FineVessels(drawnTree,drawnWidths,F("omentum.fine_step","m"),F("omentum.fine_length","m"),F("omentum.fine_width","ratio"));
                    SpleenCapsule.OmentumMaps((int)F("omentum.texture_size","count"),-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,drawnTree,drawnWidths,bowelBand,lobule,bowelLobuleWave,new List<Vector3>(),F("omentum.mass_radius","m"),F("omentum.core_width","m"),C("hilar.ligament_color"),C("omentum.membrane_color"),C("omentum.vessel_color"),F("omentum.fat_alpha","ratio"),F("omentum.bowel_membrane_alpha","ratio"),F("omentum.vessel_fraction","ratio"),F("omentum.membrane_smoothness","ratio"),F("omentum.fat_smoothness","ratio"),F("omentum.gloss_breakup_wavelength","m"),out var bowelLace,out var bowelGloss,SpleenCapsule.OmentumPart.OnBowel);
                    StartupPhase.Mark("bowel_omentum_maps");yield return null;
                    // Free margin on both sides: the lace fades out over one band width beyond an inset of up to omentum.edge_amplitude (Perlin
                    // along z, omentum.edge_wavelength, one noise row per side), so the sheet ends in an irregular edge, not the straight grid edge.
                    // The sheet also spread cranially past the bowel (omentum.cover_reach and the smoothing) and lay over the liver, where the lamp
                    // drew it as a pale torn patch (#225, Pharaoh stages 8 and 9). It fades out where the liver is the top organ.
                    var liverClear=LiverClear(-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength);
                    // The far side (farBand) is seen almost edge-on: over one band width the sheet ended there in a level line (N486).
                    {var px=bowelLace.GetPixels();int n=bowelLace.width;var kept=new Vector3[n];var whole=new float[n*n];var share=new float[n*n];const float farBand=0.03f;float amp=F("omentum.edge_amplitude","m"),wave=F("omentum.edge_wavelength","m");System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,n),rows=>{for(int y=rows.Item1;y<rows.Item2;y++){float z=Mathf.Lerp(fieldZ-cutHalfLength,fieldZ+cutHalfLength,(y+.5f)/n),lo=-cutHalfWidth+amp*Mathf.PerlinNoise(z/wave,3),hi=cutHalfWidth-amp*Mathf.PerlinNoise(z/wave,5);for(int x=0;x<n;x++){float wx=Mathf.Lerp(-cutHalfWidth,cutHalfWidth,(x+.5f)/n);whole[y*n+x]=px[y*n+x].a;px[y*n+x].a*=Mathf.SmoothStep(0,1,(former(wx,z)-bowelCover(wx,z))/depthStep)*Mathf.SmoothStep(0,1,Mathf.Min((wx-lo)/band,(hi-wx)/farBand));float was=px[y*n+x].a;float clear=liverClear(wx,z),climb=Climb(wx,z);px[y*n+x].a=was*clear*(1-climb);share[y*n+x]=px[y*n+x].a/Mathf.Max(whole[y*n+x],1e-4f);kept[y]+=new Vector3(was*clear,was*clear*(1-climb),was);}}});var sum=Vector3.zero;foreach(var row in kept)sum+=row;Debug.Log("DCL_OMENTUM_NET over the bowel, share taken away: by the liver "+(1-sum.x/sum.z).ToString("P1")+", by the climb beside the stomach "+((sum.x-sum.y)/sum.z).ToString("P1"));
                        // All these fades follow the grids, so the thin sheet ended as a hazy rectangle with straight sides in the air behind the bowel (N486). Each place
                        // now also takes the share of a place some millimetres away, chosen by noise, where that is less: the edge runs in and out, and nothing is added.
                        const float fray=0.008f,frayWave=0.022f,frayFine=0.007f;
                        System.Threading.Tasks.Parallel.For(0,n,y=>{float z=Mathf.Lerp(-cutHalfLength,cutHalfLength,(y+.5f)/n);for(int x=0;x<n;x++){float wx=Mathf.Lerp(-cutHalfWidth,cutHalfWidth,(x+.5f)/n);
                            float Noise(float row)=>1.4f*Mathf.PerlinNoise(wx/frayWave+row,z/frayWave+row)+0.6f*Mathf.PerlinNoise(wx/frayFine-row,z/frayFine+2*row)-1;
                            int px2=Mathf.Clamp(x+Mathf.RoundToInt(fray*Noise(11)*n/(2*cutHalfWidth)),0,n-1),py2=Mathf.Clamp(y+Mathf.RoundToInt(fray*Noise(37)*n/(2*cutHalfLength)),0,n-1);
                            px[y*n+x].a=whole[y*n+x]*Mathf.Min(share[y*n+x],share[py2*n+px2]);}});
                        bowelLace.SetPixels(px);bowelLace.Apply();}
                    StartupPhase.Mark("bowel_omentum_edge");yield return null;
                    ShadeOmentumByDepth(bowelLace,-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,bowelLaid);
                    StartupPhase.Mark("bowel_omentum_shade");yield return null;
                    procedureVisuals.DrapeBowelOmentum(2*(int)F("omentum.veil_columns","count")-1,BowelLift,NetMaterial(bowelLace,bowelGloss,F("omentum.fat_smoothness","ratio"),F("material.default_metallic","ratio"),-cutHalfWidth,cutHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength),bowelLaid,F("omentum.bowel_clearance","m"));
                    StartupPhase.Mark("bowel_omentum_drape");yield return null;
                }
                // The backdrop dish rose to the wound edges through the displayed bowel loops, showing only their tops (HILUM-CAPTURE-96),
                // yet lay under the CT great vessels, which showed blue and red under the loops through the retracted wound (HILUM-CAPTURE-106).
                float cavityHalfWidth=cutHalfWidth*F("cut.retraction","ratio");
                var cavityFloor=CavityFloor(-cavityHalfWidth,cavityHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,bowelLoops?.Host.GetComponent<MeshFilter>(),referenceOrgans["bowel"].GetComponent<MeshFilter>(),referenceOrgans["stomach"].GetComponent<MeshFilter>(),referenceOrgans["liver"].GetComponent<MeshFilter>());var cavityCeiling=CavityCeiling(-cavityHalfWidth,cavityHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,referenceOrgans["vein"].GetComponent<MeshFilter>(),referenceOrgans["artery"].GetComponent<MeshFilter>());
                procedureVisuals.LowerCavity(cavityFloor,cavityCeiling,F("cavity.rim_blend","ratio"));
                BuildCavityFill(cavityHalfWidth,fieldZ-cutHalfLength,fieldZ+cutHalfLength,cavityFloor,cavityCeiling);
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCavityProbe")>=0)CavityProbe(cavityHalfWidth,cutHalfLength,fieldZ);StartupPhase.Mark("lower_cavity");yield return null;
            }
            procedureVisuals.ConfigureExplorationMotion(OrganMotionSettings("peritoneum"),OrganMotionSettings("omentum"),(int)F("spleen.motion.iterations","count"),F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"),Time.fixedDeltaTime,F("needle.float_tolerance","m"),F("explore.membrane_local.radius_fraction","ratio"),F("explore.membrane_local.strength","ratio"),F("explore.membrane_local.soft_start","ratio"),(int)F("explore.membrane_local.solver_iterations","count"),CompliantOrganGrab);
            StartupPhase.Mark("exploration_motion");yield return null;
            supportPad=procedureVisuals.CreateSupportPad(supportCentre,supportExtent,supportMaterial,F("projection.bin_size","m"),F("support.fold_thickness","m"),F("support.fold_inset","m"),F("support.corner_radius","m"),F("support.edge_wobble","m"),F("support.fold_wavelength","m"),F("support.bridge_span","m"),F("support.bridge_span_along","m"),out supportSurface);
            StartupPhase.Mark("support_pad");yield return null;
            // Moist laparotomy cloth (user decision 2026-11-16: material and shape only, placement unchanged): woven cotton tile on the pad
            // and wound sponges, and soft folds raised on the pad. Raised, not pressed: pressing them down let the drape show through
            // the pad in two patches (screen check 2026-11-16); the lift is at most gauze.wrinkle, hidden under the opaque spleen.
            {float period=F("support.weave_period","m"),mean=WeaveTile((int)F("support.texture_size","count"),F("support.weave_gap_shade","ratio"),supportMaterial,F("support.smoothness","ratio"));supportMaterial.mainTextureScale=Vector2.one/(2*period);
             // The even weave gives way to one with uneven threads, creases and lint; its mean brightness stays.
             float threads=F("support.detail_threads","count");supportMaterial.color=(supportMaterial.color.linear*new Color(mean,mean,mean,1)).gamma;supportMaterial.mainTexture=null;
             CloseDetail(supportMaterial,"_Detail","CottonDetail","support.detail_",threads*period,2/threads);
             var padMesh=supportPad.GetComponent<MeshFilter>().sharedMesh;var pv=padMesh.vertices;var uv=new Vector2[pv.Length];float depth=F("gauze.wrinkle","m"),wave=F("support.fold_wavelength","m");
             for(int i=0;i<pv.Length;i++){var w=supportPad.transform.TransformPoint(pv[i]);uv[i]=new Vector2(w.x,w.z);w.y+=depth*Mathf.PerlinNoise(w.x/wave,w.z/wave);pv[i]=supportPad.transform.InverseTransformPoint(w);}
             padMesh.vertices=pv;padMesh.uv=uv;padMesh.RecalculateNormals();padMesh.RecalculateBounds();}
            supportPad.layer=LayerMask.NameToLayer("Ignore Raycast");supportPadCollider=supportPad.AddComponent<MeshCollider>();supportPadCollider.sharedMesh=supportPad.GetComponent<MeshFilter>().sharedMesh;
            PadSurface(); // the pad stays where it is: read here, not in the frame that first draws the fat over it (59 ms of the entry into stage 8, #236)
            StartupPhase.Mark("pad_weave");yield return null;
            // Moist laparotomy sponges along both wound edges, as in every reviewed video (HILAR_VISUAL_REFERENCE.md). Display only, no collider.
            {float inner=F("cut.half_width","m")*F("cut.retraction","ratio")+F("gauze.inset","m"),outer=inner+F("gauze.width","m");
             gauze.Add(GauzeStrip("Wound sponge left",-inner,-outer,supportMaterial));gauze.Add(GauzeStrip("Wound sponge right",inner,outer,supportMaterial));}
            // Moderate blood (issue #225, user 2026-12-13 "적당히로 해보고 결과물 보고 너무하면 최소로 바꿔줘"): red blotches soaked into the
            // wound sponges, denser at the wound edge. Coverage 0 is the minimal fallback (no sponge stain). Display only.
            if(F("blood.sponge_stain_coverage","ratio")>0)
            {var stain=Mat(C("blood.sponge_stain_color"),F("blood.sponge_stain_smoothness","ratio"));stain.SetFloat("_Mode",2);stain.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);stain.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);stain.SetInt("_ZWrite",0);stain.EnableKeyword("_ALPHABLEND_ON");stain.renderQueue=(int)RenderQueue.Transparent;stain.SetFloat("_Scatter",F("cloth.scatter","ratio"));stain.SetFloat("_Breathe",1); // rises with its sponge, which hid it at every breath (#225)
             stain.mainTexture=SpongeStainTile(F("gauze.width","m"),2*F("cut.half_length","m"));foreach(var strip in gauze)SpongeStain(strip,stain);
             PadStain(stain);}
             StartupPhase.Mark("gauze");yield return null;
            UpdateSupportedSpleenPosition();SpleenSeep();
            StartupPhase.Mark("support_position");yield return null;
            InitializeSpecimenPlacement();
            StartupPhase.Mark("specimen");yield return null;
unfoldDistance=F("drape.unfold_distance","m");
            InitializeOperativeHand();
            StartupPhase.Mark("operative_hand");yield return null;
            var patientBridge=patientAsset!=null?patientAsset.GetComponent<PatientVisualBridge>():null;
            var skinFilters=new List<MeshFilter>(patientBridge!=null?patientBridge.SurfaceFilters():existing.PatientFilters());int[][] sourceIds=null;
            if(patientBridge!=null&&patientBridge.TryGetComponent<SkinSourceMapping>(out var mapping))
                try{sourceIds=mapping.Resolve(skinFilters);Debug.Log("DCL_SKIN_SOURCE_MAPPING_VERIFIED parts="+sourceIds.Length);}catch(Exception error){Debug.LogWarning("DCL_SKIN_SOURCE_MAPPING_UNAVAILABLE "+error.Message);}
                StartupPhase.Mark("skin_source");yield return null;
            skinClosure=new SutureClosureView(transform,skinFilters,profile,existing.Available?existing.FieldZ:0,SurgerySession.Steps[13].count,Mat(C("hand.steel_color"),F("hand.steel_smoothness","ratio")),thread,skin=>existing.RebuildPatientProjection(F("projection.bin_size","m"),patientBridge,skin.ProjectionDirty,skin.ProjectionMoved),currentProjection:existing.PatientProjection,sourceIds:sourceIds);
            skinClosure.SkinUnder=(x,z)=>existing.PatientHeight(x,z);
            StartupPhase.Mark("skin_closure");yield return null;
            procedureVisuals.SetPulledSurfaceSampler((x,z)=>skinClosure.PulledSurfacePoint(x,z)??(gapeActive?skinGape.Edge(x,z):null));
            if(SkinGape.Requested&&patientAsset!=null)
            {
                skinGape=SkinGape.TryLoad((patientAsset.GetComponent<PatientPose>()?.Current??"rest"));
                Debug.Log(skinGape==null?"DCL_SKIN_GAPE_UNAVAILABLE pose="+(patientAsset.GetComponent<PatientPose>()?.Current??"rest"):"DCL_SKIN_GAPE_ATTACHED matched="+skinGape.Attach(skinFilters)+" clinical=false");
            }
            StartupPhase.Mark("skin_gape");yield return null;
            var closureSteel=Mat(C("hand.steel_color"),F("hand.steel_smoothness","ratio"));
            var clampSteel=Mat(C("hand.steel_color"),F("hand.steel_smoothness","ratio"),F("hand.steel_metallic","ratio"));clampSteel.SetFloat("_Breathe",1);clampSteel.SetFloat("_MarkWrite",(float)UnityEngine.Rendering.StencilOp.Replace); /* retractor: its blades push the peritoneum outward with the wall, so the film never lies over them (N801) */ clampSteel.SetFloat("_ShadowInset",F("light.thin_shadow_inset","ratio")); // clamped to drape and skin (#225)
            towelClamps=new TowelClampSet(transform,clampSteel,k=>FieldWorld(ClampCorner(k)),k=>FieldWorld(ClampStaging(k)),(x,z)=>procedureVisuals.ClothHeight(x,z-(existing.Available?existing.FieldZ:0),3),existing.PatientHeight,(x,z)=>procedureVisuals.QuarterDrapesLaid?.Invoke(x,z)??float.NaN,F("drape.clamp_open_angle","deg"),F("drape.clamp_tilt","deg"),F("drape.clamp_hover_lift","m"));
            {float field=existing.Available?existing.FieldZ:0,windowX=F("drape.aperture_x","m"),windowZ=F("drape.aperture_z","m");
             float Skin(float x,float z){float y=existing.PatientHeight(x,z+field);return float.IsFinite(y)?y:F("drape.fallback_surface_y","m");}
             var wireSteel=new Material(clampSteel);wireSteel.SetColor("_ClothLight",C("skin.prepared_color")*0.8f); // what the wound throws back: the wire going down its wall was black (N539)
             retractor=new AbdominalRetractor(transform,clampSteel,wireSteel,field,(x,z)=>x*x/(windowX*windowX)+z*z/(windowZ*windowZ)<1?Skin(x,z):procedureVisuals.ClothHeight(x,z),Skin,F("cut.half_width","m")*F("cut.retraction","ratio"),F("cut.half_length","m"),
                F("retractor.bar_gap","m"),F("retractor.bar_spacing","m"),F("retractor.bar_half_span","m"),F("retractor.bar_radius","m"),F("retractor.arm_radius","m"),F("retractor.arm_bulge","m"),F("retractor.blade_z","m"),F("retractor.blade_half_width","m"),F("retractor.blade_depth","m"),F("retractor.blade_hook","m"),F("retractor.blade_radius","m"),F("retractor.centre_half_width","m"),F("retractor.centre_flare","m"),F("retractor.centre_depth","m"),F("retractor.centre_thickness","m"));}
            procedureVisuals.PacketLanded=()=>towelClamps.Apply(stage==4&&!home,Interaction.Drapes);
            StartupPhase.Mark("towel_clamps");yield return null;
            if(patientAsset!=null&&existing.Available)Debug.Log("DCL_PATIENT_TABLE_GAP "+PatientTableGap(patientAsset.transform,existing.WorkingTableBounds,existing.TableHeight));
            // Self-test only: the span scans every skin vertex (about 15 ms at startup, review #268 check).
            if(patientAsset!=null&&existing.Available&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySelfTest")>=0)Debug.Log("DCL_PATIENT_TABLE_SPAN "+PatientTableSpan(patientAsset.transform,existing.WorkingTableBounds));
            StartupPhase.Mark("limb_ties");yield return null;
            // Thread that lies in the wound is wet with blood: the clean thread's near-black read as pen strokes there (N233).
            var deepThread=new Material(thread){name="Thread in the wound",color=Color.Lerp(thread.color,C("hilar.bleed_color"),0.5f)};deepThread.SetFloat("_Rod",F("thread.light","ratio")*2);{var soaked=C("hilar.bleed_color")*0.85f;soaked.a=1;deepThread.SetColor("_RodBlood",soaked);}
            fasciaClosure=new SutureClosureView(transform,Array.Empty<MeshFilter>(),profile,existing.Available?existing.FieldZ:0,SurgerySession.Steps[11].count,closureSteel,deepThread,_=>{},(i,opposite)=>DeepSuturePoint(11,i,opposite),deepGap:b=>DeepSutureGap(11,b),tissuePoint:(z,opposite)=>DeepSuturePoint(11,z,opposite),openHalfWidth:z=>procedureVisuals.OpenHalfWidth(z,1),needleDepth:NeedleDepth(11));
            subcutisClosure=new SutureClosureView(transform,Array.Empty<MeshFilter>(),profile,existing.Available?existing.FieldZ:0,SurgerySession.Steps[12].count,closureSteel,deepThread,_=>{},(i,opposite)=>DeepSuturePoint(12,i,opposite),deepGap:b=>DeepSutureGap(12,b),tissuePoint:(z,opposite)=>DeepSuturePoint(12,z,opposite),openHalfWidth:z=>procedureVisuals.OpenHalfWidth(z,F("closure.subcutis_initial","ratio")));
            skinClosure.TissueLeft=p=>TissueUnderHoles(13,p);fasciaClosure.TissueLeft=p=>TissueUnderHoles(11,p);subcutisClosure.TissueLeft=p=>TissueUnderHoles(12,p);
            fasciaClosure.HoleTissue=new[]{woundTissues[2],woundTissues[3]};subcutisClosure.HoleTissue=new[]{woundTissues[1]};fasciaClosure.PulledTissue=subcutisClosure.PulledTissue=new[]{woundTissues[1],woundTissues[2],woundTissues[3]};
            fasciaClosure.TissueAt=(z,opposite,aside)=>DeepSuturePoint(11,z,opposite,aside);subcutisClosure.TissueAt=(z,opposite,aside)=>DeepSuturePoint(12,z,opposite,aside);
            subcutisClosure.SkinOver=SkinDrawnAt;fasciaClosure.SkinUnder=subcutisClosure.SkinUnder=skinClosure.SkinUnder;
            foreach(var view in new[]{fasciaClosure,subcutisClosure,skinClosure}){view.ShadeSkin=(x,z)=>SkinDrawnAt(x,z,false);view.LampWay=()=>keyLight.transform.forward;}
            // Closed fat covers the fascia sutures as the skin does.
            fasciaClosure.SkinOver=(x,z,across)=>{float y=SkinDrawnAt(x,z,across),at=z-(existing.Available?existing.FieldZ:0),closed=stage==12?DeepClosed(at):0;if(closed<=0)return y;float fat=(fatEdge??=procedureVisuals.EdgeHeight(2,DeepOpening(12),Interaction))(at,x>0)-closed*F("layer.depth_step","m");return float.IsFinite(y)?Mathf.Min(y,fat):fat;};
            StartupPhase.Mark("fascia_subcutis_closure");yield return null;
            closureMask=new Texture2D(1,incisionMask.height,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            foreach(var renderer in GetComponentsInChildren<Renderer>(true))foreach(var material in renderer.sharedMaterials)if(material.HasProperty("_ClosureMask"))material.SetTexture("_ClosureMask",closureMask);
            StartupPhase.Mark("closure_mask");yield return null;
            movedWoundMask=new Texture2D(1,(int)F("layer.stations","count")*Interaction.Incision.Length*2+1,TextureFormat.RGBAFloat,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            woundBoundarySamples=movedWoundMask.height;
            movedWoundMaterials.Add(skin);skin.SetTexture("_MovedWound",movedWoundMask);
            foreach(var renderer in GetComponentsInChildren<Renderer>(true))foreach(var material in renderer.sharedMaterials)if(material!=null&&material.HasProperty("_MovedWound")&&!movedWoundMaterials.Contains(material)){movedWoundMaterials.Add(material);material.SetTexture("_MovedWound",movedWoundMask);}
            StartupPhase.Mark("moved_wound_mask");yield return null;
            UpdateMasks();StartupPhase.Mark("update_masks");yield return null;ApplySurfaceFinishing();CaptureSkyReflection();StartupPhase.Mark("apply_surface_finishing");yield return null;PrepareLiverDistance();
            StartupPhase.Mark("prepare_liver_distance");yield return null;
            SetStage(0,new HashSet<int>(),true,false,false);
            StartupPhase.Mark("set_stage");yield return null;
            visibilityAudit=SurgeryVisibilityAudit.TryCreate(cameraView,VisibilityRequestState,VisibilityRenderSnapshot);
            StartupPhase.Mark("visibility_audit");yield return null;
        }
        // Table contact check (issue #212): the dorsal midline (skin within 3 cm of the table centre line) over the tabletop, in 5 cm craniocaudal
        // bins; each bin's lowest skin point minus the support under it (table, or the Pharaoh vacuum positioner). Positive is a gap under the back,
        // negative is skin inside the support. Coat ribbons ("Fur") are not skin. Reports the bin count and the smallest, median and largest gap.
        // How far the patient's skin (coat excluded) reaches past each table end and side, in metres; positive is past the edge (#225 POSTF13 p0 overview).
        static string PatientTableSpan(Transform patient,Bounds table)
        {
            var span=new Bounds();bool any=false;
            foreach(var f in patient.GetComponentsInChildren<MeshFilter>(true)){var m=f.sharedMesh;if(m==null||m.name.Contains("Fur"))continue;var w=f.transform.localToWorldMatrix;foreach(var p in m.vertices){var q=w.MultiplyPoint3x4(p);if(any)span.Encapsulate(q);else{span=new Bounds(q,Vector3.zero);any=true;}}}
            if(!any)return "skin=0";
            return $"zMinPast={table.min.z-span.min.z:F3} zMaxPast={span.max.z-table.max.z:F3} xMinPast={table.min.x-span.min.x:F3} xMaxPast={span.max.x-table.max.x:F3} table={table.min.z:F3}..{table.max.z:F3} skin={span.min.z:F3}..{span.max.z:F3}";
        }
        static string PatientTableGap(Transform patient,Bounds table,System.Func<float,float,float> support)
        {
            const float half=0.03f,bin=0.05f;var low=new System.Collections.Generic.SortedDictionary<int,float>();
            foreach(var f in patient.GetComponentsInChildren<MeshFilter>(true))
            {
                var m=f.sharedMesh;if(m==null||m.name.Contains("Fur"))continue;var w=f.transform.localToWorldMatrix;
                foreach(var p in m.vertices){var q=w.MultiplyPoint3x4(p);if(Mathf.Abs(q.x-table.center.x)>half||q.z<table.min.z||q.z>table.max.z)continue;float g=q.y-support(q.x,q.z);if(!float.IsFinite(g))continue;int k=Mathf.FloorToInt(q.z/bin);low[k]=low.TryGetValue(k,out var y)?Mathf.Min(y,g):g;}
            }
            if(low.Count==0)return "bins=0";var gaps=new System.Collections.Generic.List<float>(low.Values);var line=new System.Text.StringBuilder();
            foreach(var kv in low)line.Append($" {kv.Key*bin:F2}:{kv.Value:F3}");
            gaps.Sort();return $"bins={gaps.Count} min={gaps[0]:F4} median={gaps[gaps.Count/2]:F4} max={gaps[gaps.Count-1]:F4} z:gap{line}";
        }
        // The bead bag takes the shape of the patient that lies on it: once at install, and again for each side position of the ultrasound guide.
        GameObject vacuumBag;
        GameObject MouldPositioner(PatientVisualBridge bridge){
            // Film drawn tight over the beads (N437). The bag has no texture coordinates: the picture lies along its axes.
            var film=Mat(C("patient.pharaoh_positioner.color"),F("patient.pharaoh_positioner.smoothness","ratio"));CloseDetail(film,"_Detail","BeadBagDetail","patient.pharaoh_positioner.detail_",F("patient.pharaoh_positioner.detail_size","m"));
            return VacuumPositioner.Build(transform,bridge.SurfaceFilters(),existing.WorkingTableBounds,new VacuumPositioner.Settings{cell=F("patient.pharaoh_positioner.cell","m"),wrap=F("patient.pharaoh_positioner.wrap_height","m"),gap=F("patient.pharaoh_positioner.gap","m"),opening=F("patient.pharaoh_positioner.opening_radius","m"),slope=F("patient.pharaoh_positioner.wall_slope","ratio"),endRadius=F("patient.pharaoh_positioner.end_radius","m"),edge=F("patient.pharaoh_positioner.edge_height","m"),rim=F("patient.pharaoh_positioner.rim_thickness","m"),pucker=F("patient.pharaoh_positioner.rim_pucker","ratio"),smoothPasses=(int)F("patient.pharaoh_positioner.smooth_passes","count")},film);}
        // Procedure position: CT splenectomy uses tied dorsal recumbency, the only golden pose (user decision 2026-12-12).
        public const string PatientPoseName="dorsal";
        float RecessPatientField(PatientVisualBridge bridge,float binSize)=>bridge.RecessPreparedField(existing.Available?existing.FieldZ:0,new Vector2(F("field.half_x","m"),F("field.half_z","m")),new Vector2(F("field.fade_low","ratio"),F("field.fade_high","ratio")),binSize,(int)F("patient.v59_recess.fit_bins","count"));
        bool TryInstallPatient(GameObject prefab,float authoredUV,float binSize,bool pharaoh=false)
        {
            GameObject candidate=null;
            try
            {
                candidate=Instantiate(prefab,transform);candidate.SetActive(true);
                StartupPhase.Mark("pt_instantiate");
                // Root fit of the exterior to the CT body and organs; the asset meshes and CT affine stay unchanged. The Pharaoh keeps its real size
                // (user decision 2026-12-07); its CT frame takes its own scale and pivot instead (SurgeryProfile.ApplyFit).
                if(pharaoh){candidate.name=PharaohPatient.RootName;candidate.transform.localScale=Vector3.one;candidate.transform.localPosition=V("patient."+PatientChoice.Current+"_fit.offset","m");}
                else{candidate.transform.localScale=V("patient.v59_fit.scale","ratio");candidate.transform.localPosition=V("patient.v59_fit.offset","m");}
                var bridge=candidate.GetComponent<PatientVisualBridge>();
                if(bridge==null||!bridge.HasOperativeSurface())throw new InvalidOperationException("Candidate lacks an operable prepared skin surface");
                bridge.BindOperativeSkin(skin,authoredUV);
                StartupPhase.Mark("pt_bind_skin");
                // Procedure position applied at install from the pristine, hash-verified rest; the asset meshes stay untouched.
                // The pose rig is derived from the V59 asset and lives with that asset outside git; without it the golden is rejected (no raised-limb rest pose).
                // The Pharaoh is exported already in tied dorsal recumbency, so the V59 rig and the V59 patch recess do not apply to it.
                var rig=pharaoh?null:Resources.Load<TextAsset>("PatientPoses/V59PoseRig");
                PatientPose pose=null;if(rig!=null){pose=candidate.AddComponent<PatientPose>();pose.rig=rig;pose.Apply(LimbPosePreset.FromProfile(profile,PatientPoseName));}else if(!pharaoh)throw new InvalidOperationException("Resources/PatientPoses/V59PoseRig not in this build");
                StartupPhase.Mark("pt_pose");
                if(!pharaoh)RecessPatientField(bridge,binSize);
                StartupPhase.Mark("pt_recess");
                // The trunk rounding follows the recess, which measures its step on the unrounded pose.
                if(pose!=null)pose.RoundTrunk(LimbPosePreset.FromProfile(profile,PatientPoseName));
                StartupPhase.Mark("pt_round_trunk");
                existing.BuildProjection(binSize,bridge);
                if(pharaoh&&PatientChoice.IsPharaoh&&existing.Available)  // positioner is Pharaoh-only (issue #212); the golden lies tied as before
                {
                    vacuumBag=MouldPositioner(bridge);
                    existing.AddTableSupport(vacuumBag.GetComponent<MeshFilter>());existing.BuildProjection(binSize,bridge);
                }
                StartupPhase.Mark("pt_projection");
                patientAsset=candidate;body.SetActive(false);return true;
            }
            catch(Exception error)
            {
                Debug.LogWarning("DCL_PATIENT_CANDIDATE_REJECTED "+error.GetType().Name+": "+error.Message);
                if(candidate!=null){candidate.SetActive(false);candidate.GetComponent<PatientVisualBridge>()?.DisposeMaterials();if(Application.isPlaying)Destroy(candidate);else DestroyImmediate(candidate);}return false;
            }
        }
        internal void AuditVisibility(string label)=>visibilityAudit?.Request(label);
        void OnDestroy()
        {
            DropPads();foreach(var plain in plainTubes){Destroy(plain.trunk);Destroy(plain.distal);}if(plainFat!=null)Destroy(plainFat);
            try
            {
                sourceLighting?.Dispose();sourceLighting=null;bowelLoops?.Dispose();bowelLoops=null;
                visibilityAudit?.Dispose();skinClosure?.Dispose();fasciaClosure?.Dispose();subcutisClosure?.Dispose();spleenMotion?.Dispose();InvalidateContactTemplate();DisposeStomachMotion();DisposeSoftTissue();procedureVisuals?.DisposeExploration();
                foreach(var texture in new[]{incisionMask,prepMask,closureMask,movedWoundMask})if(texture!=null){if(Application.isPlaying)Destroy(texture);else DestroyImmediate(texture);}
                incisionMask=prepMask=closureMask=movedWoundMask=null;
            }
            finally
            {
                try{RetireOrganWork();}
                finally
                {
                    if(sourceDisplayLook)
                    {
                        sourceDisplayLook.enabled=false;
                        if(Application.isPlaying)Destroy(sourceDisplayLook);else DestroyImmediate(sourceDisplayLook);
                        sourceDisplayLook=null;
                    }
                }
            }
        }
        internal Task RetireOrganWork()
        {
            var work=organWork;var cancel=organWorkCancel;organWork=null;organWorkCancel=null;runningOrganTransaction=null;
            if(work==null){cancel?.Dispose();return Task.CompletedTask;}
            if(!work.IsCompleted)cancel?.Cancel();
            return work.ContinueWith(completed=>{var observed=completed.Exception;cancel?.Dispose();},System.Threading.Tasks.TaskScheduler.Default);
        }
        void OnApplicationQuit()=>visibilityAudit?.Dispose();
        int lastSkinFixedFrame=-1;double lastSkinRealtime;bool skinClockActive;
        ulong freeOrganStepStamp;
        internal ulong FreeOrganStepStamp=>freeOrganStepStamp;
        internal bool FreeOrganReplayReady=>freeOrganFilter!=null&&!explorationMotionFault&&(kidneyPair!=null&&kidneyPair.Filter==freeOrganFilter||organWork==null&&!Array.Exists(organQueued,x=>x)&&!Array.Exists(organReleaseAfter,x=>x));
        internal bool FreeOrganReplayBlocked=>!(kidneyPair!=null&&kidneyPair.Filter==freeOrganFilter)&&LastOrganContactBlocked;
        int lastGuideTargetFrame=-1;bool bowelLoopsDue,bowelLoopsMoving;
        void MarkBowelLoopsDue(){bowelLoopsDue=true;bowelLoopsMoving|=bowelMotion.Count>0||freeOrganFilter!=null&&freeOrganFilter==referenceOrgans["bowel"].GetComponent<MeshFilter>();} // other grabbed organs leave the CT bowel mesh unchanged
        // Several fixed steps and one refresh, as in a slow frame.
        internal void AuditBowelLoopsForTest(int steps)
        {
            if(bowelLoops==null||bowelMotion.Count==0)throw new InvalidOperationException("Bowel loop fixture is not moving");
            var before=bowelLoops.Host.GetComponent<MeshFilter>().sharedMesh.vertices;for(int i=0;i<steps;i++){TickStomachMotionForTest(Time.fixedDeltaTime);MarkBowelLoopsDue();}
            SyncBowelLoopsInUpdate();var after=bowelLoops.Host.GetComponent<MeshFilter>().sharedMesh.vertices;float moved=0;for(int i=0;i<after.Length;i++)moved=Mathf.Max(moved,(after[i]-before[i]).magnitude);
            if(!(moved>0)||!bowelLoops.DrawnMatchesSourceForTest())throw new InvalidOperationException("Drawn bowel loops do not follow the last fixed step: moved="+moved);
            Debug.Log("DCL_BOWEL_LOOP_FRAME_SELF_TEST PASS steps="+steps+" refreshes=1 moved="+moved.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" equalsFullRefresh=true");
        }
        // Only the drawing reads the loops, so they follow the last fixed step of a rendered frame; repeating this on every catch-up step made slow frames slower.
        internal void SyncBowelLoopsInUpdate(){if(!bowelLoopsDue)return;bool moving=bowelLoopsMoving;bowelLoopsDue=bowelLoopsMoving=false;bowelLoops?.Sync(moving);}
        void FixedUpdate()
        {
            bool beforeSkin=SkinPullActive,beforeSpleen=SpleenMotionActive;
            bool skinTicked=lastSkinFixedFrame!=Time.frameCount;
            if(skinTicked)
            {
                lastSkinFixedFrame=Time.frameCount;double now=Time.realtimeSinceStartupAsDouble;float skinStep=Time.fixedDeltaTime;
                if(skinClockActive&&skinClosure!=null&&skinClosure.HasSkinPull){double elapsed=(now-lastSkinRealtime)*Time.timeScale;if(double.IsFinite(elapsed)&&elapsed>0)skinStep=(float)Math.Max(skinStep,Math.Min(elapsed,skinStep*TissueSkinPull.MaxRecoveryStepsPerCall));}
                skinClockActive=SkinPullActive;lastSkinRealtime=now;TickSkinPull(skinStep);
            }
            if(OrganGrabLog){long t0=System.Diagnostics.Stopwatch.GetTimestamp();TickSpleenFixed();long t1=System.Diagnostics.Stopwatch.GetTimestamp();TickExplorationMotion(Time.fixedDeltaTime);long t2=System.Diagnostics.Stopwatch.GetTimestamp();TickStomachMotion(Time.fixedDeltaTime);long t3=System.Diagnostics.Stopwatch.GetTimestamp();LogFixedCost(t0,t1,t2,t3);}
            else{TickSpleenFixed();TickExplorationMotion(Time.fixedDeltaTime);TickStomachMotion(Time.fixedDeltaTime);}
            TickSoftTissue(Time.fixedDeltaTime);PrepareContactAhead();
            MarkBowelLoopsDue();
            freeOrganStepStamp++;
            long targetStart=OrganGrabLog?System.Diagnostics.Stopwatch.GetTimestamp():0;
            // Guide targets follow the camera and the organ surface; once per rendered frame is enough, and repeating the mesh search on every catch-up fixed step made slow frames slower.
            if(lastGuideTargetFrame!=Time.frameCount)
            {
                lastGuideTargetFrame=Time.frameCount;
                bool exploration=!home&&!complete&&!anatomy&&stage==6&&done.Count<2,spleenTarget=!home&&!complete&&!anatomy&&!SpleenMotionActive&&(stage==6&&done.Count>=2||stage==7);
                if(exploration||spleenTarget)UpdateGuideTargetsIfChanged(exploration,spleenTarget);
            }
            if(OrganGrabLog)targetTicks+=(System.Diagnostics.Stopwatch.GetTimestamp()-targetStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if(tissueMotionCapture&&(skinTicked&&(beforeSkin||SkinPullActive)||beforeSpleen||SpleenMotionActive))
            {var skinResult=skinClosure.PullAllMeshAudit();var organResult=spleenMotion.MeshAudit();Debug.Log("DCL_TISSUE_FIXED frame="+Time.frameCount+" time="+Time.realtimeSinceStartupAsDouble.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" stage="+stage+" skinActive="+SkinPullActive+" skinAuditValid="+SkinPullAuditValid+" skinActualMax="+skinResult.maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" skinFinite="+skinResult.finite+" spleenActive="+SpleenMotionActive+" spleenActualMax="+organResult.maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" spleenFinite="+organResult.finite);}
        }
        public bool SpleenMotionActive=>spleenMotion!=null&&(spleenMotion.Active||spleenPoseReturning||spleenSettling);
        public float ExplorationMotionOffset(int target)=>procedureVisuals.ExplorationOffset(target);
        internal bool OmentumFollowBoundForTest=>organOmentumBound;
        internal bool RetractedMembraneVisible(int target)=>procedureVisuals.RenderedExplorationFilter(target)!=null;
        internal float RetractedMembraneX(int target)=>procedureVisuals.RenderedExplorationFilter(target).transform.localPosition.x;
        internal float RetractedMembraneWidth(int target)=>procedureVisuals.RenderedExplorationFilter(target).transform.localScale.x;
        // Registered retained width of a membrane: explore.retained_membrane_width divided by its width scale (#274).
        internal float RetainedMembraneWidth(int target)=>procedureVisuals.RetainedWidth(target);
        internal void AuditRetainedOmentum()
        {
            var filter=procedureVisuals.RenderedExplorationFilter(1);if(filter==null)throw new InvalidOperationException("Retained omentum unavailable");
            var vertices=filter.sharedMesh.vertices;var indices=filter.sharedMesh.triangles;
            foreach(var vertex in vertices)
            {
                var p=filter.transform.TransformPoint(vertex);float y=existing.PatientHeight(p.x,p.z);
                if(!float.IsFinite(y)||!TrySkinPointClipped(new Vector3(p.x,y,p.z),skin.GetFloat("_FieldZ"),skin.GetFloat("_Open"),skin.GetVector("_CutLimits"),incisionMask,closureMask,movedWoundMask,skin.GetVector("_MovedWoundRange"),skin.GetFloat("_MovedWoundEnabled")>0.5f,out bool clipped))throw new InvalidOperationException("Retained omentum skin clearance unknown");
                if(!clipped&&p.y>y)throw new InvalidOperationException("Retained omentum protruded through intact skin");
            }
            int visible=0,faces=indices.Length/3,stride=Mathf.Max(1,faces/64);
            for(int face=0;face<faces;face+=stride)
            {
                int i=face*3;var centre=filter.transform.TransformPoint((vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3);var p=cameraView.WorldToScreenPoint(centre);if(!ExplorationScreenUsable(p,Screen.width,Screen.height,false))continue;
                var screen=new Vector2(p.x,p.y);if(TrySurfaceRay(filter,cameraView.ScreenPointToRay(screen),out _,out _,out _,null,true)&&ExplorationRayAvailable(filter,screen,out _,out _,out _))visible++;
            }
            if(visible==0)throw new InvalidOperationException("No retained omentum sample visible through skin and drapes");
            Debug.Log("DCL_RETAINED_OMENTUM_SELF_TEST PASS operativeVisibleSamples="+visible+" intactSkinVerticesClear=true geometryOnly=true gpu=false");
        }
        internal void AuditRetractedMembraneOcclusion()
        {
            var completed=procedureVisuals.RenderedExplorationFilter(0);var target=procedureVisuals.ExplorationFilter(1);var screen=TargetScreenPoint(1);var ray=cameraView.ScreenPointToRay(screen);
            if(completed==null||target==null||!ExplorationRayAvailable(target,screen,out var hit,out _,out _))throw new InvalidOperationException("Retracted membrane occlusion fixture unavailable");
            var vertices=completed.sharedMesh.vertices;var triangles=completed.sharedMesh.triangles;int face=-1;float alignment=0;
            for(int i=0;i<triangles.Length;i+=3){var a=completed.transform.TransformPoint(vertices[triangles[i]]);var b=completed.transform.TransformPoint(vertices[triangles[i+1]]);var c=completed.transform.TransformPoint(vertices[triangles[i+2]]);float value=Mathf.Abs(Vector3.Dot(Vector3.Cross(b-a,c-a),ray.direction));if(value>alignment){alignment=value;face=i;}}
            if(face<0)throw new InvalidOperationException("Retracted membrane fixture has no face");var original=completed.transform.position;float distance=Vector3.Distance(ray.origin,hit);
            try{var centre=completed.transform.TransformPoint((vertices[triangles[face]]+vertices[triangles[face+1]]+vertices[triangles[face+2]])/3);completed.transform.position+=ray.GetPoint(distance/2)-centre;if(!SurfaceBefore(completed,ray,distance)||ExplorationRayAvailable(target,screen,out _,out _,out _))throw new InvalidOperationException("Rendered completed membrane failed to block target");}
            finally{completed.transform.position=original;}
            if(!ExplorationRayAvailable(target,screen,out _,out _,out _))throw new InvalidOperationException("Restored membrane kept blocking target");
            Debug.Log("DCL_RETRACTED_MEMBRANE_OCCLUSION_SELF_TEST PASS movedForTest=true blocks=true restored=true gpu=false");
        }
        void FailExplorationMotion(){DisposeSoftTissue();spleenOmentumPending=spleenOmentumAttempted=spleenOmentumBound=false;companionOmentumRelease=false;explorationMotionFault=true;procedureVisuals.AbortExploration();try{DisposeStomachMotion(true);}catch(Exception error){organCleanupFault=true;Debug.LogException(error);}if(stage==6&&spleenMotion!=null){spleenMotion.Reset();spleenMotionFault=true;ResetSpleenPose();UpdatePedicles();}session.ReportExplorationMotionFailure();}
        public void PrepareExplorationGesture(){explorationMotionFault=false;procedureVisuals.PrepareExploration();}
        internal bool ExplorationReleasePending=>procedureVisuals!=null&&procedureVisuals.PendingExplorationRelease>=0;
        public void TickExplorationMotion(float step)
        {
            if(procedureVisuals==null)return;int pending=procedureVisuals.PendingExplorationRelease;if(pending<0)companionOmentumRelease=false;bool companion=pending==1&&companionOmentumRelease;if(!procedureVisuals.TickExploration(step,!home&&!complete&&stage==6)){FailExplorationMotion();return;}
            int remaining=procedureVisuals.PendingExplorationRelease;if(pending==1&&remaining!=1)companionOmentumRelease=false;
            if(pending>=0&&stage==6&&!home&&!complete&&remaining!=pending&&!companion)session.CompleteExplorationMembraneRelease(pending);
            if(stage==6&&!home&&!complete&&!anatomy&&session.SelectedTool==5&&operativeHand!=null&&procedureVisuals.ExplorationContactHeld&&procedureVisuals.TryExplorationContact(out var point)&&Vector3.Distance(operativeHand.WorkingTip,point)>F("needle.float_tolerance","m"))
                try{MoveInstrument(explorationPointerScreen,5,true);}catch(Exception error){Debug.LogException(error);FailExplorationMotion();}
        }
        internal void TickExplorationGuideForTest(float step){TickExplorationMotion(step);if(!home&&!complete&&!anatomy&&stage==6&&done.Count<2)UpdateExplorationTarget();}
        internal void WaitExplorationGuideForTest(int target)
        {
            if(target<0||target>=explorationGuideTriangles.Length)throw new ArgumentOutOfRangeException(nameof(target));
            for(int frame=0;frame<400;frame++){TickExplorationGuideForTest(Time.fixedDeltaTime);if(explorationGuideTriangles[target]>=0)return;}
            throw new InvalidOperationException("Exploration guide search did not finish: "+target);
        }
        public bool StomachMotionActive=>stomachMotion.Count>0;
        // E6: the engine starts at the exploration stage when every engine organ shows its reference mesh, and ends with the stage.
        void TickSoftTissue(float step)
        {
            if(!SoftTissueExploration.Enabled)return;if(stage!=6||home||complete||anatomy){DisposeSoftTissue();return;}
            try
            {
                if(softTissue==null&&!softTissueFault)
                {
                    var shown=new MeshFilter[SoftTissueScene.Organs.Length];
                    for(int o=0;o<shown.Length;o++){string id=SoftTissueScene.Organs[o];if(id=="candidate50")continue;var selected=organDisplay.SelectedFilters(id);var reference=referenceOrgans[id].GetComponent<MeshFilter>();if(selected.Length!=1||selected[0]!=reference)return;shown[o]=reference;}
                    softTissue=new SoftTissueExploration(profile,shown,organs.transform.InverseTransformDirection(Vector3.down));
                    Debug.Log("DCL_SOFT_TISSUE_ENGINE active particles="+softTissue.World.ParticleCount+" organs="+string.Join(",",SoftTissueScene.Organs)+" clinical=false");
                }
                softTissue?.Tick(step);
            }
            catch(Exception error){Debug.LogException(error);softTissueFault=true;DisposeSoftTissue();OrganContactStatus="연조직 엔진 오류로 엔진 조작을 중단했습니다.";}
        }
        void DisposeSoftTissue(){if(softTissue==null)return;var engine=softTissue;softTissue=null;if(freeOrganFilter!=null&&engine.Owns(freeOrganFilter))freeOrganFilter=null;engine.Dispose();}
        internal SoftTissueExploration SoftTissueForTest=>softTissue;
        internal Vector3 StomachGrabAnchor=>stomachGrabAnchor;
        internal Vector3 BowelGrabAnchor=>bowelGrabAnchor;
        bool CanCorrectReferenceOrgan(string id,MeshFilter[] filters)
        {return (id=="stomach"||id=="bowel")&&filters.Length==1&&filters[0]==referenceOrgans[id].GetComponent<MeshFilter>()&&filters[0].sharedMesh==(smoothSurface?smoothMeshes[id]:originalMeshes[id]);}
        bool ReferenceContactSelected()
        {foreach(var id in new[]{"stomach","bowel","liver"}){var selected=organDisplay.SelectedFilters(id);if(selected.Length!=1||selected[0]!=referenceOrgans[id].GetComponent<MeshFilter>())return false;}return true;}
#if DCL_PARTIAL_ORGAN_PROBE
        internal void AuditPartialReferenceOrganMotion()
        {
            if(organDisplay.UseFinished)throw new InvalidOperationException("Partial fixture requires reference mode");var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var maps=(Dictionary<string,MeshFilter[]>)typeof(DerivedOrganDisplay).GetField("derivedFilters",flags).GetValue(organDisplay);var setter=typeof(DerivedOrganDisplay).GetProperty("UseFinished").GetSetMethod(true);var source=referenceOrgans["artery"];bool wasActive=source.activeSelf;var dummy=new GameObject("Partial derived artery software fixture");var filter=dummy.AddComponent<MeshFilter>();filter.sharedMesh=source.GetComponent<MeshFilter>().sharedMesh;dummy.AddComponent<MeshRenderer>().sharedMaterial=source.GetComponent<MeshRenderer>().sharedMaterial;
            try
            {
                maps.Add("artery",new[]{filter});setter.Invoke(organDisplay,new object[]{true});source.SetActive(false);
                foreach(var id in new[]{"stomach","bowel","liver","kidneys"})if(organDisplay.SelectedFilters(id).Length!=1||organDisplay.SelectedFilters(id)[0]!=referenceOrgans[id].GetComponent<MeshFilter>())throw new InvalidOperationException("Partial fixture did not retain reference "+id);
                if(!CanCorrectReferenceOrgan("stomach",organDisplay.SelectedFilters("stomach"))||!CanCorrectReferenceOrgan("bowel",organDisplay.SelectedFilters("bowel"))||!CanMoveKidneys(organDisplay.SelectedFilters("kidneys")[0]))throw new InvalidOperationException("Partial derived display disabled retained reference motion");
                WaitForOrganContactForTest();if(!PrepareOmentumContact()||stomachLiverContact==null)throw new InvalidOperationException("Partial derived display disabled retained reference contact");
                var activeStomach=referenceOrgans["stomach"].GetComponent<MeshFilter>();var referenceMesh=activeStomach.sharedMesh;if(!FreeOrganFixturePoint("stomach",out var point)||!BeginFreeOrgan(point))throw new InvalidOperationException("Partial reference stomach input unavailable");MoveFreeOrgan(point+Vector2.right*StrokeTravelPixels);TickStomachMotionForTest(Time.fixedDeltaTime);if(!StomachMotionActive||!StomachMeshAudit.finite||StomachMeshAudit.maximum<=0||!StomachVolumeCorrectionActive)throw new InvalidOperationException("Partial reference stomach did not deform: active="+StomachMotionActive+" finite="+StomachMeshAudit.finite+" max="+StomachMeshAudit.maximum+" correction="+StomachVolumeCorrectionActive+" blocked="+LastOrganContactBlocked);
                var externalMesh=Instantiate(referenceMesh);try{activeStomach.sharedMesh=externalMesh;TickStomachMotionForTest(Time.fixedDeltaTime);if(StomachMotionActive||activeStomach.sharedMesh!=externalMesh)throw new InvalidOperationException("Active partial source replacement was overwritten or retained");}finally{activeStomach.sharedMesh=referenceMesh;Destroy(externalMesh);}ClearGesture();DisposeStomachMotion();
                foreach(var id in new[]{"stomach","bowel","liver"}){maps.Add(id,new[]{filter});try{if(ReferenceContactSelected()||!ContactSurfaceMatches(id,id=="stomach"?stomachMotion:id=="bowel"?bowelMotion:liverMotion)||CanCorrectReferenceOrgan(id,organDisplay.SelectedFilters(id)))throw new InvalidOperationException("Mixed derived "+id+" selection invalid");}finally{maps.Remove(id);DisposeStomachMotion();}}
                maps.Add("kidneys",new[]{filter});try{if(CanMoveKidneys(organDisplay.SelectedFilters("kidneys")[0]))throw new InvalidOperationException("Derived kidney accepted reference topology");}finally{maps.Remove("kidneys");}
                var stomach=referenceOrgans["stomach"].GetComponent<MeshFilter>();var original=stomach.sharedMesh;var position=stomach.transform.localPosition;var replacement=Instantiate(original);try{stomach.transform.localPosition=position+Vector3.right;if(PrepareOmentumContact())throw new InvalidOperationException("Changed reference frame accepted");stomach.transform.localPosition=position;stomach.sharedMesh=replacement;if(PrepareOmentumContact())throw new InvalidOperationException("Changed reference mesh accepted");}finally{stomach.transform.localPosition=position;stomach.sharedMesh=original;Destroy(replacement);}
                Debug.Log("DCL_PARTIAL_REFERENCE_ORGAN_SELF_TEST PASS syntheticArtery=true stomachBowelContact=true volumeCorrection=true stomachMotion=true kidneySelection=true mixedSelected=true changedFrameRejected=true changedMeshRejected=true activeReplacementPreserved=true clinicalValidation=false gpu=false");
            }
            finally{DisposeStomachMotion();setter.Invoke(organDisplay,new object[]{false});maps.Remove("artery");source.SetActive(wasActive);Destroy(dummy);}
        }
#endif
        Task<SignedMeshDistance> PrepareLiverDistance()
        {
            var selected=organDisplay.SelectedFilters("liver");var reference=referenceOrgans["liver"].GetComponent<MeshFilter>();var source=organDisplay.UseFinished&&selected.Length==1&&selected[0]!=reference?selected[0].sharedMesh:(smoothSurface?smoothMeshes["liver"]:originalMeshes["liver"]);
            if(!liverDistanceTasks.TryGetValue(source,out var task))
            {
                var vertices=source.vertices;var triangles=source.triangles;float tolerance=F("needle.float_tolerance","m");
                task=Task.Run(()=>new SignedMeshDistance(vertices,triangles,tolerance));liverDistanceTasks.Add(source,task);
            }
            return task;
        }
        readonly Dictionary<string,Mesh> selectedContactSources=new Dictionary<string,Mesh>();
        bool CommonRigidContactFrame(MeshFilter filter)
        {
            var liver=organDisplay.SelectedFilters("liver");if(filter==null||liver.Length!=1||liver[0]==null)return false;
            var frame=filter.transform.localToWorldMatrix;if(!float.IsFinite(frame.m03)||!float.IsFinite(frame.m13)||!float.IsFinite(frame.m23)||!frame.Equals(liver[0].transform.localToWorldMatrix))return false;
            return TissueOrganMotion.IsUnitRigidFrame(frame);
        }
        bool ContactSurfaceMatches(string id,List<TissueOrganMotion> motions)
        {
            var selected=organDisplay.SelectedFilters(id);if(selected.Length!=1||selected[0]==null||!CommonRigidContactFrame(selected[0]))return false;var filter=selected[0];var reference=referenceOrgans[id].GetComponent<MeshFilter>();
            if(motions.Count>0)return motions.Count==1&&motions[0].Filter==filter&&motions[0].OwnsCurrentMesh;
            if(filter==reference)return filter.sharedMesh==(smoothSurface?smoothMeshes[id]:originalMeshes[id]);
            if(!organDisplay.UseFinished||filter.sharedMesh==null)return false;
            return stomachLiverContact==null||selectedContactSources.TryGetValue(id,out var source)&&source==filter.sharedMesh;
        }
        bool ContactSurfacesMatch()=>ContactSurfaceMatches("stomach",stomachMotion)&&ContactSurfaceMatches("liver",liverMotion)&&ContactSurfaceMatches("bowel",bowelMotion);
        bool PrepareStomachLiverContact()
        {
            if(!ContactSurfacesMatch()){OrganContactStatus="장기 표면이나 좌표가 변경되어 접촉 기준을 사용할 수 없습니다.";return false;}
            if(stomachLiverContact!=null)return true;
            if(stomachMotion.Count>0||liverMotion.Count>0||bowelMotion.Count>0){OrganContactStatus="이전 장기 움직임이 끝난 뒤 다시 잡으세요.";return false;}
            var stomach=organDisplay.SelectedFilters("stomach")[0];var liver=organDisplay.SelectedFilters("liver")[0];
            if(!CommonRigidContactFrame(stomach)||!CommonRigidContactFrame(liver)){OrganContactStatus="장기 접촉 좌표를 확인할 수 없어 조작을 시작하지 않았습니다.";return false;}
            var task=PrepareLiverDistance();if(!task.IsCompleted){OrganContactStatus="장기 접촉 표면을 준비 중입니다. 잠시 후 다시 잡으세요.";return false;}
            if(task.IsFaulted||task.IsCanceled){if(task.IsFaulted)Debug.LogException(task.Exception);liverDistanceTasks.Remove(liver.sharedMesh);OrganContactStatus="장기 접촉 표면을 준비하지 못했습니다. 다시 잡아 시도하세요.";return false;}
            try
            {
                var bowel=organDisplay.SelectedFilters("bowel")[0];var liverVertices=liver.sharedMesh.vertices;var liverTriangles=liver.sharedMesh.triangles;
                if(!task.Result.MatchesReference(liverVertices,liverTriangles)){liverDistanceTasks.Remove(liver.sharedMesh);PrepareLiverDistance();OrganContactStatus="간 표면이 바뀌어 접촉 기준을 다시 준비 중입니다. 잠시 후 다시 잡으세요.";return false;}
                var bowelVertices=bowel.sharedMesh.vertices;var bowelTriangles=bowel.sharedMesh.triangles;var stomachVertices=stomach.sharedMesh.vertices;var stomachTriangles=stomach.sharedMesh.triangles;
                bool expanded=ReferenceContactSelected()&&ExpandedOrganContact;bool allNear=!ReferenceContactSelected()||expanded;BowelContactPreparation prepared=null;for(int i=bowelTemplates.Count-1;i>=0;i--){var item=bowelTemplates[i];if(item.liver==liver.sharedMesh&&item.stomach==stomach.sharedMesh&&item.bowel==bowel.sharedMesh&&item.data.allNear==allNear&&item.data.Matches(liverVertices,liverTriangles,bowelVertices,bowelTriangles,stomachVertices,stomachTriangles)){prepared=item.data;break;}}
                if(prepared==null&&(bowelPreparation==null||bowelPreparationLiver!=liver.sharedMesh||bowelPreparationStomach!=stomach.sharedMesh||bowelPreparationSource!=bowel.sharedMesh||bowelPreparationAllNear!=allNear))
                {
                    StartBowelPreparation(liver.sharedMesh,stomach.sharedMesh,bowel.sharedMesh,liverVertices,liverTriangles,bowelVertices,bowelTriangles,stomachVertices,stomachTriangles,liver.sharedMesh.bounds,allNear);
                }
                if(prepared==null)
                {
                    if(!bowelPreparation.IsCompleted){OrganContactStatus="장기 접촉 표면을 준비 중입니다. 잠시 후 다시 잡으세요.";return false;}
                    if(bowelPreparation.IsFaulted||bowelPreparation.IsCanceled){if(bowelPreparation.IsFaulted)Debug.LogException(bowelPreparation.Exception);CancelBowelPreparation();OrganContactStatus="장기 접촉 기준을 준비하지 못했습니다. 다시 잡아 시도하세요.";return false;}
                    prepared=bowelPreparation.Result;if(!prepared.Matches(liverVertices,liverTriangles,bowelVertices,bowelTriangles,stomachVertices,stomachTriangles)){CancelBowelPreparation();OrganContactStatus="장기 표면이 바뀌어 접촉 기준을 다시 준비 중입니다. 잠시 후 다시 잡으세요.";return false;}
                }
                if(nextContact==null||nextContact.IsFaulted||!ReferenceEquals(nextContactSource,prepared)||nextContactExpanded!=expanded)StartContact(prepared,expanded); // a failed build is tried once more here
                if(ContactBuilding&&!ContactWaitsForTest){OrganContactStatus="장기 접촉 표면을 준비 중입니다. 잠시 후 다시 잡으세요.";return false;} // the picture never waits for it
                var building=nextContact;DropNextContact();stomachLiverContact=building.GetAwaiter().GetResult();selectedContactSources["liver"]=liver.sharedMesh;selectedContactSources["stomach"]=stomach.sharedMesh;selectedContactSources["bowel"]=bowel.sharedMesh;bowelLocal=prepared.local;stomachLocal=prepared.stomachLocal;contactAfterRelease=(prepared,expanded); // built at the release: the next grab may follow at once
                if(!bowelTemplates.Exists(item=>ReferenceEquals(item.data,prepared))){while(bowelTemplates.Count>=(int)F("explore.contact_template_capacity","count"))bowelTemplates.RemoveAt(0);bowelTemplates.Add((liver.sharedMesh,stomach.sharedMesh,bowel.sharedMesh,prepared));}CancelBowelPreparation();return true;
            }
            catch(Exception error){Debug.LogException(error);CancelBowelPreparation();OrganContactStatus="장기 접촉 기준을 확인하지 못해 조작을 시작하지 않았습니다.";return false;}
        }
        // The contact object of the next grab, built off the main thread from an unchanged template (0.3 s, formerly inside the press).
        Task<SampledOrganContact> nextContact;BowelContactPreparation nextContactSource;bool nextContactExpanded;
        internal static bool ContactWaitsForTest; // the self-test presses again within the frame that ended the last grab
        bool ContactBuilding=>nextContact!=null&&!nextContact.IsCompleted;
        internal void WaitForContactBuildForTest(){try{nextContact?.Wait(TimeSpan.FromSeconds(30));}catch(AggregateException){}}
        (BowelContactPreparation source,bool expanded) contactAfterRelease;
        void DropNextContact(){nextContact=null;nextContactSource=null;contactAfterRelease=default;}
        void StartContact(BowelContactPreparation prepared,bool expanded)
        {
            int samples=prepared.allNear?prepared.stomachVertices.Length:(int)F("explore.stomach_liver_contact_samples","count"),divisions=(int)F("explore.contact_face_subdivisions","count"),passes=(int)F("explore.contact_projection_passes","count"),depth=(int)F("explore.contact_refit_depth","count");
            float tolerance=F("needle.float_tolerance","m"),motion=prepared.allNear?2*F("explore.organ_contact_max_displacement","m"):0;
            nextContactSource=prepared;nextContactExpanded=expanded;
            bool fail=failNextContactForTest;failNextContactForTest=false;
            nextContact=Task.Run(()=>
            {
                if(fail)throw new InvalidOperationException("Expected contact build failure fixture");
                var distance=prepared.liver.CloneUnmodified();var witness=prepared.bowel.CloneFor(distance);
                var contact=new SampledOrganContact(distance,prepared.liverVertices,prepared.stomachVertices,samples,tolerance,divisions,passes,depth,motion,prepared.stomachWitness,expanded);
                if(!contact.AttachBowel(witness))throw new InvalidOperationException("Bowel baseline rejected");return contact;
            });
            nextContact.ContinueWith(t=>Debug.LogException(t.Exception),System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
        }
        bool failNextContactForTest;
        // The background result equals the object the press used to build from the source meshes, a failed build is logged and tried again by the press.
        internal void AuditContactAheadForTest()
        {
            DisposeStomachMotion(true);if(!EnsureContactReadyForTest()||bowelTemplates.Count==0)throw new InvalidOperationException("Contact template unavailable");
            var prepared=bowelTemplates[bowelTemplates.Count-1].data;bool expanded=ReferenceContactSelected()&&ExpandedOrganContact;DisposeStomachMotion(true);
            var liver=organDisplay.SelectedFilters("liver")[0].sharedMesh;var stomach=organDisplay.SelectedFilters("stomach")[0].sharedMesh;
            var distance=prepared.liver.CloneUnmodified();var witness=prepared.bowel.CloneFor(distance);
            var direct=new SampledOrganContact(distance,liver.vertices,stomach.vertices,prepared.allNear?stomach.vertexCount:(int)F("explore.stomach_liver_contact_samples","count"),F("needle.float_tolerance","m"),(int)F("explore.contact_face_subdivisions","count"),(int)F("explore.contact_projection_passes","count"),(int)F("explore.contact_refit_depth","count"),prepared.allNear?2*F("explore.organ_contact_max_displacement","m"):0,prepared.stomachWitness,expanded);
            if(!direct.AttachBowel(witness))throw new InvalidOperationException("Bowel baseline rejected");
            StartContact(prepared,expanded);var ahead=nextContact;if(!ahead.Wait(TimeSpan.FromSeconds(30)))throw new InvalidOperationException("Contact build timed out");
            int values=0;string difference=ObjectDifference(direct,ahead.Result,"contact",new Dictionary<object,object>(ReferenceComparer.Instance),ref values);if(difference!=null)throw new InvalidOperationException("Background contact differs: "+difference);
            var field=typeof(SampledOrganContact).GetField("initialDistances",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);var changed=(float[])field.GetValue(ahead.Result);float kept=changed[0];changed[0]=kept+1;int again=0;
            bool detects=ObjectDifference(direct,ahead.Result,"contact",new Dictionary<object,object>(ReferenceComparer.Instance),ref again)!=null;changed[0]=kept;if(!detects)throw new InvalidOperationException("Contact comparison misses a changed value");
            if(!PrepareStomachLiverContact()||!ReferenceEquals(stomachLiverContact,ahead.Result)||ReferenceEquals(nextContact,ahead))throw new InvalidOperationException("The press did not take the prepared contact");DisposeStomachMotion(true);
            bool waits=ContactWaitsForTest;ContactWaitsForTest=false;StartContact(prepared,expanded);bool early=PrepareStomachLiverContact();ContactWaitsForTest=waits;if(early||stomachLiverContact!=null||string.IsNullOrEmpty(OrganContactStatus))throw new InvalidOperationException("The press waited for a contact that was still being built");WaitForContactBuildForTest();
            failNextContactForTest=true;StartContact(prepared,expanded);try{nextContact.Wait(TimeSpan.FromSeconds(30));}catch(AggregateException){}
            if(!nextContact.IsFaulted||!EnsureContactReadyForTest()||stomachLiverContact==null)throw new InvalidOperationException("A failed background build left the organs without contact");DisposeStomachMotion(true);
            Debug.Log("DCL_CONTACT_AHEAD_SELF_TEST PASS valuesCompared="+values+" equal=true changedValueDetected=true takenByPress=true pressNeverWaits=true failureLogged=true failureRecovered=true");
        }
        sealed class ReferenceComparer:IEqualityComparer<object>{internal static readonly ReferenceComparer Instance=new ReferenceComparer();bool IEqualityComparer<object>.Equals(object a,object b)=>ReferenceEquals(a,b);int IEqualityComparer<object>.GetHashCode(object o)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);}
        // First differing field of two object graphs, or null. Lock objects have no fields and compare equal.
        static string ObjectDifference(object a,object b,string path,Dictionary<object,object> seen,ref int values)
        {
            if(a==null||b==null)return ReferenceEquals(a,b)?null:path+" null";var type=a.GetType();if(type!=b.GetType())return path+" type";
            if(type.IsPrimitive||type.IsEnum||a is string||a is Vector3||a is Bounds){values++;return a.Equals(b)?null:path+" "+a+" / "+b;}
            if(!type.IsValueType){if(ReferenceEquals(a,b))return null;if(seen.TryGetValue(a,out var known))return ReferenceEquals(known,b)?null:path+" shares another object";seen.Add(a,b);}
            if(a is Array first){var second=(Array)b;if(first.Length!=second.Length)return path+" length";for(int i=0;i<first.Length;i++){var found=ObjectDifference(first.GetValue(i),second.GetValue(i),path+"["+i+"]",seen,ref values);if(found!=null)return found;}return null;}
            if(a is Delegate)return null;
            for(var t=type;t!=null&&t!=typeof(object);t=t.BaseType)foreach(var f in t.GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.DeclaredOnly)){var found=ObjectDifference(f.GetValue(a),f.GetValue(b),path+"."+f.Name,seen,ref values);if(found!=null)return found;}
            return null;
        }
        // During exploration the contact is prepared before the press that needs it, and from the skin incision on, so that the first grab finds it ready. The press still checks that every source mesh is unchanged.
        void PrepareContactAhead()
        {
            // Built while the tissue was still held, it shared the first frames of the drag with the grab itself and made the longest one longer (N86).
            if(contactAfterRelease.source!=null&&!session.PointerPressed){if(nextContact==null)StartContact(contactAfterRelease.source,contactAfterRelease.expanded);contactAfterRelease=default;return;}
            if(stage!=5&&stage!=6||home||complete){DropNextContact();return;}
            if(anatomy||organTestTick||organCleanupFault||nextContact!=null||stomachLiverContact!=null||stomachMotion.Count>0||liverMotion.Count>0||bowelMotion.Count>0)return;
            if(bowelPreparation!=null&&!bowelPreparation.IsCompletedSuccessfully||!ContactSurfacesMatch())return;
            bool reference=ReferenceContactSelected(),expanded=reference&&ExpandedOrganContact,allNear=!reference||expanded;
            if(bowelPreparation!=null){StartContact(bowelPreparation.Result,expanded);return;}
            var liver=organDisplay.SelectedFilters("liver")[0].sharedMesh;var stomach=organDisplay.SelectedFilters("stomach")[0].sharedMesh;var bowel=organDisplay.SelectedFilters("bowel")[0].sharedMesh;
            foreach(var item in bowelTemplates)if(item.liver==liver&&item.stomach==stomach&&item.bowel==bowel&&item.data.allNear==allNear){StartContact(item.data,expanded);return;}
            if(PrepareLiverDistance().IsCompletedSuccessfully)StartBowelPreparation(liver,stomach,bowel,liver.vertices,liver.triangles,bowel.vertices,bowel.triangles,stomach.vertices,stomach.triangles,liver.bounds,allNear);
        }
        void StartBowelPreparation(Mesh liverSource,Mesh stomachSource,Mesh bowelSource,Vector3[] liverVertices,int[] liverTriangles,Vector3[] vertices,int[] triangles,Vector3[] stomachVertices,int[] stomachTriangles,Bounds bounds,bool allNear)
        {
            CancelBowelPreparation();bowelPreparationLiver=liverSource;bowelPreparationStomach=stomachSource;bowelPreparationSource=bowelSource;bowelPreparationAllNear=allNear;
            int samples=(int)F("explore.stomach_liver_contact_samples","count"),divisions=(int)F("explore.contact_face_subdivisions","count"),chunks=(int)F("explore.contact_parallel_chunks","count");float tolerance=F("needle.float_tolerance","m"),limit=F("explore.organ_contact_max_displacement","m");
            bowelPreparationCancellation=new System.Threading.CancellationTokenSource();var token=bowelPreparationCancellation.Token;
            bowelPreparation=Task.Run(()=>{
                token.ThrowIfCancellationRequested();var local=new BowelLocalCorrection(vertices,triangles,limit);var stomachGraph=new BowelLocalCorrection(stomachVertices,stomachTriangles,limit);
                BowelContactPreparation Make(){token.ThrowIfCancellationRequested();var distance=new SignedMeshDistance(liverVertices,liverTriangles,tolerance);token.ThrowIfCancellationRequested();var witness=new BowelLiverWitness(distance,vertices,bounds,samples,samples,2*limit+tolerance,divisions,tolerance,allNear){ParallelChunks=chunks};(int[] indices,float[] distances)? stomachWitness=allNear?SampledOrganContact.PrepareAllNear(distance,stomachVertices,2*limit,tolerance,chunks,token):null;distance.FreezeForClone();return new BowelContactPreparation{allNear=allNear,liverVertices=liverVertices,stomachWitness=stomachWitness,liver=distance,bowel=witness,bowelVertices=vertices,bowelTriangles=triangles,stomachVertices=stomachVertices,stomachTriangles=stomachTriangles,local=local,stomachLocal=stomachGraph};}
                var first=Make();token.ThrowIfCancellationRequested();return first;
            },token);
            bowelPreparation.ContinueWith(t=>{var ignored=t.Exception;},System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
        }
        void CancelBowelPreparation(){if(bowelPreparationCancellation!=null){bowelPreparationCancellation.Cancel();bowelPreparationCancellation.Dispose();}bowelPreparationCancellation=null;bowelPreparation=null;bowelPreparationLiver=bowelPreparationStomach=bowelPreparationSource=null;}
        internal bool PrepareOmentumContact()
        {OrganContactStatus=null;if(organCleanupFault){OrganContactStatus="장기 표면 복구에 실패해 조작을 중단했습니다.";return false;}if(softTissue?.Awake==true){OrganContactStatus="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}if(organWork!=null&&(!stomachAnchorBound||!bowelAnchorBound)){OrganContactStatus="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}return PrepareStomachLiverContact();}
        internal void FailOmentumContactPreparationForTest()
        {DisposeStomachMotion();var source=smoothSurface?smoothMeshes["liver"]:originalMeshes["liver"];liverDistanceTasks[source]=Task.FromException<SignedMeshDistance>(new InvalidOperationException("Expected omentum contact preparation failure"));}
        internal bool OmentumContactValidatorForTest=>stomachLiverContact!=null&&stomachMotion.Count>0&&stomachMotion.TrueForAll(m=>m.CandidateValidator!=null);
        internal void WaitForOrganContactForTest()
        {
            bool original=smoothSurface;try{foreach(bool value in new[]{false,true}){smoothSurface=value;var task=PrepareLiverDistance();if(!task.Wait(TimeSpan.FromSeconds(30)))throw new InvalidOperationException("Contact surface preparation timed out");}}
            finally{smoothSurface=original;}
            if(!EnsureContactReadyForTest())throw new InvalidOperationException("Contact preparation did not complete: "+OrganContactStatus);
        }
        bool EnsureContactReadyForTest()
        {
            for(int attempt=0;attempt<6;attempt++)
            {
                if(PrepareStomachLiverContact())return true;var liverTask=PrepareLiverDistance();try{if(!liverTask.Wait(TimeSpan.FromSeconds(30)))return false;if(bowelPreparation!=null&&!bowelPreparation.Wait(TimeSpan.FromSeconds(30))||nextContact!=null&&!nextContact.Wait(TimeSpan.FromSeconds(30)))return false;}catch(AggregateException error){Debug.LogException(error);return false;}
            }
            return false;
        }
        internal void AuditOrganContactSurfaceChanges(Vector2 screen)
        {
            var filter=referenceOrgans["liver"].GetComponent<MeshFilter>();var original=filter.sharedMesh;var originalVertices=original.vertices;var replacement=UnityEngine.Object.Instantiate(original);var position=filter.transform.localPosition;
            try
            {
                foreach(bool cancel in new[]{false,true})
                {
                    liverDistanceTasks[original]=cancel?Task.FromCanceled<SignedMeshDistance>(new System.Threading.CancellationToken(true)):Task.FromException<SignedMeshDistance>(new InvalidOperationException("Expected contact prepare failure fixture"));
                    if(PrepareStomachLiverContact()||stomachLiverContact!=null||liverDistanceTasks.ContainsKey(original))throw new InvalidOperationException("Failed contact preparation remained cached");
                    if(!PrepareLiverDistance().Wait(TimeSpan.FromSeconds(30))||!EnsureContactReadyForTest())throw new InvalidOperationException("Contact preparation did not recover after failure");DisposeStomachMotion();
                }
                Debug.Log("DCL_CONTACT_PREPARATION_RETRY_SELF_TEST PASS fault=true cancellation=true rebuilt=true gpu=false OSInput=false");
                var edited=(Vector3[])originalVertices.Clone();edited[0]+=Vector3.right*.000001f;original.vertices=edited;
                if(PrepareStomachLiverContact()||stomachLiverContact!=null)throw new InvalidOperationException("Changed source reused cached contact");
                if(!PrepareLiverDistance().Wait(TimeSpan.FromSeconds(30))||!EnsureContactReadyForTest())throw new InvalidOperationException("Changed source did not rebuild contact");
                DisposeStomachMotion();original.vertices=originalVertices;
                if(PrepareStomachLiverContact()||stomachLiverContact!=null)throw new InvalidOperationException("Restored source reused edited contact");
                if(!PrepareLiverDistance().Wait(TimeSpan.FromSeconds(30))||!EnsureContactReadyForTest())throw new InvalidOperationException("Restored source did not rebuild contact");
                DisposeStomachMotion();Debug.Log("DCL_CONTACT_SOURCE_REBUILD_SELF_TEST PASS inPlaceMutationRejected=true editedRebuilt=true originalRebuilt=true gpu=false OSInput=false");
                if(!EnsureContactReadyForTest()||!BeginFreeOrgan(screen)||!LiverMotionActive)throw new InvalidOperationException("Contact surface fixture unavailable");
                filter.sharedMesh=replacement;TickStomachMotionForTest(Time.fixedDeltaTime);
                if(LiverMotionActive||filter.sharedMesh!=replacement)throw new InvalidOperationException("Changed organ mesh was overwritten or retained");
                filter.sharedMesh=original;PrepareExplorationGesture();
                // PrepareExplorationGesture returns the omental veil to rest; on the Pharaoh it covers the first fixture point, so a fresh visible liver point is taken (issue #178).
                {bool ready=EnsureContactReadyForTest();if(ready&&FreeOrganFixturePoint("liver",out var fresh))screen=fresh;bool began=ready&&BeginFreeOrgan(screen);if(!ready||!began||!LiverMotionActive)throw new InvalidOperationException("Contact transform fixture unavailable: ready="+ready+" began="+began+" screen="+screen+" miss="+FreeOrganMiss+" "+OrganContactStatus+" liver="+LiverUsesSelectedSurface+" stomach="+StomachUsesSelectedSurface);}
                filter.transform.localPosition=position+Vector3.right*F("needle.float_tolerance","m");TickStomachMotionForTest(Time.fixedDeltaTime);
                if(LiverMotionActive||filter.sharedMesh!=original)throw new InvalidOperationException("Changed organ transform retained its contact");
            }
            finally{filter.transform.localPosition=position;DisposeStomachMotion();original.vertices=originalVertices;filter.sharedMesh=original;Destroy(replacement);PrepareExplorationGesture();}
            Debug.Log("DCL_ORGAN_CONTACT_SURFACE_SELF_TEST PASS changedMeshPreserved=true changedTransformRestored=true gpu=false");
        }
        bool CanMoveKidneys(MeshFilter filter)
        {return filter==referenceOrgans["kidneys"].GetComponent<MeshFilter>()&&(filter.sharedMesh==(smoothSurface?smoothMeshes["kidneys"]:originalMeshes["kidneys"])||kidneyPair!=null&&kidneyPair.Filter==filter&&kidneyPair.OwnsCurrentMesh);}
        internal static bool[] KidneyComponentMask(Mesh mesh,int triangle)
        {
            var indices=mesh.triangles;int count=mesh.vertexCount;if(triangle<0||triangle>=indices.Length/3)return null;var parent=new int[count];for(int i=0;i<count;i++)parent[i]=i;
            int Root(int value){while(parent[value]!=value){parent[value]=parent[parent[value]];value=parent[value];}return value;}
            for(int i=0;i<indices.Length;i+=3){int a=Root(indices[i]),b=Root(indices[i+1]),c=Root(indices[i+2]);parent[b]=a;parent[c]=a;}
            int selected=Root(indices[triangle*3]);var roots=new HashSet<int>();var mask=new bool[count];for(int i=0;i<count;i++){int root=Root(i);roots.Add(root);mask[i]=root==selected;}return roots.Count==2?mask:null;
        }
        internal void AuditKidneyComponents()
        {
            foreach(var source in new[]{originalMeshes["kidneys"],smoothMeshes["kidneys"]})
            {
                var indices=source.triangles;var first=KidneyComponentMask(source,0);if(first==null)throw new InvalidOperationException("Kidney component topology is not two pieces");int other=-1;
                for(int i=0;i<indices.Length;i+=3)if(!first[indices[i]]){other=i/3;break;}if(other<0)throw new InvalidOperationException("Opposite kidney component missing");
                foreach(int triangle in new[]{0,other})
                {
                    var mask=KidneyComponentMask(source,triangle);if(mask==null)throw new InvalidOperationException("Kidney component mask missing");
                    var host=new GameObject("Kidney isolated component fixture");var filter=host.AddComponent<MeshFilter>();filter.sharedMesh=source;TissueOrganMotion motion=null;
                    try
                    {
                        float maximum=F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio");var originalVertices=source.vertices;var originalNormals=source.normals;
                        motion=new TissueOrganMotion(filter,F("spleen.motion.compliance","ratio"),F("spleen.motion.inverse_mass","ratio"),F("spleen.motion.damping","ratio"),(int)F("spleen.motion.iterations","count"),maximum,Time.fixedDeltaTime,null,true,false,mask);
                        motion.Grab(originalVertices[indices[triangle*3]],Vector3.right*(maximum/2));motion.Step(Time.fixedDeltaTime,Vector3.zero);
                        if(motion.MeshAudit().maximum<=0)throw new InvalidOperationException("Selected kidney component did not deform");var actual=filter.sharedMesh.vertices;var normals=filter.sharedMesh.normals;
                        for(int i=0;i<mask.Length;i++)if(!mask[i]&&(!actual[i].Equals(originalVertices[i])||!normals[i].Equals(originalNormals[i])))throw new InvalidOperationException("Unselected kidney component changed");
                    }
                    finally{motion?.Dispose();if(filter.sharedMesh!=source)throw new InvalidOperationException("Kidney fixture did not restore source");Destroy(host);}
                }
            }
            Debug.Log("DCL_KIDNEY_COMPONENT_SELF_TEST PASS original=true smooth=true bothComponents=true otherVerticesNormalsExact=true restored=true gpu=false");
        }
        internal bool StomachVolumeCorrectionActive=>stomachMotion.Count==1&&stomachMotion[0].VolumeCorrection;
        internal bool BowelVolumeCorrectionActive=>bowelMotion.Exists(m=>m.VolumeCorrection);
        internal (Vector3 stomach,Vector3 bowel) AuditExplorationOrganAnchor(Vector2 screen)
        {
            if(!PointerOnPlane(screen,out var plane)||!procedureVisuals.TryExplorationContact(out var contact))throw new InvalidOperationException("Missing exploration anchor fixture");contact=OmentumSelectionPoint(contact);
            Vector3 stomach=default,bowel=default;
            foreach(var id in new[]{"stomach","bowel"})
            {
                var filters=organDisplay.SelectedFilters(id);var planeHit=ClosestOrganVertexBinding(filters,plane);var contactHit=ClosestOrganVertexBinding(filters,contact);
                Debug.Log("DCL_EXPLORATION_ANCHOR_AUDIT organ="+id+" plane="+plane.ToString("R")+" contact="+contact.ToString("R")+" differentVertex="+(planeHit.filter!=contactHit.filter||planeHit.index!=contactHit.index));
                if(id=="stomach")stomach=contactHit.vertex;else bowel=contactHit.vertex;
            }
            return (stomach,bowel);
        }
        public bool BowelMotionActive=>bowelMotion.Count>0;
        internal static Vector3 ClosestOrganVertex(MeshFilter[] filters,Vector3 fieldAnchor)=>ClosestOrganVertexBinding(filters,fieldAnchor).vertex;
        internal static (MeshFilter filter,int index,Vector3 vertex) ClosestOrganVertexBinding(MeshFilter[] filters,Vector3 fieldAnchor)
        {
            if(filters==null||filters.Length==0||filters[0]==null)throw new ArgumentException("Missing organ meshes");
            var frame=filters[0].transform.localToWorldMatrix;
            if(!float.IsFinite(fieldAnchor.x)||!float.IsFinite(fieldAnchor.z))throw new ArgumentException("Nonfinite exploration point");
            float best=float.PositiveInfinity;Vector3 result=default;MeshFilter selected=null;int selectedIndex=-1;
            foreach(var filter in filters)
            {
                if(filter==null||filter.sharedMesh==null||!filter.transform.localToWorldMatrix.Equals(frame))throw new InvalidOperationException("Organ meshes do not share a coordinate frame");
                var vertices=filter.sharedMesh.vertices;for(int i=0;i<vertices.Length;i++)
                {
                    var vertex=vertices[i];if(!float.IsFinite(vertex.x)||!float.IsFinite(vertex.y)||!float.IsFinite(vertex.z))throw new InvalidOperationException("Nonfinite organ vertex");
                    float x=frame.m00*vertex.x+frame.m01*vertex.y+frame.m02*vertex.z+frame.m03-fieldAnchor.x,z=frame.m20*vertex.x+frame.m21*vertex.y+frame.m22*vertex.z+frame.m23-fieldAnchor.z,d=x*x+z*z;if(d<best){best=d;result=vertex;selected=filter;selectedIndex=i;}
                }
            }
            if(!float.IsFinite(best))throw new InvalidOperationException("Organ has no usable vertices");return (selected,selectedIndex,result);
        }
        internal static int ClosestProjectedVertex(Camera camera,MeshFilter filter,Vector2 screen,float tieTolerance)
        {
            if(camera==null||filter==null||filter.sharedMesh==null||!float.IsFinite(screen.x)||!float.IsFinite(screen.y)||!float.IsFinite(tieTolerance)||tieTolerance<0)throw new ArgumentException("Invalid projected organ selection");
            var vertices=filter.sharedMesh.vertices;var projected=new Vector3[vertices.Length];float nearest=float.PositiveInfinity;
            for(int i=0;i<vertices.Length;i++)
            {
                var p=camera.WorldToScreenPoint(filter.transform.TransformPoint(vertices[i]));projected[i]=p;if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)||p.z<=0)continue;
                nearest=Mathf.Min(nearest,Vector2.Distance(screen,new Vector2(p.x,p.y)));
            }
            int best=-1;float depth=float.PositiveInfinity;for(int i=0;i<projected.Length;i++)
            {var p=projected[i];if(float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z)&&p.z>0&&p.z<depth&&Vector2.Distance(screen,new Vector2(p.x,p.y))<=nearest+tieTolerance){best=i;depth=p.z;}}
            if(best<0)throw new InvalidOperationException("No projected organ vertex in front of camera");return best;
        }
        internal static bool ManagedRaysForTest;
        internal static bool TrySurfaceRay(MeshFilter filter,Ray ray,out Vector3 point,out int triangle,out Vector3 barycentric,Func<Vector3,bool> visible=null,bool frontOnly=false)
        {
            point=default;triangle=-1;barycentric=default;if(filter==null||filter.sharedMesh==null)return false;
            var renderer=filter.GetComponent<MeshRenderer>();
            if(renderer!=null&&renderer.enabled&&filter.gameObject.activeInHierarchy)
            {
                var bounds=filter.sharedMesh.bounds;var lo=bounds.min;var hi=bounds.max;var determinant=filter.transform.localToWorldMatrix.determinant;var origin=filter.transform.InverseTransformPoint(ray.origin);var direction=filter.transform.InverseTransformVector(ray.direction);
                if(float.IsFinite(determinant)&&determinant!=0&&float.IsFinite(lo.x)&&float.IsFinite(lo.y)&&float.IsFinite(lo.z)&&float.IsFinite(hi.x)&&float.IsFinite(hi.y)&&float.IsFinite(hi.z)&&hi.x>lo.x&&hi.y>lo.y&&hi.z>lo.z&&float.IsFinite(origin.x)&&float.IsFinite(origin.y)&&float.IsFinite(origin.z)&&float.IsFinite(direction.x)&&float.IsFinite(direction.y)&&float.IsFinite(direction.z)&&direction.sqrMagnitude>0&&!bounds.IntersectRay(new Ray(origin,direction)))return false;
            }
            var matrix=filter.transform.localToWorldMatrix;int count=ManagedRaysForTest?-1:SurfaceRayKernel.Crossings(filter.sharedMesh,matrix,ray.origin,ray.direction,frontOnly,surfaceRayHits);
            if(count<0)return TrySurfaceRayManaged(filter,ray,out point,out triangle,out barycentric,visible,frontOnly);
            float nearest=float.PositiveInfinity;
            for(int i=0;i<count;i++)
            {
                var crossing=surfaceRayHits[i];if(crossing.distance>=nearest)continue;var hit=ray.GetPoint(crossing.distance);if(visible!=null&&!visible(hit))continue;
                nearest=crossing.distance;point=hit;triangle=crossing.triangle;barycentric=new Vector3(1-crossing.u-crossing.v,crossing.u,crossing.v);
            }
            return triangle>=0;
        }
        static readonly SurfaceRayHit[] surfaceRayHits=new SurfaceRayHit[64];
        // For a mesh layout the kernel does not read, and the reference the self-test holds the kernel to.
        internal static bool TrySurfaceRayManaged(MeshFilter filter,Ray ray,out Vector3 point,out int triangle,out Vector3 barycentric,Func<Vector3,bool> visible=null,bool frontOnly=false)
        {
            point=default;triangle=-1;barycentric=default;
            var vertices=filter.sharedMesh.vertices;var indices=filter.sharedMesh.triangles;var matrix=filter.transform.localToWorldMatrix;float closest=float.PositiveInfinity;
            // Each vertex once: about six triangles share it.
            for(int i=0;i<vertices.Length;i++)vertices[i]=matrix.MultiplyPoint3x4(vertices[i]);
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];
                var e1=b-a;var e2=c-a;var p=Vector3.Cross(ray.direction,e2);float determinant=Vector3.Dot(e1,p);if(!float.IsFinite(determinant)||determinant==0||(frontOnly&&determinant<0))continue;
                var offset=ray.origin-a;float u=Vector3.Dot(offset,p)/determinant;if(!float.IsFinite(u)||u<0||u>1)continue;
                var q=Vector3.Cross(offset,e1);float v=Vector3.Dot(ray.direction,q)/determinant;if(!float.IsFinite(v)||v<0||u+v>1)continue;
                float distance=Vector3.Dot(e2,q)/determinant;if(!float.IsFinite(distance)||distance<=0||distance>=closest)continue;
                var hit=ray.GetPoint(distance);if(visible!=null&&!visible(hit))continue;
                closest=distance;point=hit;triangle=i/3;barycentric=new Vector3(1-u-v,u,v);
            }
            return triangle>=0;
        }
        bool ExplorationRayAvailable(MeshFilter filter,Vector2 screen,out Vector3 point,out int triangle,out Vector3 barycentric)
        {
            point=default;triangle=-1;barycentric=default;if(!float.IsFinite(screen.x)||!float.IsFinite(screen.y))return false;
            var ray=cameraView.ScreenPointToRay(screen);if(!TrySurfaceRay(filter,ray,out point,out triangle,out barycentric))return false;
            float distance=Vector3.Distance(ray.origin,point);if(!TrySkinOcclusion(screen,distance,out bool blocked)||blocked)return false;
            foreach(var drape in procedureVisuals.DrapeOccluders())if(drape.GetComponent<Renderer>().bounds.IntersectRay(ray,out float boundsDistance)&&boundsDistance<distance&&SurfaceBefore(drape,ray,distance))return false;
            for(int i=0;i<2;i++)
            {
                var other=procedureVisuals.RenderedExplorationFilter(i);if(other==null||other==filter)continue;var renderer=other.GetComponent<Renderer>();
                // The other membrane blocks contact by identity, not by shader, whether opaque or translucent: the omentum (1) changed from
                // WetTissue to the Standard lace omentum in the H87 merge, and the peritoneum (0) from the opaque access layer to a clear
                // film for the stage-6 veil (#225 Goal A, 2026-12-15).
                if(renderer.bounds.IntersectRay(ray,out float boundsDistance)&&boundsDistance<distance&&SurfaceBefore(other,ray,distance))return false;
            }
            return true;
        }
        internal static bool SurfaceBefore(MeshFilter filter,Ray ray,float distance)
        {return TrySurfaceRay(filter,ray,out var hit,out _,out _)&&Vector3.Distance(ray.origin,hit)<distance;}
        bool VisibleOrganPoint(MeshFilter filter,Vector3 point)
        {return TryVisibleOrganPoint(filter,point,out bool visible)&&visible;}
        bool TryVisibleOrganPoint(MeshFilter filter,Vector3 point,out bool visible)
        {
            visible=false;
            var renderer=filter.GetComponent<Renderer>();if(renderer==null||!renderer.enabled||!filter.gameObject.activeInHierarchy)return false;
            var materials=renderer.sharedMaterials;if(materials.Length!=1||materials[0]==null||materials[0].shader==null)return false;
            var material=materials[0];if(material.shader.name=="DCL/StandardLit"){visible=material.color.a>=1;return true;}
            if(material.shader.name!="DCL/OperativeSurface")return false;
            var window=material.GetVector("_Window");float z=point.z-material.GetFloat("_FieldZ");
            if(!float.IsFinite(window.x)||!float.IsFinite(window.y)||!float.IsFinite(window.z)||!float.IsFinite(window.w)||!float.IsFinite(z)||window.x<=0||window.y<=0||incisionMask==null||!incisionMask.isReadable||incisionMask.filterMode!=FilterMode.Bilinear||incisionMask.wrapMode!=TextureWrapMode.Clamp)return false;
            float depth=SampleShaderMask(incisionMask,(z/window.y+1)/2);
            if(!float.IsFinite(depth)||!float.IsFinite(point.x)||!float.IsFinite(point.y))return false;
            bool inside=Mathf.Abs(point.x)<=WoundOutline.HalfWidth(z,window.x,window.y,Vector3.zero);
            if(material.HasProperty("_MovedWoundEnabled")&&material.GetFloat("_MovedWoundEnabled")>0.5f)
            {
                if(movedWoundMask==null||!material.HasProperty("_MovedWound")||!material.HasProperty("_MovedWoundRange")||!material.HasProperty("_NonuniformWound")||material.GetTexture("_MovedWound")!=movedWoundMask||skin.GetFloat("_MovedWoundEnabled")<0.5f)return false;
                var range=material.GetVector("_MovedWoundRange");if(range!=skin.GetVector("_MovedWoundRange")||material.GetFloat("_FieldZ")!=skin.GetFloat("_FieldZ")||(material.GetFloat("_NonuniformWound")>0.5f)!=(movedWoundMask.filterMode==FilterMode.Point)||(movedWoundMask.filterMode==FilterMode.Point&&movedWoundMask.height>2049))return false;
                if(!TrySkinPointClipped(new Vector3(point.x,skin.GetVector("_CutLimits").y+1,point.z),material.GetFloat("_FieldZ"),1,skin.GetVector("_CutLimits"),incisionMask,closureMask,movedWoundMask,range,true,out inside))return false;
            }
            // #274 A3: OperativeSurface no longer clips organs at the organ ceiling, so picking does not either and agrees with what is drawn.
            visible=Mathf.Abs(z)<=window.y&&inside&&depth>=window.w;return true;
        }
        bool OrganSurfaceBefore(MeshFilter filter,Ray ray,float distance)
        {
            var renderer=filter.GetComponent<Renderer>();var materials=renderer!=null?renderer.sharedMaterials:null;
            bool cutaway=materials!=null&&materials.Length==1&&materials[0]!=null&&materials[0].shader!=null&&materials[0].shader.name=="DCL/OperativeSurface"&&materials[0].GetFloat("_IsOrgan")>0.5f&&materials[0].GetFloat("_Layer")==0&&materials[0].GetFloat("_Anatomy")<0.5f&&materials[0].GetTexture("_IncisionMask")==incisionMask;
            return cutaway?CutawaySurfaceBefore(filter,ray,distance):SurfaceBefore(filter,ray,distance);
        }
        bool CutawaySurfaceBefore(MeshFilter filter,Ray ray,float distance)
        {return TrySurfaceRay(filter,ray,out var hit,out _,out _,p=>!TryVisibleOrganPoint(filter,p,out bool visible)||visible)&&Vector3.Distance(ray.origin,hit)<distance;}
        // Why the last BeginFreeOrgan found nothing to grab (self-test diagnostics; not shown to the user).
        internal string FreeOrganMiss;
        internal bool BeginFreeOrgan(Vector2 screen)
        {
            FreeOrganReleasePending=false;OrganContactStatus=null;FreeOrganMiss=null;organPartialLimited=false;
            if(spleenOmentumPending){OrganContactStatus="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}
            if(SpleenNeighbourContactHoldsOrgans){OrganContactStatus="비장 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}
            if(pendingOmentumFilter!=null){FreeOrganReleasePending=true;OrganContactStatus="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}
            if(organCleanupFault){OrganContactStatus="장기 표면 복구에 실패해 조작을 중단했습니다.";return false;}
            if(stage!=6||home||complete||anatomy||!float.IsFinite(screen.x)||!float.IsFinite(screen.y)){FreeOrganMiss="state";return false;}
            var ray=cameraView.ScreenPointToRay(screen);MeshFilter selected=null;Vector3 point=default,weights=default;int triangle=-1;string organ=null;float closest=float.PositiveInfinity;
            foreach(var id in new[]{"stomach","bowel","liver","kidneys"})foreach(var filter in organDisplay.SelectedFilters(id))
            {
                if(id=="kidneys"&&!CanMoveKidneys(filter))continue;
                // A hidden organ (inactive or renderer off) is neither grabbable nor in front, the same rule as the occluder check below (H99).
                if(!filter.gameObject.activeInHierarchy||filter.GetComponent<Renderer>()?.enabled!=true)continue;
                if(TrySurfaceRay(filter,ray,out var hit,out int face,out var bary,p=>VisibleOrganPoint(filter,p)))
                {float distance=Vector3.Distance(ray.origin,hit);if(distance<closest){closest=distance;selected=filter;point=hit;triangle=face;weights=bary;organ=id;}}
            }
            if(selected==null){FreeOrganMiss="no organ hit";return false;}if(!TrySkinOcclusion(screen,closest,out bool blocked)||blocked){FreeOrganMiss="skin";return false;}
            foreach(var filter in procedureVisuals.ExplorationOccluders())if(filter.GetComponent<Renderer>()?.enabled!=false&&SurfaceBefore(filter,ray,closest)){FreeOrganMiss="occluder "+filter.name;return false;}
            foreach(var id in referenceOrgans.Keys)if(id!="stomach"&&id!="bowel"&&id!="liver")foreach(var filter in organDisplay.SelectedFilters(id))
                if(!(id=="kidneys"&&CanMoveKidneys(filter)))
                if(filter.gameObject.activeInHierarchy&&filter.GetComponent<Renderer>()?.enabled==true&&OrganSurfaceBefore(filter,ray,closest)){FreeOrganMiss="organ "+filter.name;return false;}
            if(organWork!=null){FreeOrganReleasePending=true;OrganContactStatus="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}
            if(SpleenNeighbourReachRefused(organ)){OrganContactStatus="비장과 맞닿을 수 있는 장기는 비장 접촉 검사 중에 움직이지 않습니다.";return false;}
            try
            {
                var indices=selected.sharedMesh.triangles;int first=triangle*3;freeOrganA=indices[first];freeOrganB=indices[first+1];freeOrganC=indices[first+2];freeOrganWeights=weights;
                if(softTissue!=null&&softTissue.Owns(selected))
                {
                    if(stomachMotion.Count>0||bowelMotion.Count>0||liverMotion.Count>0||kidneyPair!=null){FreeOrganReleasePending=true;OrganContactStatus="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";return false;}
                    softTissue.Grab(selected,freeOrganA,freeOrganB,freeOrganC,weights);organRecoveryPaused=false;
                    freeOrganFilter=selected;freeOrganPlane=new Plane(cameraView.transform.forward,point);freeOrganStart=point;freeOrganScreen=screen;explorationMotionFault=false;return true;
                }
                if(organ=="kidneys")
                {
                    var mask=KidneyComponentMask(selected.sharedMesh,triangle);if(mask==null)return false;
                    if(kidneyPair==null){var material=OrganMotionSettings("kidney");kidneyPair=new KidneyPairMotion(selected,mask,material.compliance,material.inverseMass,material.damping,(int)F("spleen.motion.iterations","count"),F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"),Time.fixedDeltaTime,CanCorrectReferenceOrgan(organ,organDisplay.SelectedFilters(organ)),(int)F("explore.contact_parallel_chunks","count"),CompliantOrganGrab);}
                    if(kidneyPair.ReleasePending)kidneyPair.Step(Time.fixedDeltaTime,Physics.gravity);
                    kidneyPair.Select(freeOrganA);kidneyPair.BindLocalContact(freeOrganA,freeOrganB,freeOrganC,weights,F("needle.float_tolerance","m"),F("explore.kidney_local.radius_fraction","ratio"),F("explore.kidney_local.strength","ratio"),F("explore.kidney_local.soft_start","ratio"),(int)F("explore.kidney_local.solver_iterations","count"));kidneyMask=mask;
                    freeOrganAnchor=kidneyPair.RestVertex(freeOrganA)*weights.x+kidneyPair.RestVertex(freeOrganB)*weights.y+kidneyPair.RestVertex(freeOrganC)*weights.z;
                    organRecoveryPaused=false;kidneyPair.Grab(freeOrganAnchor,Vector3.zero);freeOrganFilter=selected;freeOrganPlane=new Plane(cameraView.transform.forward,point);freeOrganStart=point;freeOrganScreen=screen;explorationMotionFault=false;return true;
                }
                var motions=organ=="stomach"?stomachMotion:organ=="bowel"?bowelMotion:liverMotion;var filters=organDisplay.SelectedFilters(organ);
                int releaseIndex=organ=="liver"?0:organ=="stomach"?1:organ=="bowel"?2:-1;if(motions.Exists(m=>m.ReleasePending)||(releaseIndex>=0&&organReleaseAfter[releaseIndex])){FreeOrganReleasePending=true;return false;}
                if((organ=="stomach"||organ=="liver"||organ=="bowel")&&!PrepareStomachLiverContact()){FreeOrganReleasePending=ContactBuilding;return false;} // the held press starts once the contact is built
                if(stomachLiverContact!=null&&organ=="stomach"&&!stomachLiverContact.IncludeStomachFace(new[]{freeOrganA,freeOrganB,freeOrganC},selected.sharedMesh.vertices)){OrganContactStatus="잡은 부위의 기존 접촉을 확인할 수 없어 조작을 시작하지 않았습니다.";return false;}
                if(stomachLiverContact!=null&&organ=="bowel"&&!stomachLiverContact.IncludeBowelFace(new[]{freeOrganA,freeOrganB,freeOrganC},selected.sharedMesh.vertices)){OrganContactStatus="잡은 부위의 기존 접촉을 확인할 수 없어 조작을 시작하지 않았습니다.";return false;}
                var previous=motions.Find(m=>m.Filter==selected);
                if(previous!=null)freeOrganAnchor=previous.RestVertex(freeOrganA)*weights.x+previous.RestVertex(freeOrganB)*weights.y+previous.RestVertex(freeOrganC)*weights.z;
                else{var vertices=selected.sharedMesh.vertices;freeOrganAnchor=vertices[freeOrganA]*weights.x+vertices[freeOrganB]*weights.y+vertices[freeOrganC]*weights.z;}
                if(motions.Count==0)
                {
                    var frame=filters[0].transform.localToWorldMatrix;var bounds=filters[0].sharedMesh.bounds;
                    foreach(var filter in filters){if(!filter.transform.localToWorldMatrix.Equals(frame))throw new InvalidOperationException("Organ meshes do not share a coordinate frame");bounds.Encapsulate(filter.sharedMesh.bounds);}
                    bool correct=CanCorrectReferenceOrgan(organ,filters);var material=OrganMotionSettings(organ);foreach(var filter in filters)motions.Add(new TissueOrganMotion(filter,material.compliance,material.inverseMass,material.damping,(int)F("spleen.motion.iterations","count"),F("explore.organ_contact_max_displacement","m"),Time.fixedDeltaTime,bounds,true,correct,null,true,0,CompliantOrganGrab,PassiveEndSupportScale(organ),PassiveSupportScale(organ)));
                }
                if(stomachLiverContact!=null&&(organ=="stomach"||organ=="liver"))foreach(var motion in motions){motion.CandidateValidator=organ=="stomach"?stomachLiverContact.CheckStomach:stomachLiverContact.CheckLiver;}
                if(stomachLiverContact!=null&&organ=="bowel"){bowelContactVertex=freeOrganA;foreach(var motion in motions)ConfigureBowelContact(motion);}
                if(stomachLiverContact!=null&&organ=="liver")foreach(var motion in motions){motion.CandidateCorrection=stomachLiverContact.SuggestLiverCorrection;motion.CandidateCorrectionAttempts=(int)F("explore.contact_correction_attempts","count");motion.CandidateParallelChunks=(int)F("explore.contact_parallel_chunks","count");}
                if(stomachLiverContact!=null&&filters.Length==1&&CommonRigidContactFrame(selected))
                {
                    var local=motions.Find(m=>m.Filter==selected);local.BindBufferedLocalContact(freeOrganA,freeOrganB,freeOrganC,weights,F("needle.float_tolerance","m"),F("spleen.local.radius_fraction","ratio"),F("spleen.local.strength","ratio"),F("spleen.local.soft_start","ratio"),(int)F("spleen.local.solver_iterations","count"));
                }
                foreach(var motion in motions)QueueOrganGrab(organ,motion,freeOrganAnchor,Vector3.zero);
                freeOrganFilter=selected;freeOrganPlane=new Plane(cameraView.transform.forward,point);freeOrganStart=point;freeOrganScreen=screen;explorationMotionFault=false;return true;
            }
            catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();return false;}
        }
        TissueOrganMotion AcquireCompanion(int index)
        {
            string id=index==1?"stomach":index==2?"bowel":throw new ArgumentException("Invalid companion");var list=index==1?stomachMotion:bowelMotion;if(list.Count!=0||!ContactSurfaceMatches(id,list))throw new InvalidOperationException("Companion source changed");var filter=organDisplay.SelectedFilters(id)[0];TissueOrganMotion motion=null;
            try{var material=OrganMotionSettings(id);motion=new TissueOrganMotion(filter,material.compliance,material.inverseMass,material.damping,(int)F("spleen.motion.iterations","count"),F("explore.organ_contact_max_displacement","m"),Time.fixedDeltaTime,null,true,true,null,true,0,CompliantOrganGrab,PassiveEndSupportScale(id),PassiveSupportScale(id));if(index==1){motion.CandidateValidator=stomachLiverContact.CheckStomach;}else ConfigureBowelContact(motion);list.Add(motion);return motion;}
            catch(Exception failure){try{motion?.Dispose();}catch(Exception cleanup){throw new OrganCleanupException("Companion construction cleanup failed",new[]{failure,cleanup});}throw;}
        }
        void ReleaseCompanion(int index,TissueOrganMotion motion)
        {var list=index==1?stomachMotion:index==2?bowelMotion:throw new ArgumentException("Invalid companion");if(!list.Contains(motion))throw new InvalidOperationException("Companion ownership changed");motion.Dispose();list.Remove(motion);}
        void QueueOrganGrab(string organ,TissueOrganMotion motion,Vector3 anchor,Vector3 offset)
        {
            organRecoveryPaused=false;int index=organ=="liver"?0:organ=="stomach"?1:organ=="bowel"?2:-1;if(index<0||stomachLiverContact==null){motion.Grab(anchor,offset);return;}if(!organQueued[index]||!organAnchors[index].Equals(anchor)||!organOffsets[index].Equals(offset)||organReleaseAfter[index]){if(organWork!=null&&(!workGrabs[index]||!workAnchors[index].Equals(anchor)||!ForwardOrganOffset(workOffsets[index],offset)||!ForwardOrganOffset(organOffsets[index],offset))){workPathCompatible=false;if(!organWork.IsCompleted)organWorkCancel?.Cancel();}organInputRevision++;}organQueued[index]=true;organAnchors[index]=anchor;organOffsets[index]=offset;organReleaseAfter[index]=false;
        }
        void ConfigureBowelContact(TissueOrganMotion motion)
        {
            motion.CandidateValidator=stomachLiverContact.CheckBowel;motion.CandidateLocalCorrection=candidate=>stomachLiverContact.CorrectBowelLocally(candidate,bowelLocal);
            motion.CandidateCorrection=_=>Vector3.zero;motion.CandidateCorrectionAttempts=0;motion.CandidateParallelChunks=(int)F("explore.contact_parallel_chunks","count");
        }
        bool TryFreeOrganContact(out Vector3 point)=>TryFreeOrganContact(freeOrganFilter,out point);
        bool TryFreeOrganContact(MeshFilter filter,out Vector3 point)
        {
            point=default;if(filter==null)return false;
            if(softTissue!=null&&softTissue.TryGripPoint(filter,out var gripped)){point=filter.transform.TransformPoint(gripped);return true;}
            var motion=stomachMotion.Find(m=>m.Filter==filter)??bowelMotion.Find(m=>m.Filter==filter)??liverMotion.Find(m=>m.Filter==filter);
            Vector3 a,b,c;
            if(kidneyPair!=null&&kidneyPair.Filter==filter){if(!kidneyPair.TryCurrentVertex(freeOrganA,out a)||!kidneyPair.TryCurrentVertex(freeOrganB,out b)||!kidneyPair.TryCurrentVertex(freeOrganC,out c))return false;}
            else if(motion==null||!motion.TryCurrentVertex(freeOrganA,out a)||!motion.TryCurrentVertex(freeOrganB,out b)||!motion.TryCurrentVertex(freeOrganC,out c))return false;
            point=filter.transform.TransformPoint(a*freeOrganWeights.x+b*freeOrganWeights.y+c*freeOrganWeights.z);
            return float.IsFinite(point.x)&&float.IsFinite(point.y)&&float.IsFinite(point.z);
        }
        internal void MoveFreeOrgan(Vector2 screen)
        {
            if(freeOrganFilter==null||explorationMotionFault)return;freeOrganScreen=screen;
            var ray=cameraView.ScreenPointToRay(screen);if(!freeOrganPlane.Raycast(ray,out float distance))return;
            try
            {
                var offset=CtBlockTurn*(ray.GetPoint(distance)-freeOrganStart);
                if(softTissue!=null&&softTissue.Gripping&&softTissue.Owns(freeOrganFilter)){softTissue.Move(freeOrganFilter.transform.InverseTransformVector(offset));MoveInstrument(screen,5,true);return;}
                if(kidneyPair!=null&&kidneyPair.Filter==freeOrganFilter)kidneyPair.Grab(freeOrganAnchor,freeOrganFilter.transform.InverseTransformVector(offset));
                else{var motions=stomachMotion.Exists(m=>m.Filter==freeOrganFilter)?stomachMotion:bowelMotion.Exists(m=>m.Filter==freeOrganFilter)?bowelMotion:liverMotion;string organ=motions==stomachMotion?"stomach":motions==bowelMotion?"bowel":"liver";foreach(var motion in motions)QueueOrganGrab(organ,motion,freeOrganAnchor,motion.Filter.transform.InverseTransformVector(offset));}
                MoveInstrument(screen,5,true);
            }
            catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();}
        }
        // Dense sampling: the risen spleen covers most of the stomach in the window, and on the 1.465x CT fit 256 samples missed the visible part of a recovering stomach.
        internal bool FreeOrganFixturePoint(string id,out Vector2 screen)
        {
            screen=default;
            foreach(var filter in organDisplay.SelectedFilters(id))
            {
                var vertices=filter.sharedMesh.vertices;var triangles=filter.sharedMesh.triangles;int faces=triangles.Length/3;int step=Mathf.Max(1,faces/512),sampled=0,window=0,usable=0;
                for(int face=0;face<faces;face+=step)
                {
                    int n=face*3;var centre=filter.transform.TransformPoint((vertices[triangles[n]]+vertices[triangles[n+1]]+vertices[triangles[n+2]])/3);var projected=cameraView.WorldToScreenPoint(centre);
                    sampled++;if(VisibleOrganPoint(filter,centre))window++;
                    if(!float.IsFinite(projected.x)||!float.IsFinite(projected.y)||!ExplorationScreenUsable(projected,Screen.width,Screen.height,SurgeryUI.PointerOverUI(projected))||TryTarget(projected,out _,true))continue;
                    usable++;
                    // A probe whose ray reaches another organ first grabs that organ. If no organ was moving before the probe, retire that
                    // released, undisplaced motion at once instead of leaving it for the next self-test step to see as an organ it did not
                    // select (#225: on the pitched CT block the liver lies over some stomach faces seen from the operative camera); otherwise tick once.
                    bool idle=organWork==null&&pendingOmentumFilter==null&&stomachMotion.Count==0&&bowelMotion.Count==0&&liverMotion.Count==0&&kidneyPair==null;
                    if(!BeginFreeOrgan(projected))continue;bool correct=freeOrganFilter==filter;ClearGesture();if(!correct){if(idle)DisposeStomachMotion(true);else TickStomachMotionForTest(Time.fixedDeltaTime);}
                    if(correct){screen=projected;return true;}
                }
                Debug.Log("DCL_FREE_ORGAN_FIXTURE id="+id+" sampled="+sampled+" window="+window+" usable="+usable+" selectable=false gpu=false");
            }
            return false;
        }
        internal bool RequestRecoveryRegrab()
        {
            if(organCleanupFault||stage!=6||home||complete||anatomy||freeOrganFilter!=null)return false;
            if(pendingOmentumFilter!=null||Array.Exists(organReleaseAfter,x=>x)||ContactBuilding)return true;
            if(organWork==null||organWorkRevision!=organRevision)return false;
            for(int i=0;i<3;i++)if(workGrabs[i]||workReleases[i]||organQueued[i]||organReleaseAfter[i])return false;
            InvalidateOrganWork();return true;
        }
        internal bool RecoveryRegrabWorkPending=>organWork!=null||pendingOmentumFilter!=null||Array.Exists(organReleaseAfter,x=>x)||ContactBuilding;
        internal float RecoveryRegrabTimeoutSeconds=>F("explore.regrab_wait_timeout","s");
        internal int DeferredOrganCapacity=>(int)F("explore.deferred_drag_capacity","count");
        internal bool FreeOrganBound=>freeOrganFilter!=null;
        internal bool FreeOrganReleasePending {get;private set;}
        internal void AuditClippedVesselOcclusion()
        {
            if(!FreeOrganFixturePoint("liver",out var screen))throw new InvalidOperationException("Clipped vessel fixture has no selectable liver");SetSurfaceFinishing(smoothSurface);
            if(!BeginFreeOrgan(screen))throw new InvalidOperationException("Clipped vessel baseline is not selectable");ClearGesture();SetSurfaceFinishing(smoothSurface);
            var liver=referenceOrgans["liver"].GetComponent<MeshFilter>();var vessel=referenceOrgans["artery"].GetComponent<MeshFilter>();var ray=cameraView.ScreenPointToRay(screen);
            if(!TrySurfaceRay(liver,ray,out var target,out _,out _,p=>VisibleOrganPoint(liver,p)))throw new InvalidOperationException("Clipped vessel fixture lost liver");
            var vertices=vessel.sharedMesh.vertices;var indices=vessel.sharedMesh.triangles;int best=-1;float alignment=0;
            for(int i=0;i<indices.Length;i+=3){var a=vessel.transform.TransformPoint(vertices[indices[i]]);var b=vessel.transform.TransformPoint(vertices[indices[i+1]]);var c=vessel.transform.TransformPoint(vertices[indices[i+2]]);float value=Mathf.Abs(Vector3.Dot(Vector3.Cross(b-a,c-a),ray.direction));if(value>alignment){best=i;alignment=value;}}
            if(best<0)throw new InvalidOperationException("Clipped vessel fixture has no triangle");var position=vessel.transform.position;float distance=Vector3.Distance(ray.origin,target);
            try
            {
                var centre=vessel.transform.TransformPoint((vertices[indices[best]]+vertices[indices[best+1]]+vertices[indices[best+2]])/3);vessel.transform.position+=ray.GetPoint(distance/2)-centre;
                if(!TrySurfaceRay(vessel,ray,out var hit,out _,out _)||Vector3.Distance(ray.origin,hit)>=distance||VisibleOrganPoint(vessel,hit))throw new InvalidOperationException("Clipped vessel fixture did not produce a hidden foreground triangle");
                if(CutawaySurfaceBefore(vessel,ray,distance))throw new InvalidOperationException("Clipped vessel CPU mask blocked visible organ");
                var actual=vessel.GetComponent<Renderer>().sharedMaterial.GetTexture("_IncisionMask");
                if(actual==incisionMask){if(OrganSurfaceBefore(vessel,ray,distance)||!BeginFreeOrgan(screen))throw new InvalidOperationException("Known clipped vessel blocked visible organ");ClearGesture();SetSurfaceFinishing(smoothSurface);}
                else{if(!OrganSurfaceBefore(vessel,ray,distance)||BeginFreeOrgan(screen))throw new InvalidOperationException("Unknown bound mask was not conservatively blocked");Debug.Log("DCL_CLIPPED_VESSEL_INTEGRATION_SELF_TEST SKIP reason=mask-binding-unavailable gpu=false");}
                var renderer=vessel.GetComponent<Renderer>();var material=renderer.sharedMaterial;var unknown=new Material(Shader.Find("DCL/StandardLit"));var otherMask=new Material(material);otherMask.SetTexture("_IncisionMask",Texture2D.blackTexture);
                try{foreach(var unverified in new[]{unknown,otherMask}){renderer.sharedMaterial=unverified;if(!OrganSurfaceBefore(vessel,ray,distance)||BeginFreeOrgan(screen))throw new InvalidOperationException("Unknown vessel material or mask was not conservatively blocked");}}
                finally{renderer.sharedMaterial=material;Destroy(unknown);Destroy(otherMask);}
                vessel.transform.position=position;centre=vessel.transform.TransformPoint((vertices[indices[best]]+vertices[indices[best+1]]+vertices[indices[best+2]])/3);vessel.transform.position+=ray.GetPoint(distance-F("needle.float_tolerance","m"))-centre;
                if(!CutawaySurfaceBefore(vessel,ray,distance)||!OrganSurfaceBefore(vessel,ray,distance)||BeginFreeOrgan(screen))throw new InvalidOperationException("Visible vessel failed to block organ");
                Debug.Log("DCL_CLIPPED_VESSEL_SELF_TEST PASS cpuClippedAllows=true visibleBlocks=true unknownBlocks=true vesselMovedForTest=true gpu=false");
            }
            finally{vessel.transform.position=position;ClearGesture();SetSurfaceFinishing(smoothSurface);}
        }
        internal void HideOtherOrgansForKidneyTest(List<Renderer> hidden)
        {
            foreach(var id in referenceOrgans.Keys)if(id!="kidneys")foreach(var filter in organDisplay.SelectedFilters(id))
            {var renderer=filter.GetComponent<Renderer>();if(renderer!=null&&renderer.enabled){renderer.enabled=false;hidden.Add(renderer);}}
            // The exploration occluders (omental veil) are re-shaped on refresh; the isolated kidney fixture hides them too (H99).
            foreach(var filter in procedureVisuals.ExplorationOccluders()){var renderer=filter.GetComponent<Renderer>();if(renderer!=null&&renderer.enabled){renderer.enabled=false;hidden.Add(renderer);}}
        }
        internal Vector3 PlaceKidneyForPointerTest(Vector2 screen,out Vector3 destination)
        {
            var liver=referenceOrgans["liver"].GetComponent<MeshFilter>();var ray=cameraView.ScreenPointToRay(screen);
            if(!TrySurfaceRay(liver,ray,out destination,out _,out _,p=>VisibleOrganPoint(liver,p)))throw new InvalidOperationException("Kidney pointer fixture has no liver surface");
            return PlaceKidneyTestSurface(ray,destination,false);
        }
        internal void PlaceOppositeKidneyForPointerTest(Vector2 screen,Vector3 destination){PlaceKidneyTestSurface(cameraView.ScreenPointToRay(screen),destination,true);}
        Vector3 PlaceKidneyTestSurface(Ray ray,Vector3 destination,bool opposite)
        {
            var kidney=referenceOrgans["kidneys"].GetComponent<MeshFilter>();var vertices=kidney.sharedMesh.vertices;var indices=kidney.sharedMesh.triangles;int best=-1;float alignment=0;
            for(int i=0;i<indices.Length;i+=3)
            {
                if(opposite&&(kidneyMask==null||kidneyMask[indices[i]]))continue;
                var a=kidney.transform.TransformPoint(vertices[indices[i]]);var b=kidney.transform.TransformPoint(vertices[indices[i+1]]);var c=kidney.transform.TransformPoint(vertices[indices[i+2]]);var normal=Vector3.Cross(b-a,c-a);float value=Mathf.Abs(Vector3.Dot(normal,ray.direction));
                if(value>alignment){alignment=value;best=i;}
            }
            if(best<0)throw new InvalidOperationException("Kidney pointer fixture has no surface");var position=kidney.transform.position;var centre=kidney.transform.TransformPoint((vertices[indices[best]]+vertices[indices[best+1]]+vertices[indices[best+2]])/3);kidney.transform.position+=destination-centre;return position;
        }
        internal void RestoreKidneyPointerTest(Vector3 position){referenceOrgans["kidneys"].transform.position=position;}
        internal float FreeOrganContactError=>TryFreeOrganContact(out var point)&&operativeHand!=null?Vector3.Distance(operativeHand.WorkingTip,point):float.PositiveInfinity;
        internal static bool ExplorationScreenUsable(Vector3 screen,int width,int height,bool covered)
        {return width>0&&height>0&&float.IsFinite(screen.x)&&float.IsFinite(screen.y)&&float.IsFinite(screen.z)&&screen.z>0&&screen.x>=0&&screen.x<=width&&screen.y>=0&&screen.y<=height&&!covered;}
        bool TryExplorationGuide(int target,Vector3 preferred,out Vector3 point)
        {
            ExplorationGuideLastCandidates=0;point=default;var filter=procedureVisuals.ExplorationFilter(target);if(filter==null||filter.sharedMesh==null){explorationGuideTriangles[target]=-1;explorationGuidePending[target]=null;return false;}
            var vertices=filter.sharedMesh.vertices;var indices=filter.sharedMesh.triangles;var transform=filter.transform.localToWorldMatrix;
            var view=cameraView.worldToCameraMatrix;var projection=cameraView.projectionMatrix;int cached=explorationGuideTriangles[target]*3;
            bool Reprojectable(Vector3 hit)
            {
                var field=existing.Available?existing.FieldZ:0;hit.z=(hit.z-field)+field;var screen=cameraView.WorldToScreenPoint(hit);
                return ExplorationScreenUsable(screen,Screen.width,Screen.height,SurgeryUI.PointerOverUI(screen))&&ExplorationRayAvailable(filter,screen,out _,out _,out _);
            }
            if(explorationGuideFilters[target]==filter&&cached>=0&&cached+2<indices.Length&&explorationGuideCameras[target].Equals(view)&&explorationGuideProjections[target].Equals(projection)&&explorationGuideTransforms[target].Equals(transform))
            {
                var w=explorationGuideWeights[target];point=transform.MultiplyPoint3x4(vertices[indices[cached]]*w.x+vertices[indices[cached+1]]*w.y+vertices[indices[cached+2]]*w.z);
                var screen=cameraView.WorldToScreenPoint(point);if(ExplorationScreenUsable(screen,Screen.width,Screen.height,SurgeryUI.PointerOverUI(screen))&&ExplorationRayAvailable(filter,screen,out point,out int hitTriangle,out var hitWeights)&&Reprojectable(point))
                {explorationGuideTriangles[target]=hitTriangle;explorationGuideWeights[target]=hitWeights;return true;}
            }
            var candidates=explorationGuidePending[target];
            if(candidates==null||explorationSearchFilters[target]!=filter||!explorationSearchCameras[target].Equals(view)||!explorationSearchProjections[target].Equals(projection)||!explorationSearchTransforms[target].Equals(transform)||explorationGuideWidths[target]!=Screen.width||explorationGuideHeights[target]!=Screen.height)
            {
                var preferredScreen=cameraView.WorldToScreenPoint(preferred);candidates=new List<(float distance,int index)>();
                for(int i=0;i<indices.Length;i+=3)
                {
                    var a=transform.MultiplyPoint3x4(vertices[indices[i]]);var b=transform.MultiplyPoint3x4(vertices[indices[i+1]]);var c=transform.MultiplyPoint3x4(vertices[indices[i+2]]);
                    if(Vector3.Cross(b-a,c-a).sqrMagnitude==0)continue;var screen=cameraView.WorldToScreenPoint((a+b+c)/3);
                    if(!ExplorationScreenUsable(screen,Screen.width,Screen.height,false))continue;
                    float distance=Vector2.Distance(screen,preferredScreen);if(float.IsFinite(distance))candidates.Add((distance,i));
                }
                candidates.Sort((a,b)=>{int order=a.distance.CompareTo(b.distance);return order!=0?order:a.index.CompareTo(b.index);});explorationGuidePending[target]=candidates;GuideListsForTest++;explorationGuideNext[target]=0;explorationSearchFilters[target]=filter;explorationSearchCameras[target]=view;explorationSearchProjections[target]=projection;explorationSearchTransforms[target]=transform;explorationGuideWidths[target]=Screen.width;explorationGuideHeights[target]=Screen.height;
            }
            explorationGuideTriangles[target]=-1;int end=Math.Min(candidates.Count,explorationGuideNext[target]+SpleenGuideCandidatesPerCall);
            while(explorationGuideNext[target]<end)
            {
                int i=candidates[explorationGuideNext[target]++].index;ExplorationGuideLastCandidates++;var a=transform.MultiplyPoint3x4(vertices[indices[i]]);var b=transform.MultiplyPoint3x4(vertices[indices[i+1]]);var c=transform.MultiplyPoint3x4(vertices[indices[i+2]]);var screen=cameraView.WorldToScreenPoint((a+b+c)/3);
                if(ExplorationScreenUsable(screen,Screen.width,Screen.height,SurgeryUI.PointerOverUI(screen))&&ExplorationRayAvailable(filter,screen,out var hit,out int triangle,out var weights)&&Reprojectable(hit))
                {point=hit;explorationGuideFilters[target]=filter;explorationGuideTriangles[target]=triangle;explorationGuideWeights[target]=weights;explorationGuideCameras[target]=view;explorationGuideProjections[target]=projection;explorationGuideTransforms[target]=transform;explorationGuidePending[target]=null;return true;}
            }
            if(explorationGuideNext[target]>=candidates.Count)explorationGuidePending[target]=null;return false;
        }
        internal bool BindExplorationContact(int target,Vector2 screen)
        {var filter=procedureVisuals.ExplorationFilter(target);return filter!=null&&ExplorationRayAvailable(filter,screen,out _,out int triangle,out var barycentric)&&procedureVisuals.BindExplorationContact(target,triangle,barycentric);}
        internal bool AuditExplorationGuide(int target)
        {
            var filter=procedureVisuals.ExplorationFilter(target);var screen=TargetScreenPoint(target);var ray=cameraView.ScreenPointToRay(screen);
            bool hit=TrySurfaceRay(filter,ray,out var point,out var triangle,out _),skinKnown=PointerOnSkin(screen,out var skinPoint);
            bool skinAhead=hit&&skinKnown&&!SkinPointClipped(skinPoint,skin.GetFloat("_FieldZ"),skin.GetFloat("_Open"),skin.GetVector("_CutLimits"),incisionMask,closureMask,movedWoundMask,skin.GetVector("_MovedWoundRange"),skin.GetFloat("_MovedWoundEnabled")>0.5f)&&Vector3.Distance(ray.origin,skinPoint)<Vector3.Distance(ray.origin,point);
            float offset=hit?Vector2.Distance(screen,cameraView.WorldToScreenPoint(filter.transform.TransformPoint(filter.sharedMesh.vertices[ClosestProjectedVertex(cameraView,filter,screen,F("camera.axis_tolerance","px"))]))):float.NaN;
            Debug.Log("DCL_EXPLORATION_GUIDE_RAY target="+target+" active="+(filter!=null)+" triangleHit="+hit+" triangle="+triangle+" skinCandidateKnown="+skinKnown+" visibleSkinCandidateAhead="+skinAhead+" nearestVertexScreenOffsetPx="+offset.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" gpu=false allOccludersChecked=false");
            return filter!=null&&ExplorationRayAvailable(filter,screen,out _,out _,out _);
        }
        internal bool ExplorationContactBound=>procedureVisuals.TryExplorationContact(out _);
        internal void AuditExplorationOcclusion()
        {
            var filter=procedureVisuals.ExplorationFilter(0);var screen=TargetScreenPoint(0);var ray=cameraView.ScreenPointToRay(screen);
            if(!ExplorationRayAvailable(filter,screen,out var contact,out _,out _))throw new InvalidOperationException("Exploration drape fixture has no visible contact");
            MeshFilter drape=null;foreach(var candidate in procedureVisuals.DrapeOccluders()){drape=candidate;break;}if(drape==null)throw new InvalidOperationException("Exploration drape fixture missing");
            void CheckBlocker(MeshFilter blocker)
            {
                if(blocker==null)throw new InvalidOperationException("Exploration blocker fixture missing");var vertices=blocker.sharedMesh.vertices;var indices=blocker.sharedMesh.triangles;int face=-1;
                for(int i=0;i<indices.Length;i+=3)if(Vector3.Cross(vertices[indices[i+1]]-vertices[indices[i]],vertices[indices[i+2]]-vertices[indices[i]]).sqrMagnitude>0){face=i;break;}
                if(face<0)throw new InvalidOperationException("Exploration blocker fixture degenerate");var position=blocker.transform.position;
                try
                {
                    var centre=blocker.transform.TransformPoint((vertices[indices[face]]+vertices[indices[face+1]]+vertices[indices[face+2]])/3);
                    blocker.transform.position+=Vector3.Lerp(ray.origin,contact,0.5f)-centre;
                    if(!SurfaceBefore(blocker,ray,Vector3.Distance(ray.origin,contact))||ExplorationRayAvailable(filter,screen,out _,out _,out _))throw new InvalidOperationException("Surface did not block exploration contact");
                }
                finally{blocker.transform.position=position;}
                if(!ExplorationRayAvailable(filter,screen,out _,out _,out _))throw new InvalidOperationException("Exploration contact did not recover after blocker restore");
            }
            CheckBlocker(drape);CheckBlocker(procedureVisuals.ExplorationFilter(1));
            Debug.Log("DCL_EXPLORATION_OCCLUSION_SELF_TEST PASS drape=true otherMembrane=true restored=true");
        }
        internal void AuditExplorationSearchRecovery()
        {
            var filter=procedureVisuals.ExplorationFilter(0);if(filter==null)throw new InvalidOperationException("Exploration fixture missing");
            var original=incisionMask.GetPixels();var blocked=new Color[original.Length];int limit=filter.sharedMesh.triangles.Length/3+1;var preferred=TargetWorldPoint(0);
            try
            {
                incisionMask.SetPixels(blocked);incisionMask.Apply(false);explorationGuidePending[0]=null;
                bool exhausted=false;for(int i=0;i<limit;i++)
                {if(TryExplorationGuide(0,preferred,out _)||ExplorationGuideLastCandidates>SpleenGuideCandidatesPerCall)throw new InvalidOperationException("Blocked exploration guide accepted or exceeded candidate limit");if(explorationGuidePending[0]==null){exhausted=true;break;}}
                if(!exhausted||TryTarget(cameraView.WorldToScreenPoint(preferred),out _))throw new InvalidOperationException("Blocked exploration target remained selectable");
            }
            finally{incisionMask.SetPixels(original);incisionMask.Apply(false);explorationGuidePending[0]=null;explorationGuideTriangles[0]=-1;}
            bool recovered=false;for(int i=0;i<limit;i++){UpdateExplorationTarget();if(explorationGuideTriangles[0]>=0){recovered=true;break;}}
            if(!recovered||!AuditExplorationGuide(0))throw new InvalidOperationException("Exploration guide failed to recover after opening restored");
            Debug.Log("DCL_EXPLORATION_SEARCH_SELF_TEST PASS blocked=true bounded=true recovered=true guidesHidden="+!session.ShowGuides);
        }
        internal float ExplorationToolContactError=>procedureVisuals.TryExplorationContact(out var point)&&operativeHand!=null?Vector3.Distance(operativeHand.WorkingTip,point):float.PositiveInfinity;
        static (float maximum,bool finite) MotionAudit(List<TissueOrganMotion> motions)
        {float max=0;bool finite=true;foreach(var motion in motions){var sample=motion.MeshAudit();max=Mathf.Max(max,sample.maximum);finite&=sample.finite;}return (max,finite);}
        public (float maximum,bool finite) BowelMeshAudit=>MotionAudit(bowelMotion);
        internal bool LiverMotionActive=>liverMotion.Count>0;
        internal bool KidneyMotionActive=>kidneyPair!=null;
        internal bool KidneyFirstVertexSelected=>kidneyMask!=null&&kidneyMask[0];
        internal (float maximum,bool finite) KidneyMeshAudit=>kidneyPair?.Audit()??(0,true);
        internal bool KidneyUsesSelectedSurface=>referenceOrgans["kidneys"].GetComponent<MeshFilter>().sharedMesh==(smoothSurface?smoothMeshes["kidneys"]:originalMeshes["kidneys"]);
        internal bool KidneyOtherComponentUnchanged
        {get{return kidneyPair!=null&&kidneyPair.OtherComponentUnchanged();}}
        internal (float maximum,bool finite) LiverMeshAudit=>MotionAudit(liverMotion);
        internal Vector3[] LiverMotionVerticesForTest=>liverMotion.Count==0?null:liverMotion[0].Filter.sharedMesh.vertices;
        internal Vector3[] LiverDisplayedVerticesForTest=>referenceOrgans["liver"].GetComponent<MeshFilter>().sharedMesh.vertices;
        internal Vector3[] LiverMotionNormalsForTest=>liverMotion.Count==0?null:liverMotion[0].Filter.sharedMesh.normals;
        internal float LiverFrameMotionForTest=>liverMotion.Count==0?0:liverMotion[0].MaximumFrameMotion;
        internal float LiverEdgeResidualForTest=>liverMotion.Count==0?0:liverMotion[0].EdgeResidualForTest;
        internal bool LiverUsesSelectedSurface=>referenceOrgans["liver"].GetComponent<MeshFilter>().sharedMesh==(smoothSurface?smoothMeshes["liver"]:originalMeshes["liver"]);
        public bool BowelUsesSelectedSurface=>referenceOrgans["bowel"].GetComponent<MeshFilter>().sharedMesh==(smoothSurface?smoothMeshes["bowel"]:originalMeshes["bowel"]);
        public bool StomachUsesSelectedSurface=>referenceOrgans["stomach"].GetComponent<MeshFilter>().sharedMesh==(smoothSurface?smoothMeshes["stomach"]:originalMeshes["stomach"]);
        public (float maximum,bool finite) StomachMeshAudit=>MotionAudit(stomachMotion);
        void DisposeStomachMotion(bool keepContactCache=false)
        {
            softTissue?.Release();
            InvalidateOrganWork();if(pendingOmentumFilter!=null)procedureVisuals?.ReleaseExploration();pendingOmentumFilter=null;pendingOmentumIndex=-1;organRecoveryPaused=false;var errors=new List<Exception>();if(!keepContactCache)try{CancelBowelPreparation();}catch(Exception error){errors.Add(error);}
            stomachLiverContact=null;bowelLocal=stomachLocal=null;organTransaction=null;transactionGuard=null;Array.Clear(transactionOwners,0,3);Array.Clear(organQueued,0,3);Array.Clear(organReleaseAfter,0,3);freeOrganFilter=null;
            void DisposeAll(List<TissueOrganMotion> motions){for(int i=motions.Count-1;i>=0;i--)try{motions[i].Dispose();motions.RemoveAt(i);}catch(Exception error){errors.Add(error);}}
            DisposeAll(stomachMotion);DisposeAll(bowelMotion);DisposeAll(liverMotion);if(kidneyPair!=null)try{kidneyPair.Dispose();kidneyPair=null;}catch(Exception error){errors.Add(error);}kidneyMask=null;bowelContactVertex=-1;stomachAnchorBound=bowelAnchorBound=false;
            if(errors.Count>0){organCleanupFault=true;throw new OrganCleanupException("Organ cleanup failed",errors);}
        }
        internal void InvalidateContactTemplate(){CancelBowelPreparation();DropNextContact();bowelTemplates.Clear();}
        internal void RestoreExplorationSurfaces()
        {if(stage==7&&!SpleenSupported){spleenMotion.Reset();ResetSpleenPose();UpdateSpleenTarget();UpdatePedicles();return;}if(stage!=6)return;DisposeSoftTissue();DisposeStomachMotion();procedureVisuals.AbortExploration();procedureVisuals.PrepareExploration();procedureVisuals.SnapExplorationOnApply();spleenMotion.Reset();}
        internal bool LastOrganContactBlocked {get;private set;}
        // -surgeryOrganGrabLog: one line per finished async organ step, for on-screen drag measurements (development only).
        static readonly bool OrganGrabLog=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryOrganGrabLog")>=0;
        long organWorkStarted;
        // Per-second FixedUpdate breakdown under -surgeryOrganGrabLog: fixed steps per frame and main-thread ms per tick kind.
        long fixedLogStart;int fixedLogFrame,fixedCalls;double spleenTicks,explorationTicks,stomachTicks,targetTicks,moveTicks,contactTicks;
        void LogFixedCost(long t0,long t1,long t2,long t3)
        {
            double unit=1000.0/System.Diagnostics.Stopwatch.Frequency;spleenTicks+=(t1-t0)*unit;explorationTicks+=(t2-t1)*unit;stomachTicks+=(t3-t2)*unit;fixedCalls++;
            if(fixedLogStart==0){fixedLogStart=t3;fixedLogFrame=Time.frameCount;PhaseClock.Install();Array.Clear(PhaseClock.Ms,0,4);SessionUpdateMs=UiGuideMs=0;return;}
            double elapsed=(t3-fixedLogStart)*unit;int frames=Time.frameCount-fixedLogFrame;if(elapsed<1000||frames<=0)return;
            var c=System.Globalization.CultureInfo.InvariantCulture;
            Debug.Log("DCL_FIXED_COST frames="+frames+" frameMs="+(elapsed/frames).ToString("F1",c)+" fixedPerFrame="+((double)fixedCalls/frames).ToString("F2",c)+" spleenMs="+(spleenTicks/fixedCalls).ToString("F2",c)+" explorationMs="+(explorationTicks/fixedCalls).ToString("F2",c)+" stomachMs="+(stomachTicks/fixedCalls).ToString("F2",c)+" targetMs="+(targetTicks/fixedCalls).ToString("F2",c)+" fixedShare="+((spleenTicks+explorationTicks+stomachTicks+targetTicks)/elapsed).ToString("F2",c)+" instrumentMs="+(moveTicks/frames).ToString("F2",c)+" contactMs="+(contactTicks/frames).ToString("F2",c)+" sessionUpdateMs="+(SessionUpdateMs/frames).ToString("F2",c)+" uiGuideMs="+(UiGuideMs/frames).ToString("F2",c)+" loopInitMs="+(PhaseClock.Ms[0]/frames).ToString("F1",c)+" loopUpdateMs="+(PhaseClock.Ms[1]/frames).ToString("F1",c)+" loopLateMs="+(PhaseClock.Ms[2]/frames).ToString("F1",c)+" loopRenderMs="+(PhaseClock.Ms[3]/frames).ToString("F1",c)+" handSkipped="+VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.SkippedEvaluations+" handEvaluations="+VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.Evaluations+" handEvaluateMs="+(VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.EvaluateMs/frames).ToString("F2",c)+" handCaptures="+VetLabXR.Redesign.Spatial.FullInfluenceHandSurface.Captures+" handCaptureMs="+(VetLabXR.Redesign.Spatial.FullInfluenceHandSurface.CaptureMs/frames).ToString("F2",c));
            fixedLogStart=t3;fixedLogFrame=Time.frameCount;fixedCalls=0;Array.Clear(PhaseClock.Ms,0,4);SessionUpdateMs=UiGuideMs=0;spleenTicks=explorationTicks=stomachTicks=targetTicks=moveTicks=contactTicks=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.SkippedEvaluations=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.Evaluations=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.EvaluateMs=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSurface.Captures=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSurface.CaptureMs=0;
        }
        void LogOrganGrabStep(bool accepted,bool partial)
        {
            var c=System.Globalization.CultureInfo.InvariantCulture;int held=Array.IndexOf(workGrabs,true);string[] names={"liver","stomach","bowel"};
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-organWorkStarted)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            Debug.Log("DCL_ORGAN_GRAB_STEP frame="+Time.frameCount+" organ="+(held<0?"none":names[held])+" stepMs="+ms.ToString("F1",c)+" accepted="+accepted+" blocked="+LastOrganContactBlocked+" partial="+partial+" requestedOffset="+(held<0?0:workOffsets[held].magnitude).ToString("F4",c)+" liverM="+MotionAudit(liverMotion).maximum.ToString("F4",c)+" stomachM="+MotionAudit(stomachMotion).maximum.ToString("F4",c)+" bowelM="+MotionAudit(bowelMotion).maximum.ToString("F4",c));
        }
        bool organPartialLimited;
        internal static bool MeasureInstrumentForTest;
        internal static double SessionUpdateMs,UiGuideMs;
        bool auditingSupport; // the check below needs the resting hand, which is no longer shown in its stage
        internal void AuditFixedSupportRepeatability(){auditingSupport=true;try{FixedSupportRepeatability();}finally{auditingSupport=false;}}
        void FixedSupportRepeatability()
        {
            if(stage!=6)throw new InvalidOperationException("Fixed support probe requires stage 6");supportHand.Hide();PoseSupportHand(true);var vertices=supportHand.SkinVerticesForTest;var wrist=supportHand.Wrist;var grip=supportHand.GripPosition;var opacity=supportHand.Opacity;bool visible=supportHand.ForearmVisible,stateMatch=true;int mismatches=0;float maximum=0,wristMaximum=0,gripMaximum=0;
            var previous=vertices;
            for(int pass=0;pass<12;pass++)
            {
                PoseSupportHand(true);var current=supportHand.SkinVerticesForTest;if(current.Length!=vertices.Length)throw new InvalidOperationException("Support mesh size changed");
                int changed=0;float frameMaximum=0;for(int i=0;i<current.Length;i++)if(!current[i].Equals(previous[i])){changed++;frameMaximum=Mathf.Max(frameMaximum,Vector3.Distance(current[i],previous[i]));}
                for(int i=0;i<current.Length;i++)if(!current[i].Equals(vertices[i])){mismatches++;maximum=Mathf.Max(maximum,Vector3.Distance(current[i],vertices[i]));}
                wristMaximum=Mathf.Max(wristMaximum,Vector3.Distance(supportHand.Wrist,wrist));gripMaximum=Mathf.Max(gripMaximum,Vector3.Distance(supportHand.GripPosition,grip));stateMatch&=supportHand.Opacity==opacity&&supportHand.ForearmVisible==visible;
                Debug.Log("DCL_FIXED_SUPPORT_DRIFT_PROBE pass="+pass+" changed="+changed+" maxFrame="+frameMaximum.ToString("R"));previous=current;
            }
            Debug.Log("DCL_FIXED_SUPPORT_REPEATABILITY_PROBE passes=12 vertices="+vertices.Length+" mismatches="+mismatches+" maxVertex="+maximum.ToString("R")+" maxWrist="+wristMaximum.ToString("R")+" maxGrip="+gripMaximum.ToString("R")+" stateMatch="+stateMatch+" opacity="+opacity.ToString("R")+" visible="+visible+" gpu=false");supportHand.Hide();
        }
        void TickOrganMotion(List<TissueOrganMotion> motions,float step)
        {
            if(motions.Count==0)return;
            try
            {
                bool settled=true;foreach(var motion in motions){motion.Step(step,Physics.gravity);if(motion.ContactBlocked)LastOrganContactBlocked=true;settled&=!motion.Suspended&&motion.MaximumOffset<=F("needle.float_tolerance","m");}
                if(settled&&(stomachLiverContact==null||motions!=stomachMotion&&motions!=liverMotion&&motions!=bowelMotion)){foreach(var motion in motions)motion.Dispose();motions.Clear();}
            }
            catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();}
        }
        void TickKidneyMotion(float step)
        {
            if(kidneyPair==null)return;
            try{kidneyPair.Step(step,Physics.gravity);if(!kidneyPair.Suspended&&!kidneyPair.ReleasePending&&kidneyPair.MaximumOffset<=F("needle.float_tolerance","m")){kidneyPair.Dispose();kidneyPair=null;kidneyMask=null;}}
            catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();}
        }
        internal bool FreeOrganContactBlocked=>freeOrganFilter!=null&&(stomachMotion.Exists(m=>m.Filter==freeOrganFilter&&m.ContactBlocked)||liverMotion.Exists(m=>m.Filter==freeOrganFilter&&m.ContactBlocked)||bowelMotion.Exists(m=>m.Filter==freeOrganFilter&&m.ContactBlocked));
        internal bool GrabbedStomachWitnessesForTest=>stomachLiverContact!=null&&stomachLiverContact.HasSelectedFaceForTest&&freeOrganFilter!=null&&stomachMotion.Exists(m=>m.Filter==freeOrganFilter)&&stomachLiverContact.HasWitnessForTest(freeOrganA)&&stomachLiverContact.HasWitnessForTest(freeOrganB)&&stomachLiverContact.HasWitnessForTest(freeOrganC);
        bool ForwardOrganOffset(Vector3 previous,Vector3 latest)
        {
            float tolerance=F("needle.float_tolerance","m"),before=previous.sqrMagnitude,after=latest.sqrMagnitude,projection=Vector3.Dot(previous,latest);
            return float.IsFinite(before)&&float.IsFinite(after)&&float.IsFinite(projection)&&(double)projection+(double)tolerance*Math.Sqrt(before)>=before;
        }
        bool IntermediateOrganInputCompatible()
        {
            for(int i=0;i<3;i++)
            {
                if(workReleases[i]||organReleaseAfter[i]||workGrabs[i]!=organQueued[i])return false;if(!workGrabs[i])continue;if(!workAnchors[i].Equals(organAnchors[i]))return false;
                if(!ForwardOrganOffset(workOffsets[i],organOffsets[i]))return false;
            }
            return true;
        }
        void TickStomachMotion(float step)
        {
            bool kidneyTicked=false,completedPassive=false,completedAccepted=false;
            if(DevelopmentPassiveOrgans&&!home&&!complete&&stage==6&&!anatomy&&!explorationMotionFault&&!organCleanupFault&&!organRecoveryPaused&&organWork==null&&freeOrganFilter==null&&!Array.Exists(organQueued,x=>x)&&!Array.Exists(organReleaseAfter,x=>x)&&(stomachMotion.Count==0||bowelMotion.Count==0||liverMotion.Count==0))
            {
                try
                {
                    if(!ExpandedOrganContact||!CompliantOrganGrab)throw new InvalidOperationException("Passive organ prototype requires expanded contact and compliant grab");
                    if(PrepareStomachLiverContact())
                    {
                        foreach(var id in new[]{"liver","stomach","bowel"}){var motions=id=="liver"?liverMotion:id=="stomach"?stomachMotion:bowelMotion;if(motions.Count>0)continue;var filters=organDisplay.SelectedFilters(id);if(filters.Length!=1)throw new InvalidOperationException("Passive organ needs one mesh per organ");var material=OrganMotionSettings(id);bool volume=CanCorrectReferenceOrgan(id,filters);var motion=new TissueOrganMotion(filters[0],material.compliance,material.inverseMass,material.damping,(int)F("spleen.motion.iterations","count"),F("explore.organ_contact_max_displacement","m"),Time.fixedDeltaTime,null,true,volume,null,true,0,CompliantOrganGrab,PassiveEndSupportScale(id),PassiveSupportScale(id));motions.Add(motion);}
                    }
                }
                catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();return;}
            }
            if(organCleanupFault)
            {
                if(organWork!=null)
                {
                    if(!organWork.IsCompleted)organWorkCancel?.Cancel();
                    else{var failedWork=organWork;organWork=null;runningOrganTransaction=null;organWorkCancel?.Dispose();organWorkCancel=null;if(failedWork.IsFaulted)Debug.LogException(failedWork.Exception);}
                }
                return;
            }
            if(organWork!=null)
            {
                if(!organWork.IsCompleted){if(!home&&!complete&&stage==6&&!anatomy)TickKidneyMotion(step);return;}var work=organWork;var transaction=runningOrganTransaction;long revision=organWorkRevision;organWork=null;runningOrganTransaction=null;organWorkCancel?.Dispose();organWorkCancel=null;
                if(work.IsCanceled)return;
                try
                {
                    var result=work.GetAwaiter().GetResult();if(revision!=organRevision)return;bool exactInput=organInputRevision==organWorkInputRevision;if(!exactInput&&(!workPathCompatible||!IntermediateOrganInputCompatible()))return;if(stomachLiverContact==null||!ContactSurfacesMatch())throw new InvalidOperationException("Organ sources changed while computing");
                    if(transaction.Commit(result)){organPartialLimited=result.partial;completedAccepted=true;completedPassive=Array.TrueForAll(workGrabs,x=>!x)&&Array.TrueForAll(workReleases,x=>!x);if(DevelopmentPassiveOrgans){float still=F("needle.float_tolerance","m");passiveStillTicks=completedPassive&&exactInput&&liverMotion.TrueForAll(m=>m.MaximumFrameMotion<=still)&&stomachMotion.TrueForAll(m=>m.MaximumFrameMotion<=still)&&bowelMotion.TrueForAll(m=>m.MaximumFrameMotion<=still)?passiveStillTicks+1:0;passiveRestRevision=organRevision;}if(exactInput){Array.Clear(organQueued,0,3);Array.Clear(organReleaseAfter,0,3);}}
                    else{LastOrganContactBlocked=true;bool passive=freeOrganFilter==null&&Array.TrueForAll(workGrabs,x=>!x)&&Array.TrueForAll(workReleases,x=>!x)&&Array.TrueForAll(organQueued,x=>!x)&&Array.TrueForAll(organReleaseAfter,x=>!x);var motions=new[]{liverMotion.Count==0?null:liverMotion[0],stomachMotion.Count==0?null:stomachMotion[0],bowelMotion.Count==0?null:bowelMotion[0]};for(int i=0;i<3;i++){motions[i]?.MarkTransactionBlocked();if(organReleaseAfter[i]){motions[i]?.Release();organReleaseAfter[i]=false;organQueued[i]=false;}}if(passive){organRecoveryPaused=true;OrganContactStatus="장기 복원이 접촉 제한으로 멈췄습니다. 다시 잡거나 홈으로 이동해 주세요.";session.ReportOrganRecoveryBlocked();}}
                    if(OrganGrabLog)LogOrganGrabStep(completedAccepted,result.partial);
                }
                catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();return;}
                bool finishedOmentum=pendingOmentumFilter!=null&&workReleases[pendingOmentumIndex];
                FinishOrganTick(step,completedAccepted,finishedOmentum);if(finishedOmentum){pendingOmentumFilter=null;pendingOmentumIndex=-1;bool followRelease=completedAccepted&&organOmentumBound;procedureVisuals.ReleaseExploration(followRelease?1:-1);if(followRelease)companionOmentumRelease=true;organOmentumAttempted=organOmentumBound=false;}kidneyTicked=true;bool queued=Array.Exists(organQueued,x=>x),releasing=Array.Exists(organReleaseAfter,x=>x);bool resumeRecovery=completedPassive&&freeOrganFilter==null&&!queued&&!releasing;bool resumeGrab=completedAccepted&&freeOrganFilter!=null&&queued&&!releasing;if(organTestTick||organRecoveryPaused||!resumeRecovery&&!resumeGrab)return;
            }
            if(stomachMotion.Count==0&&bowelMotion.Count==0&&liverMotion.Count==0&&kidneyPair==null)return;
            if(home||complete||stage!=6||anatomy){DisposeStomachMotion();return;}
            if(organRecoveryPaused){if(!kidneyTicked)TickKidneyMotion(step);return;}
            // Gravity-only organs that moved less than the float tolerance for several committed steps are at rest; skip recomputation until input or a revision change.
            if(DevelopmentPassiveOrgans&&!organTestTick&&passiveStillTicks>=PassiveRestTicks&&passiveRestRevision==organRevision&&freeOrganFilter==null&&!Array.Exists(organQueued,x=>x)&&!Array.Exists(organReleaseAfter,x=>x)){PassiveRestSkipsForTest++;if(!kidneyTicked)TickKidneyMotion(step);return;}
            LastOrganContactBlocked=false;if(stomachLiverContact!=null&&!ContactSurfacesMatch()){FailExplorationMotion();return;}
            if(stomachLiverContact==null){TickOrganMotion(stomachMotion,step);TickOrganMotion(bowelMotion,step);TickOrganMotion(liverMotion,step);if(!kidneyTicked)FinishOrganTick(step);return;}
            if(!kidneyTicked)TickKidneyMotion(step);if(explorationMotionFault)return;
            try
            {
                if(stomachMotion.Count>1||bowelMotion.Count>1||liverMotion.Count>1)throw new InvalidOperationException("Unsupported grouped organ topology");
                var motions=new[]{liverMotion.Count==0?null:liverMotion[0],stomachMotion.Count==0?null:stomachMotion[0],bowelMotion.Count==0?null:bowelMotion[0]};
                if(organTransaction==null||transactionGuard!=stomachLiverContact||!ReferenceEquals(transactionOwners[0],motions[0])||!ReferenceEquals(transactionOwners[1],motions[1])||!ReferenceEquals(transactionOwners[2],motions[2]))
                {
                    var filters=new[]{organDisplay.SelectedFilters("liver")[0],organDisplay.SelectedFilters("stomach")[0],organDisplay.SelectedFilters("bowel")[0]};var previousTransaction=transactionGuard==stomachLiverContact?organTransaction:null;var carry=new bool[3];for(int i=0;i<3;i++)carry[i]=motions[i]!=null&&freeOrganFilter!=null&&ReferenceEquals(freeOrganFilter,motions[i].Filter)&&!organReleaseAfter[i]&&ReferenceEquals(transactionOwners[i],motions[i]);organTransaction=new AsyncTripleBufferedTransaction(stomachLiverContact,motions,filters,(int)F("explore.contact_parallel_chunks","count"),bowelLocal,true,stomachLocal,F("explore.organ_contact_max_displacement","m"),AcquireCompanion,ReleaseCompanion,(int)F("explore.contact_correction_attempts","count"),F("explore.contact_recovery_fraction","ratio"));organTransaction.InheritAccepted(previousTransaction,carry);transactionGuard=stomachLiverContact;Array.Copy(motions,transactionOwners,3);
                }
                organWorkStarted=System.Diagnostics.Stopwatch.GetTimestamp();
                workPathCompatible=true;organWorkCancel=new System.Threading.CancellationTokenSource();organWorkRevision=organRevision;organWorkInputRevision=organInputRevision;workGrabs=(bool[])organQueued.Clone();workReleases=(bool[])organReleaseAfter.Clone();workAnchors=(Vector3[])organAnchors.Clone();workOffsets=(Vector3[])organOffsets.Clone();runningOrganTransaction=organTransaction;organWork=DevelopmentPassiveOrgans?organTransaction.BeginPassive(workGrabs,workAnchors,workOffsets,workReleases,step,Physics.gravity,organWorkCancel.Token,new[]{motions[0]!=null,motions[1]!=null,motions[2]!=null}):organTransaction.Begin(workGrabs,workAnchors,workOffsets,workReleases,step,Physics.gravity,organWorkCancel.Token);
            }
            catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();}
        }
        void FinishOrganTick(float step,bool accepted=true,bool finishPendingOmentum=false)
        {
            TickKidneyMotion(step);
            if(stomachLiverContact!=null)
            {
                bool Settled(List<TissueOrganMotion> motions){float tolerance=F("needle.float_tolerance","m");return motions.TrueForAll(m=>!m.Suspended&&(m.MaximumOffset<=tolerance||!organRecoveryPaused&&!m.ContactBlocked&&m.MaximumOffset<=2*tolerance&&m.MaximumFrameMotion<=tolerance));}
                if(!DevelopmentPassiveOrgans&&!organQueued[0]&&!organQueued[1]&&!organQueued[2]&&!organReleaseAfter[0]&&!organReleaseAfter[1]&&!organReleaseAfter[2]&&Settled(stomachMotion)&&Settled(liverMotion)&&Settled(bowelMotion)){foreach(var motion in stomachMotion)motion.Dispose();stomachMotion.Clear();foreach(var motion in liverMotion)motion.Dispose();liverMotion.Clear();foreach(var motion in bowelMotion)motion.Dispose();bowelMotion.Clear();stomachLiverContact=null;}
            }
            var followFilter=finishPendingOmentum?pendingOmentumFilter:freeOrganFilter;
            if(accepted&&!FreeOrganContactBlocked&&organOmentumPrototype&&followFilter!=null&&(stomachMotion.Exists(m=>m.Filter==followFilter)||bowelMotion.Exists(m=>m.Filter==followFilter)))
            {
                if(!float.IsFinite(organOmentumReach)||organOmentumReach<=0||!float.IsFinite(organOmentumFollow)||organOmentumFollow<0||organOmentumFollow>1){FailExplorationMotion();return;}
                if(!TryFreeOrganContact(followFilter,out var acceptedPoint)){FailExplorationMotion();return;}
                var displacement=acceptedPoint-freeOrganStart;float tolerance=F("needle.float_tolerance","m");
                if(!organOmentumAttempted&&displacement.sqrMagnitude>tolerance*tolerance){organOmentumAttempted=true;organOmentumBound=procedureVisuals.TryCompanionOmentumAnchor(freeOrganStart,organOmentumReach,out organOmentumAnchor);}
                if(organOmentumBound&&!procedureVisuals.PreviewCompanionOmentum(organOmentumAnchor,displacement*organOmentumFollow)){FailExplorationMotion();return;}
            }
            if(freeOrganFilter!=null){MoveInstrument(freeOrganScreen,5,true);session.ReportOrganContactBlocked(FreeOrganContactBlocked,organPartialLimited);}
        }
        public void TickStomachMotionForTest(float step)
        {
            organTestTick=true;try{TickStomachMotion(step);var work=organWork;if(work!=null){try{work.Wait(TimeSpan.FromSeconds(30));}catch(AggregateException){}if(!work.IsCompleted)throw new InvalidOperationException("Async organ self-test timed out");TickStomachMotion(step);}freeOrganStepStamp++;}finally{organTestTick=false;}
        }
        internal MeshFilter LiverFilterForAsyncTest=>referenceOrgans["liver"].GetComponent<MeshFilter>();
        internal void TickOneStomachMotionForTest(float step)=>TickOrganMotion(stomachMotion,step);
        internal void TickOneLiverMotionForTest(float step)=>TickOrganMotion(liverMotion,step);
        internal void TickOneKidneyMotionForTest(float step)=>TickKidneyMotion(step);
        public float SpleenMotionDisplacement=>spleenMotion?.MaximumOffset??0;
        readonly List<Vector3> spleenReadVertices=new List<Vector3>();readonly List<int> spleenReadIndices=new List<int>(); // mesh.vertices and .triangles make a new copy at each call
        Vector3 SpleenGrabPoint(){spleen.GetComponent<MeshFilter>().sharedMesh.GetVertices(spleenReadVertices);var v=spleenReadVertices;return spleen.transform.TransformPoint(v[spleenGrabA]*spleenGrabWeights.x+v[spleenGrabB]*spleenGrabWeights.y+v[spleenGrabC]*spleenGrabWeights.z);}
        internal float SpleenToolContactError=>!spleenAnchorBound||operativeHand==null?float.PositiveInfinity:Vector3.Distance(operativeHand.WorkingTip,SpleenGrabPoint());
        internal float SpleenGrabSurfaceError=>!spleenAnchorBound?float.PositiveInfinity:Vector3.Distance(SpleenGrabPoint(),spleen.transform.TransformPoint(spleenMotion.DeformPoint(spleenMotion.RestVertex(spleenGrabA))*spleenGrabWeights.x+spleenMotion.DeformPoint(spleenMotion.RestVertex(spleenGrabB))*spleenGrabWeights.y+spleenMotion.DeformPoint(spleenMotion.RestVertex(spleenGrabC))*spleenGrabWeights.z));
        internal Vector3[] SpleenVerticesForTest=>spleen.GetComponent<MeshFilter>().sharedMesh.vertices;
        internal float SpleenSelectionScreenError(Vector2 screen)=>!spleenAnchorBound?float.PositiveInfinity:Vector2.Distance(screen,cameraView.WorldToScreenPoint(SpleenGrabPoint()));
        bool SpleenRayAvailable(Vector2 screen,out Vector3 point,out int triangle,out Vector3 weights)
        {
            point=default;triangle=-1;weights=default;var filter=spleen.GetComponent<MeshFilter>();var renderer=spleen.GetComponent<Renderer>();
            if(!float.IsFinite(screen.x)||!float.IsFinite(screen.y)||screen.x<0||screen.y<0||screen.x>Screen.width||screen.y>Screen.height||!spleen.activeInHierarchy||renderer==null||!renderer.enabled||renderer.sharedMaterial==null||renderer.sharedMaterial.shader==null||renderer.sharedMaterial.shader.name!="DCL/CapsuleSurface")return false;
            var material=renderer.sharedMaterial;var ray=cameraView.ScreenPointToRay(screen);
            bool Visible(Vector3 p)
            {
                if(material.GetFloat("_InSitu")<=0)return true;var window=material.GetVector("_Window");float z=p.z-material.GetFloat("_FieldZ");
                if(window.x<=0||window.y<=0||incisionMask==null||!incisionMask.isReadable||incisionMask.filterMode!=FilterMode.Bilinear||incisionMask.wrapMode!=TextureWrapMode.Clamp)return false;
                float depth=SampleShaderMask(incisionMask,(z/window.y+1)/2);
                return float.IsFinite(depth)&&Mathf.Abs(z)<=window.y&&Mathf.Abs(p.x)<=WoundOutline.HalfWidth(z,window.x,window.y)&&depth>=1;
            }
            if(!TrySurfaceRay(filter,ray,out point,out triangle,out weights,Visible,true))return false;float distance=Vector3.Distance(ray.origin,point);
            bool known=TrySkinOcclusion(screen,distance,out bool blocked);
            if(!known&&!SpleenSupported)return false;if(known&&blocked)return false;
            foreach(var blocker in procedureVisuals.ExplorationOccluders())if(SurfaceBefore(blocker,ray,distance))return false;
            return !supportPad.activeInHierarchy||!supportPadCollider.Raycast(ray,out _,distance);
        }
        bool FindSpleenGuide(Vector3 preferred,out Vector3 point)
        {
            SpleenGuideLastCandidates=0;point=default;var filter=spleen.GetComponent<MeshFilter>();if(filter==null||filter.sharedMesh==null)return false;
            int tag=stage==6?0:SpleenSupported?2:1;var renderer=spleen.GetComponent<Renderer>();var material=renderer!=null?renderer.sharedMaterial:null;
            if(material!=null&&material.GetFloat("_InSitu")>0&&SpleenWindowDisjoint(renderer.bounds,material.GetFloat("_FieldZ"),material.GetVector("_Window"))){spleenGuideTriangles[tag]=-1;spleenGuidePending[tag]=null;return false;}
            filter.sharedMesh.GetVertices(spleenReadVertices);filter.sharedMesh.GetTriangles(spleenReadIndices,0);var vertices=spleenReadVertices;var indices=spleenReadIndices;var frame=filter.transform.localToWorldMatrix;var view=cameraView.worldToCameraMatrix;var projection=cameraView.projectionMatrix;int cached=spleenGuideTriangles[tag]*3;
            Vector3 OnSpleen(int first,Vector3 w)=>frame.MultiplyPoint3x4(vertices[indices[first]]*w.x+vertices[indices[first+1]]*w.y+vertices[indices[first+2]]*w.z);
            bool Reprojectable(Vector3 hit)
            {
                var field=existing.Available?existing.FieldZ:0;hit.z=(hit.z-field)+field;var projected=cameraView.WorldToScreenPoint(hit);
                return float.IsFinite(projected.x)&&float.IsFinite(projected.y)&&ExplorationScreenUsable(projected,Screen.width,Screen.height,SurgeryUI.PointerOverUI(projected))&&SpleenRayAvailable(projected,out _,out _,out _);
            }
            if(cached>=0&&cached+2<indices.Count&&spleenGuideCameras[tag].Equals(view)&&spleenGuideProjections[tag].Equals(projection)&&spleenGuideTransforms[tag].Equals(frame))
            {
                var cachedPoint=OnSpleen(cached,spleenGuideWeights[tag]);var screen=cameraView.WorldToScreenPoint(cachedPoint);
                if(float.IsFinite(screen.x)&&float.IsFinite(screen.y)&&ExplorationScreenUsable(screen,Screen.width,Screen.height,SurgeryUI.PointerOverUI(screen))&&SpleenRayAvailable(screen,out _,out _,out _)&&Reprojectable(cachedPoint))
                {point=cachedPoint;return true;} // the kept point itself: taken from the ray through its screen place, it crept by micrometres at every call
            }
            var candidates=spleenGuidePending[tag];Func<Vector2,bool> overUI=null;
            if(candidates==null||!spleenSearchCameras[tag].Equals(view)||!spleenSearchProjections[tag].Equals(projection)||!spleenSearchTransforms[tag].Equals(frame)||spleenGuideWidths[tag]!=Screen.width||spleenGuideHeights[tag]!=Screen.height)
            {
                var preferredScreen=cameraView.WorldToScreenPoint(preferred);candidates=new List<(float distance,int index,Vector2 screen)>();
                for(int i=0;i<indices.Count;i+=3)
                {
                    var a=frame.MultiplyPoint3x4(vertices[indices[i]]);var b=frame.MultiplyPoint3x4(vertices[indices[i+1]]);var c=frame.MultiplyPoint3x4(vertices[indices[i+2]]);
                    if(Vector3.Cross(b-a,c-a).sqrMagnitude==0)continue;var screen=cameraView.WorldToScreenPoint((a+b+c)/3);
                    if(!float.IsFinite(screen.x)||!float.IsFinite(screen.y)||!ExplorationScreenUsable(screen,Screen.width,Screen.height,false))continue; // the interface is looked up below, only for the nearest ones
                    float distance=Vector2.Distance(screen,preferredScreen);if(float.IsFinite(distance))candidates.Add((distance,i,screen));
                }
                candidates.Sort((a,b)=>{int order=a.distance.CompareTo(b.distance);return order!=0?order:a.index.CompareTo(b.index);});spleenGuidePending[tag]=candidates;GuideListsForTest++;spleenGuideNext[tag]=0;spleenSearchCameras[tag]=view;spleenSearchProjections[tag]=projection;spleenSearchTransforms[tag]=frame;spleenGuideWidths[tag]=Screen.width;spleenGuideHeights[tag]=Screen.height;
            }
            while(spleenGuideNext[tag]<candidates.Count&&SpleenGuideLastCandidates<SpleenGuideCandidatesPerCall)
            {
                var candidate=candidates[spleenGuideNext[tag]++];overUI??=SurgeryUI.OverUINow();if(overUI(candidate.screen))continue;SpleenGuideLastCandidates++;if(SpleenRayAvailable(candidate.screen,out _,out int triangle,out var weights)&&Reprojectable(OnSpleen(triangle*3,weights)))
                {point=OnSpleen(triangle*3,weights);spleenGuideTriangles[tag]=triangle;spleenGuideWeights[tag]=weights;spleenGuideCameras[tag]=view;spleenGuideProjections[tag]=projection;spleenGuideTransforms[tag]=frame;spleenGuidePending[tag]=null;return true;}
            }
            if(spleenGuideNext[tag]>=candidates.Count)spleenGuidePending[tag]=null;spleenGuideTriangles[tag]=-1;return false;
        }
        internal static bool SpleenWindowDisjoint(Bounds bounds,float field,Vector4 window)
        {
            if(!float.IsFinite(field)||!float.IsFinite(window.x)||!float.IsFinite(window.y)||window.x<=0||window.y<=0)return false;
            var lo=bounds.min;var hi=bounds.max;if(!float.IsFinite(lo.x)||!float.IsFinite(lo.z)||!float.IsFinite(hi.x)||!float.IsFinite(hi.z))return false;
            return lo.x>window.x||hi.x< -window.x||lo.z-field>window.y||hi.z-field< -window.y;
        }
        bool ResolveSpleenContact(Vector2 screen,out int triangle,out Vector3 weights)
        {
            if(SpleenRayAvailable(screen,out _,out triangle,out weights))return true;
            if(!float.IsFinite(screen.x)||!float.IsFinite(screen.y)||screen.x<0||screen.y<0||screen.x>Screen.width||screen.y>Screen.height||SurgeryUI.PointerOverUI(screen)||stage!=6||session==null||!session.IsPractice||!session.ShowGuides||spleenGuideTriangles[0]<0)return false;
            for(int i=0;i<targets.Count;i++)
            {
                if(targets[i]==null||targetIds[i]!=2)continue;
                var marker=cameraView.WorldToScreenPoint(targets[i].transform.position);
                if(!float.IsFinite(marker.x)||!float.IsFinite(marker.y)||marker.z<=0||Vector2.Distance(screen,marker)>F("target.acquire_radius","px")||SurgeryUI.PointerOverUI(marker))return false;
                return SpleenRayAvailable(marker,out _,out triangle,out weights);
            }
            return false;
        }
        internal bool BindSpleenContact(Vector2 screen)
        {
            if(stage==6&&organOmentumPrototype&&pendingOmentumFilter!=null)return false;
            if(!ResolveSpleenContact(screen,out int triangle,out var weights)||!PrepareSpleenNeighbourContact())return false;var indices=spleen.GetComponent<MeshFilter>().sharedMesh.triangles;int first=triangle*3;
            int a=indices[first],b=indices[first+1],c=indices[first+2];var anchor=spleenMotion.RestVertex(a)*weights.x+spleenMotion.RestVertex(b)*weights.y+spleenMotion.RestVertex(c)*weights.z;
            try{spleenMotion.BindLocalContact(a,b,c,weights,F("needle.float_tolerance","m"),F("spleen.local.radius_fraction","ratio"),F("spleen.local.strength","ratio"),F("spleen.local.soft_start","ratio"),(int)F("spleen.local.solver_iterations","count"));}catch(Exception error){Debug.LogException(error);return false;}
            spleenGrabA=a;spleenGrabB=b;spleenGrabC=c;spleenGrabWeights=weights;spleenGrabAnchor=anchor;spleenAnchorBound=true;if(stage==6&&spleenOmentumFollow){spleenOmentumStart=SpleenGrabPoint();spleenOmentumAttempted=spleenOmentumBound=spleenOmentumPending=false;}return true;
        }
        internal bool CheckSpleenPointer(Vector2 screen)=>ResolveSpleenContact(screen,out _,out _);
        internal bool AuditSpleenGuide(int target)
        {var screen=TargetScreenPoint(target);if(SpleenGuideLastCandidates>SpleenGuideCandidatesPerCall)throw new InvalidOperationException("Spleen guide candidate budget exceeded");return SpleenRayAvailable(screen,out _,out _,out _);}
        public (float maximum,bool finite) SpleenMeshAudit=>spleenMotion.MeshAudit();
        public void VerifySupportedSpleenClearance()
        {
            if(!SpleenSupported)throw new InvalidOperationException("Spleen is not supported");
            foreach(var vertex in spleen.GetComponent<MeshFilter>().sharedMesh.vertices)
            {var p=spleen.transform.TransformPoint(vertex);var floor=procedureVisuals.ClothHeight(p.x,p.z-(existing.Available?existing.FieldZ:0));var patient=existing.PatientHeight(p.x,p.z);if(float.IsFinite(patient))floor=Mathf.Max(floor,patient);if(p.y+F("needle.float_tolerance","m")<floor)throw new InvalidOperationException("Supported spleen intersects its surface");}
            var centre=spleen.GetComponent<Renderer>().bounds.center;var ray=new Ray(cameraView.transform.position,(centre-cameraView.transform.position).normalized);
            if(procedureVisuals.TryClothPoint(ray,out var hit)&&Vector3.Distance(ray.origin,hit)<Vector3.Distance(ray.origin,centre))throw new InvalidOperationException("Supported spleen centre hidden by cloth");
            for(int i=0;i<vessels.Count;i++)
            {
                var mesh=vessels[i].GetComponent<MeshFilter>().sharedMesh;foreach(var vertex in mesh.vertices)
                {var p=vessels[i].transform.TransformPoint(vertex);float z=p.z-(existing.Available?existing.FieldZ:0);if((Mathf.Abs(p.x)>F("drape.aperture_x","m")||Mathf.Abs(z)>F("drape.aperture_z","m"))&&p.y+F("needle.float_tolerance","m")<PedicleSupportHeight(p))throw new InvalidOperationException("Supported vessel intersects its surface: branch "+i+" point "+p.ToString("F4")+" support "+PedicleSupportHeight(p).ToString("F4"));}
                var distal=distalVessels[i].GetComponent<MeshFilter>().sharedMesh.vertices;int sides=(int)F("pedicle.tube_sides","count");var join=Vector3.zero;for(int j=0;j<sides;j++)join+=distal[j];join/=sides;
                if(Vector3.Distance(join,vesselPaths[i][vesselPaths[i].Length-1])>F("needle.float_tolerance","m"))throw new InvalidOperationException("Supported vessel join disconnected");
            }
        }
        public void PrepareSpleenGesture(){spleenMotionFault=false;spleenAnchorBound=false;spleenDragOrigin=spleen.transform.position;spleenPoseReturning=false;spleenSettling=false;supportStillLastFrame=false;spleenSupportBlend=0;}
        internal void BeginSpleenSupportSettlement(){spleenPoseReturning=false;spleenSettling=true;}
        internal bool SpleenReleasePending=>spleenMotion!=null&&spleenMotion.ReleasePending;
        internal bool SpleenLimitBlocked=>spleenMotion!=null&&spleenMotion.ContactBlocked;
        // Test only: stands in for a failed spleen contact correction so the held-forceps Tension path can be checked headless.
        internal void SetSpleenLimitBlockedForTest(bool blocked){if(blocked)spleenMotion.MarkTransactionBlocked();else spleenMotion.ClearTransactionBlockedForTest();}
        internal bool SkinPullAtLimit=>skinClosure!=null&&skinClosure.SkinPullAtLimit;
        public void TickSpleenMotion(float step)=>TickSpleenMotion(step,Physics.gravity);
        internal void TickSpleenMotion(float step,Vector3 gravity){long t2=System.Diagnostics.Stopwatch.GetTimestamp();TickSpleenMotionCore(step,gravity);Profile(2,t2);}
        void TickSpleenMotionCore(float step,Vector3 gravity)
        {
            if(spleenMotion==null||!SpleenMotionActive)return;
            if(home||stage<6||stage>9||SpleenRemoved){spleenMotion.Reset();UpdatePedicles();return;}
            try
            {
                bool releaseStep=spleenMotion.ReleasePending,finishExploration=stage==6&&releaseStep,releaseRejected=false;
                if(spleenMotion.Active)
                {
                    StepSpleenWithNeighbourContact(step,gravity);releaseRejected=releaseStep&&spleenMotion.ContactBlocked;
                    if(stage==6&&spleenOmentumFollow&&(spleenAnchorBound||spleenOmentumPending))
                    {
                        if(!spleenMotion.ContactBlocked)
                        {
                            var displacement=SpleenGrabPoint()-spleenOmentumStart;float tolerance=F("needle.float_tolerance","m");
                            if(!spleenOmentumAttempted&&displacement.sqrMagnitude>tolerance*tolerance){spleenOmentumAttempted=true;spleenOmentumBound=procedureVisuals.TryCompanionOmentumAnchor(spleenOmentumStart,organOmentumReach,out spleenOmentumAnchor);}
                            if(spleenOmentumBound&&!procedureVisuals.PreviewCompanionOmentum(spleenOmentumAnchor,displacement*organOmentumFollow)){FailExplorationMotion();return;}
                        }
                        if(finishExploration&&spleenOmentumPending){bool followRelease=!spleenMotion.ContactBlocked&&spleenOmentumBound;procedureVisuals.ReleaseExploration(followRelease?1:-1);if(followRelease)companionOmentumRelease=true;spleenOmentumPending=spleenOmentumAttempted=spleenOmentumBound=false;}
                    }
                    if(spleenAnchorBound&&spleenMotion.Suspended)session.ReportSpleenLimitBlocked(spleenMotion.ContactBlocked);
                    if(stage==7&&!SpleenSupported&&spleenAnchorBound&&spleenMotion.Suspended&&spleenSupportBlend>0)
                    {
                        var previousSupport=SupportedSpleenPosition;UpdateSupportedSpleenPosition();spleen.transform.position+=(SupportedSpleenPosition-previousSupport)*spleenSupportBlend;
                    }
                    if(!spleenMotion.Suspended)
                    {
                        if(SpleenSupported){if(spleenMotion.RecoveryAdvanced>0){bool still=spleenMotion.MaximumFrameMotion<=F("needle.float_tolerance","m");if(still&&supportStillLastFrame)spleenMotion.FreezeSupported();supportStillLastFrame=still;}}
                        else if(spleenMotion.MaximumOffset<=F("needle.float_tolerance","m"))spleenMotion.Reset();
                    }
                }
                if(spleenPoseReturning&&!SpleenSupported)
                {
                    if(!float.IsFinite(step)||step<=0)throw new ArgumentException("Invalid spleen return step");
                    var target=OperativeSpleenPosition();spleen.transform.position=Vector3.Lerp(target,spleen.transform.position,Mathf.Pow(F("spleen.motion.damping","ratio"),step/Time.fixedDeltaTime));
                    if(Vector3.Distance(spleen.transform.position,target)<=F("needle.float_tolerance","m")){spleen.transform.position=target;spleenPoseReturning=false;}
                }
                if(releaseRejected&&stage==7){spleenSettling=false;spleenPoseReturning=true;session.ReportSpleenLimitBlocked(true);}
                bool settledSupport=false;
                if(spleenSettling)
                {
                    if(!float.IsFinite(step)||step<=0)throw new ArgumentException("Invalid spleen settlement step");
                    UpdateSupportedSpleenPosition();float factor=1-Mathf.Pow(F("spleen.motion.damping","ratio"),step/Time.fixedDeltaTime);float distance=Vector3.Distance(spleen.transform.position,SupportedSpleenPosition);
                    float maxStep=F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio")*step/Time.fixedDeltaTime;
                    spleen.transform.position=Vector3.MoveTowards(spleen.transform.position,SupportedSpleenPosition,Mathf.Min(distance*factor,maxStep));spleen.transform.rotation=Quaternion.Slerp(spleen.transform.rotation,SpleenRest,factor);
                    // Part way over, the organ stands on its border: it rises as far as the pad under it asks.
                    spleen.transform.position+=Vector3.up*SupportLift(spleen.transform.position,spleen.transform.rotation);
                    if(Vector3.Distance(spleen.transform.position,SupportedSpleenPosition)<=F("needle.float_tolerance","m")&&Quaternion.Angle(spleen.transform.rotation,SpleenRest)<0.01f){spleen.transform.position=SupportedSpleenPosition;spleen.transform.rotation=SpleenRest;spleenSettling=false;settledSupport=true;}
                }
                if(SpleenSupported){spleenPoseReturning=false;UpdateSupportedSpleenPosition();spleen.transform.position=SupportedSpleenPosition;}GuardSpleenRigidPose(false);FollowSpleen(finishExploration||settledSupport);if(finishExploration&&!spleenMotion.ReleasePending){if(releaseRejected)session.ReportSpleenLimitBlocked(true);else session.CompleteExplorationSpleenRelease();}if(settledSupport&&!session.CompleteSpleenSupportSettlement())spleenPoseReturning=true;if((stage==6||stage==7)&&spleenAnchorBound&&spleenMotion.Suspended&&session.SelectedTool==5&&SpleenToolContactError>F("needle.float_tolerance","m"))MoveInstrument(spleenPointerScreen,5,true);
            }
            catch(Exception e){FailSpleenMotion(e);}
        }
        public bool SkinPullActive=>skinClosure!=null&&skinClosure.HasSkinPull;
        public bool SkinRetentionActive=>skinRetentionDisplay&&SkinPullActive;
        public bool SkinPullAuditValid=>skinClosure!=null&&skinClosure.PullAuditValid;
        public void EndSkinAuditSession(){skinPointerBound=false;if(skinRetentionDisplay){skinRetentionDisplay=false;skinRetentionApproach=Vector3.zero;supportHand?.Hide();if(operativeHand!=null)operativeHand.SupportOrigin=null;}skinClosure?.ResetSkinPull();skinClosure?.EndPullAudit();procedureVisuals?.InvalidateWound();}
        internal bool SkinPullHandVisible=>operativeHand!=null&&operativeHand.HoldingTool;
        public (float maximum,bool finite) SkinPullMeshAudit=>skinClosure.PullMeshAudit();
        internal Vector3[] SkinPullVerticesForTest=>skinClosure.PullVerticesForTest();
        internal (int uploaded,int total) SkinUploadAudit=>skinClosure.SkinUploadAudit;
        internal int LinkedSkinPullCount=>skinClosure.LinkedPullCount;
        internal int SkinPullMatchingCount=>skinClosure.PullMatchingCount;
        internal bool LinkedSkinPullVerticesMatch()=>skinClosure.LinkedPullVerticesMatch();
        internal string SkinOpeningAudit()=>skinClosure.OpeningAudit();
        internal string SkinEdgeStationAudit()=>skinClosure.EdgeStationAudit(woundBoundarySamples);
        internal bool SkinEdgeCurvesValid()=>skinClosure.TryCurrentEdgeCurves(woundBoundarySamples,out _,out _);
        internal string SkinWallCurveAudit()
        {bool valid=procedureVisuals.TrySutureWallDeviation(out float error,out var uncovered);return "valid="+valid+" error="+error.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" uncovered="+uncovered.ToString("R");}
        internal bool SkinWallCurveMatches()=>procedureVisuals.TrySutureWallDeviation(out float error,out var uncovered)&&error<=F("needle.float_tolerance","m")&&uncovered.Equals(Vector2.zero);
        internal bool SkinKnotShaderReferenceAudit()
        {
            if(!skinClosure.TryAcceptedBoundary(out var left,out var right,out var knots,out var range))return false;double max=0;
            for(int i=0;i<knots.Length*2-1;i++)
            {
                float z=Mathf.Lerp(range.x,range.y,(float)i/(knots.Length*2-2));
                if(!WoundBoundaryResampler.TryEmulateKnotShader(knots,z,out var actual))return false;
                max=Math.Max(max,Math.Max(Math.Abs(WoundBoundaryResampler.ReferenceCurveX(left,z)-actual.x),Math.Abs(WoundBoundaryResampler.ReferenceCurveX(right,z)-actual.y)));
            }
            Debug.Log("DCL_CT_KNOT_SHADER_CPU_REFERENCE maxError="+max.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" gpu=false");return max<=F("needle.float_tolerance","m");
        }
        internal bool SkinOpeningMatchesSurface()
        {
            var limits=skin.GetVector("_CutLimits");float open=skin.GetFloat("_Open");
            if(open<=0||!Mathf.Approximately(limits.z*open,skinClosure.RestOpeningHalfWidth(0)))return false;
            var pixels=closureMask.GetPixels32();int last=closureMask.height-1;
            foreach(int i in new[]{last/4,last/2,last*3/4})
            {
                float z=Mathf.Lerp(-F("cut.half_length","m"),F("cut.half_length","m"),(float)i/last);
                Color32 expected=new Color(skinClosure.MeasuredOpening(z),0,0,1);
                if(pixels[i].r!=expected.r)return false;
            }
            if(skin.GetFloat("_MovedWoundEnabled")<0.5f||!skinClosure.TryAcceptedBoundary(out _,out _,out var edges,out var range))return false;
            var expectedRange=new Vector4(range.x-skin.GetFloat("_FieldZ"),range.y-skin.GetFloat("_FieldZ"),movedWoundMask.height,0);
            bool nullGraphics=SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null;
            foreach(var material in movedWoundMaterials)
            {
                bool hasMode=material.HasProperty("_NonuniformWound"),binding=material.GetTexture("_MovedWound")==movedWoundMask;
                if(material.GetFloat("_MovedWoundEnabled")<0.5f||material.GetVector("_MovedWoundRange")!=expectedRange||!nullGraphics&&(!binding||!hasMode||material.GetFloat("_NonuniformWound")<0.5f))return false;
            }
            if(nullGraphics)Debug.Log("DCL_WOUND_MATERIAL_GPU_BINDING_SELF_TEST SKIP nullGraphics=true");
            var moved=movedWoundMask.GetPixels();foreach(int i in new[]{edges.Length/4,edges.Length/2,edges.Length*3/4})if(!moved[i].Equals(edges[i]))return false;
            float middleZ=(range.x+range.y)/2,fieldZ=skin.GetFloat("_FieldZ");if(!WoundBoundaryResampler.TrySampleKnotTexture(movedWoundMask,middleZ,out var centre)||centre.x>=centre.y)return false;var movedRange=skin.GetVector("_MovedWoundRange");
            if(!TrySkinPointClipped(new Vector3((centre.x+centre.y)/2,limits.y+1,middleZ),fieldZ,open,limits,incisionMask,closureMask,movedWoundMask,movedRange,true,out bool inside)||!inside)return false;
            if(!TrySkinPointClipped(new Vector3(centre.x-(centre.y-centre.x),limits.y+1,middleZ),fieldZ,open,limits,incisionMask,closureMask,movedWoundMask,movedRange,true,out bool outside)||outside)return false;
            float wallError=procedureVisuals.WoundBoundaryError(movedWoundMask,new Vector2(movedRange.x,movedRange.y));
            Debug.Log("DCL_CT_SUTURE_BOUNDARY_WALL_ERROR metres="+wallError.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" gpu=false");
            if(!float.IsFinite(wallError)||wallError>F("needle.float_tolerance","m"))return false;
            return true;
        }
        internal bool PatientProjectionFollowsMeshes=>existing.PatientProjection.FollowsMeshes();
        internal (int rays,int hits,int moved) CompareGrazingRays(int perSurface)=>existing.PatientProjection.CompareGrazingRays(perSurface,F("needle.float_tolerance","m"));
        internal bool FreshPatientProjectionMatches()
        {
            var fresh=new SurfaceProjection(F("projection.bin_size","m"));var bridge=patientAsset!=null?patientAsset.GetComponent<PatientVisualBridge>():null;
            foreach(var filter in bridge!=null?bridge.SurfaceFilters():existing.PatientFilters())fresh.Add(filter);
            // The hit point decides the match: on an edge two triangles (or two coincident split surfaces) give the same point, and which one a bin keeps
            // can differ with float order between platforms (Pharaoh keel on Windows, issue #178).
            var a=SkinPullTestAnchor;foreach(var p in new[]{a,new Vector3(-a.x,a.y,a.z),new Vector3(a.x,a.y,a.z+F("projection.bin_size","m"))})
            {bool current=existing.PatientProjection.TryHit(p.x,p.z,out var x),reference=fresh.TryHit(p.x,p.z,out var y);if(current!=reference||current&&Vector3.Distance(x.Point,y.Point)>F("needle.float_tolerance","m"))return false;}
            return true;
        }
        internal float SkinPullNormalsMaxError=>skinClosure.PullNormalsMaxError();
        internal float SkinToolContactError=>!skinPointerBound||operativeHand==null?float.PositiveInfinity:Vector3.Distance(operativeHand.WorkingTip,skinClosure.SkinPullContact);
        public Vector3 SkinPullTestAnchor=>skinClosure.Anchor(0,false);
        public Vector2 SkinPullTestScreenPoint
        {
            get{var anchor=SkinPullTestAnchor;float x=-F("cut.half_width","m")*StageRetraction,y=existing.PatientHeight(x,anchor.z);if(!float.IsFinite(y))throw new InvalidOperationException("Visible skin test point has no patient surface");var screen=cameraView.WorldToScreenPoint(new Vector3(x,y,anchor.z));return SkinPointAvailable(screen,out _)?(Vector2)screen:TryExplorationSkinTestScreen(out var visible)?visible:(Vector2)screen;}
        }
        internal bool TryExplorationSkinTestScreen(out Vector2 screen)
        {
            screen=default;int count=Interaction.Incision.Length*2;float field=existing.Available?existing.FieldZ:0;
            for(int i=0;i<=count;i++)foreach(int side in new[]{-1,1})
            {
                float z=field+Mathf.Lerp(-F("cut.half_length","m"),F("cut.half_length","m"),(float)i/count);float x=side*F("cut.half_width","m")*StageRetraction;float y=existing.PatientHeight(x,z);if(!float.IsFinite(y))continue;
                var projected=cameraView.WorldToScreenPoint(new Vector3(x,y,z));if(!ExplorationScreenUsable(projected,Screen.width,Screen.height,SurgeryUI.PointerOverUI(projected))||TryTarget(projected,out _,true)||!SkinPointAvailable(projected,out _))continue;
                screen=projected;return true;
            }
            return false;
        }
        internal float SkinPointerScreenError(Vector2 screen)=>PointerOnSkin(screen,out var point)?Vector2.Distance(screen,cameraView.WorldToScreenPoint(point)):float.PositiveInfinity;
        internal Vector3 SkinPointerTestPoint(Vector2 screen)=>SkinDragPoint(screen,out var point)?point:new Vector3(float.NaN,float.NaN,float.NaN);
        internal float WoundSurfaceMaxError=>procedureVisuals.WoundSurfaceMaxError();
        internal string WoundSurfaceWorst=>procedureVisuals.WoundSurfaceWorst();
        internal bool WoundBindingGuardSelfTest()=>procedureVisuals.WoundBindingGuardSelfTest(Interaction,stage==11||stage==12?DeepOpening(stage):F("closure.skin_initial","ratio"),movedWoundMask);
        internal float MovedWoundBoundaryError {get{if(skin.GetFloat("_MovedWoundEnabled")<0.5f)return float.PositiveInfinity;var r=skin.GetVector("_MovedWoundRange");return procedureVisuals.WoundBoundaryError(movedWoundMask,new Vector2(r.x,r.y));}}
        internal (float error,float planar,int sampled,float shaderGap) PulledWallAudit=>procedureVisuals.PulledWallAudit(Interaction,stage==11||stage==12?DeepOpening(stage):F("closure.skin_initial","ratio"));
        public void TickSkinPull(float step)
        {
            if(skinClosure==null||!skinClosure.HasSkinPull)return;
            if(home||complete||anatomy||!(stage>=5&&stage<=9||stage>=11&&stage<=13)){skinPointerBound=false;skinClosure.ResetSkinPull();procedureVisuals.InvalidateWound();RenderState();return;}
            try
            {
                if(!float.IsFinite(step)||step<=0)throw new ArgumentException("Invalid skin step");
                if(skinRetentionDisplay&&skinClosure.FrozenSkinPull){if(!skinClosure.SkinFramesValid)throw new InvalidOperationException("Retained skin source changed");return;}
                bool profile=skinProfile;
                long start=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
                skinClosure.StepSkinPull(step);procedureVisuals.InvalidateWound();long afterStep=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
                RenderState();if(skinPointerBound&&skinClosure.HasSkinPull)MoveInstrument(skinPointerScreen,session.SelectedTool,true);else if(skinRetentionDisplay&&skinClosure.HasSkinPull){PoseSupportHand(UnityEngine.InputSystem.Mouse.current!=null&&UnityEngine.InputSystem.Mouse.current.leftButton.isPressed);if(skinClosure.CanFreezeSkinPull)skinClosure.FreezeSkinPull();}
                if(profile)Debug.Log("DCL_SKIN_PROFILE stepMs="+((afterStep-start)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" renderMs="+((System.Diagnostics.Stopwatch.GetTimestamp()-afterStep)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
            }
            catch(Exception e){skinPointerBound=false;if(skinRetentionDisplay){skinRetentionDisplay=false;skinRetentionApproach=Vector3.zero;supportHand?.Hide();if(operativeHand!=null)operativeHand.SupportOrigin=null;}skinClosure.ResetSkinPull();procedureVisuals.InvalidateWound();bool restored=true;try{RenderState();}catch(Exception restoreError){restored=false;Debug.LogException(restoreError);}Debug.LogException(e);session.ReportSkinMotionFailure(restored);}
        }
        bool drapeSupportWasPulling;SurfaceProjection drapeProjection;long drapeProjectionRevision;
        Plane skinPointerPlane;bool skinPointerBound,skinRetentionDisplay;Vector2 skinPointerScreen;Vector3 skinRetentionApproach;
        internal static float SampleShaderMask(Texture2D texture,float uv)=>texture.GetPixelBilinear(0.5f,Mathf.Clamp01(uv-0.5f/texture.height)).r;
        // Match PatientCutaway's strict clip boundaries before binding a skin pull.
        internal static bool SkinPointClipped(Vector3 point,float fieldZ,float opening,Vector4 limits,Texture2D incision,Texture2D closure,Texture2D moved,Vector4 movedRange,bool movedEnabled)
        {return !TrySkinPointClipped(point,fieldZ,opening,limits,incision,closure,moved,movedRange,movedEnabled,out bool clipped)||clipped;}
        static bool TrySkinPointClipped(Vector3 point,float fieldZ,float opening,Vector4 limits,Texture2D incision,Texture2D closure,Texture2D moved,Vector4 movedRange,bool movedEnabled,out bool clipped)
        {
            clipped=false;
            if(!float.IsFinite(point.x)||!float.IsFinite(point.y)||!float.IsFinite(point.z)||!float.IsFinite(fieldZ)||!float.IsFinite(opening)||!float.IsFinite(limits.y)||!float.IsFinite(limits.z)||!float.IsFinite(limits.w)||limits.z<=0||limits.w<=0)return false;
            if(opening<=0||point.y<=limits.y)return true;float z=point.z-fieldZ;
            try
            {
                if(movedEnabled)
                {
                    if(moved==null||!moved.isReadable||(moved.filterMode!=FilterMode.Bilinear&&moved.filterMode!=FilterMode.Point)||moved.wrapMode!=TextureWrapMode.Clamp||!float.IsFinite(movedRange.x)||!float.IsFinite(movedRange.y)||!float.IsFinite(movedRange.z)||movedRange.y<=movedRange.x||movedRange.z!=moved.height)return false;
                    float t=(z-movedRange.x)/(movedRange.y-movedRange.x);if(t<0||t>1)return true;
                    if(moved.filterMode==FilterMode.Point){if(!WoundBoundaryResampler.TrySampleKnotTexture(moved,point.z,out var knots))return false;clipped=point.x>knots.x&&point.x<knots.y;return true;}
                    var edges=moved.GetPixelBilinear(0.5f,Mathf.Clamp01(t)*(movedRange.z-1)/movedRange.z);
                    if(!float.IsFinite(edges.r)||!float.IsFinite(edges.g)||edges.r>edges.g)return false;
                    clipped=point.x>edges.r&&point.x<edges.g;return true;
                }
                if(Mathf.Abs(z)>=limits.w)return true;
                if(incision==null||closure==null||!incision.isReadable||!closure.isReadable||incision.filterMode!=FilterMode.Bilinear||closure.filterMode!=FilterMode.Bilinear||incision.wrapMode!=TextureWrapMode.Clamp||closure.wrapMode!=TextureWrapMode.Clamp)return false;
                float uv=(z/limits.w+1)/2,depth=SampleShaderMask(incision,uv),width=SampleShaderMask(closure,uv);
                if(!float.IsFinite(depth)||!float.IsFinite(width)||depth<0||width<0)return false;
                float threshold=WoundOutline.HalfWidth(z,limits.z*opening*width*depth,limits.w);
                clipped=depth>0&&Mathf.Abs(point.x)<threshold;return true;
            }
            catch(UnityException){return false;}
        }
        public bool BeginSkinPull(Vector2 screen)
        {
            if(!(stage>=5&&stage<=9||stage>=11&&stage<=13)||home||complete||anatomy||!SkinPointAvailable(screen,out var point)||!skinClosure.BeginSkinPull(point,Time.fixedDeltaTime))return false;
            if(skinRetentionDisplay){skinRetentionDisplay=false;skinRetentionApproach=Vector3.zero;supportHand?.Hide();if(operativeHand!=null)operativeHand.SupportOrigin=null;}
            skinPointerPlane=new Plane(cameraView.transform.forward,point);skinPointerScreen=screen;skinPointerBound=true;return true;
        }
        // Height of the skin where the shader draws it, NaN in the opening unless its level across the opening is asked for. The closure mask narrows the opening stitch by stitch.
        long buriedAtSkinMove=-1;
        Func<float,bool,float> fatEdge; // height of the fat over the fascia thread in the wound of this moment
        float SkinDrawnAt(float x,float z,bool across)
        {
            float y=existing.PatientHeight(x,z);
            return across||float.IsFinite(y)&&!SkinPointClipped(new Vector3(x,y,z),skin.GetFloat("_FieldZ"),skin.GetFloat("_Open"),skin.GetVector("_CutLimits"),incisionMask,closureMask,movedWoundMask,skin.GetVector("_MovedWoundRange"),skin.GetFloat("_MovedWoundEnabled")>0.5f)?y:float.NaN;
        }
        bool SkinPointAvailable(Vector2 screen,out Vector3 point)
        {
            if(!PointerOnSkin(screen,out point)||SkinPointClipped(point,skin.GetFloat("_FieldZ"),skin.GetFloat("_Open"),skin.GetVector("_CutLimits"),incisionMask,closureMask,movedWoundMask,skin.GetVector("_MovedWoundRange"),skin.GetFloat("_MovedWoundEnabled")>0.5f))return false;
            var ray=cameraView.ScreenPointToRay(screen);float distance=Vector3.Distance(ray.origin,point);
            foreach(var drape in procedureVisuals.DrapeOccluders())if(drape.GetComponent<Renderer>().bounds.IntersectRay(ray,out float boundsDistance)&&boundsDistance<distance&&SurfaceBefore(drape,ray,distance))return false;
            if(supportPad.activeInHierarchy&&supportPadCollider.Raycast(ray,out _,distance))return false;
            return true;
        }
        internal bool SkinPullPendingAt(Vector2 screen)=>skinClosure!=null&&skinClosure.PullReleasePending&&SkinPointAvailable(screen,out _);
        internal void AuditSkinDrape(Vector2 screen)
        {
            if(!PointerOnSkin(screen,out var skinPoint))throw new InvalidOperationException("Skin drape fixture has no skin projection");var ray=cameraView.ScreenPointToRay(screen);MeshFilter drape=null;
            foreach(var candidate in procedureVisuals.DrapeOccluders()){drape=candidate;break;}if(drape==null)throw new InvalidOperationException("Skin drape fixture missing");
            var vertices=drape.sharedMesh.vertices;var indices=drape.sharedMesh.triangles;int face=-1;for(int i=0;i<indices.Length;i+=3)if(Vector3.Cross(vertices[indices[i+1]]-vertices[indices[i]],vertices[indices[i+2]]-vertices[indices[i]]).sqrMagnitude>0){face=i;break;}
            if(face<0)throw new InvalidOperationException("Skin drape fixture degenerate");var position=drape.transform.position;
            try
            {
                var centre=drape.transform.TransformPoint((vertices[indices[face]]+vertices[indices[face+1]]+vertices[indices[face+2]])/3);drape.transform.position+=Vector3.Lerp(ray.origin,skinPoint,0.5f)-centre;
                if(!SurfaceBefore(drape,ray,Vector3.Distance(ray.origin,skinPoint))||BeginSkinPull(screen)){EndSkinAuditSession();throw new InvalidOperationException("Drape did not block skin pull");}
            }
            finally{drape.transform.position=position;}
        }
        // Lowest height of the wound sponges over the skin, sampled across every triangle; negative means skin shows through the cloth.
        internal float SpongeSkinMargin()
        {
            float margin=float.PositiveInfinity;
            foreach(var strip in gauze){var mesh=strip.GetComponent<MeshFilter>().sharedMesh;var v=mesh.vertices;var t=mesh.triangles;for(int k=0;k<t.Length;k+=3)margin=Mathf.Min(margin,OverSkin(v[t[k]],v[t[k+1]],v[t[k+2]]));}
            return margin;
        }
        // Lowest height of a triangle over the skin, sampled in quarters of its sides (world space; the sponge objects sit at the origin).
        float OverSkin(Vector3 a,Vector3 b,Vector3 c)
        {
            float low=float.PositiveInfinity;const int n=4;
            for(int i=0;i<=n;i++)for(int j=0;j<=n-i;j++){var p=(a*i+b*j+c*(n-i-j))/n;float skin=existing.PatientHeight(p.x,p.z);if(float.IsFinite(skin))low=Mathf.Min(low,p.y-skin);}
            return low;
        }
        internal float SupportPadDrapeMargin=>procedureVisuals.SupportPadDrapeMargin(supportPad);
        internal void AuditSkinSupportPad(Vector2 screen)
        {
            if(!supportPad.activeInHierarchy||!PointerOnSkin(screen,out var point))throw new InvalidOperationException("Skin support fixture unavailable");
            var ray=cameraView.ScreenPointToRay(screen);float distance=Vector3.Distance(ray.origin,point);var mesh=supportPad.GetComponent<MeshFilter>().sharedMesh;var vertices=mesh.vertices;var indices=mesh.triangles;int face=-1;float alignment=0;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=supportPad.transform.TransformPoint(vertices[indices[i]]);var b=supportPad.transform.TransformPoint(vertices[indices[i+1]]);var c=supportPad.transform.TransformPoint(vertices[indices[i+2]]);float front=-Vector3.Dot(Vector3.Cross(b-a,c-a),ray.direction);
                if(front>alignment){alignment=front;face=i;}
            }
            if(face<0)throw new InvalidOperationException("Skin support fixture has no front face");var position=supportPad.transform.position;
            try
            {
                var centre=supportPad.transform.TransformPoint((vertices[indices[face]]+vertices[indices[face+1]]+vertices[indices[face+2]])/3);supportPad.transform.position+=ray.GetPoint(distance/2)-centre;Physics.SyncTransforms();
                if(!supportPadCollider.Raycast(ray,out _,distance)||BeginSkinPull(screen)){EndSkinAuditSession();throw new InvalidOperationException("Support pad did not block skin pull");}
            }
            finally{supportPad.transform.position=position;Physics.SyncTransforms();}
        }
        internal bool TryClippedSkinTestScreen(out Vector2 screen)
        {
            screen=default;float z=skin.GetFloat("_FieldZ"),y=existing.PatientHeight(0,z);if(!float.IsFinite(y))return false;
            var projected=cameraView.WorldToScreenPoint(new Vector3(0,y,z));if(projected.z<=0)return false;screen=projected;
            return PointerOnSkin(screen,out var point)&&SkinPointClipped(point,z,skin.GetFloat("_Open"),skin.GetVector("_CutLimits"),incisionMask,closureMask,movedWoundMask,skin.GetVector("_MovedWoundRange"),skin.GetFloat("_MovedWoundEnabled")>0.5f);
        }
        bool SkinDragPoint(Vector2 screen,out Vector3 point)
        {point=default;if(!skinPointerBound)return false;var ray=cameraView.ScreenPointToRay(screen);if(!skinPointerPlane.Raycast(ray,out float distance))return false;point=ray.GetPoint(distance);return true;}
        public void MoveSkinPull(Vector2 screen)
        {if(SkinDragPoint(screen,out var point)){skinPointerScreen=screen;skinClosure.MoveSkinPull(point);MoveInstrument(screen,session.SelectedTool,true);}}
        // The left hand that keeps hold of pulled skin (stage 6) is lifted until no point of it is under the skin. Poses it at places along the pulled
        // edge, where every lift is compared with the full search (ComparePoseForTest), and says how many had to be lifted.
        internal int SupportLiftsOnPulledSkinForTest()
        {
            if(skinClosure==null||!skinClosure.HasSkinPull||!skinClosure.TrySkinPullNormal(out var normal))throw new InvalidOperationException("No pulled skin to hold");
            var at=skinClosure.SkinPullContact;var approach=Vector3.ProjectOnPlane(cameraView.transform.position-at,normal);int before=OperativeToolHand.LiftsComparedForTest;
            for(int i=-3;i<=3;i++){var p=at;p.z+=i*0.01f;p.y=existing.PatientHeight(p.x,p.z);if(!float.IsFinite(p.y))continue;supportHand.Select(1);supportHand.UpdateSupportPose(p,normal,approach,false,false,existing.PatientHeight,null,existing.PatientHeightAbove);}
            supportHand.Hide();return OperativeToolHand.LiftsComparedForTest-before;
        }
        public bool RetainSkinPull(){if(!skinPointerBound||skinClosure==null||!skinClosure.HasSkinPull)return false;skinRetentionDisplay=true;skinRetentionApproach=Vector3.zero;try{PoseSupportHand(false);skinPointerBound=false;return true;}catch(Exception error){skinRetentionDisplay=false;skinRetentionApproach=Vector3.zero;supportHand?.Hide();if(operativeHand!=null)operativeHand.SupportOrigin=null;Debug.LogException(error);return false;}}
        public void ReleaseSkinPull(bool finish=false){skinPointerBound=false;if(skinRetentionDisplay){skinRetentionDisplay=false;skinRetentionApproach=Vector3.zero;supportHand?.Hide();if(operativeHand!=null)operativeHand.SupportOrigin=null;}skinClosure?.ReleaseSkinPull(finish);}
        SurgeryVisibilityAudit.RequestState VisibilityRequestState()
        {
            var values=new List<SurgeryVisibilityAudit.Metric>{
                existing.Available?SurgeryVisibilityAudit.Number("FieldZ","m","world",existing.FieldZ):SurgeryVisibilityAudit.Number("FieldZ","m","world",null),
                SurgeryVisibilityAudit.Vector("focus","m","world",focus),SurgeryVisibilityAudit.Number("view","yaw/elevation deg; distance m","camera orbit",yaw,elevation,distance),
                SurgeryVisibilityAudit.Vector("supportSurface.position","m","world",supportSurface.position)};
            void Heights(string label,Vector3 p)
            {
                values.Add(SurgeryVisibilityAudit.Vector(label+".coordinate","m","world; registered or actual as labelled",p));
                if(!existing.Available){values.Add(SurgeryVisibilityAudit.Number(label+".patient/support/cloth","m","unavailable FieldZ/projection",null));return;}
                float relativeZ=p.z-existing.FieldZ;
                values.Add(SurgeryVisibilityAudit.Number(label+".clothQueryXZ","m","x world; z relative to actual FieldZ",p.x,relativeZ));
                values.Add(SurgeryVisibilityAudit.Number(label+".patientY","m","world; ExistingSurgicalScene.PatientHeight",existing.PatientHeight(p.x,p.z)));
                values.Add(SurgeryVisibilityAudit.Number(label+".supportY","m","world; ExistingSurgicalScene.SupportHeight",existing.SupportHeight(p.x,p.z)));
                values.Add(SurgeryVisibilityAudit.Number(label+".clothY","m","world; ProcedureVisuals.ClothHeight default layer4; includes existing clearance/stack/wrinkle",procedureVisuals.ClothHeight(p.x,relativeZ)));
            }
            Heights("registry.tray.position",V("tray.position","m"));Heights("registry.specimen.position",V("specimen.position","m"));
            Heights("actual.tray.position",specimenTray.transform.position);Heights("actual.capsule.position",spleen.transform.position);
            var cameras=Camera.allCameras;if(cameras.Length>16)throw new InvalidDataException("Camera count exceeds bounded witness");
            var other=new List<SurgeryVisibilityAudit.CameraInfo>();foreach(var camera in cameras)if(camera!=cameraView)other.Add(SurgeryVisibilityAudit.ReadCamera(camera));
            var worldDone=new int[done.Count];done.CopyTo(worldDone);Array.Sort(worldDone);
            return new SurgeryVisibilityAudit.RequestState{state=session.VisibilityState(),worldStage=stage,worldDone=worldDone,worldHome=home,worldComplete=complete,worldAnatomy=anatomy,spleenSupported=SpleenSupported,spleenRemoved=SpleenRemoved,existingAvailable=existing.Available,fieldAndSurfaces=values.ToArray(),camera=SurgeryVisibilityAudit.ReadCamera(cameraView),
                otherCameras=other.ToArray()};
        }
        SurgeryVisibilityAudit.Snapshot VisibilityRenderSnapshot()=>new SurgeryVisibilityAudit.Snapshot{requestState=VisibilityRequestState(),
            renderers=SurgeryVisibilityAudit.ReadRenderers(transform,cameraView,specimenTray,spleen,supportPad)};
        // -surgeryWristFollow <0..1>: development-only side-by-side comparison of the registry wrist follow; the user picks the value, the registry stays the source.
        static float WristFollowForComparison(float registry)
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryWristFollow");
            if(at<0||at+1>=args.Length||!Debug.isDebugBuild)return registry;
            if(!float.TryParse(args[at+1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float value)||!float.IsFinite(value)||value<0||value>1)throw new ArgumentException("-surgeryWristFollow needs a value in 0..1");
            Debug.Log("DCL_WRIST_FOLLOW_COMPARISON registry="+registry.ToString("R")+" override="+value.ToString("R"));return value;
        }
        void InitializeOperativeHand()
        {
            float toolScale=F("hand.tool_scale","ratio"),hoverCurl=F("hand.source_hover_amount","ratio"),contactCurl=F("hand.source_contact_amount","ratio");
            var pencil=new[]{OperativeToolHand.GripMode.Pencil};var ring=new[]{OperativeToolHand.GripMode.Ring};
            OperativeToolHand.Tool Tool(string resource,Vector3 grip,OperativeToolHand.Attachment attachment,Vector3 tip=default,OperativeToolHand.GripMode[] grips=null)=>new OperativeToolHand.Tool{Resource=resource,GripAnchor=grip,TipAnchor=tip,Scale=toolScale,HoverCurl=hoverCurl,ContactCurl=contactCurl,Attachment=attachment,Grips=grips??pencil};
            var tools=new OperativeToolHand.Tool[15];
            tools[1]=Tool(null,V("hand.tool_3.grip","m"),OperativeToolHand.Attachment.None);
            tools[2]=Tool(null,V("hand.tool_2.grip","m"),OperativeToolHand.Attachment.PovidoneSwab);
            tools[9]=Tool(null,V("hand.tool_2.grip","m"),OperativeToolHand.Attachment.Swab);
            tools[3]=Tool(null,V("hand.tool_3.grip","m"),OperativeToolHand.Attachment.Cloth);
            tools[4]=Tool("ProcedureTools/scalpel",V("hand.tool_4.grip","m"),OperativeToolHand.Attachment.None);
            tools[5]=Tool("ProcedureTools/tissue_forceps",V("hand.tool_5.grip","m"),OperativeToolHand.Attachment.None,V("hand.forceps.tip","m"));
            tools[6]=Tool(null,V("hand.tool_6.grip","m"),OperativeToolHand.Attachment.None); // hand tie: the fingers pinch the thread end; the tails are drawn from the knot
            tools[7]=Tool("ProcedureTools/mayo_scissors",V("hand.tool_7.grip","m"),OperativeToolHand.Attachment.None,V("hand.scissors.tip","m"),ring);
            // Needle holder: ring grip by default, palmed (thenar eminence) grip selectable with G (issue #111).
            // Stage 10 (surgery lecture): the electrocautery pencil is held like the scalpel (same authored handle frame); rolled gauze is held at the fingertips (OperativeToolHand.GauzeMesh).
            tools[10]=Tool("ProcedureTools/electrocautery_pencil",V("hand.tool_4.grip","m"),OperativeToolHand.Attachment.None);
            tools[12]=Tool("ProcedureTools/vessel_sealer",V("hand.clamp.grip","m"),OperativeToolHand.Attachment.None,V("hand.clamp.tip","m"),ring); // optional vessel sealer: ring-handled like the hemostat
            tools[11]=Tool(null,V("hand.tool_11.grip","m"),OperativeToolHand.Attachment.Gauze);
            tools[SurgerySession.SalineBowl]=Tool(null,Vector3.zero,OperativeToolHand.Attachment.None); // the fingers pinch the rim; the bowl is placed at the pinch point (SurgeryWorld.Lavage)
            tools[SurgerySession.SuctionTip]=Tool(null,new Vector3(0,0,PooleTip.Grip),OperativeToolHand.Attachment.Suction);
            var gauzeMaterial=Mat(C("support.color"),F("support.smoothness","ratio"));{// Held close to the eye: the same uneven cotton as the pad, at the brightness of the even weave.
             float mean=WeaveTile((int)F("cloth.texture_size","count"),F("hand.gauze.gap_shade","ratio"),gauzeMaterial,F("support.smoothness","ratio")),threads=F("support.detail_threads","count");gauzeMaterial.color=(gauzeMaterial.color.linear*new Color(mean,mean,mean,1)).gamma;GauzeSoakPicture(gauzeMaterial,out float shrink);
             CloseDetail(gauzeMaterial,"_Detail","CottonDetail","support.detail_",threads*F("hand.gauze.weave_period","m"),2/threads/shrink);}
            tools[8]=Tool("ProcedureTools/needle_driver",V("hand.tool_8.grip","m"),OperativeToolHand.Attachment.None,V("hand.needle.tip","m"),new[]{OperativeToolHand.GripMode.Ring,OperativeToolHand.GripMode.Palmed});
            for(int side=0;side<2;side++){
            var hand=new GameObject(side==0?"Right working hand":"Left supporting hand").AddComponent<OperativeToolHand>();hand.transform.SetParent(transform,false);
            hand.Initialize(new OperativeToolHand.Config{
                HandResource="ProcedureHands/Original323/v323metric-fk-d/source323-default-quality-hands",
                LeftHand=side==1,SurgeonView=cameraView.transform,
                PressedAlpha=F("hand.pressed_alpha","ratio"),HoverAlpha=F("hand.hover_alpha","ratio"),TyingAlpha=F("hand.tying_alpha","ratio"),ForearmFadeRatio=F("hand.forearm_fade_ratio","ratio"),MaximumRingOffset=F("hand.max_ring_offset","m"),RingCurlSteps=(int)F("hand.ring_curl_steps","count"),MaximumFingerFlexScale=F("hand.max_finger_flex_scale","ratio"),MaximumThumbOppositionDegrees=F("hand.max_thumb_opposition","deg"),
                RingIndexExtension=F("hand.ring_index_extension","ratio"),RingSupportFlexMax=F("hand.ring_support_flex_max","ratio"),RingSupportSteps=(int)F("hand.ring_support_steps","count"),RingSupportIterations=(int)F("hand.ring_support_iterations","count"),RingContactTolerance=F("hand.ring_contact_tolerance","m"),
                PalmedIndexCurl=F("hand.palmed_index_curl","ratio"),PalmedContactTolerance=F("hand.palmed_contact_tolerance","m"),PalmedPenetrationTolerance=F("hand.palmed_penetration_tolerance","m"),
                Tools=tools,
                ClampTool=Tool("ProcedureTools/hemostat",V("hand.clamp.grip","m"),OperativeToolHand.Attachment.None,V("hand.clamp.tip","m"),ring),
                ApproachDegrees=F("hand.approach","deg"),ScissorsApproachDegrees=F("hand.scissors_approach","deg"),SwabRollDegrees=F("hand.swab_roll","deg"),SwabYawDegrees=F("hand.swab_yaw","deg"),SwabLiftDegrees=F("hand.swab_lift","deg"),NeedleWristFollow=WristFollowForComparison(F("hand.needle_wrist_follow","ratio")),NeedleWristRollRange=F("hand.needle_wrist_roll_range","deg"),
                ApproachYawDegrees=F("hand.approach_yaw","deg"),
                ContactPitchDegrees=F("hand.contact_pitch","deg"),
                HoverLift=F("hand.hover_lift","m"),
                MinimumClearance=F("hand.minimum_clearance","m"),
                PoseResponse=F("hand.pose_response","per_s"),
                SteelColor=C("hand.steel_color"),
                DarkSteelColor=C("hand.dark_steel_color"),SeamShade=F("hand.seam_shade","ratio"),RatchetGloss=F("hand.ratchet_gloss","ratio"),
                GoldColor=C("hand.gold_color"),
                SwabColor=C("hand.swab_color"),PovidoneSwabColor=C("skin.prepared_color"),
                DrapeColor=C("cloth.color"),
                ThreadColor=C("thread.color"),
                GloveSmoothness=F("hand.glove_smoothness","ratio"),
                SteelSmoothness=F("hand.steel_smoothness","ratio"),
                SteelMetallic=F("hand.steel_metallic","ratio"),SteelDetail=SteelDetail,GloveDetail=glove=>CloseDetail(glove,"_Detail","GloveDetail","hand.glove_detail_",F("hand.glove_detail_size","m"),F("hand.glove_uv_width","m")/F("hand.glove_detail_size","m")),
                NonMetallic=F("material.default_metallic","ratio"),
                SwabScale=V("hand.swab_scale","m"),GauzeSize=V("hand.gauze.size","m"),GauzePleat=F("hand.gauze.pleat","ratio"),GauzeWeavePeriod=F("hand.gauze.weave_period","m"),GauzeMaterial=gauzeMaterial,
                ClothScale=V("hand.cloth_scale","m"),
                ThreadRadius=F("hand.thread_radius","m"),
                ThreadTubeRadius=F("hand.thread_tube_radius","m"),
                ThreadSegments=(int)F("hand.thread_segments","count"),SkinParallelChunks=(int)F("hand.skin_parallel_chunks","count")
            });
            if(side==0)operativeHand=hand;else supportHand=hand;
            }
            supportHand.VerifySourcePair(operativeHand);
            // The needle hand keeps clear of the skin in the window and of the drape beside it.
            operativeHand.NeedleSurface=(x,z)=>Mathf.Max(existing.PatientHeight(x,z),procedureVisuals.FullDrapeTop(x,z));
            HeldToolCable.Create(transform,operativeHand,HeldCableSupport,HeldCableExit);
            operativeHand.NeedleSurfaceAbove=(x,z,floor)=>Mathf.Max(existing.PatientHeightAbove(x,z,floor),procedureVisuals.FullDrapeTop(x,z));
            operativeHand.NeedleSurfaceMax=(x0,x1,z0,z1)=>Mathf.Max(existing.PatientProjection?.MaxHeight(x0,x1,z0,z1)??float.PositiveInfinity,procedureVisuals.FullDrapeMax(x0,x1,z0,z1));
        }
        public void VerifyVisualGeometry()
        {
            if(!existing.CutawaySynchronized)throw new Exception("Filled patient exterior still covers the CT access window");
            if(!home&&!SpleenRemoved&&existing.PracticeMayoVisible)throw new Exception("Mayo obstructs practice");
            if(!home&&existing.LegacyClothVisible)throw new Exception("Legacy and practice cloth overlap");
            foreach(var pair in originalMeshes){var source=pair.Value.vertices;var smooth=smoothMeshes[pair.Key].vertices;if(source.Length!=smooth.Length)throw new Exception("Display topology changed");for(int i=0;i<source.Length;i++)if(Vector3.Distance(source[i],smooth[i])>F("finish.maximum_displacement","m")+float.Epsilon)throw new Exception("Display smoothing exceeded registered displacement");}
            foreach(string view in new[]{"overview","operative","detail"}){SetView(view);var axis=cameraView.WorldToScreenPoint(focus+Vector3.forward)-cameraView.WorldToScreenPoint(focus);if(Mathf.Abs(axis.y)>F("camera.axis_tolerance","px"))throw new Exception("Patient long axis is still diagonal");}
            if(spleen.activeSelf&&!SpleenSupported&&!SpleenRemoved&&!anatomy&&existing.Available){float surface=existing.PatientHeight(spleen.transform.position.x,spleen.transform.position.z);var top=spleen.transform.position.y+spleen.GetComponent<MeshFilter>().sharedMesh.bounds.max.y;if(spleen.transform.position.x<=0||top>=surface)throw new Exception("Discovered spleen is outside patient before deposit");}
        }
        void ConfigureSkin()
        {
            Shader.SetGlobalFloat("_WoundSpindle",WoundOutline.Power);  // spindle wound outline for every clipping shader (WoundOutline.cginc)
            // DCLPatientPoint adds _DCLPatientShift (frame inverse minus identity, SurgeryWorld.Ultrasound) to the world point. Until the
            // ultrasound guide first set it the global was never written, and the Mac player read the unset matrix as identity: every
            // patient point doubled, so the skin cutaway opened at half the wound size and half its distance from the frame origin, hiding
            // the dermis and fat walls under the skin (2026-12-16 Mac wall-colour diagnosis). Zero means no shift.
            Shader.SetGlobalMatrix("_DCLPatientShift",Matrix4x4.zero);
            skin.SetVector("_CutLimits",new Vector4(F("cut.anatomy_y","m"),F("cut.surface_y","m"),F("cut.half_width","m"),F("cut.half_length","m")));
            skin.SetVector("_FieldExtent",new Vector4(F("field.clip_view_half_x","m"),F("field.clip_view_half_z","m"),F("field.clip_fade_low","ratio"),F("field.clip_fade_high","ratio")));
            skin.SetVector("_VentralFade",new Vector4(F("field.ventral_low","m"),F("field.ventral_high","m"),F("field.clip_slant_height","m"),F("field.clip_slant_depth","m")));Shader.SetGlobalVector("_DCLClipEdge",new Vector4(F("field.clip_edge_wander","m"),F("field.clip_hair_over","m"),F("field.clip_hollow_drop","m"),F("field.clip_corner_radius","m")));skin.SetFloat("_ClippedFill",F("field.clipped_shade_fill","ratio"));skin.SetFloat("_ClippedShadowEdge",F("field.clipped_shadow_edge","m"));skin.SetFloat("_ClippedSoften",F("field.clipped_soften","ratio"));skin.SetFloat("_CoatShadeFill",F("field.coat_shade_fill","ratio"));
            skin.SetVector("_SurfaceValues",new Vector4(F("texture.coat_frequency","cycles_per_m"),F("texture.skin_frequency","cycles_per_m"),F("surface.dry_smoothness","ratio"),F("surface.prepared_smoothness","ratio")));
            var iodine=C("prep.stain_tint");iodine.a=F("prep.stain_variation","ratio");skin.SetColor("_StainTint",iodine);
            skin.SetColor("_CoatTint",C("coat.tint"));skin.SetVector("_CoatRange",new Vector4(F("coat.shade_low","ratio"),F("coat.shade_high","ratio"),0,0));
            var clip=new Vector4[6];var prep=new Vector4[6];
            for(int i=0;i<6;i++){clip[i]=new Vector4(i%2==0?-F("clip.x","m"):F("clip.x","m"),F("clip.z_start","m")+(i/2)*F("clip.z_step","m"),0,0);float angle=i*Mathf.PI*F("prep.angle_step","pi_ratio");prep[i]=new Vector4(Mathf.Sin(angle)*i*F("prep.x_step","m"),Mathf.Cos(angle)*i*F("prep.z_step","m"),0,0);}
            skin.SetVectorArray("_ClipPoints",clip);skin.SetVectorArray("_PrepPoints",prep);
        }
        // Translucent procedural fat: ships with Resources/Materials/DCL_WetTissue.mat so the shader survives build stripping.
        Material WetTissue(Color c,float alpha,float smooth)
        {
            var shader=Shader.Find("DCL/WetTissue");if(shader==null)throw new InvalidOperationException("DCL/WetTissue shader missing from the build");
            var m=new Material(shader);m.SetColor("_Color",c);m.SetFloat("_Alpha",alpha);m.SetFloat("_Glossiness",smooth);m.SetColor("_VeinColor",C("hilar.capillary_color"));
            m.SetFloat("_VeinScale",F("hilar.capillary_scale","count"));m.SetFloat("_VeinStrength",F("hilar.capillary_strength","ratio"));var axis=new Vector3(F("pedicle.end_x","m")-F("pedicle.start_x","m"),0,F("pedicle.end_z","m")-F("pedicle.start_z","m")).normalized;m.SetVector("_VeinAxis",axis);m.SetFloat("_VeinStretch",F("hilar.capillary_stretch","ratio"));m.SetFloat("_VeinWarp",F("hilar.capillary_warp","ratio"));m.SetFloat("_LobuleScale",F("hilar.lobule_scale","count"));m.SetFloat("_LobuleStrength",F("hilar.lobule_strength","ratio"));return m;
        }
        Material Mat(Color c,float smooth,float? metal=null){var m=new Material(Shader.Find("DCL/StandardLit"));m.color=c;m.SetFloat("_Glossiness",smooth);m.SetFloat("_Metallic",metal??F("material.default_metallic","ratio"));if(metal>.3f)SteelDetail(m);return m;}
        void SteelDetail(Material steel)=>CloseDetail(steel,"_Detail","SteelDetail","hand.steel_detail_",F("hand.steel_detail_size","m"));
        // Built-in ran with lightsUseLinearIntensity off: a light's linear colour was GammaToLinear(color*intensity). URP always uses
        // linear(color)*intensity, so under URP set the colour and intensity that give the same linear result (URP stage 1, 2026-12-04).
        static void SetLightColor(Light l,Color color,float intensity)
        {
            if(GraphicsSettings.currentRenderPipeline==null){l.color=color;l.intensity=intensity;return;}
            var linear=(color*intensity).linear;float max=Mathf.Max(linear.r,Mathf.Max(linear.g,linear.b));
            l.color=max>0?new Color(linear.r/max,linear.g/max,linear.b/max).gamma:Color.black;l.intensity=max;
        }
        Light LightAt(string name,Vector3 rotation,float intensity,Color color){var l=new GameObject(name).AddComponent<Light>();l.type=LightType.Directional;l.transform.eulerAngles=rotation;SetLightColor(l,color,intensity);l.shadows=LightShadows.Soft;l.shadowStrength=F("light.shadow_strength","ratio");l.shadowBias=F("light.shadow_bias","ratio");return l;}
        // Merged perivascular fat pads own their meshes; each is kept until its own input changes or stage 8 ends.
        readonly Dictionary<(int branch,float side),((float,float) from,Mesh mesh)> padMeshes=new Dictionary<(int,float),((float,float),Mesh)>();static Mesh unitSphere;
        // One closed mesh for the smooth union of ellipsoids (pad frame: x across, y up, z along the vessel). Each vertex of the unit sphere,
        // stretched to the union's bounds, is cast from the mean centre and bisected onto the zero set of the polynomial smooth-min of the
        // ellipsoid distance estimates (blend width k). The union is star-shaped from the mean centre for overlapping lobules. Display only.
        // bump/wave: a low surface relief (3-plane Perlin, seeded per pad) so the mass is not a smooth bean (Windows SCREEN-CHECK-308 memo).
        static Mesh FatPadMesh(Vector3[] centres,Vector3[] radii,float k,Matrix4x4 toMesh,float bump,float wave,float seed)
        {
            float Relief(Vector3 p){var q=p/wave+Vector3.one*seed;return (Mathf.PerlinNoise(q.x,q.y)+Mathf.PerlinNoise(q.y+5.2f,q.z)+Mathf.PerlinNoise(q.z+9.7f,q.x))/3*2-1;}
            float Sdf(Vector3 p)
            {
                float d=float.PositiveInfinity;
                for(int i=0;i<centres.Length;i++)
                {
                    var q=p-centres[i];var r=radii[i];float e=(new Vector3(q.x/r.x,q.y/r.y,q.z/r.z).magnitude-1)*Mathf.Min(r.x,Mathf.Min(r.y,r.z));
                    if(float.IsPositiveInfinity(d)){d=e;continue;}float h=Mathf.Clamp01(0.5f+0.5f*(e-d)/k);d=Mathf.Lerp(e,d,h)-k*h*(1-h);
                }
                return d-bump*Relief(p);
            }
            var origin=Vector3.zero;var lo=Vector3.positiveInfinity;var hi=Vector3.negativeInfinity;
            for(int i=0;i<centres.Length;i++){origin+=centres[i]/centres.Length;lo=Vector3.Min(lo,centres[i]-radii[i]);hi=Vector3.Max(hi,centres[i]+radii[i]);}
            var half=(hi-lo)/2+Vector3.one*(k+bump);float far=half.magnitude*2;var src=UnitSphere();var v=src.vertices;var normals=new Vector3[v.Length];float eps=k*0.05f;
            // Each vertex depends on nothing but itself, so they are worked out in parallel (eight pads: 45 ms of the entry into stage 8, #236).
            System.Threading.Tasks.Parallel.For(0,v.Length,n=>
            {
                var dir=Vector3.Scale(v[n].normalized,half).normalized;float a=0,b=far;
                for(int it=0;it<24;it++){float m=(a+b)/2;if(Sdf(origin+dir*m)<0)a=m;else b=m;}
                var p=origin+dir*a;v[n]=toMesh.MultiplyPoint3x4(p);
                // Normals from the field gradient, so the sphere's UV seam (split vertices) does not show as a crease.
                var g=new Vector3(Sdf(p+Vector3.right*eps)-Sdf(p-Vector3.right*eps),Sdf(p+Vector3.up*eps)-Sdf(p-Vector3.up*eps),Sdf(p+Vector3.forward*eps)-Sdf(p-Vector3.forward*eps));
                normals[n]=toMesh.MultiplyVector(g.sqrMagnitude>0?g/eps:dir).normalized; // per eps: at a pad's tip the plain difference is under Unity's cutoff (1e-5), and a zero normal drew a black point
            });
            var mesh=new Mesh{name="Perivascular fat"};mesh.vertices=v;mesh.triangles=src.triangles;mesh.uv=src.uv;mesh.normals=normals;mesh.RecalculateTangents();mesh.RecalculateBounds();return mesh;
        }
        // How far a perivascular fat pad must go down to lie under the fat sheet. The pads lie level beside the vessel, but the sheet slopes: on its low side
        // a pad came out above it and stood alone as a bright orange piece (stage 8, 2026-12-26). covered: share of the pad that has the sheet over or under it.
        float PadSink(Mesh pad,Vector3 at,Quaternion turn,float margin,out float covered)
        {
            if(padSheet.Count==0) // once per redraw, and only the strip of the sheet that the eight pads lie in: a pull redraws at every step
            {
                var filter=ligament.GetComponent<MeshFilter>();filter.sharedMesh.GetVertices(padShape);filter.sharedMesh.GetTriangles(padSheetFaces,0);var frame=filter.transform.localToWorldMatrix;
                float reach=F("hilar.fat_lobe_length","m")*2;Vector2 from=Vector2.positiveInfinity,to=Vector2.negativeInfinity;
                for(int b=0;b<vessels.Count;b++){var q=PatientSidePoint(b,F("ligation.loop_spacing","m")*1.5f,out _);var flat=new Vector2(q.x,q.z);from=Vector2.Min(from,flat-Vector2.one*reach);to=Vector2.Max(to,flat+Vector2.one*reach);}
                var world=padShape.ToArray();var near=new bool[world.Length];for(int i=0;i<world.Length;i++){var q=world[i]=frame.MultiplyPoint3x4(world[i]);near[i]=q.x>=from.x&&q.x<=to.x&&q.z>=from.y&&q.z<=to.y;}
                for(int t=0;t<padSheetFaces.Count;t+=3){int i=padSheetFaces[t],j=padSheetFaces[t+1],k=padSheetFaces[t+2];if(near[i]||near[j]||near[k]){padSheet.Add(world[i]);padSheet.Add(world[j]);padSheet.Add(world[k]);}}
            }
            pad.GetVertices(padShape);var points=new List<Vector3>();for(int i=0;i<padShape.Count;i+=3)points.Add(at+turn*padShape[i]);var top=new float[points.Count];Vector2 lo=Vector2.positiveInfinity,hi=Vector2.negativeInfinity;
            for(int i=0;i<top.Length;i++){top[i]=float.NegativeInfinity;var q=new Vector2(points[i].x,points[i].z);lo=Vector2.Min(lo,q);hi=Vector2.Max(hi,q);}
            for(int t=0;t<padSheet.Count;t+=3)
            {
                Vector3 a=padSheet[t],b=padSheet[t+1],c=padSheet[t+2];
                if(Mathf.Max(a.x,Mathf.Max(b.x,c.x))<lo.x||Mathf.Min(a.x,Mathf.Min(b.x,c.x))>hi.x||Mathf.Max(a.z,Mathf.Max(b.z,c.z))<lo.y||Mathf.Min(a.z,Mathf.Min(b.z,c.z))>hi.y)continue;
                float area=(b.x-a.x)*(c.z-a.z)-(c.x-a.x)*(b.z-a.z);if(Mathf.Abs(area)<1e-14f)continue;
                for(int i=0;i<top.Length;i++)
                {
                    float px=points[i].x-a.x,pz=points[i].z-a.z,u=(px*(c.z-a.z)-(c.x-a.x)*pz)/area,w=((b.x-a.x)*pz-px*(b.z-a.z))/area;
                    if(u>=0&&w>=0&&u+w<=1)top[i]=Mathf.Max(top[i],a.y+u*(b.y-a.y)+w*(c.y-a.y));
                }
            }
            float sink=0;int under=0;for(int i=0;i<top.Length;i++)if(!float.IsNegativeInfinity(top[i])){under++;sink=Mathf.Max(sink,points[i].y+margin-top[i]);}
            covered=(float)under/top.Length;return sink;
        }
        readonly List<Vector3> padSheet=new List<Vector3>(),padShape=new List<Vector3>();readonly List<int> padSheetFaces=new List<int>();
        static Mesh UnitSphere(){if(unitSphere==null){var g=GameObject.CreatePrimitive(PrimitiveType.Sphere);unitSphere=g.GetComponent<MeshFilter>().sharedMesh;Destroy(g);}return unitSphere;}
        GameObject Shape(string name,PrimitiveType type,Vector3 pos,Vector3 scale,Material mat)
        {var g=GameObject.CreatePrimitive(type);g.name=name;g.transform.SetParent(transform,false);g.transform.position=pos;g.transform.localScale=scale;g.GetComponent<Renderer>().sharedMaterial=mat;Destroy(g.GetComponent<Collider>());return g;}
        GameObject Line(string name,Vector3 a,Vector3 b,float width,Material mat)
        {var g=new GameObject(name);g.transform.SetParent(transform,false);var l=g.AddComponent<LineRenderer>();l.positionCount=2;l.SetPosition(0,a);l.SetPosition(1,b);l.startWidth=l.endWidth=width;l.numCapVertices=(int)F("line.cap_vertices","count");l.sharedMaterial=mat;l.generateLightingData=mat==thread;return g;}
        // Plain weave over one 2 x 2 thread repeat: the thread on top alternates at each crossing and dips where it passes under. Albedo
        // falls to gapShade between threads; the gloss map alpha carries the same height, so wet threads shine and gaps stay matte.
        // Slope of the creases in the drapes (N238), drawn once into a picture that repeats: worked out for every pixel it cost eighteen creases each.
        // At most one crease starts in each square of the spacing, lies roughly along one direction and bends a little; a finer second set crosses it, and faint short ones
        // fill the ground between them: a few clear bows alone on smooth cloth read as scratches of a fingernail (N605).
        static void CreaseTile(Material mat,float spacing,float width,float height)
        {
            const int size=1024,squares=16;float side=squares*spacing,texel=side/size;var slope=new Vector2[size*size];var random=new System.Random(238);float R(float a,float b)=>Mathf.Lerp(a,b,(float)random.NextDouble());
            void Set(int count,float step,float wide_,float high,float share,float along)
            {
                for(int cy=0;cy<count;cy++)for(int cx=0;cx<count;cx++)
                {
                    float x0=(cx+R(0,1))*step,y0=(cy+R(0,1))*step,angle=along+R(-1.4f,1.4f),half=step*R(.37f,.95f),bend=R(-.09f,.09f),wide=wide_*R(.7f,1.5f),h=high*R(-.4f,1);if(R(0,1)>share)continue;
                    float ux=Mathf.Cos(angle),uy=Mathf.Sin(angle),off=7*wide,reach=half+off+Mathf.Abs(bend)*half;int n=Mathf.CeilToInt(reach/texel),ix=Mathf.FloorToInt(x0/texel),iy=Mathf.FloorToInt(y0/texel);
                    for(int j=-n;j<=n;j++)
                    {
                      // Only the texels of this row that the crease crosses.
                      float dy=(iy+j+.5f)*texel-y0,a=1/(Mathf.Abs(ux)+1e-6f)*Mathf.Sign(ux),b=1/(Mathf.Abs(uy)+1e-6f)*Mathf.Sign(uy),am=-dy*uy*a,ar=Mathf.Abs(half*a),bm=dy*ux*b,br=Mathf.Abs((off+Mathf.Abs(bend)*half)*b);
                      int from=Mathf.Max(-n,Mathf.FloorToInt((Mathf.Max(am-ar,bm-br)+x0)/texel)-ix-1),to=Mathf.Min(n,Mathf.CeilToInt((Mathf.Min(am+ar,bm+br)+x0)/texel)-ix+1);
                      for(int i=from;i<=to;i++)
                      {
                        float dx=(ix+i+.5f)*texel-x0,s=(dx*ux+dy*uy)/half;if(s*s>=1)continue;
                        float t=dy*ux-dx*uy+bend*half*s*s;if(t>off||t<-off)continue;
                        float end=1-s*s,far=Mathf.Sqrt(t*t+.25f*texel*texel),hill=h*Mathf.Exp(-far/wide),across=-hill*end*end*t/(far*wide),down=across*2*bend*s-hill*end*4*s/half;
                        slope[((iy+j)&(size-1))*size+((ix+i)&(size-1))]+=new Vector2(ux*down-uy*across,uy*down+ux*across);
                      }
                    }
                }
            }
            Set(squares,spacing,width,height,.6f,.6f);Set(2*squares,.5f*spacing,.63f*width,.54f*height,.5f,2);Set(4*squares,.25f*spacing,.5f*width,.22f*height,.85f,1.3f);
            var data=new ushort[2*slope.Length];for(int i=0;i<slope.Length;i++){data[2*i]=Mathf.FloatToHalf(slope[i].x);data[2*i+1]=Mathf.FloatToHalf(slope[i].y);}
            var tile=new Texture2D(size,size,TextureFormat.RGHalf,true,true){name="Drape creases",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};tile.SetPixelData(data,0);tile.Apply(true,true);
            mat.SetTexture("_CreaseTile",tile);mat.SetFloat("_CreaseTileSize",side);
        }
        // Returns the mean brightness of the tile (linear). Not read back from the material: without a graphics device it keeps no picture.
        static float WeaveTile(int size,float gapShade,Material mat,float smoothness)
        {
            var albedo=new Texture2D(size,size,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
            var gloss=new Texture2D(size,size,TextureFormat.RGBA32,true,true){wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float u=2f*(x+.5f)/size,v=2f*(y+.5f)/size,cu=u-Mathf.Floor(u),cv=v-Mathf.Floor(v);bool warpOver=((int)u+(int)v)%2==0;
                float across=Mathf.Sin(Mathf.PI*(warpOver?cu:cv)),along=Mathf.Sin(Mathf.PI*(warpOver?cv:cu)),h=across*(.5f+.5f*along);
                float a=Mathf.Lerp(gapShade,1,h);albedo.SetPixel(x,y,new Color(a,a,a,1));gloss.SetPixel(x,y,new Color(0,0,0,h));
            }
            albedo.Apply(true);gloss.Apply(true);mat.mainTexture=albedo;mat.SetTexture("_MetallicGlossMap",gloss);mat.EnableKeyword("_METALLICGLOSSMAP");mat.SetFloat("_GlossMapScale",smoothness);
            return albedo.GetPixels(albedo.mipmapCount-1)[0].linear.r;
        }
        // Fine surface for close views (CloseDetail.hlsl): one of the pictures of tools/close_detail/tiles.py, width metres across.
        void CloseDetail(Material mat,string property,string picture,string id,float width,float widthsPerUV=0)
        {
            var tile=Resources.Load<Texture2D>("CloseDetail/"+picture);if(tile==null)throw new InvalidDataException("Close detail picture missing: "+picture);
            mat.SetTexture(property,tile);mat.SetVector(property+"Size",new Vector4(width,F(id+"slope_square","ratio"),widthsPerUV,0));mat.SetVector(property+"Form",new Vector4(F(id+"relief","ratio"),F(id+"tone","ratio"),F(id+"gloss","ratio"),0));
        }
        // Alpha tile across (u, 0 at the wound edge) and along (v) a wound sponge: summed Perlin blotches of blood.sponge_stain_blot
        // size, biased toward the wound edge, cut at the quantile that leaves blood.sponge_stain_coverage of the tile stained.
        // On the narrow wound sponge one blotch size made an even row of teeth, so its soaked depth also changes slowly along the wound and its edge frays.
        // Texels are at most blood.sponge_stain_texel wide: at a fixed 32 across, the 0.096 m pad got 3 mm texels and the stain lobes
        // showed blocky (#242 item 2). The same cap applies to the wound-gauze tiles (about 36 across instead of 32); never fewer than 32.
        // The laparotomy pad takes its own blot, edge bias and softness (blood.pad_stain_*, #225 Goal A 2026-12-21): the wound-sponge
        // values left a regular sawtooth band along the pad's wound edge, where live video shows diffuse, blotchy staining.
        Texture2D SpongeStainTile(float width,float length,string shape="blood.sponge_stain_",float hem=0)
        {
            int nu=Mathf.Max(32,Mathf.CeilToInt(width/F("blood.sponge_stain_texel","m"))),nv=Mathf.Max(32,Mathf.CeilToInt(nu*length/width));float blot=F(shape+"blot","m"),bias=F(shape+"edge_bias","ratio"),soft=F(shape+"soft","ratio"),alpha=F("blood.sponge_stain_alpha","ratio");
            bool strip=shape=="blood.sponge_stain_";float run=F("blood.sponge_stain_run","m"),runs=F("blood.sponge_stain_run_weight","ratio"),fray=F("blood.sponge_stain_fray","m"),frays=F("blood.sponge_stain_fray_weight","ratio"),dark=F("blood.sponge_stain_soaked_dark","ratio"),creep=F("blood.pad_stain_creep","ratio"),creepLength=F("blood.pad_stain_creep_length","m"),yarn=F("support.weave_period","m"),start=F("blood.pad_stain_start","ratio"),stop=F("blood.pad_stain_stop","ratio"),thin=F("blood.pad_stain_thin","ratio"),creepReach=strip?0:F("blood.pad_stain_creep_reach","m"),endFade=F("blood.pad_stain_end_fade","m");static float Creep(float u,float v)=>2*Mathf.PerlinNoise(u,v)-.93f; // blood lies thicker, so darker, where the cloth is soaked through
            var n=new float[nu*nv];for(int j=0;j<nv;j++)for(int i=0;i<nu;i++){float x=(i+.5f)/nu*width,z=(j+.5f)/nv*length;
                // The end of a pad stain lies a few millimetres farther on one yarn than on the next, however steeply the blot ends: with the creep in its strength alone a steep end stayed a ruled line (N529).
                // It runs outwards at both ends, each by its own length: moved as a whole along the yarn, every blot had teeth that all pointed one way (N906).
                float Blots(float bx,float bz)=>Mathf.PerlinNoise(bx/blot+31.7f,bz/blot+11.3f)+.5f*Mathf.PerlinNoise(2*bx/blot+5.1f,2*bz/blot+71.9f);
                float Run(float along,float over,float a,float b)=>creepReach*Mathf.Max(0,1+Creep(along/creepLength+a,over/yarn+b)+Creep(along/creepLength+a+10.8f,over/(5*yarn)+b+3.6f));
                n[j*nu+i]=(strip?Blots(x,z):Mathf.Max(Blots(x+Run(x,z,3.1f,7.7f),z+Run(z,x,4.3f,9.7f)),Blots(x-Run(x,z,43.1f,27.7f),z-Run(z,x,54.3f,39.7f))))+bias*(1-(i+.5f)/nu);if(strip)n[j*nu+i]+=runs*Mathf.PerlinNoise(17.3f,z/run+43.9f)+frays*Mathf.PerlinNoise(x/fray+3.7f,z/fray+9.1f);}
            var sorted=(float[])n.Clone();Array.Sort(sorted);float cut=sorted[Mathf.Clamp((int)((1-F("blood.sponge_stain_coverage","ratio"))*n.Length),0,n.Length-1)];
            var tex=new Texture2D(nu,nv,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,name="Sponge blood stain"};
            for(int j=0;j<nv;j++)for(int i=0;i<nu;i++){float t=Mathf.Clamp01((n[j*nu+i]-cut)/Mathf.Max(soft,1e-4f)),wet=strip?1-dark*t*t*t:1,cover=1-(1-t)*(1-t)*(1-t);
                // On the pad the stain keeps its shape, but blood creeps on along the yarns and stops there: a thin even fade read as sprayed on (N467).
                if(!strip){float x=(i+.5f)/nu*width,z=(j+.5f)/nv*length;t=Mathf.Clamp01((n[j*nu+i]-cut)/Mathf.Max(soft,1e-4f)+creep*(Mathf.PerlinNoise(x/creepLength+8.3f,z/yarn+2.7f)+Mathf.PerlinNoise(x/yarn+5.9f,z/creepLength+61.1f)-.93f));
                    // Toward the hem of the pad it thins out along the yarns: at full strength it broke off at the hem in a ruled line (N789). hem: width of that border (m).
                    float end=Mathf.Min(width-x,Mathf.Min(z,length-z))-hem+.35f*endFade*(Creep(x/yarn+21.3f,z/creepLength+6.1f)+Creep(x/(5*yarn)+4.7f,z/creepLength+33.9f));t*=Mathf.SmoothStep(0,1,end/endFade);
                    cover=Mathf.SmoothStep(0,1,(t-start)/stop)*Mathf.Lerp(thin,1,t);} // it thickens evenly inwards and keeps its red: filling up at once and darkening made the pad look twice as bloody (N508)
                tex.SetPixel(i,j,new Color(wet,wet*wet,wet*wet,alpha*cover));} // thick blood hides the cotton and stays red; thin and only darkened it turned grey
            tex.Apply(true);return tex;
        }
        // The stain is drawn on the very vertices of its sponge (equal depth passes the depth test): lifted above it, white
        // cloth showed under it as a line (#225). u is measured from the wound edge.
        void SpongeStain(GameObject strip,Material stain)
        {
            var source=strip.GetComponent<MeshFilter>().sharedMesh;var v=source.vertices;var uv=new Vector2[v.Length];float width=F("gauze.width","m"),half=F("cut.half_length","m"),near=float.MaxValue,fieldZ=existing.Available?existing.FieldZ:0;foreach(var p in v)near=Mathf.Min(near,Mathf.Abs(p.x));
            for(int i=0;i<v.Length;i++)uv[i]=new Vector2((Mathf.Abs(v[i].x)-near)/width,(v[i].z-fieldZ+half)/(2*half));
            var mesh=new Mesh{vertices=v,uv=uv,triangles=source.triangles};mesh.RecalculateNormals();mesh.RecalculateBounds();
            var g=new GameObject(strip.name+" blood stain");g.transform.SetParent(strip.transform,false);g.layer=strip.layer;g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterial=stain;
        }
        // The moist pad soaks from its edge nearest the wound: u runs from that edge (smallest |x|) outward, v along z.
        void PadStain(Material spongeStain)
        {
            var source=supportPad.GetComponent<MeshFilter>().sharedMesh;var v=source.vertices;var w=new Vector3[v.Length];float near=float.MaxValue,far=float.MinValue,z0=float.MaxValue,z1=float.MinValue;  // drawn on the pad's own vertices, as SpongeStain
            for(int i=0;i<v.Length;i++){w[i]=supportPad.transform.TransformPoint(v[i]);float ax=Mathf.Abs(w[i].x);near=Mathf.Min(near,ax);far=Mathf.Max(far,ax);z0=Mathf.Min(z0,w[i].z);z1=Mathf.Max(z1,w[i].z);}
            // The rim row of top faces (those touching a vertex shared with a side face), where the pad top rounds over its step or
            // roll, carries the stain at blood.pad_stain_rim_alpha of its strength. At full strength it read as a thin saturated red
            // line against the skin (#242 item 3); left bare, it read as a hard white stripe and uncovered the Pharaoh pad-to-skin gap
            // (#258 Mac review).
            var top=procedureVisuals.SupportPadTop;var all=source.triangles;var rim=new bool[v.Length];
            var faces=new HashSet<(int,int,int)>();for(int k=0;k<top.Length;k+=3)faces.Add((top[k],top[k+1],top[k+2]));
            for(int k=0;k<all.Length;k+=3)if(!faces.Contains((all[k],all[k+1],all[k+2])))for(int j=0;j<3;j++)rim[all[k+j]]=true;
            var inner=new List<int>();var edge=new List<int>();for(int k=0;k<top.Length;k+=3)(rim[top[k]]||rim[top[k+1]]||rim[top[k+2]]?edge:inner).AddRange(new[]{top[k],top[k+1],top[k+2]});
            var uv=new Vector2[v.Length];for(int i=0;i<v.Length;i++)uv[i]=new Vector2((Mathf.Abs(w[i].x)-near)/Mathf.Max(far-near,1e-4f),(w[i].z-z0)/Mathf.Max(z1-z0,1e-4f));
            float hem=float.MaxValue;foreach(int i in inner)if(Mathf.Abs(w[i].x)>(near+far)/2)hem=Mathf.Min(hem,Mathf.Min(w[i].z-z0,z1-w[i].z)); // on the open half: at the fold the hem runs out (N905), and the stain would reach the end of the pad
            var material=new Material(spongeStain){mainTexture=SpongeStainTile(far-near,z1-z0,"blood.pad_stain_",hem)};var faint=new Material(material);var tint=faint.color;tint.a*=F("blood.pad_stain_rim_alpha","ratio");faint.color=tint;
            // Top faces only (Mac review 2026-12-13: the stain on the pad sides spilled onto the drape), as built by CreateSupportPad.
            var mesh=new Mesh{vertices=v,uv=uv,subMeshCount=2};mesh.SetTriangles(inner,0);mesh.SetTriangles(edge,1);mesh.RecalculateNormals();mesh.RecalculateBounds();
            var g=padStain=new GameObject("Moist pad blood stain");g.transform.SetParent(supportPad.transform,false);g.layer=supportPad.layer;g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterials=new[]{material,faint};
        }
        // Blood and lavage seep into the pad along the outline of the spleen that lies on it, darkest at the organ. The other stains do not know where the
        // organ lies, and on clean cotton up to its edge it seemed to float (N776). Painted once for the resting pose; shown and hidden with the pad's stain.
        void SpleenSeep()
        {
            if(padStain==null)return;const float texel=.0005f,reach=.0035f;var pad=padStain.GetComponent<MeshFilter>().sharedMesh;float near=float.MaxValue,far=float.MinValue,z0=float.MaxValue,z1=float.MinValue;
            foreach(var p in pad.vertices){var w=padStain.transform.TransformPoint(p);near=Mathf.Min(near,Mathf.Abs(w.x));far=Mathf.Max(far,Mathf.Abs(w.x));z0=Mathf.Min(z0,w.z);z1=Mathf.Max(z1,w.z);}
            int nu=Mathf.Max(2,Mathf.CeilToInt((far-near)/texel)),nv=Mathf.Max(2,Mathf.CeilToInt((z1-z0)/texel));var away=new float[nu*nv];for(int i=0;i<away.Length;i++)away[i]=1e6f;
            // Every cell under the organ, seen from above, is 0; from there the distance grows outwards in two sweeps.
            var organ=spleen.GetComponent<MeshFilter>().sharedMesh;var rest=Matrix4x4.TRS(SupportedSpleenPosition,SpleenRest,spleen.transform.lossyScale);var corners=organ.vertices;var faces=organ.triangles;var flat=new Vector2[corners.Length];
            for(int i=0;i<corners.Length;i++){var w=rest.MultiplyPoint3x4(corners[i]);flat[i]=new Vector2((Mathf.Abs(w.x)-near)/texel,(w.z-z0)/texel);}
            for(int k=0;k<faces.Length;k+=3)
            {
                Vector2 a=flat[faces[k]],b=flat[faces[k+1]],c=flat[faces[k+2]];float area=(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);if(Mathf.Abs(area)<1e-6f)continue;
                for(int j=Mathf.Max(0,(int)Mathf.Min(a.y,b.y,c.y));j<=Mathf.Min(nv-1,(int)Mathf.Max(a.y,b.y,c.y));j++)for(int i=Mathf.Max(0,(int)Mathf.Min(a.x,b.x,c.x));i<=Mathf.Min(nu-1,(int)Mathf.Max(a.x,b.x,c.x));i++)
                {float x=i+.5f,y=j+.5f,s=((b.x-x)*(c.y-y)-(b.y-y)*(c.x-x))/area,t=((c.x-x)*(a.y-y)-(c.y-y)*(a.x-x))/area;if(s>=0&&t>=0&&s+t<=1)away[j*nu+i]=0;}
            }
            void Near(int at,int i,int j,float step){if(i>=0&&i<nu&&j>=0&&j<nv)away[at]=Mathf.Min(away[at],away[j*nu+i]+step);}
            for(int j=0;j<nv;j++)for(int i=0;i<nu;i++){int at=j*nu+i;Near(at,i-1,j,1);Near(at,i,j-1,1);Near(at,i-1,j-1,1.414f);Near(at,i+1,j-1,1.414f);}
            for(int j=nv-1;j>=0;j--)for(int i=nu-1;i>=0;i--){int at=j*nu+i;Near(at,i+1,j,1);Near(at,i,j+1,1);Near(at,i+1,j+1,1.414f);Near(at,i-1,j+1,1.414f);}
            float yarn=F("support.weave_period","m"),blot=F("blood.pad_stain_creep_length","m"),creep=F("blood.pad_stain_creep","ratio"),start=F("blood.pad_stain_start","ratio"),stop=F("blood.pad_stain_stop","ratio"),thin=F("blood.pad_stain_thin","ratio");var paint=new Color[nu*nv];
            for(int j=0;j<nv;j++)for(int i=0;i<nu;i++)
            {
                // It creeps farther in some places than in others, and along the yarns, so its outer end is no line drawn round the organ.
                // It stops on the yarns as the other stains of the pad do (SpongeStainTile): with an even fade it looked blurred beside them (N916).
                float x=i*texel,z=j*texel,wide=reach*(.25f+1.5f*Mathf.PerlinNoise(x/(2*blot)+3.3f,z/(2*blot)+8.1f)),run=creep*(Mathf.PerlinNoise(x/blot+6.7f,z/yarn+1.9f)+Mathf.PerlinNoise(x/yarn+4.1f,z/blot+9.3f)-.93f);
                float wet=Mathf.Clamp01(1-away[j*nu+i]*texel/Mathf.Max(wide,1e-4f)+run),deep=Mathf.Lerp(1,.85f,wet*wet*wet*wet),blotch=Mathf.PerlinNoise(x/blot+21.3f,z/blot+15.7f);paint[j*nu+i]=new Color(deep,deep*deep,deep*deep,Mathf.Lerp(.35f,.85f,blotch)*Mathf.SmoothStep(0,1,(wet-start)/stop)*Mathf.Lerp(thin,1,wet));
            }
            var picture=new Texture2D(nu,nv,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,name="Damp pad along the spleen"};picture.SetPixels(paint);picture.Apply(true);
            var g=new GameObject("Damp pad along the spleen");g.transform.SetParent(padStain.transform,false);g.layer=padStain.layer;g.AddComponent<MeshFilter>().sharedMesh=pad;var damp=new Material(padStain.GetComponent<Renderer>().sharedMaterial){mainTexture=picture};g.AddComponent<MeshRenderer>().sharedMaterials=new[]{damp,damp};
        }
        // A strip that follows the skin from x0 (wound side) to x1 along the incision, lifted by gauze.lift with a small hashed wrinkle. It ends
        // at the drape window (ellipse): the window edge lies on the skin, so fabric past it stood through the drape. While gauze.end_width is still
        // left beside the wound its corner turns outward and goes under the drape: followed to the end, the strip ran out into a black needle point.
        // The stations lie closer toward the ends, where the corner turns.
        GameObject GauzeStrip(string name,float x0,float x1,Material mat)
        {
            float windowX=F("drape.aperture_x","m"),windowZ=F("drape.aperture_z","m"),ratio=Mathf.Abs(x0)/windowX;if(ratio>=1)throw new InvalidDataException("Wound sponge lies outside the drape window");
            const int fine=6;int stations=Mathf.Max(2,(int)F("gauze.stations","count")),columns=2*fine+1;float fieldZ=existing.Available?existing.FieldZ:0,end=F("gauze.end_width","m"),reach=(Mathf.Abs(x0)+end)/windowX;if(reach>=1)throw new InvalidDataException("No width is left for the end of a wound sponge");float half=Mathf.Min(F("cut.half_length","m"),windowZ*Mathf.Sqrt(1-reach*reach)),lift=F("gauze.lift","m"),wrinkle=F("gauze.wrinkle","m"),fallback=F("drape.fallback_surface_y","m"),waver=F("gauze.edge_waver","m"),waverSpacing=F("gauze.edge_waver_spacing","m"),rollWidth=F("gauze.roll_width","m"),roll=F("gauze.roll_height","m");
            var v=new Vector3[stations*columns];var t=new List<int>();
            for(int k=0;k<stations;k++)for(int c=0;c<columns;c++)
            {
                float along=-half*Mathf.Cos(Mathf.PI*k/(stations-1)),edge=windowX*Mathf.Sqrt(Mathf.Max(0,1-along*along/(windowZ*windowZ))),turn=Mathf.Max(0,1-(half-Mathf.Abs(along))/end),
                    // The border at the wound wanders a little away from it: laid by hand it never runs exactly parallel to the cut (E2).
                    near=Mathf.Abs(x0)+waver*(.5f+.3f*Mathf.Sin(2*Mathf.PI*along/waverSpacing+x0*1000)+.2f*Mathf.Sin(3.4f*Mathf.PI*along/waverSpacing+1.9f)),
                    outer=Mathf.Clamp(edge,near,Mathf.Max(near,Mathf.Abs(x1))),x=Mathf.Sign(x1)*Mathf.Lerp(Mathf.Lerp(outer,near,Mathf.Sqrt(Mathf.Max(0,1-turn*turn*turn*turn))),outer,Mathf.Pow(c/(float)(columns-1),1.6f)),z=along+fieldZ,y=existing.PatientHeight(x,z);if(!float.IsFinite(y))y=fallback;
                // Height over the skin at the wound border, the middle and the outer border, linear between them; the columns between follow the
                // skin, which bulged through a cloth spanning half its width (#361). The outer border is low: lifted, it stood over the far skin
                // edge as a white line (#225). The border at the wound is low too: behind the far wound edge of the Pharaoh it rose a hair over
                // the skin and drew a dotted line on the drape (N145).
                float Over(int i)=>i!=1?lift*.5f:lift+wrinkle*Mathf.Repeat(Mathf.Sin(k*12.9898f+i*78.233f)*43758.5453f,1);
                // The folded edge at the wound is a soft roll: as a flat film the cloth looked see-through over the wound edge (N290).
                // The two ends are blunt and folded as well: they ran out into a thin torn point over the drape (N765).
                int part=Mathf.Min(c/fine,1);v[k*columns+c]=new Vector3(x,y+Mathf.Lerp(Over(part),Over(part+1),c/(float)fine-part)+roll*Mathf.Sin(Mathf.PI*Mathf.Clamp01(Mathf.Min(Mathf.Abs(x)-near,half-Mathf.Abs(along))/rollWidth)),z);
                if(k+1<stations&&c+1<columns){int p=k*columns+c,q=p+1,s=p+columns,u=s+1;t.AddRange(x1>x0?new[]{p,s,q,q,s,u}:new[]{p,q,s,q,u,s});}
            }
            // Between stations the skin can still bulge through a face: its corners rise until the face clears the skin by a quarter of the lift.
            for(int pass=0;pass<3;pass++)
            {
                var raise=new float[v.Length];bool any=false;
                for(int k=0;k<t.Count;k+=3){float missing=lift*.25f-OverSkin(v[t[k]],v[t[k+1]],v[t[k+2]]);if(missing>0){any=true;for(int j=0;j<3;j++)raise[t[k+j]]=Mathf.Max(raise[t[k+j]],missing);}}
                if(!any)break;for(int i=0;i<v.Length;i++)v[i].y+=raise[i];
            }
            // The weave is laid along the cloth, not seen from above: on the slope of the flank its threads were drawn long, like knitting (N943).
            var uv=new Vector2[v.Length];for(int i=0;i<v.Length;i++)uv[i]=new Vector2(i%columns==0?v[i].x:uv[i-1].x+Mathf.Sign(x1)*Vector3.Distance(v[i],v[i-1]),v[i].z);
            var mesh=new Mesh{vertices=v,uv=uv,triangles=t.ToArray()};mesh.RecalculateNormals();mesh.RecalculateBounds();
            var g=new GameObject(name);g.transform.SetParent(transform,false);g.layer=LayerMask.NameToLayer("Ignore Raycast");g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterial=mat;return g;
        }
        // The surgical lamp's images on a wet organ. The liver takes fewer, larger and softer ones than the smooth spleen: its CT surface has many small
        // bumps, and each bump mirrored each of the spleen's small lamps again, which read as scratches.
        Cubemap LampImages(string count,string size)=>SpleenCapsule.GlintCube((int)F("spleen.glint_face_size","count"),(int)F(count,"count"),F("spleen.glint_cone","deg")*Mathf.Deg2Rad,F(size,"deg")*Mathf.Deg2Rad);
        // Serosal appearance per CT organ (engineering display values; organs without entries stay plain).
        static readonly string[] AppearanceOrgans={"liver","stomach","bowel","kidneys"};
        void OrganAppearance(Material display,string name)
        {
            if(Array.IndexOf(AppearanceOrgans,name)<0)return;string id=name=="kidneys"?"kidney":name;
            display.SetFloat("_OrganMottle",F(id+".mottle","ratio"));display.SetFloat("_OrganMottleScale",F(id+".mottle_scale","cycles_per_m"));
            display.SetFloat("_VesselStrength",F(id+".vessel_strength","ratio"));display.SetFloat("_VesselScale",F(id+".vessel_scale","cycles_per_m"));
            display.SetFloat("_Sheen",F(id+".sheen","ratio"));display.SetFloat("_WetVariation",F(id+".wet_variation","ratio"));
            if(name=="liver"||name=="bowel")CloseDetail(display,"_Serosa","SerosaDetail",id+".detail_",.05f);
            // The stomach too: the noise ridges ran in square closed loops there, like a maze (N964). Its vessels are larger, so the picture is wider.
            if(name=="bowel"||name=="stomach"){var size=display.GetVector("_SerosaSize");size.z=name=="bowel"?.1f:.16f;display.SetVector("_SerosaSize",size);display.SetTexture("_SerosaVessels",Resources.Load<Texture2D>("CloseDetail/SerosaVessels"));} // z = width of the picture of its thin vessels
            if(name=="stomach")display.SetVector("_Relief",new Vector4(F("stomach.relief_scale","cycles_per_m"),F("stomach.relief","ratio"),0,0));
            if(name=="liver"){display.SetTexture("_LampCube",LampImages("liver.glint_lamps","liver.glint_size"));display.SetFloat("_LampGlint",F("liver.glint_intensity","relative_intensity"));display.SetVector("_LampPatch",new Vector4(F("liver.glint_scale","cycles_per_m"),F("liver.glint_share","ratio"),0,0));}
            display.SetColor("_VesselColor",C("organ.vessel_color"));display.SetColor("_SheenColor",C("organ.sheen_color"));display.SetFloat("_CavityShade",F("organ.cavity_shade","ratio"));display.SetVector("_ScatterColor",(Vector4)C("organ.scatter_tint"));display.SetFloat("_ScatterWrap",F("organ.scatter_wrap","ratio"));display.SetFloat("_CavityDepth",F("organ.cavity_depth","m"));
        }
        void RoundOrganSliceCaps(Vector3[] vertices,int[] indices)=>SurfaceFinish.RoundSliceCaps(vertices,indices,F("organ.slice_cap_min_share","ratio"),F("organ.slice_cap_radius","m"),F("organ.slice_cap_tolerance","m"));
        GameObject CT(string name,Material mat,Transform parent)
        {
            var data=Resources.Load<TextAsset>("CT/"+name);if(data==null)throw new InvalidDataException("Missing CT mesh: "+name);
            using(var r=new BinaryReader(new MemoryStream(data.bytes)))
            {int nv=r.ReadInt32(),ni=r.ReadInt32();if(nv<=0||ni<=0||ni%3!=0||data.bytes.Length!=8L+nv*12L+ni*4L)throw new InvalidDataException("CT mesh dimensions");
             var vertices=new Vector3[nv];for(int i=0;i<nv;i++)vertices[i]=profile.OrganPoint(new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()));
             var indices=new int[ni];for(int i=0;i<ni;i++)indices[i]=r.ReadInt32();SurgeryProfile.OrganWinding(indices);
             // Stage 11 rounded the CT liver's and stomach's slice-terrace caps here (SurfaceFinish.RoundSliceCaps). Removed: the stomach's overlapped
             // liver/bowel at rest (OrganContactPrecisionProbe, PROBE-BISECT-75) and both failed -surgerySelfTest ("Display smoothing exceeded
             // registered displacement", Mac merge 3f2d91a1d). RoundSliceCaps and organ.slice_cap_* stay unused; the liver step goes to stage 11f.
             var mesh=new Mesh{name="CT "+name,indexFormat=IndexFormat.UInt32};mesh.vertices=vertices;mesh.triangles=indices;mesh.RecalculateNormals();mesh.RecalculateBounds();if(name=="liver"||name=="bowel"||name=="stomach")mesh.SetUVs(0,vertices);StartupPhase.Mark("ct_read_"+name);
             var g=new GameObject(name);g.transform.SetParent(parent,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;
             if(parent==organs?.transform){var display=new Material(Shader.Find("DCL/OperativeSurface"));display.color=mat.color;display.SetFloat("_Glossiness",mat.GetFloat("_Glossiness"));display.SetFloat("_IsOrgan",1);OrganAppearance(display,name);display.SetFloat("_FieldZ",existing.Available?existing.FieldZ:0);display.SetTexture("_IncisionMask",incisionMask);windowMaterials.Add(display);display.SetVector("_Window",new Vector4(F("cut.half_width","m"),F("cut.half_length","m"),F("drape.top_y","m")-F("layer.depth_step","m"),F("closure.fascia_reduction","ratio")));mat=display;}
             g.AddComponent<MeshRenderer>().sharedMaterial=mat;if(parent==organs?.transform){referenceOrgans.Add(name,g);originalMeshes.Add(name,mesh);smoothMeshes.Add(name,SurfaceFinish.Create(mesh,(int)F("finish.iterations","count"),F("finish.lambda","ratio"),F("finish.mu","ratio"),F("finish.maximum_displacement","m")));StartupPhase.Mark("ct_finish_"+name);}return g;}
        }
        // Moving between the closure stages (11-13) keeps the close-up, as 8-9 do, so the learner need not reselect it.
        public void SetStage(int value,HashSet<int> completed,bool isHome,bool isComplete,bool showAnatomy)
        {DropFat();if(value!=8||isHome||isComplete)exposureOffset=Vector3.zero;DepthFirstPass.Stage=isHome||isComplete||showAnatomy?0:value;bool changed=stage!=value||home!=isHome;int from=stage;if(changed)SurgeryHaptics.StopAll();if(isHome||isComplete||showAnatomy||value!=6){if(spleenOmentumPending||spleenOmentumBound)procedureVisuals?.ReleaseExploration();spleenOmentumPending=spleenOmentumAttempted=spleenOmentumBound=false;DisposeStomachMotion(true);}if(changed||complete!=isComplete||anatomy!=showAnatomy)EndSkinAuditSession();if(changed||isComplete||showAnatomy){spleenPoseReturning=false;spleenSettling=false;}stage=value;home=isHome;complete=isComplete;anatomy=showAnatomy;done.Clear();done.UnionWith(completed);StartupPhase.Mark("ss_begin");if(changed)SetView(home?"overview":currentView=="detail"&&(value==8||value==9||value>=11&&from>=11)?"detail":"operative");else if(currentView=="detail"&&hilarFocusBranch>=0&&hilarFocusBranch!=ActiveHilarBranch)SetView("detail");else FollowClosureStitch();StartupPhase.Mark("ss_view");UpdateMasks();StartupPhase.Mark("ss_masks");RenderState();}
        public void ApplyProgress(int value,int count,int required,HashSet<int> completed){TakeProgress(completed);FollowClosureStitch();RenderState();}
        // One finished action, one redraw. RefreshInteraction followed by ApplyProgress drew the whole scene twice in the same frame (#236).
        // The view follows the next stitch or branch from where the redrawn wound and vessels put it, so that step waits for them (RenderStateCore).
        public void ShowAction(HashSet<int> completed)
        {
            focusBeforeAction=closureFocusStitch;UpdateMasks();TakeProgress(completed);followInRedraw=true;try{RenderState();}finally{followInRedraw=false;}
            if(AuditActionsForTest)AuditAction();
        }
        bool followInRedraw;
        void TakeProgress(HashSet<int> completed)
        {
            bool wasRisen=SpleenRisesIntoOpening;var restedAt=AuditActionsForTest&&stage==6?OperativeSpleenPosition():default;done.Clear();done.UnionWith(completed);
            if(wasRisen||!SpleenRisesIntoOpening||stage!=6||home||SpleenSupported||SpleenRemoved)return;
            // The rise starts where the spleen rests, without a redraw in between that would put it there.
            if(AuditActionsForTest&&spleen.transform.position!=restedAt)throw new InvalidOperationException("The spleen did not rest in its bed when its rise began: "+(spleen.transform.position-restedAt).ToString("F6"));
            spleenRising=true;
        }
        // Anatomy view shows only intra-abdominal structures: CT organs, spleen/lesion, hilar vessels and their clamps/ties.
        // Everything else (skin, coat, drapes, wound layers, pad, bones, tray) is hidden until the view is turned off.
        readonly List<Renderer> isolated=new List<Renderer>();
        void ApplyAnatomyIsolation()
        {
            foreach(var r in isolated)if(r!=null)r.enabled=true;isolated.Clear();
            // The skin moved back while the full sheet was still hidden, so the sheet did not follow it.
            if(!anatomy||home||complete){procedureVisuals?.CatchUpFullDrape();return;}
            bones.SetActive(false);
            foreach(var r in GetComponentsInChildren<Renderer>(false))
            {
                if(!r.enabled||IntraAbdominal(r.transform))continue;
                r.enabled=false;isolated.Add(r);
            }
        }
        bool IntraAbdominal(Transform t)
        {
            if(t.IsChildOf(organs.transform)||t.IsChildOf(spleen.transform))return true;
            if(operativeHand!=null&&t.IsChildOf(operativeHand.transform)||supportHand!=null&&t.IsChildOf(supportHand.transform))return true;
            foreach(var v in vessels)if(t.IsChildOf(v.transform))return true;
            foreach(var g in clamps)if(g!=null&&t.IsChildOf(g.transform))return true;
            foreach(var g in ties)if(g!=null&&t.IsChildOf(g.transform))return true;
            return false;
        }
        internal (List<Vector3[]> meshes,Color[] pixels,FilterMode mode) SaveFaultVisualForTest()
        {
            var meshes=new List<Vector3[]>();var bridge=patientAsset!=null?patientAsset.GetComponent<PatientVisualBridge>():null;
            foreach(var filter in bridge!=null?bridge.SurfaceFilters():existing.PatientFilters())meshes.Add(filter.sharedMesh.vertices);
            return (meshes,movedWoundMask.GetPixels(),movedWoundMask.filterMode);
        }
        internal Action RenderFaultProbe;
        internal Action<string> RenderStageProbe;
        void RenderState()
        {
            try{RenderFaultProbe?.Invoke();long t3=System.Diagnostics.Stopwatch.GetTimestamp();RenderStateCore();Profile(3,t3);}
            catch(Exception){session?.MarkRenderFault();throw;}
        }
        SkinGape skinGape;bool gapeActive;
        // Gape preview (SkinGape): open from exploration to hemostasis; closure stages and the anatomy view show the closed skin.
        void ApplySkinGape()
        {
            bool active=skinGape!=null&&stage>=6&&stage<=10&&!home&&!anatomy;if(active==gapeActive)return;gapeActive=active;
            foreach(var material in movedWoundMaterials)if(material!=null&&material.HasProperty("_GapeAmount"))material.SetFloat("_GapeAmount",active?1:0);
            procedureVisuals.InvalidateWound();
        }
        // Kidney display (HILUM-CAPTURE-129/137, W_DCL_OPERATOR option b, 2026-11-20): the kidneys are retroperitoneal, so through the opened
        // abdomen with the parietal peritoneum intact they are not seen as a bare CT surface. During stages 6-10 their surface is not drawn
        // (Renderer.forceRenderingOff); the renderer stays enabled and the mesh, contact, pointer and organ data are unchanged.
        void ApplyKidneyDisplay()
        {
            bool hidden=stage>=6&&stage<=10&&!home&&!complete&&!anatomy;
            foreach(var filter in organDisplay.SelectedFilters("kidneys")){var r=filter.GetComponent<Renderer>();if(r!=null)r.forceRenderingOff=hidden;}
            var reference=referenceOrgans["kidneys"].GetComponent<Renderer>();if(reference!=null)reference.forceRenderingOff=hidden;
        }
        void RenderStateCore()
        {
            ApplySkinGape();ApplyKidneyDisplay();
            bool profileFrame=skinProfile&&SkinPullActive;long profileStart=profileFrame?System.Diagnostics.Stopwatch.GetTimestamp():0,closureEnd=profileStart,maskEnd=profileStart,visualEnd=profileStart;
            visibilityAudit?.Invalidate("RenderState");
            bool suturedBoundary=stage==13&&!home&&!anatomy;Vector3[] edgeLeft=null,edgeRight=null;Color[] edgePixels=null;Vector2 edgeRange=default;
            if(suturedBoundary&&SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                foreach(var material in movedWoundMaterials)if(!material.HasProperty("_NonuniformWound"))throw new InvalidOperationException("A skin material cannot represent nonuniform wound boundaries");
            float opening=stage<5?0:stage==5?1:stage<11?F("cut.retraction","ratio"):stage==11||stage==12?DeepOpening(stage):F("closure.skin_initial","ratio");
            if(home||!session.SkinSuture.free&&complete&&stage!=13)opening=0;
            // Retracted wound (stages 6-10): organs and the in-situ spleen show through the widened opening, not only the 1x cut.
            WoundOutline.Pull=StageRetraction>1?WoundOutline.Blades:Vector3.zero;Shader.SetGlobalVector("_WoundPull",WoundOutline.Pull);
            foreach(var windowMaterial in windowMaterials){var w=windowMaterial.GetVector("_Window");w.x=F("cut.half_width","m")*StageRetraction;windowMaterial.SetVector("_Window",w);}
            Vector2? skinMovedZ=null;
            if(skinClosure!=null)
            {
                skinClosure.SetBoundaryValidation(stage==13&&!home&&!anatomy?woundBoundarySamples:0);
                skinClosure.SetTool(session.SelectedTool);skinClosure.Apply(session.SkinSuture,session.CompletedInStage(13),stage==13&&!home&&!anatomy,stage==13?skinSutureProgress:0);
                if(stage==12&&!home&&!anatomy&&session.CompletedInStage(12)>=SurgerySession.Steps[12].count)skinClosure.PrewarmFirst();
                // Refresh once after release as well so the drapes return with the skin.
                bool pullingNow=SkinPullActive;
                // Stitches move the skin as well: the drape edges are clamped to it, so they follow every change of it, not only a pull by hand.
                if(pullingNow||drapeSupportWasPulling||!ReferenceEquals(drapeProjection,existing.PatientProjection)||drapeProjectionRevision!=(existing.PatientProjection?.ChangeRevision??-1))
                {
                    var region=existing.PatientProjection?.CapturedChanges;
                    bool full=!region.HasValue||region.Value.full||!ReferenceEquals(drapeProjection,existing.PatientProjection);
                    existing.PatientProjection?.GatherChangedBins();procedureVisuals.RefreshDrapeSupport(full,region.HasValue?region.Value.area:null,existing.PatientProjection!=null?(Func<float,float,bool>)existing.PatientProjection.CapturedBinChanged:null);
                    if(region?.area is Rect moved&&!full){float pad=F("projection.bin_size","m");skinMovedZ=new Vector2(moved.yMin-pad,moved.yMax+pad);}
                    drapeProjection=existing.PatientProjection;drapeProjectionRevision=drapeProjection?.ChangeRevision??-1;drapeProjection?.TakeChanges();
                }
                drapeSupportWasPulling=pullingNow;
                if(suturedBoundary)RenderStageProbe?.Invoke("after-skin");
                if(suturedBoundary&&!skinClosure.TryAcceptedBoundary(out edgeLeft,out edgeRight,out edgePixels,out edgeRange))throw new InvalidOperationException("No accepted skin wound boundary");
                bool deepLocal=(stage==11||stage==12)&&!home&&!anatomy,deepLevels=deepLocal||suturedBoundary;
                if(suturedBoundary)CollectDeepStitches(12,0,null); // the closed subcutis stays as stage 12 left it
                if(deepLocal)procedureVisuals.SetLocalClosure(deepLocalField??=DeepLocal,DeepClosureKey());else procedureVisuals.SetLocalClosure(null);
                ClosureTissueLook(stage>=11&&stage<=13&&!home&&!anatomy);
                procedureVisuals.SetLevelClosure(deepLevels?deepLevelField??=DeepLevelClosed:null);
                procedureVisuals.SetSutureEdges(edgeLeft,edgeRight);
                fatEdge=null;fasciaClosure.SetTool(session.SelectedTool);fasciaClosure.Apply(session.FascialSuture,session.CompletedInStage(11),(stage==11||stage==12)&&!home&&!anatomy,stage==11?skinSutureProgress:0);
                subcutisClosure.SetTool(session.SelectedTool);subcutisClosure.Apply(session.SubcutaneousSuture,session.CompletedInStage(12),(stage==12||stage==13)&&!home&&!anatomy,stage==12?skinSutureProgress:0);
                if(profileFrame)closureEnd=System.Diagnostics.Stopwatch.GetTimestamp();
                var values=new Color[closureMask.height];for(int i=0;i<values.Length;i++){float z=Mathf.Lerp(-F("cut.half_length","m"),F("cut.half_length","m"),(float)i/(values.Length-1));float width=stage==13&&!home&&!anatomy?skinClosure.Opening(z):deepLocal?DeepLocal(z):1;values[i]=new Color(width,0,0,1);}closureMask.SetPixels(values);closureMask.Apply(false);
                if(!deepLocal)procedureVisuals.SetLocalClosure(stage==13&&!home&&!anatomy?(Func<float,float>)skinClosure.Opening:null);
                if(profileFrame)maskEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            }
            skin.SetFloat("_Open",opening);skin.SetFloat("_Lining",!home&&!complete&&stage>=6&&stage<=11?1:0);skin.SetFloat("_Anatomy",anatomy&&!home&&!complete?1:0);
            skin.color=existing.Available?Color.white:stage>=3?C("skin.prepared_color"):C("skin.fallback");
            skin.SetFloat("_Prepared",1);
            SetCoverage("_Clip",2,true);
            SetCoverage("_Prep",3,!home&&stage>3);
            // The belly is open from stage 7; until the spleen is out at stage 10 more and more fluid and blood reaches the drape (N311).
            float soiled=home?0:Mathf.Clamp01((stage-6)/4f);if(drapeCloth!=null)drapeCloth.SetFloat("_Soil",soiled);
            skin.SetVector("_SkinBlood",new Vector4(soiled*F("blood.skin_film","ratio"),F("blood.skin_film_reach","m"),0,0));skin.SetColor("_SkinBloodTint",C("blood.skin_film_color"));
            skin.SetFloat("_DriedPrep",!home&&stage>3?F("prep.dried_stain","ratio"):0);
            foreach(var organ in referenceOrgans.Values)foreach(var r in organ.GetComponentsInChildren<Renderer>())r.sharedMaterial.SetFloat("_Anatomy",anatomy?1:0);
            procedureVisuals?.Apply(stage,!home&&(!complete||stage==13||session.SkinSuture.free),Interaction,incisionMask,session.CompletedInStage(6),opening,session.FullDrapeFirstSide);
            towelClamps?.Apply(stage==4&&!home,Interaction.Drapes,procedureVisuals.PacketAboveClamps);
            limbTies?.Apply(!UltrasoundFraming&&LimbTiesUncovered);
            Vector2 boundaryRange=default;bool movedBoundary;
            if(suturedBoundary)
            {
                if(movedWoundMask.height!=edgePixels.Length)throw new InvalidOperationException("Skin knot texture length mismatch");
                movedWoundMask.filterMode=FilterMode.Point;movedWoundMask.SetPixels(edgePixels);movedWoundMask.Apply(false);
                RenderStageProbe?.Invoke("after-texture");
                boundaryRange=new Vector2(edgeRange.x-skin.GetFloat("_FieldZ"),edgeRange.y-skin.GetFloat("_FieldZ"));movedBoundary=true;
            }
            else{movedWoundMask.filterMode=FilterMode.Bilinear;movedBoundary=(SkinPullActive||gapeActive)&&procedureVisuals.TryWoundBoundary(movedWoundMask,out boundaryRange);}
            if(SkinPullActive&&!movedBoundary)procedureVisuals.RestoreAnalyticWound(Interaction,opening);
            foreach(var material in movedWoundMaterials){material.SetFloat("_MovedWoundEnabled",movedBoundary?1:0);if(material.HasProperty("_NonuniformWound"))material.SetFloat("_NonuniformWound",suturedBoundary?1:0);if(movedBoundary)material.SetVector("_MovedWoundRange",new Vector4(boundaryRange.x,boundaryRange.y,movedWoundMask.height,0));}
            // The opening of this moment is known only now. Before the wound edges of stage 13 were set, thread beside the closed seam counted as lying in
            // the open wound and stayed above the skin (N85). A stitch of the skin also moves the skin over a row that was not drawn again.
            // While the pointer pulls, only the thread where the skin moved goes down: the whole row in every frame cost 1 to 3 ms, and once at the
            // release is too late, a row of the examination showed 0.4 mm through the skin on the way.
            long skinMoves=existing.PatientProjection?.ChangeRevision??-1;
            bool subcutisLaid=stage==13&&subcutisClosure!=null&&subcutisClosure.Relaid;
            if(stage==11||stage==12||subcutisLaid||stage==13&&subcutisClosure!=null&&skinMoves!=buriedAtSkinMove)
            {buriedAtSkinMove=skinMoves;fatEdge=null;fasciaClosure?.Bury();subcutisClosure?.Bury(stage==13&&!subcutisLaid&&session.PointerPressed?skinMovedZ:null);}

                // -surgeryWoundMaterialDump: once per stage, list the renderers over the wound and their skin-rim inputs (diagnostic).
                if(woundMaterialDumps<4&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryWoundMaterialDump")>=0)
                {
                    woundMaterialDumps++;var field=new Bounds(new Vector3(0,F("cut.surface_y","m"),existing.Available?existing.FieldZ:0),new Vector3(F("cut.half_width","m")*4,0.2f,F("cut.half_length","m")*2));var text=new System.Text.StringBuilder("DCL_WOUND_MATERIAL_DUMP stage="+stage+"\n");
                    foreach(var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))if(r.enabled&&r.gameObject.activeInHierarchy&&r.bounds.Intersects(field))foreach(var m in r.sharedMaterials)if(m!=null)
                        text.Append(r.name+" shader="+m.shader.name+(m.HasProperty("_RimWidth")?" rim="+m.GetFloat("_RimWidth")+" open="+m.GetFloat("_Open")+" cutFace="+m.GetFloat("_CutFace")+" moved="+m.GetFloat("_MovedWoundEnabled")+" nonuniform="+m.GetFloat("_NonuniformWound")+" range="+m.GetVector("_MovedWoundRange")+" incision="+(m.GetTexture("_IncisionMask")==incisionMask)+" closure="+(m.GetTexture("_ClosureMask")==closureMask):"")+"\n");
                    text.Append("depth(z=0)="+incisionMask.GetPixel(0,incisionMask.height/2).r+" localOpening(z=0)="+closureMask.GetPixel(0,closureMask.height/2).r+" limits="+skin.GetVector("_CutLimits")+"\n");
                    if(movedWoundMask!=null&&movedWoundMask.filterMode==FilterMode.Point&&WoundBoundaryResampler.TrySampleKnotTexture(movedWoundMask,skin.GetFloat("_FieldZ"),out var knotEdges))text.Append("knots(z=0) left="+knotEdges.x.ToString("R")+" right="+knotEdges.y.ToString("R")+"\n");
                    Debug.Log(text.ToString());
                }
            if(profileFrame)visualEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            existing.Apply(stage,done.Count,home,patientAsset!=null,SpleenRemoved);
            ApplyOrganVisibility();
            bones.SetActive(anatomy&&!home&&!complete);
            const float trayShade=.62f,trayGlint=.45f; // the lamp stands closer to the tray than to the pad (N248)
            bool removed=SpleenRemoved;specimenTray.SetActive(!home&&removed);
            spleen.GetComponent<Renderer>().sharedMaterial.color=removed?C("specimen.tint")*trayShade:SpleenSupported?C("specimen.tint"):Color.white; // flat under the lamp the dark organ read as light brick red (N106), and so it did on the pad (N221)
            spleen.GetComponent<Renderer>().sharedMaterial.SetVector("_GlintSwell",SpleenSupported?new Vector4(.1f,3,.8f,0):Vector4.zero); // the broad smooth face it shows on the pad mirrored only two or three lamps
            spleen.GetComponent<Renderer>().sharedMaterial.SetFloat("_GlintIntensity",F("spleen.glint_intensity","relative_intensity")*(removed?trayGlint:1)); // the uneven side it shows on the tray broke the lamps into white specks (N248)
            supportPad.SetActive(!home&&!complete&&stage>=7&&stage<=9&&!removed);
            if(padStain!=null)padStain.SetActive(SpleenSupported); // the pad is clean until the spleen lies on it (N220)
            foreach(var g in gauze)g.SetActive(!home&&!complete&&stage>=6&&stage<=10&&!anatomy);
            retractor.Apply(!home&&!complete&&stage>=6&&stage<=10&&!anatomy);
            spleen.SetActive(!home&&(stage>6||(stage==6&&done.Count>=2)||anatomy));
            if((!spleenPoseReturning&&!spleenAnchorBound||home||stage!=7||SpleenSupported||SpleenRemoved)&&!spleenSettling)ResetSpleenPose();
            if(SpleenSupported&&!supportSagPrepared){supportSagPrepared=true;supportStillLastFrame=false;spleenMotion.BeginSupportedRelaxation();}
            else if(!SpleenSupported&&supportSagPrepared){supportSagPrepared=false;supportStillLastFrame=false;spleenMotion.Reset();}
            spleen.GetComponent<Renderer>().sharedMaterial.SetFloat("_InSitu",!anatomy&&!SpleenSupported&&!SpleenRemoved?1:0);
            {long t0=System.Diagnostics.Stopwatch.GetTimestamp();UpdatePedicles();Profile(0,t0);}
            for(int i=0;i<drapes.Count;i++)drapes[i].SetActive(false);
            foreach(var g in sutures)Discard(g);sutures.Clear();
            foreach(var g in targets)Discard(g);targets.Clear();targetIds.Clear();
            if(!home&&!complete&&stage>=11&&done.Count<session.RequiredActions)
            {targets.Add(Shape("Start on left edge",PrimitiveType.Sphere,SuturePoint(done.Count,false),Vector3.one*F("target.start_diameter","m"),targetMat));targets.Add(Shape("Release on opposite edge",PrimitiveType.Sphere,SuturePoint(done.Count,true),Vector3.one*F("target.end_diameter","m"),doneMat));}
            else if(!home&&!complete&&!session.IsChecklistStage&&stage!=3&&stage!=5)for(int i=0;i<session.RequiredActions;i++)
            {if((stage==8||stage==9||stage==6||stage==4)&&i!=NextHilar)continue;var pos=TargetPosition(i);pos.z+=existing.Available?existing.FieldZ:0;var g=Shape("Action target "+i,PrimitiveType.Sphere,pos,Vector3.one*F("target.diameter","m"),done.Contains(i)?doneMat:targetMat);targets.Add(g);targetIds.Add(i);}
            foreach(var target in targets){target.SetActive(session.ShowGuides);target.GetComponent<Renderer>().enabled=false;}
            {long t1=System.Diagnostics.Stopwatch.GetTimestamp();UpdateVascularControls();Profile(1,t1);}if(home||complete)HideInstrument();else operativeHand?.Select(session.SelectedTool,stage==8&&NextHilar%HilarBranch.ControlSubsteps==(int)HilarSubstep.Clamp);
            if(patientAsset!=null){var b=patientAsset.GetComponent<PatientVisualBridge>();if(b!=null){b.Apply(stage,done.Count,session.RequiredActions,home,anatomy,complete);b.ApplySurface(skin);b.ApplyMask(incisionMask,prepMask);}}
            if(toolAsset!=null){var b=toolAsset.GetComponent<InstrumentVisualBridge>();if(b!=null)b.Select(session.SelectedTool);}
            ApplyAnatomyIsolation();
            if(followInRedraw){followInRedraw=false;FollowClosureStitch();}
            UpdateCamera();
            if(profileFrame){double unit=1000.0/System.Diagnostics.Stopwatch.Frequency;Debug.Log("DCL_SKIN_RENDER_PROFILE closureMs="+((closureEnd-profileStart)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" maskMs="+((maskEnd-closureEnd)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" visualMs="+((visualEnd-maskEnd)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" otherMs="+((System.Diagnostics.Stopwatch.GetTimestamp()-visualEnd)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));}
            if(!spleenDiagnosticRequested&&stage==7&&SpleenSupported&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySpleenDiagnostic")>=0)
            {spleenDiagnosticRequested=true;StartCoroutine(LogSupportedSpleen());}
        }
        System.Collections.IEnumerator LogSupportedSpleen()
        {
            yield return new WaitForEndOfFrame();
            var renderer=spleen.GetComponent<Renderer>();var mesh=spleen.GetComponent<MeshFilter>().sharedMesh;
            var pad=supportPad.GetComponent<Renderer>();var bounds=renderer.bounds;
            int belowCloth=0,belowPatient=0;float minCloth=float.PositiveInfinity,maxCloth=float.NegativeInfinity,minPatient=float.PositiveInfinity;
            foreach(var vertex in mesh.vertices)
            {
                var p=spleen.transform.TransformPoint(vertex);float clothY=procedureVisuals.ClothHeight(p.x,p.z-(existing.Available?existing.FieldZ:0));float patientY=existing.PatientHeight(p.x,p.z);
                float clothDelta=p.y-clothY;minCloth=Mathf.Min(minCloth,clothDelta);maxCloth=Mathf.Max(maxCloth,clothDelta);if(clothDelta<0)belowCloth++;
                if(float.IsFinite(patientY)){float patientDelta=p.y-patientY;minPatient=Mathf.Min(minPatient,patientDelta);if(patientDelta<0)belowPatient++;}
            }
            var ray=new Ray(cameraView.transform.position,(bounds.center-cameraView.transform.position).normalized);bool clothHit=procedureVisuals.TryClothPoint(ray,out var hit);
            Debug.Log("DCL_SPLEEN_CLEARANCE vertices="+mesh.vertexCount+" belowCloth="+belowCloth+" minCloth="+minCloth.ToString("R")+" maxCloth="+maxCloth.ToString("R")+" belowPatient="+belowPatient+" minPatient="+minPatient.ToString("R")+" centreDistance="+Vector3.Distance(ray.origin,bounds.center).ToString("R")+" clothHit="+clothHit+" clothHitDistance="+(clothHit?Vector3.Distance(ray.origin,hit).ToString("R"):"none"));
            Debug.Log("DCL_SPLEEN_DIAGNOSTIC stage="+stage+" supported="+SpleenSupported+" active="+spleen.activeInHierarchy+" enabled="+renderer.enabled+" visible="+renderer.isVisible+" parent="+spleen.transform.parent.name+" mesh="+mesh.name+" localBounds="+mesh.bounds+" worldBounds="+bounds+" position="+spleen.transform.position.ToString("R")+" rotation="+spleen.transform.rotation.ToString("R")+" inSitu="+renderer.sharedMaterial.GetFloat("_InSitu")+" shader="+renderer.sharedMaterial.shader.name+" camera="+cameraView.transform.position.ToString("R")+" cameraRotation="+cameraView.transform.rotation.ToString("R")+" viewport="+cameraView.WorldToViewportPoint(bounds.center).ToString("R")+" inFrustum="+GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cameraView),bounds)+" supportPosition="+supportSurface.position.ToString("R")+" supportRotation="+supportSurface.rotation.ToString("R")+" padActive="+supportPad.activeInHierarchy+" padBounds="+pad.bounds);
            for(int i=0;i<vessels.Count;i++)foreach(var part in new[]{vessels[i],distalVessels[i]})
            {
                int below=0,hidden=0;float minimum=float.PositiveInfinity;var vertices=part.GetComponent<MeshFilter>().sharedMesh.vertices;
                foreach(var vertex in vertices)
                {
                    var point=part.transform.TransformPoint(vertex);float relativeZ=point.z-(existing.Available?existing.FieldZ:0);
                    if(Mathf.Abs(point.x)>F("drape.aperture_x","m")||Mathf.Abs(relativeZ)>F("drape.aperture_z","m"))
                    {float delta=point.y-(PedicleSupportHeight(point)-F("pedicle.width","m"));minimum=Mathf.Min(minimum,delta);if(delta<0)below++;}
                    var view=new Ray(cameraView.transform.position,(point-cameraView.transform.position).normalized);float distance=Vector3.Distance(view.origin,point);
                    if((procedureVisuals.TryClothPoint(view,out var cloth)&&Vector3.Distance(view.origin,cloth)<distance)||(supportPadCollider.Raycast(view,out var padHit,distance)))hidden++;
                }
                Debug.Log("DCL_PEDICLE_DIAGNOSTIC branch="+i+" part="+part.name+" vertices="+vertices.Length+" belowSurface="+below+" minimum="+minimum.ToString("R")+" cameraOccluded="+hidden);
            }
        }
        Vector3 TargetPosition(int i)
        {
            if(stage==4){var p=i==session.DrapeNames.Length-1?new Vector3(0,F("drape.top_y","m"),0):SurgerySession.IsClampAction(i)?ClampStaging(i-4):new[]{V("drape.target_left","m"),V("drape.target_right","m"),V("drape.target_cranial","m"),V("drape.target_caudal","m")}[i];p.y=procedureVisuals.ClothHeight(p.x,p.z);return p;}
            if(stage==7)
            {var point=i==0?spleen.transform.position+spleen.transform.up*((F("spleen.thickness","m")+F("target.diameter","m"))/2):SupportedSpleenPosition;
             if(i==1&&SpleenSupported)point+=supportSurface.rotation*(Vector3.forward*(F("spleen.scale.z","m")/2)+Vector3.up*((F("spleen.thickness","m")+F("target.diameter","m"))/2));
             if((i==0&&!SpleenSupported||i==1&&SpleenSupported)&&FindSpleenGuide(point,out var surface))point=surface;
             point.z-=existing.Available?existing.FieldZ:0;return point;}
            if(stage==8||stage==9)
            {
                int branch=stage==8?i/HilarBranch.ControlSubsteps:i/HilarBranch.DivisionSubsteps,substep=i%HilarBranch.ControlSubsteps;
                // Ligature passes and ties sit at the first or second patient-side loop; the division marker at HilarDivisionFraction; other substeps act at the hilum.
                int loop=stage!=8?0:substep>=(int)HilarSubstep.PassSecond?2:substep>=(int)HilarSubstep.PassFirst?1:0;
                Vector3 point;if(stage==9&&i%2==0&&HilarBranchReady(branch))VesselFrameAt(branch,HilarDivisionFraction(branch),out point,out _);else point=stage==9&&i%2==1?PatientSidePoint(branch,0,out _):loop>0?PatientSidePoint(branch,F("ligation.loop_spacing","m")*loop,out _):vesselPaths[branch][vesselPaths[branch].Length-1];
                point.y+=F("target.diameter","m");point.z-=existing.Available?existing.FieldZ:0;return point;
            }
            if(stage==6&&i==2){var point=OperativeSpleenPosition()+Vector3.up*(F("spleen.thickness","m")/2+F("spleen.lesion_bulge","m"));if(FindSpleenGuide(point,out var surface))point=surface;point.z-=existing.Available?existing.FieldZ:0;return point;}
            if(stage==6)
            {
                var preferred=new Vector3(0,F("gesture.plane_position.y","m"),Mathf.Lerp(F("target.z_start","m"),F("target.z_end","m"),(float)i/2));
                var world=preferred;world.z+=existing.Available?existing.FieldZ:0;
                if(i<2&&TryExplorationGuide(i,world,out var visible)){visible.z-=existing.Available?existing.FieldZ:0;return visible;}return preferred;
            }
            if(stage==2)return new Vector3(i%2==0?F("clip.left_x","m"):F("clip.right_x","m"),F("clip.target_y","m"),F("clip.target_z_start","m")+(i/2)*F("clip.target_z_step","m"));
            if(stage==3){float angle=i*Mathf.PI*F("prep.target_angle","pi_ratio");return new Vector3(Mathf.Sin(angle)*i*F("prep.target_x_step","m"),F("prep.target_y","m"),Mathf.Cos(angle)*i*F("prep.target_z_step","m"));}
            return new Vector3(0,F("target.surface_y","m"),Mathf.Lerp(F("target.z_start","m"),F("target.z_end","m"),session.RequiredActions==1?0.5f:(float)i/(session.RequiredActions-1)));
        }
        // The CT window hides the guides and lies over the organ, so a search under it finds nothing. The next step after it closes looks again.
        bool GuidesUnderReview(){if(!session.IsReviewOpen)return false;guideFingerprintValid=false;return true;}
        void UpdateSpleenTarget(){if(GuidesUnderReview())return;if(stage==6||stage==7)for(int i=0;i<targets.Count;i++)if(targets[i]!=null&&(stage==6&&targetIds[i]==2||stage==7&&(targetIds[i]==0&&!SpleenSupported||targetIds[i]==1&&SpleenSupported)))targets[i].transform.position=TargetWorldPoint(targetIds[i]);}
        // The guide search (brute-force occlusion rays over the drapes and veils) costs about 5 ms; skip it while nothing it reads has changed.
        // -surgeryGuideSkipAudit recomputes on every skipped frame and logs any target that would have moved.
        static readonly bool GuideSkipAudit=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryGuideSkipAudit")>=0;
        ulong lastGuideFingerprint;bool guideFingerprintValid;int guideSkips,guideUpdates,guideMismatches;float nextGuideAuditLog;
        void UpdateGuideTargetsIfChanged(bool exploration,bool spleenTarget)
        {
            if(GuidesUnderReview())return;
            // Only the lists of the targets updated here: one left half searched at an earlier stage is never finished, and kept every later step searching.
            bool searching=exploration&&Array.Exists(explorationGuidePending,x=>x!=null)||spleenTarget&&SpleenGuideSearching;
            ulong fingerprint=GuideTargetFingerprint(exploration,spleenTarget);
            if(!searching&&guideFingerprintValid&&fingerprint==lastGuideFingerprint)
            {
                guideSkips++;
                if(GuideSkipAudit)
                {
                    var before=new Vector3[targets.Count];for(int i=0;i<targets.Count;i++)before[i]=targets[i]!=null?targets[i].transform.position:default;
                    if(exploration)UpdateExplorationTarget();if(spleenTarget)UpdateSpleenTarget();
                    for(int i=0;i<targets.Count;i++)if(targets[i]!=null&&targets[i].transform.position!=before[i]){guideMismatches++;Debug.LogWarning("DCL_GUIDE_SKIP_MISMATCH frame="+Time.frameCount+" stage="+stage+" target="+targetIds[i]+" moved="+(targets[i].transform.position-before[i]).magnitude.ToString("R"));}
                }
            }
            else
            {
                guideUpdates++;if(exploration)UpdateExplorationTarget();if(spleenTarget)UpdateSpleenTarget();
                lastGuideFingerprint=GuideTargetFingerprint(exploration,spleenTarget);guideFingerprintValid=true;
            }
            if(GuideSkipAudit&&Time.realtimeSinceStartup>=nextGuideAuditLog){nextGuideAuditLog=Time.realtimeSinceStartup+5;Debug.Log("DCL_GUIDE_SKIP_AUDIT skipped="+guideSkips+" updated="+guideUpdates+" mismatches="+guideMismatches);}
        }
        ulong GuideTargetFingerprint(bool exploration,bool spleenTarget)
        {
            ulong h=14695981039346656037UL;
            void Mix(ulong v){h^=v;h*=1099511628211UL;h^=h>>29;}
            void Float(float f)=>Mix((ulong)BitConverter.SingleToInt32Bits(f));
            ulong Id(object o)=>(ulong)(uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
            void Matrix(Matrix4x4 m){for(int i=0;i<16;i++)Float(m[i]);}
            void Filter(MeshFilter f)
            {
                if(f==null){Mix(0);return;}var r=f.GetComponent<Renderer>();Mix(Id(f));Mix(f.gameObject.activeInHierarchy&&r!=null&&r.enabled?1UL:2UL);Matrix(f.transform.localToWorldMatrix);
                if(r!=null&&r.sharedMaterial!=null){Mix(Id(r.sharedMaterial));foreach(var name in new[]{"_InSitu","_FieldZ"})if(r.sharedMaterial.HasProperty(name))Float(r.sharedMaterial.GetFloat(name));if(r.sharedMaterial.HasProperty("_Window")){var w=r.sharedMaterial.GetVector("_Window");Float(w.x);Float(w.y);Float(w.z);Float(w.w);}}
                if(f.sharedMesh!=null){Mix(Id(f.sharedMesh));Mix(DCL.Surgery.Kernels.ContentHashKernel.MeshVertices(f.sharedMesh));}
            }
            Mix((ulong)stage);Mix(exploration?1UL:0);Mix(spleenTarget?1UL:0);Mix(SpleenSupported?1UL:0);foreach(int d in done)Mix((ulong)(d+1));
            Mix((ulong)Screen.width);Mix((ulong)Screen.height);Matrix(cameraView.worldToCameraMatrix);Matrix(cameraView.projectionMatrix);
            Mix(existing!=null&&existing.Available?1UL:0);if(existing!=null){Float(existing.FieldZ);Mix((ulong)(existing.PatientProjection?.ChangeRevision??-1));}
            foreach(var mask in new Texture2D[]{incisionMask,closureMask,movedWoundMask})Mix(mask!=null?(ulong)mask.updateCount:0);
            if(skin!=null){foreach(var name in new[]{"_FieldZ","_Open","_MovedWoundEnabled"})if(skin.HasProperty(name))Float(skin.GetFloat(name));foreach(var name in new[]{"_CutLimits","_MovedWoundRange"})if(skin.HasProperty(name)){var v=skin.GetVector(name);Float(v.x);Float(v.y);Float(v.z);Float(v.w);}}
            Mix(supportPad!=null&&supportPad.activeInHierarchy?1UL:0);if(supportPad!=null)Matrix(supportPad.transform.localToWorldMatrix);
            for(int t=0;t<2;t++){Filter(procedureVisuals.ExplorationFilter(t));Filter(procedureVisuals.RenderedExplorationFilter(t));}
            foreach(var f in procedureVisuals.DrapeOccluders())Filter(f);
            if(spleen!=null){Filter(spleen.GetComponent<MeshFilter>());Matrix(spleen.transform.localToWorldMatrix);}
            for(int i=0;i<targets.Count;i++)if(targets[i]!=null){var screen=cameraView.WorldToScreenPoint(targets[i].transform.position);Mix(SurgeryUI.PointerOverUI(screen)?1UL:0);}
            return h;
        }
        void UpdateExplorationTarget(){if(GuidesUnderReview())return;for(int i=0;i<targets.Count;i++)if(targets[i]!=null&&targetIds[i]<2)targets[i].transform.position=TargetWorldPoint(targetIds[i]);}
        public Vector2 TargetScreenPoint(int index)=>cameraView.WorldToScreenPoint(TargetWorldPoint(index));
        internal Vector3 TargetWorldPointForTest(int index)=>TargetWorldPoint(index);
        internal int RetractorSightsForTest{get;private set;}
        // Each press on a target in the stages with the retractor: the target must be in sight.
        internal void AuditRetractorSight(Vector2 screen)
        {
            if(stage<6||stage>10||home||anatomy||!TryTarget(screen,out int index))return;RetractorSightsForTest++;
            if(retractor.Hides(cameraView.transform.position,TargetWorldPoint(index)))throw new InvalidOperationException("The retractor hides target "+index+" of stage "+stage);
        }
        Vector3 TargetWorldPoint(int index){var point=TargetPosition(index);point.z+=existing.Available?existing.FieldZ:0;return point;}
        public bool TryTarget(Vector2 mouse,out int index,bool includeCompleted=false)
        {index=-1;if(stage>=11||session.IsChecklistStage)return false;float best=F("target.acquire_radius","px");for(int i=0;i<targets.Count;i++){int action=targetIds[i];if(!includeCompleted&&done.Contains(action))continue;if(stage==6&&action<2){targets[i].transform.position=TargetWorldPoint(action);if(explorationGuideTriangles[action]<0)continue;}var p=cameraView.WorldToScreenPoint(targets[i].transform.position);float d=Vector2.Distance(mouse,p);if(p.z>0&&d<best){index=action;best=d;}}return index>=0;}
        void SetCoverage(string prefix,int sourceStage,bool ideal)
        {
            Vector4 first=Vector4.zero,last=Vector4.zero;
            for(int i=0;i<6;i++){float value=ideal||(!home&&stage>=sourceStage&&session.CompletedInStage(sourceStage)>0&&session.ActionInStage(sourceStage,i))?1:0;if(i<4)first[i]=value;else last[i-4]=value;}
            skin.SetVector(prefix+"A",first);skin.SetVector(prefix+"B",last);
        }
        bool PointerOnPlane(Vector2 screen,out Vector3 point)
        {var ray=cameraView.ScreenPointToRay(screen);if(stage==4)return procedureVisuals.TryClothPoint(ray,out point);var origin=stage==7?(SpleenSupported?SupportedSpleenPosition:OperativeSpleenPosition()):V("gesture.plane_position","m");var plane=new Plane(Vector3.up,origin);if(plane.Raycast(ray,out float distance)){point=ray.GetPoint(distance);if(stage>=3&&stage<=5)for(int i=0;i<(int)F("projection.ray_iterations","count");i++){float y=stage==4?procedureVisuals.ClothHeight(point.x,point.z-(existing.Available?existing.FieldZ:0)):existing.PatientHeight(point.x,point.z);if(!float.IsFinite(y))break;var surface=new Plane(Vector3.up,new Vector3(0,y,0));if(!surface.Raycast(ray,out distance))break;point=ray.GetPoint(distance);}
                // The vertical height iteration diverges on steep skin (the Pharaoh keel, issue #178); there the patient mesh ray gives the point. Converged points are unchanged.
                if(stage>=3&&stage<=5&&existing?.PatientProjection!=null){float h=existing.PatientHeight(point.x,point.z);if(!(Mathf.Abs(h-point.y)<=F("needle.float_tolerance","m"))&&existing.PatientProjection.TryRaycast(ray,F("needle.float_tolerance","m"),out var hit))point=hit.Point;}
                return true;}point=default;return false;}
        // Check later visible outer-skin intersections when the first is clipped by the wound.
        bool TrySkinOcclusion(Vector2 screen,float targetDistance,out bool blocked)
        {
            blocked=false;if(!float.IsFinite(targetDistance)||targetDistance<=0||!PointerOnSkin(screen,out var first))return false;
            var limits=skin.GetVector("_CutLimits");float field=skin.GetFloat("_FieldZ"),open=skin.GetFloat("_Open");var range=skin.GetVector("_MovedWoundRange");bool moved=skin.GetFloat("_MovedWoundEnabled")>0.5f;
            if(!TrySkinPointClipped(first,field,open,limits,incisionMask,closureMask,movedWoundMask,range,moved,out bool clipped))return false;
            var ray=cameraView.ScreenPointToRay(screen);if(!clipped){blocked=Vector3.Distance(ray.origin,first)<targetDistance;return true;}
            if(existing?.PatientProjection==null)return false;bool unknown=false;
            bool found=existing.PatientProjection.TryRaycastFiltered(ray,F("needle.float_tolerance","m"),p=>{if(Vector3.Distance(ray.origin,p)>=targetDistance)return false;if(!TrySkinPointClipped(p,field,open,limits,incisionMask,closureMask,movedWoundMask,range,moved,out bool hidden)){unknown=true;return false;}return !hidden;},out _);
            blocked=found;return !unknown;
        }
        internal bool PointerTouchesSkin(Vector2 screen)=>PointerOnSkin(screen,out _);
        // The prep ellipse stands for the clipped area; field points beyond it are treated as haired skin.
        // Rays aimed at the skin along the midline prep line, where triangles share edges, that pass through it. views: camera positions tried.
        internal int SkinRayLeaks(int views,out int rays)
        {
            int leaks=0;rays=0;float tolerance=F("needle.float_tolerance","m");
            foreach(var q in Interaction.Prep[0].Points)
            {
                if(Mathf.Abs(q.x)>tolerance)continue;float z=q.y+existing.FieldZ;var target=new Vector3(q.x,existing.PatientHeight(q.x,z),z);
                for(int i=0;i<views;i++)
                {
                    var origin=cameraView.transform.position+new Vector3(0,0.01f*i,0.007f*i);rays++;
                    if(!existing.PatientProjection.TryRaycast(new Ray(origin,(target-origin).normalized),tolerance,out var hit)||Vector3.Distance(origin,hit.Point)>Vector3.Distance(origin,target)+1e-4f)leaks++;
                }
            }
            return leaks;
        }
        internal bool PrepOutsideClipped(Vector2 screen)=>PointerInField(screen)&&OutsideClipped(ScreenFieldPoint(screen),Interaction.PrepExtent,F("sweep.hair_contact_ratio","ratio"));
        internal static bool OutsideClipped(Vector3 field,Vector2 extent,float ratio)=>new Vector2(field.x/extent.x,field.z/extent.y).magnitude>ratio;
        bool PointerOnSkin(Vector2 screen,out Vector3 point)
        {
            var ray=cameraView.ScreenPointToRay(screen);
            bool SurfaceRay(out Vector3 result)
            {
                result=default;if(existing?.PatientProjection==null||!existing.PatientProjection.TryRaycast(ray,F("needle.float_tolerance","m"),out var hit))return false;result=hit.Point;return true;
            }
            if(SurfaceRay(out point))return true;
            if(!PointerOnPlane(screen,out point))return false;
            for(int i=0;i<(int)F("projection.ray_iterations","count");i++)
            {float height=existing.PatientHeight(point.x,point.z);if(!float.IsFinite(height)||!new Plane(Vector3.up,new Vector3(0,height,0)).Raycast(ray,out float distance))return false;point=ray.GetPoint(distance);}
            float finalHeight=existing.PatientHeight(point.x,point.z);if(!float.IsFinite(finalHeight))return false;point.y=finalHeight;
            return Vector2.Distance(screen,cameraView.WorldToScreenPoint(point))<=F("camera.axis_tolerance","px");
        }
        public bool PointerInField(Vector2 screen)
        {if(!PointerOnPlane(screen,out var point))return false;point.z-=existing.Available?existing.FieldZ:0;
            // Drapes are pulled outwards, past the prepared field: their limit is the full drape.
            return Mathf.Abs(point.x)<=F(stage==4?"drape.central_half_x":"field.half_x","m")&&Mathf.Abs(point.z)<=F(stage==4?"drape.central_half_z":"field.half_z","m");
        }
        public bool InStrokeZone(Vector2 screen,int index)
        {if(!PointerOnPlane(screen,out var point))return false;var target=TargetWorldPoint(index);target.y=point.y;return Vector3.Distance(point,target)<F("stroke.zone_radius","m");}
        public bool TryStrokeZone(Vector2 screen,out int index,bool includeCompleted=false)
        {
            index=-1;if(!PointerOnPlane(screen,out var point))return false;
            float best=F("stroke.zone_radius","m");
            for(int i=0;i<session.RequiredActions;i++){if(!includeCompleted&&done.Contains(i))continue;var target=TargetPosition(i);target.z+=existing.Available?existing.FieldZ:0;target.y=point.y;float distance=Vector3.Distance(point,target);if(distance<best){best=distance;index=i;}}
            return index>=0;
        }
        Material[] woundTissues;bool seamClosed;
        // Closure stages only (#225, user decision 2026-12-22): blood-stained wet fat, the closed fascia as the stage-12 floor, a thin blood line on the skin seam.
        void ClosureTissueLook(bool on)
        {
            Material skinEdge=woundTissues[0],fat=woundTissues[1],fascia=woundTissues[2];
            // Blood on the cut wall grows while the fascia is sutured (stage 11): little after the incision, wet and orange-red at closure, with no jump between stages.
            float wet=!on?0:stage==11?Mathf.Clamp01((float)session.CompletedInStage(11)/SurgerySession.Steps[11].count):1,film=Mathf.Lerp(F("layer.film_open","ratio"),F("layer.film_closure","ratio"),wet);Color filmColor=C("layer.film_color");
            fat.SetFloat("_Blood",F("closure.fat_blood","ratio")*wet);fat.SetFloat("_BloodLeast",F("closure.fat_blood_least","ratio"));fat.SetColor("_BloodColor",C("closure.fat_blood_color"));fat.SetFloat("_Glossiness",Mathf.Lerp(F("layer.fat_smoothness","ratio"),F("closure.fat_smoothness","ratio"),wet));
            // The line appears as the skin edges meet. Before that the open cut face darkens with the wall under it: in the colour of the film alone it stood
            // over the dark wall as a fluorescent orange line (N711).
            float seam=on&&stage==13?(float)session.CompletedInStage(13)/SurgerySession.Steps[13].count:0;
            skinEdge.SetColor("_DermisColor",Color.Lerp(Color.Lerp(C("layer.dermis_color"),filmColor,film),C("closure.skin_blood_color"),Mathf.Max(seam,0.5f*wet)));
            // Drawn shut only when every stitch is tied, went through both edges and was pulled home, so a missing or loose stitch keeps its gap in view.
            bool closed=on&&stage==13&&session.CompletedInStage(13)>=SurgerySession.Steps[13].count&&skinClosure.EdgesHeld();
            foreach(var m in movedWoundMaterials)m.SetFloat("_SeamClosed",closed?1:0);
            if(closed&&!seamClosed)Debug.Log("DCL_SKIN_SEAM_CLOSED widestSolvedGapMm="+(skinClosure.WidestGap()*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
            seamClosed=closed;
            bool sewn=on&&stage>=12;float floor=!on?0:sewn?1:wet;procedureVisuals.FasciaFloor=on?F("closure.fascia_floor_half","m"):0;procedureVisuals.FasciaFloorGrows=stage==11;procedureVisuals.FatSlopeOpening=F("closure.subcutis_initial","ratio");
            Color muscle=C("layer.muscle_color"),fascial=Color.Lerp(C("layer.fascia_color"),C("closure.fascia_color"),floor),fatty=Color.Lerp(C("layer.fat_color"),C("closure.fat_blood_color"),F("closure.fat_blood","ratio")*(1+F("closure.fat_blood_least","ratio"))/2*wet);
            float mix=F("layer.edge_mix","ratio"),strength=F("layer.muscle_streaks","ratio"),lineaHeight=F("layer.linea_height","ratio"),muscleEnd=F("layer.muscle_end","ratio");
            // Wall from the fat down: thin, broken pale linea alba, blood-stained rectus muscle (it runs on into the lowest wall), peritoneum. The closed fascia of stages 12 and 13 is a sutured floor and shows neither.
            void Mix(Material m,Color above,Color below,float edge,float linea,Vector4 band){m.EnableKeyword("DCL_WALL_MIX");m.SetFloat("_EdgeMix",mix*edge);m.SetColor("_AboveColor",above);m.SetColor("_BelowColor",below);m.SetFloat("_Linea",linea);m.SetColor("_LineaColor",C("layer.linea_color"));m.SetFloat("_Muscle",band.y>band.x?strength:0);m.SetVector("_MuscleBand",band);m.SetColor("_MuscleColor",muscle);}
            Mix(fat,skinEdge.GetColor("_DermisColor"),Color.Lerp(C("layer.linea_color"),fascial,floor),0.65f,0,Vector4.zero);
            Mix(fascia,fatty,sewn?C("layer.peritoneum_color"):Color.Lerp(muscle,fascial,floor),1,lineaHeight*(1-floor),sewn?Vector4.zero:new Vector4(lineaHeight,2,0,0));
            Mix(woundTissues[3],Color.Lerp(muscle,fascial,floor),C("layer.peritoneum_color"),1,0,sewn?Vector4.zero:new Vector4(-1,muscleEnd,0,0));
            // One blood film over every layer of the open wall, so that they read as one wet surface; the sutured fascia floor has its own blood.
            float gap=!on?0:stage==12?Mathf.Lerp(.75f,1,(float)session.CompletedInStage(12)/SurgerySession.Steps[12].count):stage==13?1:0;
            foreach(var m in new[]{fat,fascia,woundTissues[3]}){m.SetFloat("_Gap",gap);m.SetColor("_GapColor",C("closure.gap_color"));}
            foreach(var m in new[]{fat,fascia,woundTissues[3]}){m.SetFloat("_Film",m!=fat?film*(1-floor):film);m.SetColor("_FilmColor",filmColor);}
            fascia.SetFloat("_Glossiness",Mathf.Lerp(F("layer.fascia_smoothness","ratio"),F("closure.fascia_smoothness","ratio"),floor));
            fascia.color=fascial;fascia.SetFloat("_Blood",F("closure.fascia_blood","ratio")*floor);fascia.SetColor("_BloodColor",C("closure.fascia_blood_color"));fascia.SetFloat("_SeamWidth",F("closure.fascia_seam_width","m")*floor);
        }
        float DeepOpening(int layer)=>DeepOpeningWithBite(layer,null);
        float DeepOpeningWithBite(int layer,FreeSutureBite activeBite)
        {
            var state=layer==11?session.FascialSuture:session.SubcutaneousSuture;
            float active=stage==layer&&session.CompletedInStage(layer)<SurgerySession.Steps[layer].count&&state.phase>=SuturePhase.Approximate?(state.phase==SuturePhase.Approximate?(activeBite!=null?activeBite.approximation:skinSutureProgress):1):0;
            int completed=session.CompletedInStage(layer),count=SurgerySession.Steps[layer].count;float start=F("suture.z_start","m"),end=F("suture.z_end","m");
            // Another layer than the one being sutured keeps the uniform state (it is finished or not begun); the local field belongs to the current stage only.
            if(layer!=stage){float fraction=(float)completed/count;return layer==11?1-F("closure.fascia_reduction","ratio")*fraction:F("closure.subcutis_initial","ratio")-F("closure.subcutis_reduction","ratio")*fraction;}
            // A hypothetical bite (gap query) must not rewrite the field the wound is drawn with.
            if(activeBite!=null)return layer==11?1:F("closure.subcutis_initial","ratio");
            CollectDeepStitches(layer,active,activeBite);
            float initial=layer==11?1:F("closure.subcutis_initial","ratio"),final=layer==11?1-F("closure.fascia_reduction","ratio"):F("closure.subcutis_initial","ratio")-F("closure.subcutis_reduction","ratio");
            deepResidual=final/initial;return initial;
        }
        void CollectDeepStitches(int layer,float active,FreeSutureBite activeBite)
        {
            var state=layer==11?session.FascialSuture:session.SubcutaneousSuture;int completed=session.CompletedInStage(layer),count=SurgerySession.Steps[layer].count;float start=F("suture.z_start","m"),end=F("suture.z_end","m");
            deepSpacing=(end-start)/(count-1);deepStart=start;deepEnd=end;deepStitches.Clear();
            for(int i=0;i<completed;i++)
            {
                if(!state.free){deepStitches.Add((Mathf.Lerp(start,end,(float)i/(count-1)),1));continue;}
                var b=state.Bite(i);if(b!=null&&b.emerged&&b.ActualAcross)deepStitches.Add((DeepBiteZ(b),b.approximation));
            }
            if(active>0)
            {
                if(!state.free)deepStitches.Add((Mathf.Lerp(start,end,(float)completed/(count-1)),active));
                else{var current=activeBite??state.Bite(completed);if(current!=null&&current.emerged&&current.ActualAcross)deepStitches.Add((DeepBiteZ(current),state.phase==SuturePhase.Approximate?active:current.approximation));}
            }
        }
        // Deep layers close around each tied stitch, not uniformly: each stitch closes a hat one stitch spacing wide (neighbouring hats sum to one,
        // so the tissue between two tied stitches is closed and a gap stays open beside an untied one); an end stitch also closes toward the incision tip.
        // With every stitch tied the field equals the former uniform end state (the layer's registry reduction).
        Func<float,float> deepLocalField;Func<float,int,float> deepLevelField;readonly List<(float z,float amount)> deepStitches=new List<(float z,float amount)>();float deepSpacing=1,deepStart,deepEnd,deepResidual=1;
        float DeepBiteZ(FreeSutureBite b)=>(b.entry.z+b.exit.z)/2-(existing.Available?existing.FieldZ:0);
        float DeepClosed(float z)
        {
            float closed=0;
            foreach(var (sz,amount) in deepStitches)
            {
                bool towardTip=z<sz&&sz-deepStart<deepSpacing/2||z>sz&&deepEnd-sz<deepSpacing/2;
                closed+=amount*(towardTip?1:Mathf.Max(0,1-Mathf.Abs(z-sz)/deepSpacing));
            }
            return Mathf.Clamp01(closed);
        }
        // The overlying levels narrow toward the layer's registry end state; the sutured level and everything below it meet edge to edge.
        float DeepLocal(float z)=>1-(1-deepResidual)*DeepClosed(z);
        float DeepLevelClosed(float z,int level)=>stage>=12&&level>=2?1:level>=(stage==11?2:1)?DeepClosed(z):0;
        // Exact key: every stitch position and amount, round-trip formatted, so two different stitch states never share a key.
        string DeepClosureKey(){var key=new System.Text.StringBuilder(stage.ToString());foreach(var (sz,amount) in deepStitches)key.Append('|').Append(sz.ToString("R")).Append(',').Append(amount.ToString("R"));return key.ToString();}
        float DeepSutureGap(int layer,FreeSutureBite bite)
        {
            float z=(bite.entry.z+bite.exit.z)/2-(existing.Available?existing.FieldZ:0),opening=DeepOpeningWithBite(layer,bite);
            int wall=layer==11?3:2; // the edges that meet: the fascia below its bare band, or the lower edge of the fat
            var left=procedureVisuals.ClosurePoint(z,false,wall,opening,Interaction);var right=procedureVisuals.ClosurePoint(z,true,wall,opening,Interaction);
            return Mathf.Max(0,right.x-left.x);
        }
        Vector3 DeepSuturePoint(int layer,int index,bool opposite)=>DeepSuturePoint(layer,Mathf.Lerp(F("suture.z_start","m"),F("suture.z_end","m"),(float)index/(SurgerySession.Steps[layer].count-1)),opposite);
        Vector3 DeepSuturePoint(int layer,float z,bool opposite)=>DeepSuturePoint(layer,z,opposite,SutureStandard.Spacing(profile)/2);
        Vector3 DeepSuturePoint(int layer,float z,bool opposite,float aside)
        {
            return procedureVisuals.StitchPoint(z,opposite,layer==11,aside,DeepOpening(layer),Interaction);
        }
        Vector3 SuturePoint(int index,bool opposite,int count=0)
        {if(count==0)count=session.RequiredActions;float z=Mathf.Lerp(F("suture.z_start","m"),F("suture.z_end","m"),(float)index/(count-1))+(existing.Available?existing.FieldZ:0);return new Vector3(opposite?F("suture.right_x","m"):F("suture.left_x","m"),F("suture.surface_y","m"),z);}
        public Vector2 SutureScreenPoint(int index,bool opposite)
        {if(stage>=11&&ActiveClosure!=null){var guide=ActiveClosure.Guide();if(guide.Length>0)return cameraView.WorldToScreenPoint(guide[opposite?guide.Length-1:0]);}return cameraView.WorldToScreenPoint(SuturePoint(index,opposite));}
        // Exam mode shows no guide: where the next gesture of a planned stitch starts and ends on the screen. For the closure walk.
        internal Vector2[] ExamStitchPath(SuturePhase phase,float aside,bool intoFlank)
        {
            if(ActiveClosure==null)return Array.Empty<Vector2>();int at=session.CompletedActions;var bite=session.ActiveSuture.Bite(at);var beside=Vector3.forward*aside;
            var path=phase==SuturePhase.Contact?new[]{ActiveClosure.Anchor(at,false)+beside,ActiveClosure.Anchor(at,true)+beside}:phase==SuturePhase.Drive&&bite!=null?new[]{bite.entry,bite.exit}:ActiveClosure.Guide();
            // Beside its place a point keeps to the slope of the body.
            if(phase==SuturePhase.Contact&&aside!=0)for(int i=0;i<path.Length;i++){float now=stage==13?existing.PatientHeight(path[i].x,path[i].z):path[i].y,then=stage==13?existing.PatientHeight(path[i].x,path[i].z-aside):now;if(float.IsFinite(now)&&float.IsFinite(then))path[i].y+=now-then;}
            if(phase>SuturePhase.Drive&&phase<SuturePhase.Cut&&bite!=null)path=new[]{bite.tip,path[path.Length-1]}; // on from where the needle is
            if(phase==SuturePhase.PullThrough||phase==SuturePhase.Approximate)
            {
                // Pulled the whole way, in the first direction where the pointer still meets the tissue: beside a steep flank it does not.
                float travel=F("needle.pull_travel","m");bool found=false;if(intoFlank){path[1]=path[0]+Vector3.right*(travel*2);return Array.ConvertAll(path,p=>(Vector2)cameraView.WorldToScreenPoint(p));}
var start=(Vector2)cameraView.WorldToScreenPoint(path[0]);
                foreach(var way in new[]{Vector3.right,Vector3.left,Vector3.forward,Vector3.back})
                {
                    path[1]=path[0]+way*(travel*1.2f);var end=(Vector2)cameraView.WorldToScreenPoint(path[1]);
                    if(TryFreeSuturePoint(start,0,out var from)&&TryFreeSuturePoint(end,0,out var to)&&Vector3.Distance(from,to)>=travel&&!SurgeryUI.PointerOverUI(end)){found=true;if(way!=Vector3.right&&examPullWay!=way)Debug.Log("DCL_GUIDED_WALK exam pull stage="+stage+" stitch="+(at+1)+" phase="+phase+" way="+way);examPullWay=way;break;}
                }
                if(!found)return Array.Empty<Vector2>();
            }
            return Array.ConvertAll(path,p=>(Vector2)cameraView.WorldToScreenPoint(p));
        }
        Vector3 examPullWay=Vector3.right;
        // Exam mode, skin: every place of the skin around the wound that the camera sees is found under its own pixel; a place that something nearer hides
        // gives the nearer tissue; beside the body nothing is found. Returns null when all is right.
        internal string ExamPointerFaultForTest(out string counts)
        {
            float z0=F("suture.z_start","m"),z1=F("suture.z_end","m"),fieldZ=existing.Available?existing.FieldZ:0;int found=0,hidden=0,edge=0;float worst=0;counts="";var faults=new List<string>();
            for(int i=0;i<=20;i++)foreach(int side in new[]{-1,1})for(float x=0.007f;x<0.05f;x+=0.006f)
            {
                float z=Mathf.Lerp(z0,z1,i/20f)+fieldZ,y=existing.PatientHeight(side*x,z);if(!float.IsFinite(y))continue;var place=new Vector3(side*x,y,z);
                // Skin seen edge-on, or turned away, has no point of its own under the pointer.
                var toEye=(cameraView.transform.position-place).normalized;bool turned=false;
                foreach(int sx in new[]{-1,1})foreach(int sz in new[]{-1,1}){float hx=(existing.PatientHeight(place.x+sx*0.002f,z)-y)/(sx*0.002f),hz=(existing.PatientHeight(place.x,z+sz*0.002f)-y)/(sz*0.002f);turned|=!(Vector3.Dot(new Vector3(-hx,1,-hz).normalized,toEye)>0.1f);}
                if(turned){edge++;continue;}
                if(!TryFreeSuturePoint(cameraView.WorldToScreenPoint(place),0,out var got)){
                    var ray=cameraView.ScreenPointToRay(cameraView.WorldToScreenPoint(place));bool met=MarchToTissue(ray,0,p=>existing.PatientHeight(p.x,p.z),out var first);string tries="";float level=F("gesture.plane_position.y","m");
                    for(int k=0;k<8&&float.IsFinite(level)&&new Plane(Vector3.up,new Vector3(0,level,0)).Raycast(ray,out float d);k++){var p=ray.GetPoint(d);level=existing.PatientHeight(p.x,p.z);tries+=" "+p.x.ToString("F4")+"/"+level.ToString("F4");}
                    faults.Add("refused at "+place.ToString("F4")+" first skin "+(met?first.ToString("F4"):"none")+" tries"+tries);continue;
                }
                // Right when it lies on the skin and no skin lies on the way to it. Behind a small step in the skin it may be a little farther than the place.
                var eye=cameraView.transform.position;var way=(got-eye).normalized;float reach=Vector3.Distance(got,eye),over=Mathf.Abs(existing.PatientHeight(got.x,got.z)-got.y);
                if(over>0.0005f){faults.Add("off the skin by "+(over*1000).ToString("F1")+" mm at "+got.ToString("F4"));continue;}
                string cover=null;for(float back=0.0005f;back<0.05f&&cover==null;back+=0.0005f){var p=eye+way*(reach-back);float deep=existing.PatientHeight(p.x,p.z)-p.y;if(deep>0.0005f)cover="skin "+(deep*1000).ToString("F1")+" mm over the way to "+got.ToString("F4")+" at "+p.ToString("F4");}
                if(cover!=null){faults.Add(cover);continue;}
                float off=Vector3.Distance(got,place);worst=Mathf.Max(worst,off<0.003f?off:0);if(off<0.003f)found++;else if(reach<Vector3.Distance(place,eye))hidden++;else faults.Add("found "+(off*1000).ToString("F1")+" mm behind "+place.ToString("F4"));
            }
            foreach(int side in new[]{-1,1})if(TryFreeSuturePoint(cameraView.WorldToScreenPoint(new Vector3(side*0.6f,0,fieldZ)),0,out var beside))faults.Add("tissue beside the body at "+beside.ToString("F4"));
            counts="found="+found+" hidden="+hidden+" edgeOn="+edge+" farthestMm="+(worst*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture);return faults.Count==0?null:faults.Count+" faults, "+counts+": "+string.Join(" | ",faults.GetRange(0,Mathf.Min(6,faults.Count)));
        }
        internal float ThreadOffTissueForTest=>ActiveClosure.ThreadOffTissue();internal float LiftedThreadOffTissueForTest=>ActiveClosure.ThreadOffTissue(.005f);
        internal float HolesOffEdgeForTest(int apart)=>ActiveClosure.HolesOffEdge(apart);internal string HolesOffEachForTest=>ActiveClosure.HolesOffEach;
        // The buried layers drawn now: stage 12 also shows the fascia's row, stage 13 only the subcutis under the skin.
        // The fascia's row alone: during a stitch of stage 12 the hands hold that stage's own thread above the skin.
        internal (float over,string where) FasciaOverFatForTest=>fasciaClosure.ThreadOverSkin();
        internal void CheckEdgeHeightForTest()
        {
            var edge=procedureVisuals.EdgeHeight(2,DeepOpening(12),Interaction);for(float z=-.05f;z<=.05f;z+=.0013f)foreach(bool side in new[]{false,true}){float a=edge(z,side),b=procedureVisuals.ClosurePoint(z,side,2,DeepOpening(12),Interaction).y;if(!(Mathf.Abs(a-b)<1e-6f))throw new InvalidOperationException($"Edge height {a:R} differs from the closure point {b:R} at {z:R}");}
        }
        internal (float under,int stitches,string where) CrossingUnderSkinForTest=>skinClosure.CrossingUnderSkin();
        internal (float over,string where) ThreadOverSkinForTest
        {
            get
            {
                var worst=(over:float.NegativeInfinity,where:"none");if(stage<11||stage>13)return worst;
                foreach(var view in stage==11?new[]{fasciaClosure}:stage==12?new[]{fasciaClosure,subcutisClosure}:new[]{subcutisClosure}){var at=view.ThreadOverSkin();if(at.over>worst.over)worst=(at.over,(view==fasciaClosure?"fascia ":"subcutis ")+at.where);}
                return worst;
            }
        }
        internal int StitchRowCountForTest=>ActiveClosure.Row().Count;
        internal (int whole,int broken,int beside) RowWithoutStitchForTest(int i)=>ActiveClosure.RowWithoutStitchForTest(i);
        // Every needle hole of the row and every point of the wound walls, to compare a closure before and after an interruption.
        internal string ClosureShapeForTest=>string.Join(";",ActiveClosure.Row().ConvertAll(s=>s.entry.ToString("F5")+s.exit.ToString("F5")))+" "+procedureVisuals.WoundShape();
        public bool TrySutureStart(Vector2 screen,int index)=>index<session.RequiredActions&&(session.FreeSutureMode?TryFreeSuturePoint(screen,0,out var p)&&(session.ActiveSuture.phase!=SuturePhase.Contact||ActiveClosure.CanChoose(p)):session.ActiveSuture.phase==SuturePhase.Cut&&ActiveClosure!=null?ActiveClosure.NearCutTail(screen,cameraView,F("target.acquire_radius","px"),out _):Vector2.Distance(screen,SutureScreenPoint(index,false))<F("target.acquire_radius","px"));
        public float ExamDepthMaximum=>F("exam.depth_max","m");
        public float ExamDepthStep=>F("exam.depth_step","m");
        public float ExamDepthDefault=>NeedleDepth(stage);
        public float NeedleDepth(int step)=>SutureStandard.NeedleDepth(profile,step,WallStep);
        public float WallStep=>F("layer.depth_step","m");
        // Exam stitches are saved where they lie. A case saved with another wall depth keeps each stitch's place along and across the wound
        // and moves it to the height of the same tissue in the present wall. Saves before 2026-12-26 do not name their depth.
        public SutureClosureState OntoWall(SutureClosureState saved,int step,float savedStep)
        {
            var moved=saved.Copy();float shift=(savedStep>0?savedStep:F("layer.former_depth_step","m"))-WallStep;if(shift==0)return moved;
            Vector3 Move(Vector3 p){p.y+=shift*procedureVisuals.OpenLevel(step==11?2:1,p.x,p.z-(existing.Available?existing.FieldZ:0));return p;}
            foreach(var b in moved.bites)if(b!=null){b.entry=Move(b.entry);b.exit=Move(b.exit);b.tip=Move(b.tip);b.tail=Move(b.tail);b.actualExit=Move(b.actualExit);}
            return moved;
        }
        public bool ValidFreeBite(FreeSutureBite b)
        {
            bool Point(Vector3 v)=>Mathf.Abs(v.x)<=F("field.half_x","m")&&Mathf.Abs(v.z-(existing.Available?existing.FieldZ:0))<=F("field.half_z","m")&&Mathf.Abs(v.y)<=F("field.half_x","m")+Mathf.Abs(F("gesture.plane_position.y","m"))+ExamDepthMaximum;
            return b!=null&&b.Valid()&&b.depth<=ExamDepthMaximum&&b.maximumDepth<=ExamDepthMaximum&&Point(b.entry)&&Point(b.exit)&&Point(b.tip)&&(!b.exitObserved||Point(b.actualExit));
        }
        // The iteration below starts at one fixed height. On the Pharaoh that lies so far under the caudal wound that the first guess fell beside the body
        // and the skin there refused every stitch (2026-12-25); on a steep flank it does not settle either. Then the ray is followed down to the tissue.
        const float raySettled=0.0001f,rayStep=0.002f;const int rayHalvings=8;
        bool MarchToTissue(Ray ray,float depth,Func<Vector3,float> tissue,out Vector3 point)
        {
            point=default;if(ray.direction.y>=0)return false;
            float above=0,end=(ray.origin.y+F("field.half_x","m")+ExamDepthMaximum)/-ray.direction.y;
            bool Under(float t){var p=ray.GetPoint(t);float y=tissue(p);return float.IsFinite(y)&&p.y<=y-depth;}
            if(Under(above))return false;float under=above;
            while(!Under(under)){above=under;under+=rayStep;if(under>end)return false;}
            for(int i=0;i<rayHalvings;i++){float mid=(above+under)/2;if(Under(mid))under=mid;else above=mid;}
            point=ray.GetPoint(under);return true;
        }
        bool InSutureField(Vector3 point)=>float.IsFinite(point.x)&&float.IsFinite(point.y)&&float.IsFinite(point.z)&&Mathf.Abs(point.x)<=F("field.half_x","m")&&Mathf.Abs(point.z-(existing.Available?existing.FieldZ:0))<=F("field.half_z","m");
        public bool TryFreeSuturePoint(Vector2 screen,float depth,out Vector3 point)
        {
            point=default;if(!float.IsFinite(screen.x)||!float.IsFinite(screen.y)||!float.IsFinite(depth)||depth<0||depth>ExamDepthMaximum)return false;
            var ray=cameraView.ScreenPointToRay(screen);float y=F("gesture.plane_position.y","m"),step=float.PositiveInfinity;
            float Tissue(Vector3 p)=>SutureSurface(p);
            for(int i=0;i<(int)F("projection.ray_iterations","count")&&float.IsFinite(y);i++)
            {
                if(!new Plane(Vector3.up,new Vector3(0,y-depth,0)).Raycast(ray,out float distance))return false;point=ray.GetPoint(distance);
                float next=Tissue(point);step=Mathf.Abs(next-y);y=next;
            }
            // Settled outside the field is the far flank, behind the skin under the pointer.
            if(!(step<raySettled&&InSutureField(point))&&!MarchToTissue(ray,depth,Tissue,out point))return false;
            // Exactly at the chosen depth: a needle left a few micrometres under the skin counts as not come out.
            point.y=Tissue(point)-depth;return InSutureField(point);
        }
        // Height of the tissue the needle meets. In the fat that is its slope: taken at the dermis above it, the holes landed up to 4 mm beside the pointer (N117).
        float SutureSurface(Vector3 p)
        {
            if(stage==13)return existing.PatientHeight(p.x,p.z);float z=p.z-(existing.Available?existing.FieldZ:0);
            if(stage==11)return procedureVisuals.ClosurePoint(z,p.x>0,2,DeepOpening(stage),Interaction).y;
            // Under the tissue the needle keeps its depth under the holes: between them the fat sinks to its lower edge, and the needle does not follow it down.
            var suture=session.ActiveSuture;float x=p.x;if(suture.phase==SuturePhase.Drive&&suture.depth>0){float hole=Mathf.Abs(DeepSuturePoint(12,z,x>0).x);if(Mathf.Abs(x)<hole)x=x>0?hole:-hole;}
            return procedureVisuals.FatHeight(x,z,DeepOpening(stage),Interaction);
        }
        float FreeDepth(Vector3 point)
        {float y=SutureSurface(point);return Mathf.Clamp(y-point.y,0,ExamDepthMaximum);}
        // The inner face lies four layer steps under the skin edge, and FreeDepth counts from the border the holes of the layer lie on.
        float TissueUnderHoles(int step,Vector3 point)=>(4-(step==13?0:procedureVisuals.OpenLevel(step==11?2:1,point.x,point.z-(existing.Available?existing.FieldZ:0))))*WallStep;
        public bool BeginFreeSuture(Vector2 screen)
        {if(!TryFreeSuturePoint(screen,session.ActiveSuture.phase==SuturePhase.Drive?session.ActiveSuture.depth:0,out var p))return false;skinSutureProgress=0;ActiveClosure.BeginFree(p);ActiveClosure.MoveFree(p,FreeDepth(p));return true;}
        public FreeSutureBite FinishFreeSuture(Vector2 screen)
        {if(!TryFreeSuturePoint(screen,session.ActiveSuture.phase==SuturePhase.Drive?session.ActiveSuture.depth:0,out var p)||session.ActiveSuture.phase==SuturePhase.Contact&&!ActiveClosure.CanChoose(p))return null;float depth=FreeDepth(p);if(stage==13&&session.ActiveSuture.phase==SuturePhase.Approximate){ActiveClosure.MoveFree(p,depth);skinSutureProgress=ActiveClosure.Progress;RenderState();}var result=ActiveClosure.FinishFree(p,depth);if(result!=null)result.depth=session.ActiveSuture.depth;return result;}
        // The same record for the screen: what a layer came to, and the numbers of the stitches to look at again. The full record stays in the report file.
        public string FreeSutureBrief(SutureClosureState value,int completed)
        {
            int made=0,gaps=0,exits=0,worstGap=0,worstExit=0;float gapSum=0,gapMost=-1,exitSum=0,exitMost=-1;var past=new List<int>();var missed=new List<int>();var tails=new List<int>();
            for(int i=0;i<value.bites.Length;i++)
            {
                var b=value.bites[i];if(b==null)continue;made++;
                if(i<completed||i==completed&&value.phase>=SuturePhase.Knot){gaps++;gapSum+=b.residualGap;if(b.residualGap>gapMost){gapMost=b.residualGap;worstGap=i+1;}}
                if(b.exitObserved&&b.emerged){exits++;exitSum+=b.exitError;if(b.exitError>exitMost){exitMost=b.exitError;worstExit=i+1;}}
                if(b.pastWall)past.Add(i+1);if(b.exitObserved&&!b.emerged)missed.Add(i+1);if(b.cut&&b.cutError>F("exam.cut_contact_radius","m"))tails.Add(i+1);
            }
            if(made==0)return "직접 꿰맨 땀이 없습니다.";
            var rows=new List<string>{made+"땀을 직접 꿰맸습니다."+(completed>=value.bites.Length&&missed.Count==0?" 그 사이의 땀은 프로그램이 이었습니다.":"")};
            if(gaps>0)rows.Add($"남은 틈: 평균 {gapSum/gaps*1000:F1} mm, 가장 큰 곳 {gapMost*1000:F1} mm ({worstGap}번째 땀)");
            if(exits>0)rows.Add(exitMost*1000<0.05f?"겨눈 자리와 바늘이 나온 자리가 같습니다.":$"겨눈 자리와 바늘이 나온 자리의 차이: 평균 {exitSum/exits*1000:F1} mm, 가장 큰 곳 {exitMost*1000:F1} mm ({worstExit}번째 땀)");
            void Again(string what,List<int> stitches){if(stitches.Count>0)rows.Add(what+": "+string.Join(", ",stitches)+"번째 땀");}
            Again("바늘이 벽 안쪽 면을 지나감",past);Again("바늘이 나오지 않아 닫히지 않음",missed);Again("실 끝이 잘리지 않음",tails);
            return string.Join("\n",rows);
        }
        public string FreeSutureResult(SutureClosureState value,int completed)
        {
            var rows=new List<string>();for(int i=0;i<value.bites.Length;i++){var b=value.bites[i];if(b==null)continue;
                bool gapMeasured=i<completed||i==completed&&value.phase>=SuturePhase.Knot;
                string gap=gapMeasured?$"기록 간격 {b.residualGap*1000:F1} mm":"기록 간격 미측정";
                string observation=b.exitObserved?(b.emerged?$"실제 배출({b.actualExit.x*1000:F1},{b.actualExit.z*1000:F1}) mm":$"배출 미확인 · 닫힘 없음 · 이동 종료({b.actualExit.x*1000:F1},{b.actualExit.z*1000:F1}) mm"):"이전 기록 · 배출 관측 없음";
                string error=b.exitObserved?$"목표와 종료점 3차원 거리 {b.exitError*1000:F1} mm":"목표와 종료점 3차원 거리 미측정";
                rows.Add($"{i+1}땀 · 계획 {(b.Across?"양측":"같은 측")} · 계획 진입({b.entry.x*1000:F1},{b.entry.z*1000:F1}) / 계획 이탈({b.exit.x*1000:F1},{b.exit.z*1000:F1}) mm · {observation} · 선택 깊이 {b.depth*1000:F1} mm / 실제 최대 {b.maximumDepth*1000:F1} mm{(b.pastWall?" · 바늘이 벽 안쪽 면을 지나감":"")} · {error} · {gap} · 절단 {(b.cut?$"거리 {b.cutError*1000:F1} mm · {(b.cutError<=F("exam.cut_contact_radius","m")?"접촉":"닿지 않음·실 끝 남음")}":"없음")}");}
            return string.Join("\n",rows);
        }
        public bool AtSutureEnd(Vector2 screen,int index)=>Vector2.Distance(screen,SutureScreenPoint(index,true))<F("target.acquire_radius","px")&&Vector2.Distance(screen,SutureScreenPoint(index,true))<Vector2.Distance(screen,SutureScreenPoint(index,false));
        public string SutureHandPoseAudit()=>"leftContact="+supportHand.SupportWitness.ToString("R")+" leftWrist="+supportHand.Wrist.ToString("R")+" rightTip="+operativeHand.WorkingTip.ToString("R")+" rightWrist="+operativeHand.Wrist.ToString("R")+" leftOpacity="+supportHand.Opacity.ToString("R")+" rightOpacity="+operativeHand.Opacity.ToString("R");
        public void CaptureSkinSutureSample(string path)
        {
            RenderTexture target=null;Texture2D pixels=null;
            var previousActive=RenderTexture.active;var previousTarget=cameraView.targetTexture;
            try {
                target=new RenderTexture(Screen.width,Screen.height,24);pixels=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
                cameraView.targetTexture=target;cameraView.Render();RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);pixels.Apply();
                byte[] png=pixels.EncodeToPNG();using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write))file.Write(png,0,png.Length);
                int stitch=session.CompletedActions;Debug.Log("DCL_SUTURE_SAMPLE_GEOMETRY acceptedSkinRevision="+skinClosure.AcceptedSkinRevision+" actualEntry="+skinClosure.Anchor(stitch,false).ToString("R")+" actualExit="+skinClosure.Anchor(stitch,true).ToString("R")+" inputPreview="+skinClosure.Progress.ToString("R")+" camera="+cameraView.transform.position.ToString("R")+" rotation="+cameraView.transform.rotation.ToString("R"));
            }finally{cameraView.targetTexture=previousTarget;RenderTexture.active=previousActive;if(target!=null){target.Release();Destroy(target);}if(pixels!=null)Destroy(pixels);}
            if(cameraView.targetTexture!=previousTarget||RenderTexture.active!=previousActive)throw new InvalidOperationException("QA camera targets not restored");
            Debug.Log("DCL_SUTURE_SAMPLE_CLEANUP PASS cameraTargetsRestored=true temporaryTexturesReleased=true");
        }
        public void ShowGesture(Vector2 screen,int index)
        {
            if(session.FreeSutureMode&&ActiveClosure!=null)
            {if(TryFreeSuturePoint(screen,session.ActiveSuture.phase==SuturePhase.Drive?session.ActiveSuture.depth:0,out var p)){ActiveClosure.MoveFree(p,FreeDepth(p));skinSutureProgress=ActiveClosure.Progress;RenderState();PoseSupportHand(true,true);}return;}
            if(stage>=11&&ActiveClosure!=null){skinSutureProgress=ActiveClosure.StrokeProgress(screen,cameraView);RenderState();PoseSupportHand(true,true);return;}
            if(!PointerOnPlane(screen,out var point))return;
            if(gesture==null)gesture=Line("Active suture drag",SuturePoint(index,false),point,F("suture.drag_width","m"),thread);
            var line=gesture.GetComponent<LineRenderer>();line.SetPosition(0,SuturePoint(index,false));line.SetPosition(1,point);MoveInstrument(screen,session.SelectedTool);
        }
        internal bool SupportedSpleenDragPoint(Vector2 screen,out Vector3 point)
        {var plane=new Plane(Vector3.up,spleenDragOrigin);var ray=cameraView.ScreenPointToRay(screen);if(plane.Raycast(ray,out float distance)){point=ray.GetPoint(distance);return true;}point=default;return false;}
        // An exposure pull moves the vessel after this call, so there the hands are posed once, by the MoveInstrument that follows the pointer
        // samples of a frame. The fingers do not close or open during it: the forceps and the assist hand take their curl when they are selected.
        public void ShowToolDrag(Vector2 start,Vector2 screen,int target=-1,bool poseHands=true){long began=System.Diagnostics.Stopwatch.GetTimestamp();DrawToolDrag(start,screen,target,poseHands);Profile(8,began);}
        void DrawToolDrag(Vector2 start,Vector2 screen,int target,bool poseHands)
        {
            Vector3 anchor,point;
            if(stage==7&&target==1&&SpleenSupported)
            {
                if(!SupportedSpleenDragPoint(start,out anchor)||!SupportedSpleenDragPoint(screen,out point))return;
            }
            else if(HilarPointer(start,out anchor)){if(!HilarPointer(screen,out point))return;}
            else if(!PointerOnPlane(start,out anchor)||!PointerOnPlane(screen,out point))return;
            if(stage==6&&target==1&&!anatomy&&!PrepareOmentumContact()){FailExplorationMotion();return;}
            if(gesture==null)gesture=Line("Active tool drag",anchor,point,F("suture.drag_width","m"),targetMat);
            var line=gesture.GetComponent<LineRenderer>();line.SetPosition(0,anchor);line.SetPosition(1,point);
            if(stage==6)
            {
                if(explorationMotionFault)return;
                if(!procedureVisuals.PreviewExploration(target,anchor,point-anchor)){FailExplorationMotion();return;}if(target>=0&&target<2)explorationPointerScreen=screen;
                if(target==1&&!anatomy)
                {
                    // shortcut: adjacent-omentum displacement is a visual proxy, replace with measured attachments and tissue properties.
                    var offset=(point-anchor)*F("spleen.motion.max_fraction","ratio");
                    var selectionAnchor=anchor;if((!stomachAnchorBound||!bowelAnchorBound)&&procedureVisuals.TryExplorationContact(out var contact))selectionAnchor=OmentumSelectionPoint(contact);
                    void GrabSelected(string id,List<TissueOrganMotion> motions,ref Vector3 grabAnchor,ref bool anchorBound)
                    {
                        if(explorationMotionFault)return;
                        try
                        {
                            if(motions.Count==0||!anchorBound)
                            {
                                var filters=organDisplay.SelectedFilters(id);if(filters.Length==0)throw new InvalidOperationException("Organ has no selected meshes: "+id);
                                var frame=filters[0].transform.localToWorldMatrix;var bounds=filters[0].sharedMesh.bounds;
                                foreach(var host in filters){if(!host.transform.localToWorldMatrix.Equals(frame))throw new InvalidOperationException("Organ meshes do not share a coordinate frame: "+id);bounds.Encapsulate(host.sharedMesh.bounds);}
                                if(!anchorBound){var hit=ClosestOrganVertexBinding(filters,selectionAnchor);var previous=motions.Find(m=>m.Filter==hit.filter);grabAnchor=previous!=null?previous.RestVertex(hit.index):hit.vertex;if(id=="bowel"&&stomachLiverContact!=null){var indices=hit.filter.sharedMesh.triangles;int[] face=null;for(int i=0;i<indices.Length;i+=3)if(indices[i]==hit.index||indices[i+1]==hit.index||indices[i+2]==hit.index){face=new[]{indices[i],indices[i+1],indices[i+2]};break;}if(face==null||!stomachLiverContact.IncludeBowelFace(face,hit.filter.sharedMesh.vertices))throw new InvalidOperationException("Bowel grab face unavailable");bowelContactVertex=hit.index;}anchorBound=true;}
                                if(motions.Count==0){bool correct=CanCorrectReferenceOrgan(id,filters);var material=OrganMotionSettings(id);foreach(var host in filters)motions.Add(new TissueOrganMotion(host,material.compliance,material.inverseMass,material.damping,(int)F("spleen.motion.iterations","count"),F("explore.organ_contact_max_displacement","m"),Time.fixedDeltaTime,bounds,true,correct,null,true,0,CompliantOrganGrab,PassiveEndSupportScale(id),PassiveSupportScale(id)));}
                                if(id=="stomach"&&stomachLiverContact!=null)foreach(var motion in motions){motion.CandidateValidator=stomachLiverContact.CheckStomach;}
                                if(id=="bowel"&&stomachLiverContact!=null)foreach(var motion in motions)ConfigureBowelContact(motion);
                            }
                            foreach(var motion in motions){var host=motion.Filter;QueueOrganGrab(id,motion,grabAnchor,host.transform.InverseTransformVector(offset));}
                        }
                        catch(Exception error){if(error is OrganCleanupException)organCleanupFault=true;Debug.LogException(error);FailExplorationMotion();}
                    }
                    GrabSelected("stomach",stomachMotion,ref stomachGrabAnchor,ref stomachAnchorBound);GrabSelected("bowel",bowelMotion,ref bowelGrabAnchor,ref bowelAnchorBound);
                }
            }
            if((((stage==7&&target==0)||(stage==6&&target==2))&&!SpleenSupported||stage==7&&target==1&&SpleenSupported)&&!spleenMotionFault)
            {
                try
                {
                    if(!spleenAnchorBound&&!BindSpleenContact(start))return;
                    var offset=Vector3.ClampMagnitude(point-anchor,F("forceps.max_display_drag","m"));
                    if(spleenTetherPrototype&&!SpleenSupported&&!SpleenRemoved)offset=TetherSpleenOffset(offset,stage==7&&target==0?1:F("spleen.motion.max_fraction","ratio"));
                    if(stage==7&&target==0)
                    {
                        float radius=F("target.acquire_radius","px"),startDistance=Vector2.Distance(start,SupportScreenPoint),distance=Vector2.Distance(screen,SupportScreenPoint);
                        float outer=Mathf.Min(radius*2,startDistance),inner=startDistance>radius?radius:0;
                        spleenSupportBlend=screen==start||outer<=inner?0:Mathf.SmoothStep(0,1,Mathf.InverseLerp(outer,inner,distance));
                        spleen.transform.position=Vector3.Lerp(spleenDragOrigin+offset,SupportedSpleenPosition,spleenSupportBlend);GuardSpleenRigidPose(true);
                    }
                    // shortcut: this pull is a visual proxy, replace with measured contact and tissue mechanics.
                    spleenPointerScreen=screen;spleenMotion.Grab(spleenGrabAnchor,spleen.transform.InverseTransformVector(offset)*F("spleen.motion.max_fraction","ratio"));FollowSpleen(false);
                }
                catch(Exception error){spleenMotion.Reset();ResetSpleenPose();UpdateSpleenTarget();UpdatePedicles();spleenMotionFault=true;Debug.LogException(error);if(stage==6)FailExplorationMotion();else session.ReportSpleenMotionFailure();}
            }
            if(!poseHands)return;
            if(session.SelectedTool==5&&(spleenAnchorBound||procedureVisuals.TryExplorationContact(out _)))MoveInstrument(screen,session.SelectedTool,true);else MoveInstrument(screen,session.SelectedTool);
        }
        Vector3 InSituSpleenPosition()=>new Vector3(F("spleen.operative_x","m"),F("spleen.operative_y","m"),F("spleen.operative_z","m")+(existing.Available?existing.FieldZ:0));
        // -surgerySpleenVisibilityProbe: headless geometric check (no rendering) of how much of the in-situ spleen the current camera sees past the CT organ layer.
        internal string SpleenVisibilityProbe()
        {
            var temporary=new List<MeshCollider>();var organColliders=new HashSet<Collider>();var occluders=new Dictionary<string,int>();var tops=new Dictionary<string,float>();
            try
            {
                foreach(var id in referenceOrgans.Keys)foreach(var f in organDisplay!=null?organDisplay.SelectedFilters(id):new[]{referenceOrgans[id].GetComponent<MeshFilter>()})
                    if(f!=null&&f.sharedMesh!=null&&f.gameObject.activeInHierarchy){var c=f.gameObject.AddComponent<MeshCollider>();c.sharedMesh=f.sharedMesh;temporary.Add(c);organColliders.Add(c);}
                Physics.SyncTransforms();
                var eye=cameraView.transform.position;int facing=0,clear=0;float top=float.NegativeInfinity,organTop=float.NegativeInfinity;var footprint=new Bounds(spleen.transform.position,Vector3.zero);
                foreach(var f in spleen.GetComponentsInChildren<MeshFilter>())
                {
                    var mesh=f.sharedMesh;if(mesh==null)continue;var vertices=mesh.vertices;var normals=mesh.normals;
                    for(int i=0;i<vertices.Length;i++)
                    {
                        var p=f.transform.TransformPoint(vertices[i]);footprint.Encapsulate(p);top=Mathf.Max(top,p.y);var view=cameraView.WorldToViewportPoint(p);
                        if(view.z<=0||view.x<0||view.x>1||view.y<0||view.y>1||normals.Length!=vertices.Length||Vector3.Dot(f.transform.TransformDirection(normals[i]),eye-p)<=0)continue;
                        facing++;var d=p-eye;bool blocked=false;foreach(var hit in Physics.RaycastAll(eye,d.normalized,d.magnitude-0.001f))if(organColliders.Contains(hit.collider)){blocked=true;var name=hit.collider.gameObject.name;occluders[name]=occluders.TryGetValue(name,out int n)?n+1:1;break;}if(!blocked)clear++;
                    }
                }
                foreach(var c in temporary)foreach(var local in c.sharedMesh.vertices){var p=c.transform.TransformPoint(local);if(p.x>=footprint.min.x&&p.x<=footprint.max.x&&p.z>=footprint.min.z&&p.z<=footprint.max.z){organTop=Mathf.Max(organTop,p.y);var name=c.gameObject.name;tops[name]=Mathf.Max(tops.TryGetValue(name,out float t)?t:float.NegativeInfinity,p.y);}}
                // Gap map: skin minus highest organ vertex per 5 mm cell over the spleen footprint (mm; "." = no organ under the cell).
                const float cell=0.005f;int nx=Mathf.CeilToInt(footprint.size.x/cell),nz=Mathf.CeilToInt(footprint.size.z/cell);var cellTop=new float[nx*nz];for(int i=0;i<cellTop.Length;i++)cellTop[i]=float.NegativeInfinity;
                foreach(var c in temporary)foreach(var local in c.sharedMesh.vertices){var p=c.transform.TransformPoint(local);int ix=Mathf.FloorToInt((p.x-footprint.min.x)/cell),iz=Mathf.FloorToInt((p.z-footprint.min.z)/cell);if(ix>=0&&ix<nx&&iz>=0&&iz<nz)cellTop[iz*nx+ix]=Mathf.Max(cellTop[iz*nx+ix],p.y);}
                var map=new System.Text.StringBuilder(" gapMap(x "+footprint.min.x.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"+5mm cols, z rows)=");
                for(int iz=0;iz<nz;iz++){map.Append('|');for(int ix=0;ix<nx;ix++){float t=cellTop[iz*nx+ix];if(!float.IsFinite(t)){map.Append(" .");continue;}float sx=footprint.min.x+(ix+0.5f)*cell,sz=footprint.min.z+(iz+0.5f)*cell;float h=existing.Available?existing.PatientHeight(sx,sz):float.NaN;map.Append(' ').Append(Mathf.RoundToInt((h-t)*1000));}}
                // Volume overlap proxy: organ vertices that have spleen surface both straight above and straight below them.
                int inside=0;var spleenCollider=spleen.AddComponent<MeshCollider>();spleenCollider.sharedMesh=spleen.GetComponent<MeshFilter>().sharedMesh;Physics.SyncTransforms();
                try{foreach(var c in temporary)foreach(var local in c.sharedMesh.vertices){var p=c.transform.TransformPoint(local);if(p.x<footprint.min.x||p.x>footprint.max.x||p.z<footprint.min.z||p.z>footprint.max.z)continue;
                    if(spleenCollider.Raycast(new Ray(p,Vector3.up),out _,0.1f)&&spleenCollider.Raycast(new Ray(p,Vector3.down),out _,0.1f))inside++;}}
                finally{DestroyImmediate(spleenCollider);}
                var centre=spleen.transform.position;float skin=existing.Available?existing.PatientHeight(centre.x,centre.z):float.NaN;
                System.Globalization.CultureInfo inv=System.Globalization.CultureInfo.InvariantCulture;
                return "facing="+facing+" clear="+clear+" fraction="+(facing>0?(float)clear/facing:0).ToString("F3",inv)+" spleenTop="+top.ToString("F4",inv)+" organTopOverSpleen="+organTop.ToString("F4",inv)+" skin="+skin.ToString("F4",inv)+" organVerticesInsideSpleen="+inside+" risen="+SpleenRisesIntoOpening+" centre="+centre.ToString("F4")+map+" footprint="+footprint.min.ToString("F4")+".."+footprint.max.ToString("F4")+" occluders="+string.Join(",",System.Linq.Enumerable.Select(occluders,o=>o.Key+":"+o.Value))+" tops="+string.Join(",",System.Linq.Enumerable.Select(tops,o=>o.Key+":"+o.Value.ToString("F4",inv)));
            }
            finally{foreach(var c in temporary)if(c!=null)DestroyImmediate(c);}
        }
        // In-situ spleen below the skin and access layers. Once the peritoneum and omentum are retracted (stage 6 action 1) the wall no longer
        // presses on it and it rises into the opening: its top clears the CT organs under it by the presentation clearance, at most up to one
        // layer below the skin. Before that it stays under the membranes so the exploration pulls are unchanged. Volume is not changed.
        // ponytail: RenderState places the spleen directly, so the rise is a step when the omentum retraction completes; animate if it reads as a jump.
        // Editor study offset (SpleenContactPlacementOffset) on top; zero in player builds.
        Vector3 OperativeSpleenPosition()=>BaseOperativeSpleenPosition()+SpleenContactPlacementOffset;
        Vector3 PreRiseSpleenPosition()
        {
            var point=InSituSpleenPosition();if(!existing.Available)return point;var surface=existing.PatientHeight(point.x,point.z);if(!float.IsFinite(surface))return point;
            point.y=surface-F("layer.depth_step","m")*4-F("spleen.thickness","m")/2-F("spleen.lesion_bulge","m")-F("spleen.presentation_clearance","m");return point;
        }
        // #225 far wall: the organ floor and the spleen bed are taken in the CT block's own frame (the ct.fit pitch undone), so the risen
        // spleen clears the organs under it as on the level block; only the skin cap stays in world height. Identity without a pitch.
        Matrix4x4 WorldToBlock=>Matrix4x4.Rotate(Quaternion.Inverse(CtBlockTurn));
        Matrix4x4 BlockToWorld=>Matrix4x4.Rotate(CtBlockTurn);
        Vector3 BaseOperativeSpleenPosition()
        {
            var point=PreRiseSpleenPosition();if(!existing.Available||!float.IsFinite(existing.PatientHeight(point.x,point.z)))return point;
            if(!SpleenRisesIntoOpening)return point;float layer=F("layer.depth_step","m"),top=SpleenTopOffset(),floor=SpleenOrganFloor(point);
            if(float.IsFinite(floor))
            {
                var block=WorldToBlock.MultiplyPoint3x4(point);block.y=Mathf.Max(block.y,floor+F("spleen.presentation_clearance","m")-top);point=BlockToWorld.MultiplyPoint3x4(block);
                float surface=existing.PatientHeight(point.x,point.z);if(float.IsFinite(surface))point.y=Mathf.Min(point.y,surface-layer-top);
            }
            return point;
        }
        internal bool SpleenRisesIntoOpening=>stage>6||stage==6&&done.Contains(1);
        BowelLoopDisplay bowelLoops;internal BowelLoopDisplay BowelLoopsForTest=>bowelLoops;
        float spleenTopOffset=float.NaN;readonly float[] spleenOrganFloors={float.NaN,float.NaN,float.NaN,float.NaN};Bounds spleenRestBounds;
        // Rest-shape spleen extent, taken once before any deformation.
        float SpleenTopOffset(){if(float.IsNaN(spleenTopOffset)){spleenRestBounds=spleen.GetComponent<MeshFilter>().sharedMesh.bounds;spleenTopOffset=spleenRestBounds.max.y;}return spleenTopOffset;}
        // Highest displayed CT organ vertex over the in-situ spleen footprint, cached per display mode (reference/finished x original/smoothed).
        // Reference organs use their rest meshes, so a transient organ-motion mesh never moves the spleen.
        // ponytail: finished meshes are read from the displayed filters; if one is mid-motion at the first read of that mode the floor carries that pose.
        float SpleenOrganFloor(Vector3 centre)
        {
            bool finished=organDisplay!=null&&organDisplay.UseFinished;int mode=(finished?2:0)+(smoothSurface?1:0);if(!float.IsNaN(spleenOrganFloors[mode]))return spleenOrganFloors[mode];SpleenTopOffset();
            centre=WorldToBlock.MultiplyPoint3x4(centre);
            float minX=centre.x+spleenRestBounds.min.x,maxX=centre.x+spleenRestBounds.max.x,minZ=centre.z+spleenRestBounds.min.z,maxZ=centre.z+spleenRestBounds.max.z,best=float.NegativeInfinity;
            void Scan(Mesh mesh,Transform frame){if(mesh==null)return;var matrix=(WorldToBlock*frame.localToWorldMatrix);foreach(var local in mesh.vertices){var p=matrix.MultiplyPoint3x4(local);if(p.x>=minX&&p.x<=maxX&&p.z>=minZ&&p.z<=maxZ&&p.y>best)best=p.y;}}
            // CT label 50 (uncertain spleen candidate) is hidden outside the anatomy view, so it does not cover the presented spleen.
            foreach(var id in referenceOrgans.Keys)
            {
                if(id=="candidate50")continue;var selected=organDisplay!=null?organDisplay.SelectedFilters(id):new[]{referenceOrgans[id].GetComponent<MeshFilter>()};
                bool reference=selected.Length==1&&selected[0]==referenceOrgans[id].GetComponent<MeshFilter>();
                if(reference){var rest=smoothSurface&&smoothMeshes.TryGetValue(id,out var smooth)?smooth:originalMeshes.TryGetValue(id,out var original)?original:selected[0].sharedMesh;Scan(rest,selected[0].transform);}
                else foreach(var f in selected)if(f!=null)Scan(f.sharedMesh,f.transform);
            }
            spleenOrganFloors[mode]=best;return best;
        }
        // The risen spleen rests on the stomach and bowel: before any contact template is built, the reference organ meshes (original and smoothed)
        // are pressed below its underside by the presentation clearance, with a 45-degree bank around its outline so no cliff forms. The risen height
        // itself is fixed from the unpressed organs (cached floors), so the bed never lowers the spleen. Finished organ assets are not pressed.
        void BedOrgansUnderRisenSpleen()
        {
            if(!existing.Available||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSpleenBed")>=0)return;SpleenTopOffset();var centre=WorldToBlock.MultiplyPoint3x4(PreRiseSpleenPosition());float clearance=F("spleen.presentation_clearance","m"),bank=F("spleen.bed_bank_slope","ratio");
            var restMesh=spleen.GetComponent<MeshFilter>().sharedMesh;var restVertices=restMesh.vertices;var restNormals=restMesh.normals;var underside=new List<Vector3>();
            for(int i=0;i<restVertices.Length;i++)if(restNormals[i].y<0)underside.Add(restVertices[i]);if(underside.Count==0)throw new InvalidOperationException("Spleen has no underside");
            float cell=F("layer.depth_step","m")/2,lowestUnderside=float.PositiveInfinity;foreach(var q in underside)lowestUnderside=Mathf.Min(lowestUnderside,q.y);
            // The bank starts level and reaches its slope over the spleen's thickness (a bend with twice the radius of its edge). Starting at full
            // slope it left the spleen's outline as a straight crease in the organs, and the spleen's mesh rings as ribs.
            float edge=F("spleen.thickness","m")/2;float Bank(float away)=>away<2*edge?bank*away*away/(4*edge):bank*(away-edge);
            var clock=System.Diagnostics.Stopwatch.StartNew();var key=SpleenBedKey(centre,restMesh);var cache=BedCacheDisabled?null:LoadSpleenBedCache(key);SpleenBedCacheHit=cache!=null;
            var written=BedCacheWritePath!=null?new List<(string id,bool smooth,Vector3[] vertices)>():null;var organOf=new Dictionary<Mesh,string>();
            foreach(var id in referenceOrgans.Keys)if(id!="candidate50"){organOf[originalMeshes[id]]=id;organOf[smoothMeshes[id]]=id;}
            foreach(bool smooth in new[]{false,true})
            {
                var meshes=new List<(Mesh mesh,Transform frame)>();
                foreach(var id in referenceOrgans.Keys)if(id!="candidate50"){var mesh=smooth?smoothMeshes[id]:originalMeshes[id];meshes.Add((mesh,referenceOrgans[id].transform));}
                float floor=float.NegativeInfinity;
                foreach(var (mesh,frame) in meshes){var matrix=(WorldToBlock*frame.localToWorldMatrix);foreach(var local in mesh.vertices){var p=matrix.MultiplyPoint3x4(local);if(p.x>=centre.x+spleenRestBounds.min.x&&p.x<=centre.x+spleenRestBounds.max.x&&p.z>=centre.z+spleenRestBounds.min.z&&p.z<=centre.z+spleenRestBounds.max.z&&p.y>floor)floor=p.y;}}
                spleenOrganFloors[smooth?1:0]=floor;if(!float.IsFinite(floor))continue;float risenY=floor+clearance-spleenTopOffset;
                if(cache!=null){foreach(var (mesh,_) in meshes)if(cache.TryGetValue((organOf[mesh],smooth),out var cached)){mesh.vertices=cached;mesh.RecalculateNormals();mesh.RecalculateBounds();}continue;}
                // The pressed box reaches as far as an organ can stand above the bank, so the bed meets the untouched surface at its border. With a
                // fixed margin (spleen.thickness, 10 mm) the box ended while the organs were still above the bank and left a step there.
                float round=F("spleen.thickness","m"),margin=round; // round: height over which the bank runs into the untouched surface
                foreach(var (mesh,frame) in meshes){var matrix=(WorldToBlock*frame.localToWorldMatrix);foreach(var local in mesh.vertices){var p=matrix.MultiplyPoint3x4(local);
                    float dx=Mathf.Max(centre.x+spleenRestBounds.min.x-p.x,p.x-centre.x-spleenRestBounds.max.x,0),dz=Mathf.Max(centre.z+spleenRestBounds.min.z-p.z,p.z-centre.z-spleenRestBounds.max.z,0),away=Mathf.Sqrt(dx*dx+dz*dz);
                    if(away>margin&&p.y+round>risenY+lowestUnderside-clearance+Bank(away))margin=away;}}
                margin+=2*cell;float minX=centre.x+spleenRestBounds.min.x-margin,maxX=centre.x+spleenRestBounds.max.x+margin,minZ=centre.z+spleenRestBounds.min.z-margin,maxZ=centre.z+spleenRestBounds.max.z+margin;
                int nx=Mathf.CeilToInt((maxX-minX)/cell)+1,nz=Mathf.CeilToInt((maxZ-minZ)/cell)+1;Debug.Log("[SpleenBed] box margin="+(margin*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"mm cells="+nx+"x"+nz);
                // Envelope of the spleen underside lowered by the clearance, rising away from it up to spleen.bed_bank_slope (1 = 45-degree bank).
                var bed=new float[nx*nz];
                for(int iz=0;iz<nz;iz++)for(int ix=0;ix<nx;ix++)
                {
                    float x=minX+ix*cell,z=minZ+iz*cell,best=float.PositiveInfinity;
                    foreach(var q in underside){float dx=x-(centre.x+q.x),dz=z-(centre.z+q.z),v=risenY+q.y-clearance+Bank(Mathf.Sqrt(dx*dx+dz*dz));if(v<best)best=v;}
                    bed[iz*nx+ix]=best;
                }
                // Column tops per cell (dilated one cell, empty cells take the bed), so each column is compressed rather than flattened.
                var top=new float[nx*nz];for(int i=0;i<top.Length;i++)top[i]=float.NegativeInfinity;
                foreach(var (mesh,frame) in meshes){var matrix=(WorldToBlock*frame.localToWorldMatrix);foreach(var local in mesh.vertices){var p=matrix.MultiplyPoint3x4(local);int ix=Mathf.RoundToInt((p.x-minX)/cell),iz=Mathf.RoundToInt((p.z-minZ)/cell);if(ix>=0&&ix<nx&&iz>=0&&iz<nz&&p.y>top[iz*nx+ix])top[iz*nx+ix]=p.y;}}
                // Only organs reaching above bed - clearance are pressed, and only their vertices set the column bottoms, so organs lying
                // wholly below that level (the vessels) are left as they are.
                var reaching=new List<(Mesh mesh,Transform frame)>();
                foreach(var (mesh,frame) in meshes){var matrix=(WorldToBlock*frame.localToWorldMatrix);foreach(var local in mesh.vertices){var p=matrix.MultiplyPoint3x4(local);if(p.x>=minX&&p.x<=maxX&&p.z>=minZ&&p.z<=maxZ&&p.y>Sample(bed,p.x,p.z)-clearance){reaching.Add((mesh,frame));break;}}}
                // Column bottoms: the lowest pressed vertex, but never below the highest unpressed organ in the column (kidneys, vessels), so
                // pressed organs are not lowered into them; both dilated one cell, and never above bed - clearance.
                var bottom=new float[nx*nz];var obstacle=new float[nx*nz];for(int i=0;i<bottom.Length;i++){bottom[i]=float.PositiveInfinity;obstacle[i]=float.NegativeInfinity;}
                foreach(var (mesh,frame) in meshes){bool pressedOrgan=reaching.Contains((mesh,frame));var matrix=(WorldToBlock*frame.localToWorldMatrix);foreach(var local in mesh.vertices){var p=matrix.MultiplyPoint3x4(local);int ix=Mathf.RoundToInt((p.x-minX)/cell),iz=Mathf.RoundToInt((p.z-minZ)/cell);if(ix<0||ix>=nx||iz<0||iz>=nz)continue;int k=iz*nx+ix;if(pressedOrgan){if(p.y<bottom[k])bottom[k]=p.y;}else if(p.y>obstacle[k])obstacle[k]=p.y;}}
                var columnTop=new float[nx*nz];var columnBottom=new float[nx*nz];
                for(int iz=0;iz<nz;iz++)for(int ix=0;ix<nx;ix++){float best=float.NegativeInfinity,least=float.PositiveInfinity,under=float.NegativeInfinity;for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){int jx=ix+dx,jz=iz+dz;if(jx>=0&&jx<nx&&jz>=0&&jz<nz){best=Mathf.Max(best,top[jz*nx+jx]);least=Mathf.Min(least,bottom[jz*nx+jx]);under=Mathf.Max(under,obstacle[jz*nx+jx]);}}columnTop[iz*nx+ix]=Mathf.Max(best,bed[iz*nx+ix]-round);columnBottom[iz*nx+ix]=Mathf.Min(Mathf.Max(least,under),bed[iz*nx+ix]-clearance);}
                // One 3 x 3 mean, so the cells do not show as ribs on the pressed surface.
                var meanTop=new float[nx*nz];for(int iz=0;iz<nz;iz++)for(int ix=0;ix<nx;ix++){float sum=0;int count=0;for(int jz=Mathf.Max(iz-1,0);jz<=Mathf.Min(iz+1,nz-1);jz++)for(int jx=Mathf.Max(ix-1,0);jx<=Mathf.Min(ix+1,nx-1);jx++){sum+=columnTop[jz*nx+jx];count++;}meanTop[iz*nx+ix]=sum/count;}columnTop=meanTop;
                // Quadratic B-spline over 3 x 3 cells: its slope is continuous, while straight lines between the cells showed as facets one cell wide.
                float Sample(float[] grid,float x,float z)
                {
                    float fx=Mathf.Clamp((x-minX)/cell,0,nx-1),fz=Mathf.Clamp((z-minZ)/cell,0,nz-1),sum=0;int x0=Mathf.RoundToInt(fx),z0=Mathf.RoundToInt(fz);
                    float Weight(int step,float t)=>step==0?0.75f-t*t:0.5f*(0.5f+step*t)*(0.5f+step*t);
                    for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)sum+=Weight(dx,fx-x0)*Weight(dz,fz-z0)*grid[Mathf.Clamp(z0+dz,0,nz-1)*nx+Mathf.Clamp(x0+dx,0,nx-1)];
                    return sum;
                }
                // Each column [bottom, top] is scaled into [bottom, bed]: order along the column is kept, so no triangle collapses, and the gaps
                // between stacked organs shrink only by the column's own ratio. (Squeezing into a band of clearance height made those gaps
                // millimetre-thin on the 1.465x CT fit, and the stomach-liver contact guard then refused ordinary liver releases.)
                var pressed=new List<(Mesh mesh,Transform frame,float volumeBefore)>();
                foreach(var (mesh,frame) in reaching)
                {
                    var vertices=mesh.vertices;var toWorld=(WorldToBlock*frame.localToWorldMatrix);var toLocal=(frame.worldToLocalMatrix*BlockToWorld);bool changed=false;float volumeBefore=WorldVolume(mesh,toWorld);
                    for(int i=0;i<vertices.Length;i++)
                    {
                        var p=toWorld.MultiplyPoint3x4(vertices[i]);if(p.x<minX||p.x>maxX||p.z<minZ||p.z>maxZ)continue;
                        float b=Sample(bed,p.x,p.z),t=Mathf.Max(Sample(columnTop,p.x,p.z),p.y),over=t-b;if(over<=-round)continue;
                        // Rounded instead of a sharp rim where the bank meets the surface: never above the bed, and equal to it once the column stands more than round above it.
                        if(over<round)b=t-(over+round)*(over+round)/(4*round);
                        float lower=Mathf.Min(b-clearance,Sample(columnBottom,p.x,p.z));if(t<=b||p.y<=lower)continue;
                        p.y=lower+(p.y-lower)*(b-lower)/(t-lower);vertices[i]=toLocal.MultiplyPoint3x4(p);changed=true;
                    }
                    if(changed){mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateBounds();pressed.Add((mesh,frame,volumeBefore));}
                }
                RestorePressedVolume(pressed,meshes,minX,maxX,minZ,maxZ,round,smooth);
                if(written!=null)foreach(var (mesh,_,_) in pressed)written.Add((organOf[mesh],smooth,mesh.vertices));
            }
            Debug.Log("DCL_SPLEEN_BED_CACHE "+(cache!=null?"HIT":"COMPUTED")+" ms="+clock.ElapsedMilliseconds);
            if(written!=null){WriteSpleenBedCache(BedCacheWritePath,key,written);Application.Quit(0);}
        }
        // Signed volume of a closed mesh in world space (divergence theorem), taken about the mesh centre for float precision.
        static float WorldVolume(Mesh mesh,Matrix4x4 toWorld)
        {
            var vertices=mesh.vertices;var triangles=mesh.triangles;var o=toWorld.MultiplyPoint3x4(mesh.bounds.center);double sum=0;
            for(int i=0;i<triangles.Length;i+=3)
            {
                Vector3 a=toWorld.MultiplyPoint3x4(vertices[triangles[i]])-o,b=toWorld.MultiplyPoint3x4(vertices[triangles[i+1]])-o,c=toWorld.MultiplyPoint3x4(vertices[triangles[i+2]])-o;
                sum+=(double)a.x*((double)b.y*c.z-(double)b.z*c.y)-(double)a.y*((double)b.x*c.z-(double)b.z*c.x)+(double)a.z*((double)b.x*c.y-(double)b.y*c.x);
            }
            return (float)(sum/6);
        }
        // The press removes the volume of the squeezed band. Give it back by moving every vertex outside the pressed box along its outward normal
        // by one uniform distance, solved from the measured loss by bisection. The organ contact witnesses are the vertices within
        // 2 x explore.organ_contact_max_displacement of another organ (SampledOrganContact, BowelLiverWitness): those do not move, and every other
        // vertex moves at most half of its distance beyond that range (the two facing surfaces share it), so the witness sets and contact
        // states stay as they were after the press. No new number: the distance is
        // derived, the search stops at needle.float_tolerance, and it must fit within finish.maximum_displacement or loading fails.
        void RestorePressedVolume(List<(Mesh mesh,Transform frame,float volumeBefore)> pressed,List<(Mesh mesh,Transform frame)> all,float minX,float maxX,float minZ,float maxZ,float ramp,bool smooth)
        {
            if(pressed.Count==0)return;var clock=System.Diagnostics.Stopwatch.StartNew();
            float limit=F("finish.maximum_displacement","m"),tolerance=F("needle.float_tolerance","m"),contactRange=2*F("explore.organ_contact_max_displacement","m");var inv=System.Globalization.CultureInfo.InvariantCulture;
            bool Free(Vector3 p)=>p.x<minX||p.x>maxX||p.z<minZ||p.z>maxZ;
            // The move fades in over the ramp outside the box; at full size right at the border it left a line of its own height there.
            float Share(Vector3 p){float dx=Mathf.Max(minX-p.x,p.x-maxX,0),dz=Mathf.Max(minZ-p.z,p.z-maxZ,0);return Mathf.Clamp01(Mathf.Sqrt(dx*dx+dz*dz)/ramp);}
            // Distance fields of every organ in its pressed, not yet restored state, so all caps come from one consistent configuration.
            var fields=new List<(Mesh mesh,SignedMeshDistance field,Bounds bounds)>();long fieldMs,queryMs=0,solveMs=0;
            // Mesh reads stay on the main thread; the pure C# distance builds and queries run in parallel and give the same values in any order.
            var inputs=new (Vector3[] world,int[] triangles)[all.Count];var built=new SignedMeshDistance[all.Count];
            for(int k=0;k<all.Count;k++){var (mesh,frame)=all[k];var local=mesh.vertices;var world=new Vector3[local.Length];var matrix=(WorldToBlock*frame.localToWorldMatrix);for(int i=0;i<local.Length;i++)world[i]=matrix.MultiplyPoint3x4(local[i]);inputs[k]=(world,mesh.triangles);}
            System.Threading.Tasks.Parallel.For(0,all.Count,k=>built[k]=new SignedMeshDistance(inputs[k].world,inputs[k].triangles,tolerance));
            for(int k=0;k<all.Count;k++){var bounds=GeometryUtility.CalculateBounds(inputs[k].world,Matrix4x4.identity);bounds.Expand((contactRange+limit*2)*2);fields.Add((all[k].mesh,built[k],bounds));}
            fieldMs=clock.ElapsedMilliseconds;
            foreach(var (mesh,frame,volumeBefore) in pressed)
            {long start=clock.ElapsedMilliseconds;
                var toWorld=(WorldToBlock*frame.localToWorldMatrix);var toLocal=(frame.worldToLocalMatrix*BlockToWorld);float volumePressed=WorldVolume(mesh,toWorld),loss=volumeBefore-volumePressed;if(!(loss>0))continue;
                var local=mesh.vertices;var world=new Vector3[local.Length];for(int i=0;i<local.Length;i++)world[i]=toWorld.MultiplyPoint3x4(local[i]);
                // Welded area-weighted world normals, so split seam vertices move together and no crack opens.
                var weld=new Dictionary<Vector3,int>();var group=new int[local.Length];for(int i=0;i<local.Length;i++){if(!weld.TryGetValue(local[i],out var g)){g=weld.Count;weld.Add(local[i],g);}group[i]=g;}
                var sum=new Vector3[weld.Count];var triangles=mesh.triangles;
                for(int t=0;t<triangles.Length;t+=3){Vector3 a=world[triangles[t]],b=world[triangles[t+1]],c=world[triangles[t+2]];var n=Vector3.Cross(b-a,c-a);sum[group[triangles[t]]]+=n;sum[group[triangles[t+1]]]+=n;sum[group[triangles[t+2]]]+=n;}
                // Divide explicitly: Vector3.normalized returns zero below 1e-5, and summed face areas of millimetre triangles are that small.
                var normal=new Vector3[local.Length];var cap=new float[local.Length];int capped=0;
                for(int i=0;i<local.Length;i++){var n=sum[group[i]];float length=n.magnitude;normal[i]=length>0?n/length:Vector3.zero;}
                System.Threading.Tasks.Parallel.For(0,local.Length,i=>
                {
                    if(!Free(world[i]))return;float gap=float.PositiveInfinity;
                    foreach(var (other,field,bounds) in fields){if(other==mesh||!bounds.Contains(world[i]))continue;gap=field.TryDistance(world[i],out float d)?Mathf.Min(gap,d):0;}
                    cap[i]=Mathf.Clamp((gap-contactRange)/2,0,limit);
                });
                for(int i=0;i<local.Length;i++)if(Free(world[i])&&cap[i]<limit)capped++;
                queryMs+=clock.ElapsedMilliseconds-start;start=clock.ElapsedMilliseconds;
                float Gain(float distance){var moved=new Vector3[local.Length];for(int i=0;i<local.Length;i++)moved[i]=cap[i]>0?toLocal.MultiplyPoint3x4(world[i]+normal[i]*Mathf.Min(distance*Share(world[i]),cap[i])):local[i];mesh.vertices=moved;return WorldVolume(mesh,toWorld)-volumePressed;}
                if(Gain(limit)<loss)throw new InvalidOperationException("Volume of "+frame.name+" cannot be restored within finish.maximum_displacement");
                float lo=0,hi=limit;while(hi-lo>tolerance){float mid=(lo+hi)/2;if(Gain(mid)<loss)lo=mid;else hi=mid;}
                float restored=Gain(hi)+volumePressed;mesh.RecalculateNormals();mesh.RecalculateBounds();solveMs+=clock.ElapsedMilliseconds-start;
                Debug.Log("[SpleenBed] organ="+frame.name+" smooth="+smooth+" volumeBefore="+(volumeBefore*1e6f).ToString("F2",inv)+"cm3 pressed="+(volumePressed*1e6f).ToString("F2",inv)+"cm3 loss="+(loss/volumeBefore*100).ToString("F3",inv)+"% restored="+(restored*1e6f).ToString("F2",inv)+"cm3 offset="+(hi*1000).ToString("F3",inv)+"mm gapCapped="+capped+"/"+local.Length);
            }
            Debug.Log("[SpleenBed] restore smooth="+smooth+" ms="+clock.ElapsedMilliseconds+" fieldMs="+fieldMs+" queryMs="+queryMs+" solveMs="+solveMs);
        }
        void UpdateSupportedSpleenPosition()
        {
            // Stage 23: the supported centre keeps the spleen.scale.y height. The thin spleen's medial (hilar) border is at its mid-plane, so
            // it stays where the hilar branches and their judgement line were built; centred at spleen.thickness/2 the border hung past the
            // support's edge and the guided division cuff fell below hilar.cuff_length_min (SELFTEST-BUILD-159..162). The thinner body rests
            // up to (scale.y - thickness)/2 off the support, within the spleen's displacement bound (scale.y x motion.max_fraction).
            supportedSpleenPosition=supportSurface.position+supportSurface.rotation*Vector3.up*(F("spleen.scale.y","m")/2);
            supportedSpleenPosition+=Vector3.up*SupportLift(supportedSpleenPosition,SpleenRest);
        }
        // Rise needed so every spleen vertex at this supported pose clears the cloth and patient surface.
        float SupportLift(Vector3 position,Quaternion rotation)
        {
            float lift=0;foreach(var vertex in spleen.GetComponent<MeshFilter>().sharedMesh.vertices)
            {var p=position+rotation*vertex;float z=p.z-(existing.Available?existing.FieldZ:0);float floor=procedureVisuals.ClothHeightWithPatient(p.x,z,out float patient,out float patientZ);if(patientZ!=p.z)patient=existing.PatientHeight(p.x,p.z);if(float.IsFinite(patient))floor=Mathf.Max(floor,patient);lift=Mathf.Max(lift,floor-p.y);}
            return lift;
        }
        // Exposure traction on the supported spleen: straight-line branch strain relative to each branch's supported resting length.
        // shortcut: same engineering tether as free spleen pulls, not measured hilar mechanics.
        public bool TryExposureTension(Vector2 start,Vector2 end,out float tension,out Vector3 offset)
        {
            tension=0;offset=Vector3.zero;
            if(!ExposureAnchors(out var origins,out var attachments,out var lengths)||!PointerOnPlane(start,out var a)||!PointerOnPlane(end,out var b))return false;
            var limited=TissueTether.Limit(origins,attachments,lengths,b-a,spleenTetherSlack,spleenTetherMaximum,out tension);
            offset=limited+Vector3.up*SupportLift(supportedSpleenPosition+limited,SpleenRest);return true;
        }
        // Pedicle anchors of the supported spleen. PedicleHilum walks the spleen section mesh, so the guide search
        // computes these once per state instead of once per measured drag (about 12 ms each, hundreds per search).
        bool ExposureAnchors(out Vector3[] origins,out Vector3[] attachments,out float[] lengths)
        {
            origins=attachments=null;lengths=null;if(stage!=8||!SpleenSupported||SpleenRemoved)return false;
            origins=PedicleOrigins();attachments=SpleenAttachments(supportedSpleenPosition);lengths=new float[origins.Length];
            for(int i=0;i<lengths.Length;i++)lengths[i]=Vector3.Distance(origins[i],attachments[i]);return true;
        }
        bool ExposureTensionAt(Vector2 start,Vector2 end,Vector3[] origins,Vector3[] attachments,float[] lengths,out float tension)
        {
            tension=0;if(!PointerOnPlane(start,out var a)||!PointerOnPlane(end,out var b))return false;
            TissueTether.Limit(origins,attachments,lengths,b-a,spleenTetherSlack,spleenTetherMaximum,out tension);return true;
        }
        public Vector3 ExposureOffset=>exposureOffset;
        // Patient-side path plus the organ-side hilum point of one educational branch, in world space.
        Vector3[] HilarVesselLine(int branch){var path=vesselPaths[branch];var line=new Vector3[path.Length+1];Array.Copy(path,line,path.Length);line[path.Length]=PedicleHilum(branch);
            // A cut vessel ends at its stump. Places along it stay shares of the whole vessel, so the line runs on, unseen, to where the whole one would end.
            if(BranchCut(branch)&&path.Length>1){float stump=0,cut=Mathf.Max(session.Hilar(branch).Cut,.05f);for(int i=1;i<path.Length;i++)stump+=Vector3.Distance(path[i-1],path[i]);line[path.Length]=path[path.Length-1]+(path[path.Length-1]-path[path.Length-2]).normalized*(stump*(1-cut)/cut);}
            return line;}
        bool PointerAtHeight(Vector2 screen,float height,out Vector3 point){var ray=cameraView.ScreenPointToRay(screen);point=default;if(!new Plane(Vector3.up,new Vector3(0,height,0)).Raycast(ray,out float distance))return false;point=ray.GetPoint(distance);return true;}
        Vector3 HilarBranchCentre(int branch){if(BranchCut(branch)&&vesselPaths[branch].Length>1)return StumpPoint(branch); // the line runs on, unseen
            var line=HilarVesselLine(branch);return (line[0]+line[line.Length-1])/2;}
        internal Vector3 HilarBranchCentreForTest(int branch)=>HilarBranchCentre(branch);
        bool HilarBranchReady(int branch)=>(stage==8||stage==9)&&!home&&!complete&&branch>=0&&branch<vesselPaths.Count&&vesselPaths[branch].Length>0;
        // Where a click lands along the branch: 0 at the patient origin, 1 at the hilum. False when the click is off the vessel.
        public bool TryVesselFraction(int branch,Vector2 screen,out float fraction)
        {
            if(VesselScreenDistance(branch,screen,out fraction)<=F("target.acquire_radius","px"))return true;fraction=0;return false;
        }
        float VesselScreenDistance(int branch,Vector2 screen,out float fraction)
        {
            fraction=0;if(!HilarBranchReady(branch))return float.PositiveInfinity;var line=HilarVesselLine(branch);
            float total=0,bestArc=0,best=float.PositiveInfinity;
            int drawn=BranchCut(branch)?line.Length-1:line.Length; // nothing to touch beyond the stump
            for(int i=1;i<line.Length;i++)
            {
                float length=Vector3.Distance(line[i-1],line[i]);Vector3 a=cameraView.WorldToScreenPoint(line[i-1]),b=cameraView.WorldToScreenPoint(line[i]);
                if(i<drawn&&a.z>0&&b.z>0){Vector2 a2=a,b2=b,d=b2-a2;float s=d.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(screen-a2,d)/d.sqrMagnitude):0;float distance=Vector2.Distance(screen,a2+d*s);if(distance<best){best=distance;bestArc=total+s*length;}}
                total+=length;
            }
            if(total<=0)return float.PositiveInfinity;fraction=bestArc/total;return best;
        }
        // Height of the vessel sample nearest the pointer on screen; the branch descends to the pad, so one fixed plane misplaces strokes.
        float VesselHeightUnder(int branch,Vector2 screen)
        {
            var line=HilarVesselLine(branch);float best=float.PositiveInfinity,height=line[line.Length-1].y;
            for(int i=1;i<line.Length;i++)for(int k=0;k<=8;k++){var p=Vector3.Lerp(line[i-1],line[i],k/8f);Vector3 s=cameraView.WorldToScreenPoint(p);if(s.z<=0)continue;float d=Vector2.Distance(screen,s);if(d<best){best=d;height=p.y;}}
            return height;
        }
        // A spreading stroke on the horizontal plane through the vessel under the pointer: its length and its clearance from the vessel surface.
        public bool TryDissectStroke(int branch,Vector2 start,Vector2 end,out float clearance,out float spread)
        {
            clearance=spread=0;if(!HilarBranchReady(branch))return false;float height=VesselHeightUnder(branch,start);
            if(!PointerAtHeight(start,height,out var a)||!PointerAtHeight(end,height,out var b))return false;
            spread=Vector3.Distance(a,b);var line=HilarVesselLine(branch);clearance=Mathf.Max(0,HilarVesselRod.PolylineClearance(line,VesselHalfWidths(branch,line.Length),a,b,0));
            return clearance<=F("hilar.dissect_reach","m");
        }
        // Clamp jaws close across the stroke; they are perpendicular when the stroke is within tolerance of 90 degrees to the local vessel on screen.
        public bool ClampPerpendicular(int branch,Vector2 start,Vector2 end)
        {
            if(!HilarBranchReady(branch)||(end-start).sqrMagnitude<=0)return false;var line=HilarVesselLine(branch);
            Vector2 a=cameraView.WorldToScreenPoint(line[line.Length-2]),b=cameraView.WorldToScreenPoint(line[line.Length-1]);if((b-a).sqrMagnitude<=0)return false;
            return Mathf.Abs(90-Vector2.Angle(b-a,end-start))<=F("hilar.clamp_angle_tolerance","deg");
        }
        // Nearest on-screen vessel sample and the local vessel direction there.
        bool VesselScreenFrame(int branch,Vector2 screen,out Vector2 point,out Vector2 direction)
        {
            point=direction=default;if(!HilarBranchReady(branch))return false;var line=HilarVesselLine(branch);float best=float.PositiveInfinity;
            for(int i=1;i<line.Length;i++){Vector3 a=cameraView.WorldToScreenPoint(line[i-1]),b=cameraView.WorldToScreenPoint(line[i]);if(a.z<=0||b.z<=0||((Vector2)(b-a)).sqrMagnitude<=0)continue;
             Vector2 a2=a,d2=(Vector2)(b-a);var p=a2+d2*Mathf.Clamp01(Vector2.Dot(screen-a2,d2)/d2.sqrMagnitude);float d=Vector2.Distance(screen,p);if(d<best){best=d;point=p;direction=d2.normalized;}}
            return best<float.PositiveInfinity;
        }
        // Ligature pass: the stroke starts and ends on opposite sides of the branch near the working point, so the thread went around it.
        public bool LigatureEncircles(int branch,Vector2 start,Vector2 end)
        {
            // The stroke must cross the projected vessel; a side test against one segment fails on short, bent on-screen vessels.
            // The stage-8 pass is judged around the same target the guide draws (TargetScreenPoint), not around the
            // centreline polyline: the target can sit a vessel radius off the projected polyline (branch 3 at the
            // zoomed side view: 12.5 px), which pushed the guide's own start past the acquire radius.
            if(!VesselScreenFrame(branch,start,out var point,out var direction))return false;
            var anchor=point;
            if(stage==8&&!session.Hilar(branch).Bleeding){var step=(HilarSubstep)(NextHilar%HilarBranch.ControlSubsteps);if(step==HilarSubstep.PassFirst||step==HilarSubstep.PassSecond){anchor=TargetScreenPoint(NextHilar);if(!VesselScreenFrame(branch,anchor,out _,out direction))return false;}}
            if(MeasureInstrumentForTest)Debug.Log("DCL_LIGATURE_PASS_PROBE branch="+branch+" start="+start.ToString("F1")+" end="+end.ToString("F1")+" anchor="+anchor.ToString("F1")+" direction="+direction.ToString("F3")+" startDistance="+Vector2.Distance(start,anchor).ToString("F1")+" endDistance="+Vector2.Distance(end,anchor).ToString("F1"));
            if(Vector2.Distance(start,anchor)>F("target.acquire_radius","px")||Vector2.Distance(end,anchor)>F("ligation.release_radius","px"))return false;
            static float Cross(Vector2 u,Vector2 v)=>u.x*v.y-u.y*v.x;
            var line=HilarVesselLine(branch);
            for(int i=1;i<line.Length;i++)
            {
                Vector3 p=cameraView.WorldToScreenPoint(line[i-1]),q=cameraView.WorldToScreenPoint(line[i]);if(p.z<=0||q.z<=0)continue;
                Vector2 p2=p,q2=q;if(Cross(q2-p2,start-p2)*Cross(q2-p2,end-p2)<0&&Cross(end-start,p2-start)*Cross(end-start,q2-start)<=0)return true;
            }
            // Off the polyline (the target a radius away, the hilum end, a vertex) no segment straddles the stroke;
            // the vessel line through the anchor decides, within the radii checked above.
            return Cross(direction,start-anchor)*Cross(direction,end-anchor)<0;
        }
        // Knot tightening: pull length along the thread, on the plane through the vessel under the knot, over the full-tension pull.
        public bool TryTieTension(int branch,Vector2 start,Vector2 end,out float tension)
        {
            tension=0;if(!HilarBranchReady(branch))return false;float height=VesselHeightUnder(branch,start);
            if(!PointerAtHeight(start,height,out var a)||!PointerAtHeight(end,height,out var b))return false;
            tension=Mathf.Clamp01(Vector3.Distance(a,b)/F("hilar.tie_pull_full","m"));return true;
        }
        // Knot judgement (surgery lecture B6, warnings only). The support hand holds its end across the vessel at mid-band tension on the
        // side opposite the operative hand, so the learner's pull direction and tension are judged against it (H117).
        int knotFinishBranch=-1,knotFinishLoop,knotFinishSide=1;
        internal void SetKnotFinishing(int branch,int loop,int side)
        {
            bool other=branch!=knotFinishBranch||loop!=knotFinishLoop;knotFinishBranch=branch;knotFinishLoop=loop;knotFinishSide=side;
            if(other&&stage==8)UpdateVascularControls();
        }
        // The hands or the scissors are at the thread of a knot still open: it is drawn long, without the short cut ends. With any other tool the
        // knot shows its short ends.
        bool KnotThreadHeld=>stage==8&&knotFinishBranch>=0&&(session.SelectedTool==6||session.SelectedTool==7);
        public float KnotSupportTension{get{var r=HilarRules;return (r.tieTensionMin+r.tieTensionMax)/2;}}
        // Closure knots (surgery lecture, user 2026-12-04): the hilar tie's throw minimum; skin tags suture.skin_tag_min..max (study deck "about
        // 1 cm"), fascia and subcutis the soft-tissue hilar.knot_tag_min..max.
        public (int throws,float tagMin,float tagMax) SutureKnotRules=>((int)F("hilar.knot_min_throws","count"),stage==13?F("suture.skin_tag_min","m"):F("hilar.knot_tag_min","m"),stage==13?F("suture.skin_tag_max","m"):F("hilar.knot_tag_max","m"));
        public Vector2 SutureKnotScreenPoint=>ActiveClosure!=null?(Vector2)cameraView.WorldToScreenPoint(ActiveClosure.CurrentKnot):new Vector2(float.NaN,float.NaN);
        // Screen direction of the surgeon's left across the wound at the knot; a throw dragged along it is side +1.
        public Vector2 SutureThrowScreenDirection{get{if(ActiveClosure==null)return Vector2.zero;var k=ActiveClosure.CurrentKnot;Vector2 a=cameraView.WorldToScreenPoint(k),b=cameraView.WorldToScreenPoint(k+ActiveClosure.SurgeonLeftDirection*F("cut.half_width","m"));return (b-a).normalized;}}
        public int SutureThrowSide(Vector2 from,Vector2 to)=>Vector2.Dot(to-from,SutureThrowScreenDirection)>=0?1:-1;
        public bool TryCutTag(Vector2 screen,out float metres){metres=0;if(ActiveClosure==null||!ActiveClosure.NearCutTail(screen,cameraView,AcquireRadiusPixels,out var point))return false;metres=ActiveClosure.CutTag(point);return float.IsFinite(metres);}
        internal Vector2 SutureCutTailScreenForTest(float metres)=>ActiveClosure!=null?(Vector2)cameraView.WorldToScreenPoint(ActiveClosure.CutTailPointForTest(metres)):Vector2.zero;
        public (float opposite,float balance,int throws,float tagMin,float tagMax) KnotRules=>(F("hilar.knot_opposite_tolerance","deg"),F("hilar.knot_balance_tolerance","ratio"),(int)F("hilar.knot_min_throws","count"),F("hilar.knot_tag_min","m"),F("hilar.knot_tag_max","m"));
        bool KnotFrame(int branch,float fraction,out Vector3 knot,out Vector3 across)
        {
            across=default;knot=default;if(!HilarBranchReady(branch))return false;VesselFrameAt(branch,fraction,out knot,out var tangent);
            across=Vector3.Cross(Vector3.up,tangent);across.y=0;if(across.sqrMagnitude<1e-10f)return false;across.Normalize();return true;
        }
        Vector3 KnotSupportEnd(Vector3 knot,Vector3 across,Vector3 operative)
        {float side=Vector3.Dot(operative-knot,across)>=0?-1:1;return knot+across*(side*KnotSupportTension*F("hilar.tie_pull_full","m"));}
        // Angle between the operative pull and straight across the vessel away from the support end (0 = exactly opposite), and its side.
        public bool TryKnotPull(int branch,int loop,Vector2 start,Vector2 end,out float offOpposite,out int side)
        {
            offOpposite=0;side=0;if(!KnotFrame(branch,HilarTieFraction(branch,loop),out _,out var across))return false;float height=VesselHeightUnder(branch,start);
            if(!PointerAtHeight(start,height,out var a)||!PointerAtHeight(end,height,out var b))return false;var pull=b-a;pull.y=0;if(pull.sqrMagnitude<1e-12f)return false;
            side=Vector3.Dot(pull,across)>=0?1:-1;offOpposite=Vector3.Angle(pull,across*side);return true;
        }
        public Vector2 KnotScreenPoint(int branch,int loop)=>KnotFrame(branch,HilarTieFraction(branch,loop),out var knot,out _)?(Vector2)cameraView.WorldToScreenPoint(knot):new Vector2(float.NaN,float.NaN);
        // Tag length where the scissors cut a displayed tail: distance from the knot in the knot's horizontal plane.
        public bool TryTagLength(int branch,int loop,Vector2 screen,out float metres)
        {
            metres=0;if(!KnotFrame(branch,HilarTieFraction(branch,loop),out var knot,out _)||!PointerAtHeight(screen,knot.y,out var p))return false;
            metres=Vector3.Distance(p,knot);return float.IsFinite(metres);
        }
        // The finished knot's tails lie straight across the vessel at the tie reach (as drawn for the scissors).
        public bool NearTieTail(Vector2 screen)
        {
            if(knotFinishBranch<0||!KnotFrame(knotFinishBranch,HilarTieFraction(knotFinishBranch,knotFinishLoop),out var knot,out var across))return false;float reach=F("hilar.tie_pull_full","m")*KnotSupportTension;
            Vector2 a=cameraView.WorldToScreenPoint(knot-across*reach),b=cameraView.WorldToScreenPoint(knot+across*reach);var ab=b-a;
            float u=ab.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(screen-a,ab)/ab.sqrMagnitude):0;return Vector2.Distance(screen,a+ab*u)<=AcquireRadiusPixels;
        }
        internal Vector2 KnotTailPointForTest(int branch,int loop,float metres)=>KnotFrame(branch,HilarTieFraction(branch,loop),out var knot,out var across)?(Vector2)cameraView.WorldToScreenPoint(knot+across*(knotFinishSide*metres)):Vector2.zero;
        public Vector2 VesselNormalForTest(int branch,Vector2 screen)=>VesselScreenFrame(branch,screen,out _,out var direction)?new Vector2(-direction.y,direction.x):Vector2.zero;
        public Vector2 VesselScreenPointForTest(int branch,float fraction)=>cameraView.WorldToScreenPoint(VesselPointAt(branch,fraction));
        Vector3 VesselPointAt(int branch,float fraction)
        {
            var line=HilarVesselLine(branch);float total=0;for(int i=1;i<line.Length;i++)total+=Vector3.Distance(line[i-1],line[i]);float target=fraction*total;
            for(int i=1;i<line.Length;i++){float length=Vector3.Distance(line[i-1],line[i]);if(target<=length||i==line.Length-1)return Vector3.Lerp(line[i-1],line[i],length>0?Mathf.Clamp01(target/length):0);target-=length;}
            return line[line.Length-1];
        }
        // Pooled blood at each bleeding branch: at the cut once divided, otherwise at the hilum where traction or dissection tore the vessel.
        readonly List<GameObject> bleeds=new List<GameObject>();readonly List<GameObject> bleedsOnSpleen=new List<GameObject>();int bleedingShown;(int mask,int slow,int clamped,int cut,Vector3 offset) bleedsShown;readonly List<GameObject> vesselClamps=new List<GameObject>();internal int VesselClampsForTest=>vesselClamps.Count;Vector3 bleedsDrawnAt;float bleedsMovedAt;
        public int VisibleBleedCount{get{int n=0;for(int b=0;b<vesselPaths.Count;b++)if((bleedingShown>>b&1)!=0&&HilarBranchReady(b))n++;return bleeds.Count==0?0:n;}}internal int BloodPoolsForTest=>bleeds.Count;
        // mask: vessels that bleed at the patient's side, slow: those that only ooze or are pressed, drawn half as wide; clamped: held by a hemostat, only
        // the organ's side still runs.
        public void ShowHilarBleeding(int mask,int slow,int clamped)
        {
            // The blood moves with the vessel ends: a torn vessel that is then cut, and the spleen pulled for another vessel.
            int cut=0;for(int b=0;b<vesselPaths.Count;b++)if(BranchCut(b))cut|=1<<b;var shown=(mask,slow,clamped,cut,exposureOffset);
            // Drawing takes about 5 ms, too long for every frame of a pull: until the spleen has stood still for a moment, the blood at its side only moves along.
            if(mask==bleedsShown.mask&&slow==bleedsShown.slow&&clamped==bleedsShown.clamped&&cut==bleedsShown.cut&&bleeds.Count>0)
            {
                if(exposureOffset!=bleedsShown.offset){foreach(var g in bleedsOnSpleen)g.transform.position+=exposureOffset-bleedsShown.offset;bleedsShown=shown;bleedsMovedAt=Time.unscaledTime;return;}
                if(exposureOffset==bleedsDrawnAt||Time.unscaledTime-bleedsMovedAt<.25f)return;
            }
            else if(shown.Equals(bleedsShown))return;
            bleedsShown=shown;bleedsDrawnAt=exposureOffset;bleedsOnSpleen.Clear();bleedingShown=mask;foreach(var g in bleeds){var own=g.GetComponent<MeshFilter>().sharedMesh;if(own.name=="Blood run")Destroy(own);Discard(g);}bleeds.Clear();foreach(var g in vesselClamps)Discard(g);vesselClamps.Clear();
            for(int b=0;b<vesselPaths.Count;b++)if(((mask|clamped|slow)>>b&1)!=0&&HilarBranchReady(b))
            {
                float full=F("hilar.bleed_diameter","m"),size=(slow>>b&1)!=0?full/2:full;
                if((clamped>>b&1)!=0)vesselClamps.Add(PlaceStumpClamp(b,BranchCut(b)?-1:session.Hilar(b).ClampedAt));
                if((mask>>b&1)!=0){bleeds.Add(BranchCut(b)?BloodRun(b,StumpPoint(b),StumpPoint(b)-vesselPaths[b][vesselPaths[b].Length-2],size,true,(slow>>b&1)!=0?2:3.5f):Shape("Bleeding branch "+b,PrimitiveType.Sphere,PedicleHilum(b),new Vector3(size,size/4,size),bloodMat));if(!BranchCut(b))bleedsOnSpleen.Add(bleeds[bleeds.Count-1]);}
                // Without a hemostat on the spleen's side the organ's own blood runs back out of that end too; how much is not known, so it is drawn smaller and not counted.
                if(BranchCut(b)&&ControlDone(b)<=(int)HilarSubstep.Clamp&&!SpleenRemoved){bleeds.Add(BloodRun(b,OrganStubEnd(b),OrganStubEnd(b)-PedicleHilum(b),full/2,false));bleedsOnSpleen.Add(bleeds[bleeds.Count-1]);}
            }
        }
        // Screen stroke along the working end of the vessel, offset sideways by the given surface clearance; the caller reads the measured result.
        public bool DissectStrokeForTest(int branch,float offset,float length,out Vector2 start,out Vector2 end)
        {
            var line=HilarVesselLine(branch);Vector3 p=line[line.Length-2],q=line[line.Length-1],tangent=q-p;tangent.y=0;tangent.Normalize();var side=Vector3.Cross(Vector3.up,tangent).normalized;
            var radii=VesselHalfWidths(branch,line.Length);var centre=(p+q)/2;var a=centre+side*(Mathf.Max(radii[line.Length-2],radii[line.Length-1])+offset)-tangent*length/2;
            start=cameraView.WorldToScreenPoint(a);end=cameraView.WorldToScreenPoint(a+tangent*length);return tangent.sqrMagnitude>0;
        }
        // The assist hand keeps the accepted traction until the branch is ligated; stage changes release it.
        // redraw: false when ShowAction redraws the scene right after.
        public void SetExposureOffset(Vector3 offset,bool redraw=true)
        {
            if(!float.IsFinite(offset.x)||!float.IsFinite(offset.y)||!float.IsFinite(offset.z))throw new ArgumentException("Nonfinite exposure offset");
            exposureOffset=offset;if(SpleenSupported&&!SpleenRemoved){spleen.transform.position=SupportedSpleenPosition;if(redraw)UpdatePediclesAndControls();}
        }
        // Smooth rise into the opening after the omentum retraction, with the same damping as the spleen's return after a release.
        // ResetSpleenPose keeps the current in-situ position while it runs; any grab, stage change or support ends it.
        bool spleenRising;internal bool SpleenRising=>spleenRising;
        internal void FinishSpleenRiseForTest(){for(int i=0;i<10000&&spleenRising;i++)TickSpleenRise(Time.fixedDeltaTime);if(spleenRising)throw new InvalidOperationException("Spleen rise did not settle");}
        void TickSpleenRise(float step)
        {
            if(!spleenRising)return;if(stage!=6||home||complete||SpleenSupported||SpleenRemoved||spleenAnchorBound||!float.IsFinite(step)||step<=0){spleenRising=false;return;}
            var target=OperativeSpleenPosition();spleen.transform.position=Vector3.Lerp(target,spleen.transform.position,Mathf.Pow(F("spleen.motion.damping","ratio"),step/Time.fixedDeltaTime));
            if(Vector3.Distance(spleen.transform.position,target)<=F("needle.float_tolerance","m")){spleen.transform.position=target;spleenRising=false;}
            FollowSpleen(!spleenRising);
        }
        void ResetSpleenPose()
        {spleenPoseReturning=false;spleenSettling=false;if(stage!=6||home||complete||spleenAnchorBound)spleenRising=false;if(SpleenSupported)UpdateSupportedSpleenPosition();spleen.transform.position=SpleenRemoved?removedSpleenPosition:SpleenSupported?SupportedSpleenPosition:spleenRising?spleen.transform.position:OperativeSpleenPosition();spleen.transform.rotation=SpleenSupported?SpleenRest:SpleenRemoved?Quaternion.identity:CtBlockTurn;}
        // #225 far wall: the CT block pitch (ct.fit.<patient>_pitch). The in-situ spleen lies in the block, so it takes this turn (its top
        // then runs parallel to the rising skin instead of one end showing above it), and free-organ drags are turned by it so a screen
        // drag moves an organ along the pitched block as it did along the level one, not down into its neighbours. The removed specimen lies
        // level on its tray (ResetSpleenPose). Identity without a pitch.
        // Left is +x for the patient on its back with the head at +z: spleen and stomach lie there, the caudal vena cava on the other side.
        internal void CheckOrganSidesForTest()
        {
            float Side(string id){float sum=0;var v=originalMeshes[id].vertices;foreach(var p in v)sum+=p.x;return sum/v.Length;}
            float spleenX=InSituSpleenPosition().x,stomach=Side("stomach"),cava=Side("vein");
            if(!(spleenX>0&&stomach>0&&cava<0))throw new InvalidOperationException("Organs are not on the patient's own sides: spleen="+spleenX+" stomach="+stomach+" vena cava="+cava);
        }
        Quaternion CtBlockTurn=>profile!=null?profile.OrganTurn:Quaternion.identity;
        // Sterile cover of the Mayo plate: a cloth over the plate with rounded corners that hangs over its edge in shallow folds. Where the plate reaches over
        // the table, the cover ends on the drape instead of hanging through it.
        // It is the cloth of the drape, with its weave laid along the hanging sides and the light that the drapes and the floor throw back onto them:
        // without that light the front was almost black.
        GameObject StandCover(Bounds plate)
        {
            float corner=F("stand.cover_corner","m"),bend=F("stand.cover_bend","m"),hang=F("stand.cover_hang","m"),fold=F("stand.cover_fold","m"),pitch=F("stand.cover_fold_pitch","m"),over=F("stand.cover_thickness","m"),pleat=F("stand.cover_pleat","m"),fieldZ=existing.FieldZ;int pleats=(int)F("stand.cover_pleats","count");
            const int arc=32,turn=6,fall=12,edge=48;var path=new List<Vector3>();var side=new List<Vector3>();var gather=new List<float>();var gap=new List<float>(); // mesh resolution only; gap: how far a corner column lies behind the crest of its pleat, 0 to 1
            float hx=plate.extents.x+over-corner,hz=plate.extents.z+over-corner;
            for(int q=0;q<4;q++)
            {
                var c=new Vector3(q==0||q==3?hx:-hx,0,q<2?hz:-hz);
                for(int k=0;k<=arc;k++){float a=Mathf.PI/2*(q+(float)k/arc);var d=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));path.Add(c+d*corner);side.Add(d);float w=(float)k/arc;gather.Add(Mathf.Sin(Mathf.PI*w)*(.5f-.5f*Mathf.Cos(2*Mathf.PI*pleats*w)));gap.Add(Mathf.Sin(Mathf.PI*w)-gather[gather.Count-1]);}
                var last=path[path.Count-1];var out_=side[side.Count-1];int n=(q+1)%4;float aN=Mathf.PI/2*n;var next=new Vector3(n==0||n==3?hx:-hx,0,n<2?hz:-hz)+new Vector3(Mathf.Cos(aN),0,Mathf.Sin(aN))*corner;
                for(int k=1;k<edge;k++){path.Add(Vector3.Lerp(last,next,(float)k/edge));side.Add(out_);gather.Add(0);gap.Add(0);}
            }
            int count=path.Count,rings=turn+fall+1;const int rise=8;float lift=F("stand.cover_lift","m"),ease=F("stand.cover_ease","ratio"),rest=F("stand.cover_rest","m"),lay=PatientChoice.IsPharaoh?F("stand.cover_shift","m"):0;var load=specimenTray.GetComponent<Renderer>().bounds;var length=new float[count+1];for(int i=0;i<count;i++)length[i+1]=length[i]+Vector3.Distance(path[i],path[(i+1)%count]);
            float waves=Mathf.Max(1,Mathf.Round(length[count]/pitch));var v=new List<Vector3>{new Vector3(plate.center.x,plate.max.y+over,plate.center.z)};var flat=new List<Vector2>{new Vector2(plate.center.x+lay,plate.center.z)};var t=new List<int>(); // flat: the cloth laid out flat, m
            // How far each column falls: to the hem, or until it meets the drape. It ends one fold depth inside the drape, so the two surfaces meet
            // in one smooth line. (Lifting each ring onto the drape instead left a strip on it with a saw-toothed edge.)
            // The drape as drawn: ClothHeight stands 4 to 10 mm above it, so the hem lay half over the drape, half in it, and stood there in points (N717).
            procedureVisuals.CatchUpDrapes();var drawn=procedureVisuals.FullDrapeDrawn(fieldZ,.7f,.5f);
            var drop=new float[count];// Folds of two lengths, so no two are alike. At a corner there is more cloth than edge: it gathers into pleats that open right below the bend.
            float Wave(int i){float at=2*Mathf.PI*(length[i]+lay)/length[count];return (1+.6f*Mathf.Sin(waves*at)+.4f*Mathf.Sin(Mathf.Round(1.7f*waves)*at+2.1f))*(.6f+.4f*Mathf.Sin(3*at+1.3f)*Mathf.Cos(2*at));} // deep in some places, nearly flat in others: even folds stood along the edge like the teeth of a saw
            float Out(int i,float down)=>fold*down*Wave(i)+pleat*gather[i]*Mathf.Sin(Mathf.PI/2*down);
            for(int i=0;i<count;i++)
            {
                drop[i]=hang;
                for(int pass=0;pass<3;pass++) // where a column ends decides how far out it hangs, and that decides where it meets the drape
                {
                    float down=drop[i]/hang;var foot=path[i]+side[i]*(Out(i,down)+pleat*gap[i]*(1-down))+plate.center;float cloth=drawn(foot.x,foot.z);if(!float.IsFinite(cloth))cloth=procedureVisuals.ClothHeight(foot.x,foot.z-fieldZ);
                    drop[i]=float.IsFinite(cloth)?Mathf.Clamp(plate.max.y+over-bend-(cloth-fold),0,hang):hang;
                }
            }
            // The cloth does not cling to the plate: each fold of the side starts as a low roll on the top that dies away inward (N310). The tray presses it flat.
            float Roll(Vector3 at,int i){float away=new Vector2(Mathf.Max(0,Mathf.Abs(at.x-load.center.x)-load.extents.x),Mathf.Max(0,Mathf.Abs(at.z-load.center.z)-load.extents.z)).magnitude;return lift*Mathf.Clamp01(.5f*Wave(i))*Mathf.SmoothStep(0,1,away/rest);}
            for(int r=0;r<rise;r++)for(int i=0;i<count;i++)
            {
                float near=(float)r/rise;var at=(path[i]-side[i]*bend)*(1-ease*(1-near))+plate.center; // the bend over the rim begins its own radius inside the edge
                v.Add(new Vector3(at.x,plate.max.y+over+Roll(at,i)*Mathf.SmoothStep(0,1,near),at.z));flat.Add(new Vector2(at.x+lay,at.z));
                int j=(i+1)%count,a=1+r*count+i,b=1+r*count+j;if(r==0)t.AddRange(new[]{0,b,a});else t.AddRange(new[]{a-count,b-count,a,b-count,b,a});
            }
            for(int r=0;r<rings;r++)for(int i=0;i<count;i++)
            {
                float bent=Mathf.Min(1,(float)r/turn)*Mathf.PI/2,down=Mathf.Max(0,(float)(r-turn)/fall),outward=bend*(Mathf.Sin(bent)-1)+Out(i,down*drop[i]/hang); // by the length that hangs, not its share: where the drape cuts one column shorter than the next, the side stepped (N688)
                outward+=pleat*gap[i]*down*(1-drop[i]/hang); // cloth that rests on the drape closes its pleats: the drape stood through one as a spike
                var spread=path[i]+plate.center+side[i]*(bend*(bent-1)+drop[i]*down);flat.Add(new Vector2(spread.x+lay,spread.z));
                v.Add(path[i]+side[i]*outward+new Vector3(plate.center.x,plate.max.y+over+Roll(path[i]-side[i]*bend+plate.center,i)*(1-down)-bend*(1-Mathf.Cos(bent))-drop[i]*down,plate.center.z));
                int j=(i+1)%count,a=1+(rise+r)*count+i,b=1+(rise+r)*count+j;t.AddRange(new[]{a-count,b-count,a,b-count,b,a});
            }
            var mesh=new Mesh{name="Mayo cover"};mesh.SetVertices(v);mesh.SetUVs(0,flat);mesh.SetTriangles(t,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
            var clothOver=new Material(procedureVisuals.Cloth);clothOver.SetFloat("_FromUV",1);clothOver.SetFloat("_Bounce",F("stand.cover_bounce","ratio"));
            var g=new GameObject("Mayo cover");g.transform.SetParent(transform,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;var shown=g.AddComponent<MeshRenderer>();shown.sharedMaterial=clothOver;
            shown.shadowCastingMode=ShadowCastingMode.Off;return g;// Its shadow was a second, angular grey-green edge along the drape (N30).
        }
        void InitializeSpecimenPlacement()
        {
            // Legacy world Y values predate the conforming drape; keep XZ. The tray lies on the Mayo stand, whose plate reaches over the table from
            // its far side and clears the highest cloth below it (#225: the tray used to hover on that point by itself).
            var tray=specimenTray.GetComponent<Renderer>().bounds;float lip=F("tray.scale.y","m");
            var plate=existing.Available?existing.MayoPlate:tray;var shift=existing.Available?new Vector3(tray.min.x-lip-plate.min.x,0,tray.center.z-plate.center.z):Vector3.zero;
            int stations=(int)F("drape.mesh_stations","count");float highest=float.NegativeInfinity;
            for(int z=0;z<=stations;z++)for(int x=0;x<=stations;x++)
            {
                float xx=Mathf.Lerp(plate.min.x,plate.max.x,(float)x/stations)+shift.x,zz=Mathf.Lerp(plate.min.z,plate.max.z,(float)z/stations)+shift.z;
                float height=procedureVisuals.ClothHeight(xx,zz-(existing.Available?existing.FieldZ:0));
                if(float.IsFinite(height))highest=Mathf.Max(highest,height); // beyond the drape there is no cloth to clear
            }
            if(!float.IsFinite(highest))throw new InvalidDataException("Specimen tray cloth height is not finite");
            shift.y=highest-plate.min.y;
            if(existing.Available)
            {
                var seat=plate;seat.center+=shift;var cover=StandCover(seat);
                var arm=Shape("Mayo arm",PrimitiveType.Cube,Vector3.zero,Vector3.one,Mat(C("tray.color"),F("tray.smoothness","ratio"),F("tray.metallic","ratio")));
                var pole=existing.SetSpecimenStand(shift,F("stand.pole_gap","m"),cover,arm);float thick=pole.size.z/2,reach=seat.min.z+F("stand.arm_overlap","m")-pole.center.z;
                arm.transform.localScale=new Vector3(pole.size.x,thick,reach);arm.transform.position=new Vector3(pole.center.x,seat.min.y-thick/2,pole.center.z+reach/2);
            }
            var position=specimenTray.transform.position;position.y+=(existing.Available?plate.max.y+shift.y:highest)-tray.min.y;specimenTray.transform.position=position;
            tray=specimenTray.GetComponent<Renderer>().bounds;
            // A pressed sheet instead of a slab with four walls: its floor lies just above the plate, so the specimen lies in the tray, not on top of it.
            var hull=tray;hull.max+=Vector3.up*lip;float floor=tray.min.y+F("tray.sheet","m");
            Place(specimenTray,SpecimenTray.Sheet(hull,floor,F("tray.rim_radius","m"),F("tray.corner_radius","m")));
            var capsule=spleen.GetComponent<MeshFilter>().sharedMesh.bounds;removedSpleenPosition=V("specimen.position","m");
            if(removedSpleenPosition.x+capsule.min.x<tray.min.x||removedSpleenPosition.x+capsule.max.x>tray.max.x||
               removedSpleenPosition.z+capsule.min.z<tray.min.z||removedSpleenPosition.z+capsule.max.z>tray.max.z)
                throw new InvalidDataException("Registered specimen footprint does not fit its tray");
            removedSpleenPosition.y=floor-capsule.min.y;
            // The steel mirrors the organ that lies on it (N889). Strength by eye.
            var steel=specimenTray.GetComponent<Renderer>().sharedMaterial;var middle=removedSpleenPosition+capsule.center;steel.SetVector("_MirrorAt",new Vector4(middle.x,middle.y,middle.z,.75f));steel.SetVector("_MirrorHalf",capsule.extents);steel.SetColor("_MirrorTint",.9f*C("specimen.blood_color"));
            var bed=hull;bed.Expand(new Vector3(-4,0,-4)*lip);bed.max=new Vector3(bed.max.x,floor,bed.max.z);
            var blood=new GameObject("Specimen blood");blood.transform.SetParent(specimenTray.transform,false);blood.AddComponent<MeshFilter>();blood.AddComponent<MeshRenderer>().sharedMaterial=Mat(C("specimen.blood_color"),F("specimen.blood_smoothness","ratio"));
            Place(blood,SpecimenTray.Blood(bed,new Bounds(removedSpleenPosition+capsule.center,capsule.size),F("specimen.blood_height","m"),F("specimen.blood_spread","ratio"),F("specimen.blood_wander","ratio")));
            var film=new GameObject("Specimen blood film");film.transform.SetParent(specimenTray.transform,false);film.AddComponent<MeshFilter>();var wet=Mat(1.6f*C("specimen.blood_color"),F("specimen.blood_smoothness","ratio"));
            wet.SetFloat("_Mode",2);wet.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);wet.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);wet.SetInt("_ZWrite",0);wet.EnableKeyword("_ALPHABLEND_ON");wet.renderQueue=(int)RenderQueue.Transparent;
            var (sheet,stain)=SpecimenTray.Film(bed,new Bounds(removedSpleenPosition+capsule.center,capsule.size),F("specimen.blood_height","m")/3);wet.mainTexture=stain;var wetFace=film.AddComponent<MeshRenderer>();wetFace.sharedMaterial=wet;wetFace.shadowCastingMode=ShadowCastingMode.Off;Place(film,sheet);
            SpecimenHilum(floor,Place);
            // World points on an object that has a scale of its own.
            static void Place(GameObject g,Mesh mesh)
            {var v=mesh.vertices;for(int i=0;i<v.Length;i++)v[i]=g.transform.InverseTransformPoint(v[i]);mesh.vertices=v;mesh.RecalculateNormals();mesh.RecalculateBounds();g.GetComponent<MeshFilter>().sharedMesh=mesh;}
        }
        // The organ came out with what it was cut from (N427): at each branch a short stump, open and bled out, and the hilar fat between them. They lie on the
        // side of the tray that faces the wound. Lengths are a design choice; the tray leaves about 9 mm free there.
        void SpecimenHilum(float floor,Action<GameObject,Mesh> place)
        {
            spleen.GetComponent<MeshFilter>().sharedMesh.GetVertices(spleenSectionVertices);
            float width=F("pedicle.width","m");int count=SurgerySession.HilarBranchCount;
            float Z(float branch)=>F("pedicle.target_z","m")+branch*2/(count-1)*F("pedicle.target_step","m")-F("spleen.operative_z","m");
            Vector3 Edge(float z)=>removedSpleenPosition+SpleenSectionPoint(z,true);
            var tray=specimenTray.GetComponent<Renderer>().bounds;tray.Expand(1e-5f);
            void Part(string name,Mesh mesh,Material material){if(!tray.Contains(mesh.bounds.min)||!tray.Contains(mesh.bounds.max))throw new InvalidDataException(name+" does not fit the tray");var g=new GameObject(name);g.transform.SetParent(specimenTray.transform,false);g.AddComponent<MeshFilter>();g.AddComponent<MeshRenderer>().sharedMaterial=material;place(g,mesh);}
            var hilum=new Vector3[193];float from=Z(0)-6*width,to=Z(count-1)+6*width;for(int i=0;i<hilum.Length;i++)hilum[i]=Edge(Mathf.Lerp(from,to,i/(hilum.Length-1f)));
            // No two are cut at the same length or lie the same way, and an emptied vessel falls flat, a vein more than an artery (N560). Display choices.
            float EndZ(int b)=>(b%2==0?1:-1)*(1+.4f*b)*width*.6f*(b%4==2?-1.6f:1.3f);var stumps=new Vector2[count];for(int b=0;b<count;b++){float z=Edge(Z(b)).z;stumps[b]=new Vector2(z,z+EndZ(b));}
            var (fringe,skin)=SpecimenTray.HilarFat(hilum,floor,2*width,stumps,.5f*width,C("hilar.ligament_color"),C("layer.dermis_color"),C("specimen.blood_color"));
            // On lumps this small the lamp of the smooth sheet is one white pixel each (N983); display choice.
            var fat=Mat(Color.white,.62f*F("hilar.ligament_smoothness","ratio"));fat.mainTexture=skin;Part("Specimen hilar fat",fringe,fat);
            var dark=Mat(C("specimen.blood_color"),F("specimen.blood_smoothness","ratio"));var emptied=new Material(arteryWallMat){name="Emptied artery"};emptied.color=Color.Lerp(emptied.color,C("layer.dermis_color"),.6f);
            for(int b=0;b<count;b++)
            {
                bool vein=b%2==1;float radius=width*(vein?.55f:.4f);var root=Edge(Z(b));
                // Out of the fat, not over it: from its middle to a little past its edge, where the cut end lies on the tray.
                var end=new Vector3(root.x-width*(b%4==0?2.35f:b%4==1?1.75f:b%4==2?2.55f:1.95f),floor+radius,root.z+EndZ(b));root=new Vector3(root.x-width*.5f,Mathf.Lerp(floor,root.y,.45f),root.z);var middle=Vector3.Lerp(root,end,.5f)+Vector3.up*radius*.5f;
                int segments=(int)F("pedicle.tube_segments","count"),sides=(int)F("pedicle.tube_sides","count");
                float flat=vein?.42f:.58f;var from_=root;int phase=b;
                // A cut artery draws together towards its end, its wall lies in uneven folds, and without blood it is pale; an even bright red rod read as a crayon (N813).
                Mesh Fallen(Mesh m){var v=m.vertices;for(int i=0;i<v.Length;i++){float t=Mathf.Clamp01((from_.x-v[i].x)/(from_.x-end.x)),f=Mathf.Lerp(1,flat,t*t),z=Mathf.Lerp(from_.z,end.z,t),thick=1+.1f*Mathf.Sin(5*t+2*phase)-(phase%2==0?.3f*Mathf.SmoothStep(0,1,(t-.45f)/.5f):0);v[i]=new Vector3(v[i].x,floor+(v[i].y-floor)*f*thick,z+(v[i].z-z)*(1+.6f*(1-f))*thick);}m.vertices=v;m.RecalculateBounds();return m;}
                var tube=new Mesh{name="Specimen stump "+b};SpleenCapsule.Tube(tube,root,middle,end,radius,segments,sides,0,.9f,null,true);Fallen(tube);Part(tube.name,tube,vein?veinWallMat:emptied);
                var away=(end-middle).normalized;var lumen=new Mesh{name="Specimen stump lumen "+b};SpleenCapsule.Tube(lumen,end-away*radius*.3f,end-away*radius*.1f,end+away*radius*.08f,radius*.62f,2,sides,0,1,null,true);Fallen(lumen);Part(lumen.name,lumen,dark);
            }
        }
        Vector3 PedicleTarget(int i)
        {
            var original=new Vector3(F("pedicle.target_x","m"),F("pedicle.target_y","m"),F("pedicle.target_z","m")+PedicleSpread(i)*F("pedicle.target_step","m"));
            if(!SpleenSupported){var inSituLocal=original-new Vector3(F("spleen.operative_x","m"),F("spleen.operative_y","m"),F("spleen.operative_z","m"));return original+(spleen.transform.position-OperativeSpleenPosition())/2+spleen.transform.TransformVector(spleenMotion.DeformPoint(inSituLocal)-inSituLocal);}
            // Visible organ-side display points: raised above the proxy's medial edge, not buried in the CT liver.
            var local=new Vector3(-F("spleen.scale.x","m")/2,(F("spleen.thickness","m")+F("target.diameter","m"))/2,original.z-F("spleen.operative_z","m"));
            var point=spleen.transform.position+spleen.transform.rotation*spleenMotion.DeformPoint(local);point.z-=existing.Available?existing.FieldZ:0;return point;
        }
        // Ligatures, clamps and fat pads move with their vessel; left behind, a tie sank under the fat beside its own waist.
        // The step marker, the vessels and what sits on them follow the spleen but never feed back into its motion. A late frame runs several
        // physics steps (13 seen at stage 7); rebuilding them in each made the next frame later still. So steps from FixedUpdate only note
        // that the spleen moved and the next Update rebuilds once. Steps called by hand (self-test) and steps that finish an action rebuild at once.
        // The marker search tries a few candidates per call while the spleen stands still, so it gets one call per such step and is not later than before.
        bool inFixedUpdate,spleenFollowPending;int spleenFollowTurns;Matrix4x4 spleenFollowFrame;
        void FollowSpleen(bool now)
        {
            var frame=spleen.transform.localToWorldMatrix;if(!spleenFollowPending||!frame.Equals(spleenFollowFrame)){spleenFollowFrame=frame;spleenFollowTurns=0;}
            spleenFollowTurns++;spleenFollowPending=true;if(now||!inFixedUpdate&&!inSessionUpdate)FinishSpleenFollow();
        }
        void TickSpleenFixed(){inFixedUpdate=true;try{TickSpleenRise(Time.fixedDeltaTime);TickSpleenMotion(Time.fixedDeltaTime);}finally{inFixedUpdate=false;}}
        void FailSpleenMotion(Exception e)
        {
            spleenAnchorBound=false;spleenMotion.Reset();ResetSpleenPose();if(SpleenSupported){supportStillLastFrame=false;spleenMotion.BeginSupportedRelaxation();}
            try{UpdateSpleenTarget();UpdatePedicles();}finally{spleenMotionFault=true;Debug.LogException(e);if(stage==6)FailExplorationMotion();else session.ReportSpleenMotionFailure();}
        }
        // Everything that reads the pointer runs between these two. A held spleen moves in the fixed steps and again with every pointer sample, and its
        // vessels follow once, after the last of them: rebuilding them twice in a frame took as long as the rest of the frame.
        bool inSessionUpdate;
        internal void BeginSessionUpdate(){inSessionUpdate=true;if(!spleenAnchorBound)FinishSpleenFollowInUpdate();}
        // Wiping in one frame of the session: the skin drawn after it is the skin wiped.
        internal void CheckPreparedSkinForTest(Action pointerSamples)
        {
            var before=prepMask.GetPixels32();BeginSessionUpdate();try{pointerSamples();}finally{EndSessionUpdate();}var drawn=prepMask.GetPixels32();UpdateMasks();
            bool Same(Color32[] x,Color32[] y)=>System.Linq.Enumerable.SequenceEqual(x,y);
            if(Same(drawn,before)||!Same(drawn,prepMask.GetPixels32()))throw new InvalidOperationException("The wiped skin was not drawn in its frame");
        }
        // Every mouse point of a frame wipes the skin; the skin is drawn once, after the last of them.
        bool preparedSkinChanged;
        internal void EndSessionUpdate(){inSessionUpdate=false;if(preparedSkinChanged){UpdateMasks();RenderState();}FinishSpleenFollowInUpdate();}
        internal int GuideStartsReusedForTest,SpleenFollowsForTest,GuideListsForTest,PedicleUpdatesForTest;
        // One fixed step as the engine runs it; a self-test runs many in one rendered frame, so the once-a-frame guide update is let through.
        internal void FixedStepForTest(){lastGuideTargetFrame=-1;FixedUpdate();}
        internal int GuideUpdatesForTest=>guideUpdates;internal bool ExplorationSearchLeftForTest=>Array.Exists(explorationGuidePending,x=>x!=null);
        internal bool SpleenGuideFoundForTest=>spleenGuideTriangles[stage==6?0:SpleenSupported?2:1]>=0;
        internal ulong VesselHashForTest()
        {
            ulong hash=14695981039346656037UL;void Mix(Vector3 p){for(int k=0;k<3;k++)hash=(hash^(uint)BitConverter.SingleToInt32Bits(p[k]))*1099511628211UL;}
            foreach(var vessel in vessels)if(vessel!=null)foreach(var filter in vessel.GetComponentsInChildren<MeshFilter>(true))
            {Mix(filter.transform.position);Mix(filter.transform.eulerAngles);Mix(filter.transform.lossyScale);if(filter.sharedMesh!=null&&filter.sharedMesh.isReadable)foreach(var v in filter.sharedMesh.vertices)Mix(v);}
            return hash;
        }
        // One late frame with a held spleen: two fixed steps, then an update with several pointer samples. The vessels follow once and end where a rebuild now puts them.
        // One frame of a held spleen: two fixed steps, then the pointer samples of the update. Returns the organ's place and every vertex, in world metres.
        internal List<Vector3> HeldSpleenFrameForTest(Action pointerSamples)
        {
            inFixedUpdate=true;try{TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);}finally{inFixedUpdate=false;}
            BeginSessionUpdate();try{pointerSamples();}finally{EndSessionUpdate();}
            var shape=new List<Vector3>{spleen.transform.position};foreach(var v in spleen.GetComponent<MeshFilter>().sharedMesh.vertices)shape.Add(spleen.transform.TransformPoint(v));return shape;
        }
        internal void AuditHeldFollowForTest(Action pointerSamples)
        {
            ulong start=VesselHashForTest();int before=SpleenFollowsForTest;
            HeldSpleenFrameForTest(pointerSamples);
            int follows=SpleenFollowsForTest-before;ulong drawn=VesselHashForTest();if(follows!=1)throw new Exception("Vessels of the held spleen followed "+follows+" times in one frame");
            if(drawn==start)throw new Exception("Vessels did not follow the held spleen");
            if(SpleenGuideFoundForTest&&!SpleenGuideSearching){float moved=GuideStartReuseErrorForTest();if(moved!=0||!SpleenTargetFollowed)throw new Exception("Guide start of the held spleen is "+moved+" px off a new search, reused="+SpleenTargetFollowed);GuideStartsReusedForTest++;}
            DropFat();UpdatePedicles();if(VesselHashForTest()!=drawn)throw new Exception("Vessels lag behind the held spleen");
        }
        // From Update, outside the step's own catch: an error resets the pose and is reported as in the step, and the rest of Update still runs.
        internal void FinishSpleenFollowInUpdate(){try{FinishSpleenFollow();}catch(Exception e){try{FailSpleenMotion(e);}catch(Exception again){Debug.LogException(again);}}}
        void FinishSpleenFollow(){if(!spleenFollowPending)return;long began=System.Diagnostics.Stopwatch.GetTimestamp();spleenFollowPending=false;SpleenFollowsForTest++;do UpdateSpleenTarget();while(--spleenFollowTurns>0&&SpleenGuideSearching);spleenTargetFrame=Time.frameCount;spleenTargetView=cameraView.worldToCameraMatrix;spleenTargetProjection=cameraView.projectionMatrix;UpdatePediclesAndControls();Profile(9,began);}
        void UpdatePediclesAndControls(){UpdatePedicles();if(SpleenSupported&&stage>=8)UpdateVascularControls();}
        void UpdatePedicles()
        {
            PedicleUpdatesForTest++;
            plainReady=false;
            spleen.GetComponent<MeshFilter>().sharedMesh.GetVertices(spleenSectionVertices);
            // A taut branch loses its display bow; tension is the straight-line strain of the opt-in tether.
            float tension=0;if(spleenTetherPrototype&&!SpleenSupported&&!SpleenRemoved)TissueTether.Limit(PedicleOrigins(),SpleenAttachments(spleen.transform.position),PedicleRestLengths(),Vector3.zero,spleenTetherSlack,spleenTetherMaximum,out tension);
            // Held traction on the supported spleen straightens and thins the display branches; judgments still use the nominal radius.
            else if(SpleenSupported&&!SpleenRemoved&&exposureOffset!=Vector3.zero){var origins=PedicleOrigins();var attachments=SpleenAttachments(supportedSpleenPosition);var lengths=new float[origins.Length];for(int i=0;i<lengths.Length;i++)lengths[i]=Vector3.Distance(origins[i],attachments[i]);TissueTether.Limit(origins,attachments,lengths,exposureOffset,spleenTetherSlack,spleenTetherMaximum,out tension);}
            SpleenTetherTension=tension;ShownExposureTension=SpleenSupported?tension:0;
            // The branches, their stubs, twigs, ligament fat and the educational omentum all hang under vessels[] and show only in
            // stages 7-10. Once built, hidden stages skip the rebuild: it cost ~22 ms per RenderState and stalled each suture action
            // in stages 11-13 by ~100 ms (H105/H106). The next RenderState that shows them rebuilds them from the current state.
            if((home||complete||stage<7||stage>10)&&vessels.Count>0&&vesselPaths.Count==vessels.Count){foreach(var v in vessels)v.SetActive(false);return;}
            float displayRadius=F("pedicle.width","m")/2*(1-F("hilar.taut_thinning","ratio")*ShownExposureTension);
            for(int i=0;i<vessels.Count;i++)
            {
                bool divided=BranchCut(i),supported=SpleenSupported||SpleenRemoved;
                var line=vessels[i].GetComponent<LineRenderer>();vessels[i].SetActive(!home&&!complete&&stage>=7&&stage<=10);
                var branchMat=divided?i%2==0?arteryWallMat:veinWallMat:i%2==0?vesselMat:veinMat;line.sharedMaterial=branchMat;
                var a=PedicleOrigin(i);
                var b=PedicleEnd(i);
                // In the bed the branches start as deep as they did under the thicker wall of before 2026-12-26: the spleen did not move with
                // the wall, and from the higher start a vein came out of the hilar fat.
                if(!supported&&existing.Available)a.y-=4*(F("layer.former_depth_step","m")-F("layer.depth_step","m"));
                var middle=supported?PedicleHilum(i):PedicleTarget(i);
                // In its bed the spleen's branches bend halfway between their two ends, no higher over the hilum than the ligament fat is thick.
                // At the full target height and spread the fat stood over the spleen's edge as a flat flap with sharp corners (#225 T3).
                if(!supported){var h=PedicleHilum(i);middle.y=Mathf.Min(middle.y,h.y+2*F("hilar.ligament_radius","m"));middle.z=(a.z+h.z)/2;}
                // Supported branches leave the abdomen through the wound: the bend point sits in the opening on the side of the
                // supported spleen (|start x| on the hilum's side of the midline) at skin level, so no branch passes through intact
                // skin. A fixed mirror put it on the far side once the pad moved to -x, drawing a hairpin across the wound; the path
                // is also level there, so it drapes over the wound edge (R1/R2 photo comparison, 2026-11-10). The exit is at least
                // as high as the support just outside the drape window on that side; at skin level the branch ran hidden under the
                // rendered wound rim and drape edge (HILUM-CAPTURE-03).
                if(supported){var exit=new Vector3(Mathf.Abs(a.x)*Mathf.Sign(PedicleHilum(i).x),a.y,a.z);if(existing.Available){float skinY=existing.PatientHeight(exit.x,exit.z);if(float.IsFinite(skinY))exit.y=skinY+F("pedicle.width","m");}
                    exit.y=Mathf.Max(exit.y,PedicleSupportHeight(new Vector3(Mathf.Sign(exit.x)*(F("drape.aperture_x","m")+F("pedicle.width","m")),exit.y,exit.z)));
                    // Each branch crests the wound edge higher by up to pedicle.crest_rise, read from the normalised (0..1) ligament lobule
                    // map at its position along the wound (middle row), so the ligament fat that follows them does not crest in one straight
                    // line (HILUM-CAPTURE-24..27; raw Perlin noise of z kept the four rises within about +-1.6 mm, HILUM-CAPTURE-27).
                    // Raising only, so the path stays above skin and support; hilar targets are unchanged. Educational approximation.
                    exit.y+=F("pedicle.crest_rise","m")*ligamentRelief.GetPixelBilinear(exit.z/F("hilar.ligament_tile","m"),.5f).g;
                    // A divided stump stays where it was cut: removing the specimen must not move the patient-side end or its target.
                    while(dividedExits.Count<=i)dividedExits.Add(null);if(divided){if(dividedExits[i]==null)dividedExits[i]=exit;exit=dividedExits[i].Value;}else dividedExits[i]=null;middle=exit;}
                // One existing display vessel width separates the cut from the capsule; this is not a clinical distance.
                var patientEnd=PedicleHilum(i)-(PedicleHilum(i)-middle).normalized*F("pedicle.width","m");
                // A divided proxy drops back into the abdomen. User 2026-12-14 "위치·각도 고치기" (#241 follow-up, #225): ligated ends lie in
                // the hilar fat and omentum inside the opening near the splenic bed, never on skin; ending on the wound-edge crest
                // (bb550cb8e) showed them resting on the haired rim. The ligament fat and the stage-10 marks follow the path end.
                // It comes up out of the fat it runs in: its far end lies hilar.stump_dive under the sheet. At the sheet's own level the whole
                // length lay on the bowel, and the fat around it stood there as loose lumps (N41, 2026-12-27).
                if(divided){patientEnd=supported?StumpBedPoint(i):middle;middle=(a+patientEnd)/2;if(supported)a.y-=F("hilar.stump_dive","m");}
                line.positionCount=3;line.SetPosition(0,a);line.SetPosition(1,middle);line.SetPosition(2,patientEnd);line.enabled=false;
                var filter=vessels[i].GetComponent<MeshFilter>();if(filter==null){filter=vessels[i].AddComponent<MeshFilter>();filter.sharedMesh=new Mesh{name="Curved illustrative hilar vessel"};vessels[i].AddComponent<MeshRenderer>();}vessels[i].GetComponent<MeshRenderer>().sharedMaterial=branchMat;
                var path=SpleenCapsule.Tube(filter.sharedMesh,a,middle,patientEnd,displayRadius,(int)F("pedicle.tube_segments","count"),(int)F("pedicle.tube_sides","count"),F("pedicle.lateral_bow","m")*(i%2==0?1:-1)*(1-tension),F("pedicle.distal_radius_ratio","ratio"),supported?PedicleSupport():null,divided,false,supported&&!divided?F("pedicle.exit_handle_ratio","ratio"):0);
                if(vesselPaths.Count<=i)vesselPaths.Add(path);else vesselPaths[i]=path;
                ShapeVessel(filter.sharedMesh,i,true);if(supported)RestRingsOnSupport(filter.sharedMesh,vessels[i].transform);while(plainTubes.Count<=i)plainTubes.Add((new Mesh(),new Mesh()));Keep(filter.sharedMesh,plainTubes[i].trunk);PinchVessel(filter.sharedMesh,i,divided);if(!supported&&!divided)CloseTrunkEnd(filter.sharedMesh);
                if(distalVessels.Count<=i){var distal=new GameObject("Organ-side hilar branch "+i);distal.transform.SetParent(vessels[i].transform,false);distal.AddComponent<MeshFilter>().sharedMesh=new Mesh{name="Organ-side hilar segment"};distal.AddComponent<MeshRenderer>();distalVessels.Add(distal);}distalVessels[i].GetComponent<MeshRenderer>().sharedMaterial=branchMat;
                // The hilar edge faces up in the bed and on the pad, and a straight run to the end inside the organ crossed over that edge, so the
                // vessels lay on the capsule like pins (#225). They bend one display vessel width under the edge on the way to the same end.
                float twigShift=F("pedicle.twig_offset","m")*(i%2==0?1:-1);var dip=Vector3.up*F("pedicle.width","m");bool under=!divided;
                // After division a short organ-side stub stays on the spleen in its clamp and goes straight down into the organ behind it; its cut
                // face is drawn with the vascular controls.
                var end=divided?OrganStubEnd(i):path[path.Length-1];SpleenCapsule.Tube(distalVessels[i].GetComponent<MeshFilter>().sharedMesh,end,divided?PedicleHilum(i):PedicleHilum(i)-dip,divided?PedicleHilum(i)-2*dip:b,F("pedicle.width","m")/2*F("pedicle.distal_radius_ratio","ratio"),(int)F("pedicle.tube_segments","count"),(int)F("pedicle.tube_sides","count"),0,1);
                ShapeVessel(distalVessels[i].GetComponent<MeshFilter>().sharedMesh,i,false);Keep(distalVessels[i].GetComponent<MeshFilter>().sharedMesh,plainTubes[i].distal);if(!divided)JoinRings(filter.sharedMesh,distalVessels[i].GetComponent<MeshFilter>().sharedMesh);CrushAtClamp(i,filter.sharedMesh,distalVessels[i].GetComponent<MeshFilter>().sharedMesh);distalVessels[i].SetActive(!SpleenRemoved);
                // In the bed the trunk already ends in the hilar fat; the bend under the organ's edge hung out below that fat as a purple knob (#225).
                distalVessels[i].GetComponent<MeshRenderer>().enabled=supported||divided;
                // One thinner twig per branch forks off the trunk short of the hilum and enters the spleen beside it, tapering
                // (educational approximation: R1 C shows branches entering along the hilum; individual vessels are not confirmed).
                // Forked at the trunk end it ran inside the organ and was not visible (HILUM-CAPTURE-06).
                if(hilarTwigs.Count<=i){var twig=new GameObject("Organ-side hilar twig "+i);twig.transform.SetParent(vessels[i].transform,false);twig.AddComponent<MeshFilter>().sharedMesh=new Mesh{name="Organ-side hilar twig"};twig.AddComponent<MeshRenderer>().sharedMaterial=vesselMat;hilarTwigs.Add(twig);}
                var fork=divided?path[path.Length-1]:PatientSidePoint(i,F("pedicle.twig_fork_length","m"),out _);var twigEnd=PedicleEnd(i,twigShift);
                SpleenCapsule.Tube(hilarTwigs[i].GetComponent<MeshFilter>().sharedMesh,fork,under?PedicleHilum(i,twigShift)-dip:(fork+twigEnd)/2,twigEnd,F("pedicle.width","m")/2*F("pedicle.distal_radius_ratio","ratio")*F("pedicle.twig_radius_ratio","ratio"),(int)F("pedicle.tube_segments","count"),(int)F("pedicle.tube_sides","count"),0,F("pedicle.twig_radius_ratio","ratio"));
                // In the bed the fat covers this fork; drawn there, the twigs stood up through it (#225).
                hilarTwigs[i].SetActive(supported&&!SpleenRemoved&&!divided);
            }
            if(vessels.Count==0)return;
            // Gastrosplenic ligament (educational approximation, R1/R2 photo comparison 2026-11-10): one translucent lobulated fat
            // mass around each run of undivided neighbouring branches, so the vessels run inside it and only partly show through.
            // Display-only greater omentum (stage 8): built once under the first branch, so it shows with the hilar vessels
            // (stage 7 on) and lies under their wound-side origins, which sit at the omentum level (layer.depth_step*4 below the
            // patient surface). The stage-6 exploration veil and its motion are separate and unchanged.
            StartupPhase.Mark("up_vessels");
            if(omentumSheet==null)
            {
                omentumSheet=new GameObject("Educational greater omentum");omentumSheet.transform.SetParent(vessels[0].transform,false);var sheet=new Mesh{name="Educational greater omentum"};omentumSheet.AddComponent<MeshFilter>().sharedMesh=sheet;
                var origins=new List<Vector3>();for(int i=0;i<vessels.Count;i++)origins.Add(PedicleOrigin(i));
                float centreZ=existing.Available?existing.FieldZ:0,half=F("omentum.half_length","m"),x0=F("omentum.x_from","m"),x1=F("omentum.edge_x","m")+F("omentum.edge_amplitude","m"),width=F("omentum.band_width","m"),lobule=F("omentum.band_lobule","ratio"),lobuleWave=F("omentum.lobule_wavelength","m"),mass=F("omentum.mass_radius","m");
                // #274 A6: the sheet runs from omentum.caudal_half_length caudal of the field centre to omentum.half_length cranial, so its
                // caudal end lies under the wound end instead of showing as a straight edge in the deep cavity; centreZ/half below are that span.
                // The vessel tree keeps the original span (treeZ/treeHalf), so the trunks lie where they did before the sheet grew (#281 review).
                float treeZ=centreZ,treeHalf=half;
                {float caudal=F("omentum.caudal_half_length","m");centreZ+=(half-caudal)/2;half=(half+caudal)/2;}
                float Level(float x,float z){float y=existing.Available?existing.PatientHeight(x,z):float.NaN;return (float.IsFinite(y)?y-F("layer.depth_step","m")*4:F("pedicle.start_y","m"))-F("omentum.sink","m");}
                // Stage 11: where a segmented organ's top reaches the sheet (the CT liver at the cranial wound end, whose top lay at the sheet's
                // level so the fat bands came through it as yellow tents, HILUM-CAPTURE-60/61) the sheet blends down under it, to
                // omentum.organ_clearance below the organ top over omentum.organ_blend, so the omentum comes out from under the liver edge
                // as in R4; where the organ lies well below (the bowel) the sheet stays over it. Organ tops: highest vertex per omentum.organ_cell.
                var organTop=new Dictionary<(int,int),float>();float topCell=F("omentum.organ_cell","m"),clearance=F("omentum.organ_clearance","m"),blend=F("omentum.organ_blend","m");
                foreach(var id in new[]{"liver","stomach","bowel"}){var f=referenceOrgans[id].GetComponent<MeshFilter>();foreach(var p in f.sharedMesh.vertices){var w=f.transform.TransformPoint(p);var key=(Mathf.RoundToInt(w.x/topCell),Mathf.RoundToInt(w.z/topCell));organTop[key]=organTop.TryGetValue(key,out float y)?Mathf.Max(y,w.y):w.y;}}
                // The blend is judged at the sheet's own level, not at each vertex's height: judged per vertex, a fat band stood above an organ top that
                // its membrane had already tucked under, as an isolated yellow strand (HILUM-CAPTURE-62 close-c).
                // #274 follow-up: over omentum.caudal_sink_length from its caudal end the sheet sinks by up to omentum.caudal_sink, so the end
                // tucks down under the caudal wound wall instead of showing as a straight edge in the cavity (#283/#284 Windows look notes).
                float caudalSink=F("omentum.caudal_sink","m"),caudalSinkLength=F("omentum.caudal_sink_length","m");
                float Sink(float z)=>caudalSink*Mathf.SmoothStep(0,1,(centreZ-half+caudalSinkLength-z)/caudalSinkLength);
                float Settle(float x,float z,float y)=>SettleOnOrgans(x,z,y)-Sink(z);
                float SettleOnOrgans(float x,float z,float y){if(!organTop.TryGetValue((Mathf.RoundToInt(x/topCell),Mathf.RoundToInt(z/topCell)),out float top))return y;float w=Mathf.SmoothStep(0,1,(top-(Level(x,z)-blend))/blend);return Mathf.Lerp(y,Mathf.Min(y,top-clearance),w);}
                var treeWidths=new List<Vector2>();var tree=SpleenCapsule.OmentumVessels(treeZ,treeHalf,x0,x1,(int)F("omentum.trunks","count"),F("omentum.vessel_span","ratio"),F("omentum.meander","m"),F("omentum.meander_wavelength","m"),F("omentum.branch_angle","deg")*Mathf.Deg2Rad,F("omentum.branch_first","ratio"),F("omentum.branch_second","ratio"),(int)F("omentum.vessel_stations","count"),F("omentum.band_tip_ratio","ratio"),F("omentum.branch_scale","ratio"),F("omentum.branch_jitter","ratio"),treeWidths);
                // Cavity depth review A: the sheet lies on the stomach and bowel (Settle still judges the liver tuck against Level).
                var covered=OmentumCover(Level,x0,x1,centreZ-half,centreZ+half);
                StartupPhase.Mark("up_cover");
                SpleenCapsule.Omentum(sheet,covered,centreZ,half,x0,F("omentum.edge_x","m"),F("omentum.edge_amplitude","m"),F("omentum.edge_wavelength","m"),(int)F("omentum.stations_x","count"),(int)F("omentum.stations_z","count"),F("omentum.membrane_thickness","m"),F("omentum.band_height","m"),width,lobule,lobuleWave,tree,treeWidths,F("omentum.fold_height","m"),F("omentum.fold_wavelength","m"),origins,F("omentum.mass_height","m"),mass,F("omentum.edge_taper","m"),Settle);
                StartupPhase.Mark("up_omentum_mesh");
                SpleenCapsule.OmentumMaps((int)F("omentum.texture_size","count"),x0,x1,centreZ-half,centreZ+half,tree,treeWidths,width,lobule,lobuleWave,origins,mass,F("omentum.core_width","m"),C("hilar.ligament_color"),C("omentum.membrane_color"),C("omentum.vessel_color"),F("omentum.fat_alpha","ratio"),F("omentum.membrane_alpha","ratio"),F("omentum.vessel_fraction","ratio"),F("omentum.membrane_smoothness","ratio"),F("omentum.fat_smoothness","ratio"),F("omentum.gloss_breakup_wavelength","m"),out var lace,out var laceGloss,SpleenCapsule.OmentumPart.Greater);
                SpleenCapsule.FrayOmentumEdge(lace,x0,x1,centreZ-half,centreZ+half,F("omentum.edge_x","m"),F("omentum.edge_amplitude","m"),F("omentum.edge_wavelength","m"),F("omentum.edge_notch","m"),F("omentum.edge_notch_wavelength","m"),F("omentum.edge_rim","m"),C("hilar.ligament_color"),F("omentum.fat_alpha","ratio"));
                // Settle tucks the sheet under the liver only where a liver vertex lies in the same cell; between them its fat stood through as loose
                // yellow pieces on the liver, so it also thins out before the liver.
                // All fat bands start at full width on the sheet's far side, which is a straight line: they began together there, cut off level (N639).
                // The sheet comes in there over rootFade, from a place that wanders along the wound, as fat does that runs on into the mesenteric root.
                const float rootWander=0.014f,rootFade=0.012f,rootWave=0.017f,rootFine=0.005f;
                float Root(float x,float z)=>Mathf.SmoothStep(0,1,(x-x0-rootWander*(0.75f*Mathf.PerlinNoise(z/rootWave+5.3f,1.7f)+0.25f*Mathf.PerlinNoise(z/rootFine,x/rootFine+9.1f)))/rootFade);
                {var clear=LiverClear(x0,x1,centreZ-half,centreZ+half,true);var px=lace.GetPixels();int w=lace.width,h=lace.height;for(int y=0;y<h;y++)for(int x=0;x<w;x++){float wx=Mathf.Lerp(x0,x1,(x+.5f)/w),wz=Mathf.Lerp(centreZ-half,centreZ+half,(y+.5f)/h);px[y*w+x].a*=clear(wx,wz)*Root(wx,wz);}lace.SetPixels(px);lace.Apply();}
                ShadeOmentumByDepth(lace,x0,x1,centreZ-half,centreZ+half,covered);
                StartupPhase.Mark("up_shade");
                var mat=NetMaterial(lace,laceGloss,F("omentum.fat_smoothness","ratio"),F("material.default_metallic","ratio"),x0,x1,centreZ-half,centreZ+half);
                // No shadow: the sheet is mostly clear membrane, and its solid shadow drew the mesh border as a straight line over the stomach (#225).
                var sheetRenderer=omentumSheet.AddComponent<MeshRenderer>();sheetRenderer.sharedMaterial=mat;sheetRenderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            StartupPhase.Mark("up_omentum");
            if(ligament==null){ligament=new GameObject("Gastrosplenic ligament bundle");ligament.transform.SetParent(vessels[0].transform,false);ligament.AddComponent<MeshFilter>().sharedMesh=new Mesh{name="Educational gastrosplenic ligament"};ligament.AddComponent<MeshRenderer>().sharedMaterial=ligamentMat;}
            var lines=new List<Vector3[]>();var joined=new List<bool>();var hilar=new List<bool>();bool Cut(int branch)=>BranchCut(branch);
            // An undivided branch's fat line runs one display vessel width past the hilum into the organ, so the fat's near-zero end lies
            // inside the thin hilar border instead of on it, where it showed edge-on as a 1-2 px cream line (HILUM-CAPTURE-22).
            Vector3[] FatLine(int i){var line=HilarVesselLine(i);var hilum=line[line.Length-1];Array.Resize(ref line,line.Length+1);line[line.Length-1]=hilum+(PedicleEnd(i)-hilum).normalized*F("pedicle.width","m");return line;}
            var courseRadii=new List<float>();for(int i=0;i<vessels.Count;i++)courseRadii.Add(F("pedicle.width","m")/2*BranchCalibre(i));
            // A divided stump's fat closes onto the vessel at its cut end with the same taper as at the hilum (hilar.ligament_hilum_taper),
            // so its ligatures and cut face stand out of the fat (user 2026-12-14 "위치·각도 고치기": ligature caps visible).
            for(int i=0;i<vessels.Count;i++){lines.Add(Cut(i)||SpleenRemoved?vesselPaths[i]:FatLine(i));joined.Add(i+1<vessels.Count&&!Cut(i)&&!Cut(i+1));hilar.Add(Cut(i)||!SpleenRemoved);}
            bool onSupport=SpleenSupported||SpleenRemoved;if(plainFat==null)plainFat=new Mesh();int kept=PlainFatKeptForTest+FinishedFatKeptForTest+fatRuns.KeptForTest;
            if(PlainFatSame(lines,joined,hilar,courseRadii,onSupport))PlainFatKeptForTest++;
            else
            {
            plainInputs.Drop();var fatFloor=onSupport?FatFloor():null;
            ligamentCourse.Clear();SpleenCapsule.Ligament(plainFat,lines,joined,hilar,F("hilar.ligament_hilum_taper","m"),F("hilar.ligament_radius","m"),F("hilar.ligament_flatten","ratio"),F("hilar.ligament_lobule_height","m"),F("hilar.ligament_bend_smoothing","m"),(int)F("hilar.ligament_station_subdivisions","count"),(int)F("hilar.ligament_ring_vertices","count"),F("hilar.ligament_tile","m"),ligamentRelief,
                fatFloor,F("hilar.ligament_outline_amplitude","m"),F("hilar.ligament_fan_width","m"),F("hilar.ligament_head_length","m"),F("hilar.ligament_crown","ratio"),F("hilar.ligament_thickness_gain","ratio"),F("hilar.ligament_outline_wavelength","m"),F("hilar.ligament_thickness_lobes","ratio"),F("hilar.ligament_bend_clearance","ratio"),(int)F("hilar.ligament_floor_smoothing","count"),F("hilar.ligament_cord_width","m"),F("hilar.ligament_cord_relief","ratio"),SpleenRemoved?null:SpleenSectionTest(),F("hilar.ligament_head_relief_length","m"),F("hilar.ligament_cord_lobe_wavelength","m"),F("hilar.ligament_cord_lobe_depth","ratio"),F("hilar.ligament_vessel_branch_spacing","m"),F("hilar.ligament_vessel_taper_start","ratio"),F("hilar.ligament_vessel_hilum_calibre","ratio"),F("hilar.ligament_vessel_calibre_variation","ratio"),F("hilar.ligament_membrane_threshold","ratio"),F("hilar.ligament_membrane_vessel_boost","ratio"),ligamentCourse,F("pedicle.width","m")/2,courseRadii,fatRuns);TakePlainFat();
            }
            ligamentMat.SetFloat("_Folded",stage<8?1:0); // from stage 8 on the look is the user's choice
            ligament.SetActive(!SpleenRemoved); // with the spleen out, no fat is left standing around the ties; the sheet covers the vessels up to there
            FinishFat();plainReady=true;if(PlainFatKeptForTest+FinishedFatKeptForTest+fatRuns.KeptForTest>kept)CheckFat();
        }
        // The vessels lie inside the fat, so fat lies behind them as well: the sheet's own underside, drawn before the sheet and seen from above.
        // Only the upper face was drawn, and the weave of the pad showed through it, clearest where the sheet turns down to the organ. It
        // is drawn right after the pad and before everything else, so it covers the weave alone: drawn later it hid the ends of the veins,
        // which dip below the sheet at the organ. Lit as the upper face is: light passes through the fat.
        // It comes in only over the length in which the sheet closes onto the organ (hilar.ligament_hilum_taper): under the whole sheet it
        // would make all of it denser than the user's choice of density (2026-12-26).
        void BackFat(Mesh source)
        {
            if(ligamentBackMesh==null)
            {
                var back=new GameObject(FatBackName);back.transform.SetParent(ligament.transform,false);back.layer=ligament.layer;ligamentBackMesh=new Mesh{name=FatBackName};back.AddComponent<MeshFilter>().sharedMesh=ligamentBackMesh;
                var material=new Material(ligamentMat){name=FatBackName,renderQueue=(int)RenderQueue.Geometry-1};material.SetInt("_ZWrite",0);
                var r=back.AddComponent<MeshRenderer>();r.sharedMaterial=material;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
            }
            source.GetUVs(0,fatCoords);var up=ligament.transform.InverseTransformDirection(Vector3.up);for(int i=0;i<fatNormals.Count;i++)fatNormals[i]=up;
            // It does not thin out at the organ as the upper face does: the organ is drawn over it, so no outline shows there, and without it a strip of
            // bare pad stood between the fat and the spleen, across which the vessels ended as if cut with a ruler (N403).
            // The first texture coordinate is the length along the sheet, from the wound (0) to the end of each run, at the organ.
            var shade=source.colors;float tile=F("hilar.ligament_tile","m"),taper=F("hilar.ligament_hilum_taper","m"),end=0;
            for(int i=shade.Length-1;i>=0;i--){if(i==shade.Length-1||fatCoords[i+1].x<fatCoords[i].x)end=fatCoords[i].x;shade[i].r=Mathf.SmoothStep(0,1,1-(end-fatCoords[i].x)*tile/taper);}
            for(int i=0;i<fatTriangles.Count;i+=3)(fatTriangles[i],fatTriangles[i+1])=(fatTriangles[i+1],fatTriangles[i]);
            ligamentBackMesh.Clear();ligamentBackMesh.indexFormat=source.indexFormat;ligamentBackMesh.SetVertices(fatPoints);ligamentBackMesh.SetNormals(fatNormals);ligamentBackMesh.SetUVs(0,fatCoords);ligamentBackMesh.colors=shade;ligamentBackMesh.SetTriangles(fatTriangles,0);ligamentBackMesh.RecalculateBounds();
        }
        internal const string FatBackName="Ligament fat behind the vessels";Mesh ligamentBackMesh;readonly List<Vector2> fatCoords=new List<Vector2>();
        // The steps of UpdatePedicles that follow the ligatures: fat over the veins, the waist in the fat, and its colours.
        void FinishFat()
        {
            if(FinishedFatSame()){FinishedFatKeptForTest++;return;}
            finishedInputs.Drop();Keep(plainFat,ligament.GetComponent<MeshFilter>().sharedMesh);
            CoverVeins(ligament.GetComponent<MeshFilter>().sharedMesh);PinchFat(ligament.GetComponent<MeshFilter>().sharedMesh);
            // Vessel course (user decision 2026-11-16, option d): the same surface drawn again in a translucent vessel tint whose vertex
            // alpha is 1 over each vessel, so the branches read through the fat without changing the fat, the vessels or their geometry.
            {var source=ligament.GetComponent<MeshFilter>().sharedMesh;if(ligamentCourseMesh==null){var overlay=new GameObject("Ligament vessel course");overlay.transform.SetParent(ligament.transform,false);overlay.layer=ligament.layer;ligamentCourseMesh=new Mesh{name="Ligament vessel course"};overlay.AddComponent<MeshFilter>().sharedMesh=ligamentCourseMesh;var tint=WetTissue(C("vessel.color"),F("hilar.ligament_vessel_tint","ratio"),F("vessel.smoothness","ratio"));tint.SetFloat("_DepthPull",-1); /* on the very surface of the fat: patches of the tint lost the depth test and showed as light dots */ tint.SetFloat("_VeinStrength",0);tint.SetFloat("_LobuleStrength",0);tint.SetFloat("_CourseEdge",F("hilar.ligament_vessel_edge","ratio"));tint.SetVector("_Twig",new Vector4(F("hilar.ligament_twig_radius","m"),F("hilar.ligament_vessel_branch_strength","ratio"),0,0));tint.renderQueue=ligamentMat.renderQueue+1;overlay.AddComponent<MeshRenderer>().sharedMaterial=tint;}
             // The fat thins out where it meets the organ (#225): cut off at full strength, its line of contact read as a hard outline
             // across the spleen. The vessel course goes on up to the organ: faded any earlier, it bared the purple vein as a dark end (#225).
             source.GetVertices(fatPoints);source.GetNormals(fatNormals);source.GetTriangles(fatTriangles,0);var fatColours=FatOverSpleen(fatPoints,ligament.transform.localToWorldMatrix,F("hilar.ligament_contact_fade","m"));
             // Green: 0 on a vessel, 1 from two of its radii on. There the shader keeps the fat even (N980).
             for(int i=0;i<fatColours.Length;i++){var at=ligamentCourse[i];float radii=Mathf.Abs(at.z-2*Mathf.Round(at.z/2))/Mathf.Max(at.x,1e-3f);fatColours[i].g=Mathf.SmoothStep(0,1,radii-1);}
             source.colors=fatColours;
             if(courseColours.Length!=ligamentCourse.Count)courseColours=new Color[ligamentCourse.Count];var colours=courseColours;courseCoords.Clear();for(int i=0;i<colours.Length;i++){var at=ligamentCourse[i];colours[i]=new Color(Mathf.Clamp01(at.x/2),at.y/2,1,Mathf.Clamp01(40*fatColours[i].r));courseCoords.Add(new Vector2(at.z,at.w));}
             ligamentCourseMesh.Clear();ligamentCourseMesh.indexFormat=source.indexFormat;ligamentCourseMesh.SetVertices(fatPoints);ligamentCourseMesh.SetNormals(fatNormals);ligamentCourseMesh.SetUVs(0,courseCoords);ligamentCourseMesh.colors=colours;ligamentCourseMesh.SetTriangles(fatTriangles,0);ligamentCourseMesh.RecalculateBounds();}
            BackFat(ligament.GetComponent<MeshFilter>().sharedMesh);
            finishedInputs.Take();
            // Batch runs record any non-finite ligament vertex; the self-test fails on it (NaN rings after division, fixed 2026-11-16).
            if(Application.isBatchMode)foreach(var q in ligament.GetComponent<MeshFilter>().sharedMesh.vertices)if(!float.IsFinite(q.x)||!float.IsFinite(q.y)||!float.IsFinite(q.z)){LigamentNonFiniteSeen=true;break;}
        }
        // The tubes and the fat of the last full rebuild as they were before any ligature drew them in.
        readonly List<(Mesh trunk,Mesh distal)> plainTubes=new List<(Mesh,Mesh)>();Mesh plainFat;bool plainReady;readonly List<Vector2> keepCoords=new List<Vector2>();
        void Keep(Mesh from,Mesh to)
        {
            from.GetVertices(fatPoints);from.GetNormals(fatNormals);from.GetUVs(0,keepCoords);from.GetTriangles(fatTriangles,0);
            to.Clear();to.indexFormat=from.indexFormat;to.SetVertices(fatPoints);to.SetNormals(fatNormals);to.SetUVs(0,keepCoords);to.SetTriangles(fatTriangles,0);to.bounds=from.bounds;
        }
        void DropPads(){foreach(var kept in padMeshes.Values)Destroy(kept.mesh);padMeshes.Clear();}
        // While a knot is pulled only its waist changes, so only the steps that read the tension run again, on the stored tubes and fat.
        void UpdateKnotPreview(int branch)
        {
            if(stage!=8||home||complete||!SpleenSupported||!plainReady||branch<0||branch>=vessels.Count){UpdatePedicles();return;}
            var trunk=vessels[branch].GetComponent<MeshFilter>().sharedMesh;var distal=distalVessels[branch].GetComponent<MeshFilter>().sharedMesh;
            Keep(plainTubes[branch].trunk,trunk);PinchVessel(trunk,branch,false);Keep(plainTubes[branch].distal,distal);JoinRings(trunk,distal);CrushAtClamp(branch,trunk,distal);
            int kept=FinishedFatKeptForTest;FinishFat();if(FinishedFatKeptForTest>kept)CheckFat();
        }
        internal bool LigamentNonFiniteSeen{get;private set;}
        readonly List<Vector4> ligamentCourse=new List<Vector4>();readonly List<Vector2> courseCoords=new List<Vector2>();Mesh ligamentCourseMesh;
        // Kept between rebuilds, like the working arrays of SpleenCapsule.Ligament (#236).
        readonly List<Vector3> fatPoints=new List<Vector3>(),fatNormals=new List<Vector3>();readonly List<int> fatTriangles=new List<int>();Color[] fatShade=new Color[0],courseColours=new Color[0];
        public bool FatShaderReady=>fatMat!=null&&fatMat.shader!=null&&fatMat.shader.name=="DCL/WetTissue";
        int woundMaterialDumps;
        internal float ShownExposureTension{get;private set;}
        // Nominal (untensioned) cross-section per patient-side tube ring, filled by ShapeVessel: x half-width, y half-height, metres. Display and judgments read the same values.
        readonly List<Vector2[]> vesselSections=new List<Vector2[]>();
        bool BranchDissected(int branch)=>stage>8||stage==8&&ControlDone(branch)>(int)HilarSubstep.Dissect;
        // In the bed the trunk closes to a point inside the hilar fat; its blunt end showed through the thin fat as a purple dot (#225).
        void CloseTrunkEnd(Mesh trunk)
        {
            int sides=(int)F("pedicle.tube_sides","count"),segments=(int)F("pedicle.tube_segments","count"),run=segments/4;var v=trunk.vertices;if(v.Length<(segments+1)*sides)return;
            for(int k=segments-run;k<=segments;k++)
            {
                var c=Vector3.zero;for(int j=0;j<sides;j++)c+=v[k*sides+j]/sides;float size=Mathf.SmoothStep(0,1,(segments-k)/(float)run);
                for(int j=0;j<sides;j++)v[k*sides+j]=c+(v[k*sides+j]-c)*size;
            }
            trunk.SetVertices(v);trunk.RecalculateNormals();trunk.RecalculateBounds();
        }
        // The organ-side clamp presses its vessel flat: low and wide between the jaws, back to its own shape within a branch width on either side.
        // At full calibre the vessel ran on under the closed jaws as if the clamp only lay on it (N345). Display only: no path or section changes.
        void CrushAtClamp(int branch,Mesh trunk,Mesh organSide)
        {
            if(home||complete||!SpleenSupported||SpleenRemoved||(stage>8?HilarBranch.ControlSubsteps:ControlDone(branch))<=(int)HilarSubstep.Clamp)return;
            int sides=(int)F("pedicle.tube_sides","count");var bite=PedicleHilum(branch);float reach=1.4f*F("pedicle.width","m");
            foreach(var mesh in new[]{trunk,organSide})
            {
                var v=mesh.vertices;bool pressed=false;
                for(int first=0;first+sides<=v.Length;first+=sides)
                {
                    var c=Vector3.zero;for(int j=0;j<sides;j++)c+=v[first+j]/sides;float s=1-Vector3.Distance(c,bite)/reach;if(s<=0)continue;s=Mathf.SmoothStep(0,1,2*s);
                    for(int j=0;j<sides;j++){var d=v[first+j]-c;v[first+j]=c+new Vector3(d.x*(1+.4f*s),d.y*(1-.65f*s),d.z*(1+.4f*s));}pressed=true;
                }
                if(!pressed)continue;mesh.SetVertices(v);mesh.RecalculateNormals();mesh.RecalculateBounds();
            }
            // One shading across the join, as JoinRings leaves it.
            int last=(int)F("pedicle.tube_segments","count")*sides;if(BranchCut(branch)||trunk.vertexCount<last+sides||organSide.vertexCount<sides)return;
            var normals=organSide.normals;Array.Copy(trunk.normals,last,normals,0,sides);organSide.SetNormals(normals);
        }
        // The organ-side part starts on the trunk's last ring, so the two tubes share their edge where the course bends into the organ.
        void JoinRings(Mesh trunk,Mesh organSide)
        {
            int sides=(int)F("pedicle.tube_sides","count"),last=(int)F("pedicle.tube_segments","count")*sides;var from=trunk.vertices;var to=organSide.vertices;if(from.Length<last+sides||to.Length<sides)return;
            // Over the first quarter the rings turn from the trunk's end ring to their own direction; turned at once, the bend folded and flashed white.
            var end=Vector3.zero;for(int j=0;j<sides;j++)end+=from[last+j]/sides;int turn=last/sides/4;
            for(int k=0;k<=turn;k++)
            {
                var c=Vector3.zero;for(int j=0;j<sides;j++)c+=to[k*sides+j]/sides;float own=Mathf.SmoothStep(0,1,k/(float)turn);if(k==0)c=end;
                for(int j=0;j<sides;j++)to[k*sides+j]=Vector3.Lerp(c+from[last+j]-end,to[k*sides+j],own);
            }
            organSide.SetVertices(to);organSide.RecalculateNormals();var normals=organSide.normals;Array.Copy(trunk.normals,last,normals,0,sides);organSide.SetNormals(normals);organSide.RecalculateBounds();
        }
        // Fat over the veins near the hilum: where it thins out, the wide vein broke through its surface and ended there as a free purple tip (#225).
        // Fat vertices inside or close over the vein's drawn section move out to just clear it; the vein itself does not move.
        Vector3[] coverPoints=new Vector3[0];
        void CoverVeins(Mesh fat)
        {
            const float margin=1.35f;fat.GetVertices(fatPoints);int count=fatPoints.Count;if(coverPoints.Length<count)coverPoints=new Vector3[count];var points=coverPoints;fatPoints.CopyTo(points);float reach=F("hilar.ligament_hilum_taper","m");int sides=(int)F("pedicle.tube_sides","count"),rings=(int)F("pedicle.tube_segments","count")+1;bool moved=false;
            for(int branch=1;branch<vesselPaths.Count;branch+=2)
            {
                if(BranchCut(branch))continue;
                var centres=new List<Vector3>();var sizes=new List<Vector2>();int joint=0;
                foreach(var part in new[]{vessels[branch],distalVessels[branch]})
                {
                    if(!part.GetComponent<MeshRenderer>().enabled)continue;var v=part.GetComponent<MeshFilter>().sharedMesh.vertices;if(v.Length<rings*sides)continue;if(part==vessels[branch])joint=rings-1;
                    for(int k=0;k<rings;k++)
                    {
                        var c=Vector3.zero;for(int j=0;j<sides;j++)c+=v[k*sides+j];c/=sides;float high=0,wide=0;for(int j=0;j<sides;j++){var o=v[k*sides+j]-c;high=Mathf.Max(high,Mathf.Abs(o.y));wide=Mathf.Max(wide,o.magnitude);}
                        centres.Add(c);sizes.Add(new Vector2(wide,Mathf.Max(high,wide/2))*margin);
                    }
                }
                int first=joint;for(float arc=0;first>0&&arc<reach;first--)arc+=Vector3.Distance(centres[first],centres[first-1]);
                if(first+1>=centres.Count)continue;var near=new Bounds(centres[first],Vector3.zero);float widest=0;for(int k=first;k<centres.Count;k++){near.Encapsulate(centres[k]);widest=Mathf.Max(widest,sizes[k].x);}near.Expand(2*widest);
                System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,count),part=>{for(int n=part.Item1;n<part.Item2;n++)
                {
                    if(!near.Contains(points[n]))continue;
                    int best=-1;float least=1;Vector3 away=default,push=default;
                    for(int k=first+1;k<centres.Count;k++)
                    {
                        var run=centres[k]-centres[k-1];if(run.sqrMagnitude<1e-14f)continue;float t=Mathf.Clamp01(Vector3.Dot(points[n]-centres[k-1],run)/run.sqrMagnitude);
                        var off=points[n]-(centres[k-1]+run*t);var size=Vector2.Lerp(sizes[k-1],sizes[k],t);if(off.sqrMagnitude>size.x*size.x)continue;
                        var up=Vector3.ProjectOnPlane(Vector3.up,run);if(up.sqrMagnitude<1e-14f)up=Vector3.ProjectOnPlane(Vector3.forward,run);up.Normalize();float y=Vector3.Dot(off,up);var flat=off-up*y;
                        float q=Mathf.Sqrt(flat.sqrMagnitude/(size.x*size.x)+y*y/(size.y*size.y));if(q>=least)continue;
                        least=q;best=k;away=q<1e-3f?up*size.y:off/q;push=off;
                    }
                    if(best>=0){points[n]+=away-push;moved=true;}
                }});
            }
            if(moved){fat.SetVertices(points,0,count);fat.RecalculateNormals();fat.RecalculateBounds();}
        }
        // Display shape of a branch: arteries (even) rounder, veins (odd) flatter, each branch with its own calibre; calibre and flatness drift along the length
        // and the dissected working end rounds up once lifted out of the fat. Record=false shapes the organ-side stub without touching the judgment sections.
        // The shaped section (wider, calibre spread) can reach below the round tube the path was lifted for; raise each ring outside the
        // drape window just enough to rest on the support, so the drawn vessel never cuts into the sponge or drape it lies on.
        void RestRingsOnSupport(Mesh mesh,Transform frame)
        {
            int sides=(int)F("pedicle.tube_sides","count");var vertices=mesh.vertices;int rings=vertices.Length/sides;float fieldZ=existing.Available?existing.FieldZ:0,apertureX=F("drape.aperture_x","m"),apertureZ=F("drape.aperture_z","m");bool moved=false;var support=PedicleSupport();
            for(int k=0;k<rings;k++)
            {
                float lift=0;for(int j=0;j<sides;j++){var p=frame.TransformPoint(vertices[k*sides+j]);if(Mathf.Abs(p.x)>apertureX||Mathf.Abs(p.z-fieldZ)>apertureZ)lift=Mathf.Max(lift,support(p)-p.y);}
                if(lift<=0)continue;var up=frame.InverseTransformVector(Vector3.up*lift);for(int j=0;j<sides;j++)vertices[k*sides+j]+=up;moved=true;
            }
            if(moved){mesh.SetVertices(vertices);mesh.RecalculateNormals();mesh.RecalculateBounds();}
        }
        // Measured display calibre relative to pedicle.width: veins at the canine hilar vein diameter, arteries at that divided by the
        // human vein:artery ratio (user option (b), H120), with the per-branch spread.
        float BranchCalibre(int branch){float vein=F("pedicle.vein_diameter","m")/F("pedicle.width","m");return (branch%2==1?vein:vein/F("pedicle.vein_calibre_ratio","ratio"))*(1+F("pedicle.branch_calibre_spread","ratio")*Mathf.Sin(branch*2.7f+1.1f));}
        // The sheet that covers the origins of the vessels stands well above the omentum on the bowel (omentumTop): its own highest point in each cell of 4 mm.
        Dictionary<(int,int),float> sheetTop;
        bool UnderOmentumSheet(Vector3 p)
        {
            const float cell=0.004f;if(omentumSheet==null)return false;
            if(sheetTop==null){sheetTop=new Dictionary<(int,int),float>();foreach(var v in omentumSheet.GetComponent<MeshFilter>().sharedMesh.vertices){var w=omentumSheet.transform.TransformPoint(v);var key=(Mathf.RoundToInt(w.x/cell),Mathf.RoundToInt(w.z/cell));sheetTop[key]=sheetTop.TryGetValue(key,out float y)?Mathf.Max(y,w.y):w.y;}}
            return sheetTop.TryGetValue((Mathf.RoundToInt(p.x/cell),Mathf.RoundToInt(p.z/cell)),out float top)&&p.y<top-0.0015f; // clear of its upper face
        }
        void ShapeVessel(Mesh mesh,int branch,bool record)
        {
            int sides=(int)F("pedicle.tube_sides","count"),rings=(int)F("pedicle.tube_segments","count")+1;var vertices=mesh.vertices;if(sides<3||rings<2||vertices.Length<rings*sides)return;
            bool vein=branch%2==1;float flatten=F(vein?"pedicle.flatten":"pedicle.artery_flatten","ratio"),widen=F("pedicle.widen","ratio"),wobble=F("pedicle.wobble","ratio"),flatWobble=F("pedicle.flatten_wobble","ratio");
            // The artery tube takes the measured calibre; the vein tube stays at the pre-H120 size so it cannot push out of the ligament fat
            // (H120 retry). The ligament vessel course shows both at their measured calibre (BranchCalibre).
            float calibre0=Mathf.Min(BranchCalibre(branch),1+F("pedicle.branch_calibre_spread","ratio")*Mathf.Sin(branch*2.7f+1.1f));
            float originTaper=F("pedicle.origin_taper","ratio");
            float rounding=record&&BranchDissected(branch)?F("pedicle.dissected_rounding","ratio"):0,zone=F("ligation.loop_spacing","m")*3+F("hilar.fat_lobe_length","m");
            float nominal=F("pedicle.width","m")/2,distal=F("pedicle.distal_radius_ratio","ratio");
            var centres=new Vector3[rings];for(int k=0;k<rings;k++){var c=Vector3.zero;for(int j=0;j<sides;j++)c+=vertices[k*sides+j];centres[k]=c/sides;}
            var fromEnd=new float[rings];for(int k=rings-2;k>=0;k--)fromEnd[k]=fromEnd[k+1]+Vector3.Distance(centres[k],centres[k+1]);
            // A vessel starts round, a little way (3.5 mm, display choice) inside the fat it comes out of. Its whole buried length stood out below the clear sheet when
            // seen from a low side: dark, bent and pointed like a thorn (cut N845, whole N975). A whole one lies in the hilar fat there and ends where it goes in: 3.5 mm on, it hung below the fat like a bead. Path, target and judgements stay; only the drawn tube is shorter.
            int sunk=-1;if(record)for(int k=rings/2;k>=0&&sunk<0;k--)if(UnderOmentumSheet(vessels[branch].transform.TransformPoint(centres[k])))sunk=k;
            Vector2[] section=null;if(record){while(vesselSections.Count<=branch)vesselSections.Add(null);section=vesselSections[branch];if(section==null||section.Length!=rings)vesselSections[branch]=section=new Vector2[rings];}
            for(int k=0;k<rings;k++)
            {
                float calibre=calibre0*(1+wobble*(0.6f*Mathf.Sin(k*1.3f+branch*2.1f)+0.4f*Mathf.Sin(k*0.5f+branch*0.7f)));
                // The wound-side start of a display branch narrows to a point, so it no longer ends as a round stub below the ligament fat
                // where the bundle crosses the wound edge (Windows fitted close-c 205, H121). Organ-side stubs (record=false) keep their ends.
                if(sunk>=0){float past=Mathf.Clamp01((fromEnd[k]-fromEnd[sunk])/0.0035f+(BranchCut(branch)?0:1));calibre*=Mathf.Sqrt(1-past*past);}else if(record&&originTaper>0)calibre*=Mathf.SmoothStep(0,1,k/(float)(rings-1)/originTaper);
                float flat=flatten*(1+flatWobble*Mathf.Sin(k*0.9f+branch*1.9f));if(rounding>0){float s=Mathf.Clamp01(1-fromEnd[k]/zone);flat=Mathf.Lerp(flat,1,rounding*s*s*(3-2*s));}flat=Mathf.Min(flat,1);
                float across=widen*calibre,height=flat*calibre;
                // The organ-side part leaves the trunk with the trunk's own end section; with its own calibre the joint was a step with a gap in it (#225).
                if(!record&&branch<vesselSections.Count&&vesselSections[branch]!=null&&!BranchCut(branch))
                {var last=vesselSections[branch][vesselSections[branch].Length-1]/(nominal*distal);float own=Mathf.SmoothStep(0,1,k/(float)(rings-1));across=Mathf.Lerp(last.x,across,own);height=Mathf.Lerp(last.y,height,own);}
                if(section!=null){float r=nominal*Mathf.Lerp(1,distal,k/(float)(rings-1));section[k]=new Vector2(r*across,r*height);}
                var tangent=(centres[Mathf.Min(k+1,rings-1)]-centres[Mathf.Max(k-1,0)]).normalized;if(tangent.sqrMagnitude==0)continue;
                var up=Vector3.ProjectOnPlane(Vector3.up,tangent);if(up.sqrMagnitude<1e-8f)up=Vector3.ProjectOnPlane(Vector3.forward,tangent);up.Normalize();var side=Vector3.Cross(tangent,up).normalized;
                for(int j=0;j<sides;j++){var off=vertices[k*sides+j]-centres[k];vertices[k*sides+j]=centres[k]+up*(Vector3.Dot(off,up)*height)+side*(Vector3.Dot(off,side)*across)+tangent*Vector3.Dot(off,tangent);}
            }
            mesh.SetVertices(vertices);mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        // Surface half-width per HilarVesselLine point (the appended hilum repeats the last ring); round nominal rod before the first shape pass.
        float[] VesselHalfWidths(int branch,int count)
        {
            var radii=new float[count];var s=branch>=0&&branch<vesselSections.Count?vesselSections[branch]:null;
            for(int i=0;i<count;i++)radii[i]=s==null||s.Length==0?F("pedicle.width","m")/2:s[Mathf.Min(i,s.Length-1)].x;return radii;
        }
        // Nominal local cross-section (half-width, half-height) at the ring nearest the arc fraction along HilarVesselLine.
        public Vector2 VesselSectionAt(int branch,float fraction)
        {
            float r=F("pedicle.width","m")/2;var s=branch>=0&&branch<vesselSections.Count?vesselSections[branch]:null;if(s==null||s.Length==0||!HilarBranchReady(branch))return new Vector2(r,r);
            var line=HilarVesselLine(branch);float total=0;for(int i=1;i<line.Length;i++)total+=Vector3.Distance(line[i-1],line[i]);if(total<=0)return s[s.Length-1];
            int best=0;float bestError=float.PositiveInfinity,arc=0;for(int k=0;k<s.Length&&k<line.Length;k++){if(k>0)arc+=Vector3.Distance(line[k-1],line[k]);float error=Mathf.Abs(arc/total-fraction);if(error<bestError){bestError=error;best=k;}}
            return s[best];
        }
        // Loops on a branch: slot 0/1 the first and second tie, 2 the knot being pulled. Amount 0 is a slack loop, 1 a tied one. Where is the arc
        // length on the drawn tube; a divided stump keeps its ties at the authored spacing from its cut end.
        List<(int slot,float at,float amount)> TiePins(int branch,bool divided,float tube,float whole)
        {
            var pins=new List<(int,float,float)>();if(home||complete||stage<8||stage>10||session==null)return pins;
            var model=session.Hilar(branch);bool fromEnd=divided||!HilarBranchReady(branch);int state=ControlDone(branch);
            for(int tie=0;tie<2;tie++)
            {
                float at=tie==0?model.FirstTie:model.SecondTie;
                if(at>=0){if(!fromEnd)pins.Add((tie,at*whole,1));else if(!model.Sealed)pins.Add((tie,tube-F("ligation.loop_spacing","m")*(tie+1),1));}
                else if(!model.Sealed&&stage==8&&!fromEnd&&tiePreviewBranch!=branch&&state>(tie==0?(int)HilarSubstep.PassFirst:(int)HilarSubstep.PassSecond))pins.Add((tie,HilarTieFraction(branch,tie+1)*whole,0));
            }
            if(tiePreviewBranch==branch&&!fromEnd)pins.Add((2,tiePreviewFraction*whole,tiePreviewTension));
            return pins;
        }
        // The ring of the drawn tube under each loop, by branch and slot; the thread is laid on it (LigatureLoop).
        readonly Dictionary<(int branch,int slot),(Vector3[] ring,float amount)> tieRings=new Dictionary<(int,int),(Vector3[],float)>();
        // Rings added to a tube at its ties: arc length and first vertex, after the tube's own rings.
        readonly Dictionary<int,List<(float arc,int first)>> addedRings=new Dictionary<int,List<(float,int)>>();
        // Tightened ligatures (and the knot being pulled) constrict the display tube around the tie; smooth falloff over half the loop spacing.
        // The tube's own rings can lie several millimetres from a tie, so rings are added on the unchanged surface at each tie and over its
        // falloff, and only the narrowing moves them. The waist stays when the branch is cut.
        void PinchVessel(Mesh mesh,int branch,bool divided)
        {
            for(int slot=0;slot<3;slot++)tieRings.Remove((branch,slot));addedRings.Remove(branch);
            int sides=(int)F("pedicle.tube_sides","count"),rings=(int)F("pedicle.tube_segments","count")+1;var vertices=new List<Vector3>();mesh.GetVertices(vertices);if(sides<3||vertices.Count<rings*sides)return;
            var arc=new float[rings];Vector3 Centre(int first){var c=Vector3.zero;for(int j=0;j<sides;j++)c+=vertices[first+j];return c/sides;}
            for(int k=1;k<rings;k++)arc[k]=arc[k-1]+Vector3.Distance(Centre((k-1)*sides),Centre(k*sides));float tube=arc[rings-1];
            var pins=TiePins(branch,divided,tube,tube+Vector3.Distance(Centre((rings-1)*sides),PedicleHilum(branch)));if(pins.Count==0||tube<=0)return;
            float half=F("ligation.loop_spacing","m")/2,ratio=F("hilar.pinch_ratio","ratio");const int steps=10; // a round waist: with 3 the bands of 0.8 mm showed as facets in the near view (N423)
            var added=new List<(float arc,int first,int slot)>();
            foreach(var pin in pins)for(int n=-steps;n<=steps;n++)
            {
                float at=pin.at+half*n/steps;if(n==0)at=Mathf.Clamp(at,0,tube);else if(at<=0||at>=tube||added.Exists(a=>Mathf.Abs(a.arc-at)<1e-5f))continue;
                int k=1;while(k<rings-1&&arc[k]<at)k++;float t=arc[k]>arc[k-1]?(at-arc[k-1])/(arc[k]-arc[k-1]):0;
                added.Add((at,vertices.Count,n==0?pin.slot:-1));for(int j=0;j<sides;j++)vertices.Add(Vector3.Lerp(vertices[(k-1)*sides+j],vertices[k*sides+j],t));
            }
            void Narrow(int first,float at)
            {
                float scale=1;foreach(var pin in pins){float s=Mathf.Clamp01(1-Mathf.Abs(at-pin.at)/half);scale=Mathf.Min(scale,1-Mathf.Clamp01(pin.amount)*(1-ratio)*s*s*(3-2*s));}
                if(scale<1){var c=Centre(first);for(int j=0;j<sides;j++)vertices[first+j]=c+(vertices[first+j]-c)*scale;}
                // Gathered by a tie, an emptied vessel falls into folds along its length; the ring under the thread itself stays plain.
                if(divided&&scale<1){float s=(1-scale)/(1-ratio);var c=Centre(first);for(int j=0;j<sides;j++)vertices[first+j]=c+(vertices[first+j]-c)*(1+F("hilar.stump_fold","ratio")*4*s*(1-s)*Mathf.Cos(4*2*Mathf.PI*j/sides+branch));}
            }
            for(int k=0;k<rings;k++)Narrow(k*sides,arc[k]);foreach(var a in added)Narrow(a.first,a.arc);
            foreach(var a in added)if(a.slot>=0){float amount=0;foreach(var pin in pins)if(pin.slot==a.slot)amount=pin.amount;tieRings[(branch,a.slot)]=(vertices.GetRange(a.first,sides).ToArray(),amount);}
            added.Sort((a,b)=>a.arc.CompareTo(b.arc));addedRings[branch]=added.ConvertAll(a=>(a.arc,a.first));
            // Each band between two of the tube's own rings is split at the rings added inside it; the end cap follows the bands unchanged.
            var old=mesh.triangles;var triangles=new List<int>(old.Length+added.Count*sides*6);int band=sides*6,next=0;
            for(int k=1;k<rings;k++)
            {
                int from=(k-1)*sides;void Bridge(int to){for(int j=0;j<sides;j++){int n=(j+1)%sides;triangles.AddRange(new[]{from+j,from+n,to+j,from+n,to+n,to+j});}from=to;}
                for(;next<added.Count&&(added[next].arc<=arc[k]||k==rings-1);next++)Bridge(added[next].first);Bridge(k*sides);
            }
            for(int i=(rings-1)*band;i<old.Length;i++)triangles.Add(old[i]);
            mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        // A tie takes the fat around the vessel in with it: over the falloff of the waist the fat closes down onto the vessel, so the thread lies on
        // the surface instead of under it; around a cut stump, whose fat is its own, over twice that length, or it ended in sharp flaps. On branches that still share one sheet of fat only the cord over the tied vessel is drawn in.
        void PinchFat(Mesh fat)
        {
            if(tieRings.Count==0)return;fat.GetVertices(fatPoints);int count=fatPoints.Count;if(coverPoints.Length<count)coverPoints=new Vector3[count];var points=coverPoints;fatPoints.CopyTo(points);float half=F("ligation.loop_spacing","m")/2,cord=F("hilar.ligament_cord_width","m"),ratio=F("hilar.pinch_ratio","ratio");bool moved=false;
            var ties=new List<(bool cut,Vector3 centre,Vector3 along,float radius,float amount)>();
            foreach(var tie in TiesInOrder())
            {
                if(tie.amount<=0)continue;var ring=tie.ring;var c=Vector3.zero;foreach(var p in ring)c+=p/ring.Length;float radius=0;foreach(var p in ring)radius+=Vector3.Distance(p,c)/ring.Length;
                ties.Add((BranchCut(tie.branch),c,Vector3.Cross((ring[0]-c).normalized,(ring[ring.Length/4]-c).normalized).normalized,radius,tie.amount));
            }
            fat.GetNormals(fatNormals);var shared=new bool[count];var uncut=new List<(Vector3[] path,Bounds box)>();
            if(!SpleenRemoved)for(int b=0;b<vesselPaths.Count;b++)if(!BranchCut(b)){var box=new Bounds(vesselPaths[b][0],Vector3.zero);foreach(var p in vesselPaths[b])box.Encapsulate(p);uncut.Add((vesselPaths[b],box));}
            // Whether an uncut path passes nearer to p than r. A path whose box is clearly further away is not walked (the slack is well above rounding).
            bool UncutNearer(Vector3 p,float r)
            {
                foreach(var (path,box) in uncut)
                {
                    if(box.SqrDistance(p)>r*r*1.001f+1e-10f)continue;
                    for(int k=1;k<path.Length;k++){var run=path[k]-path[k-1];float d=run.sqrMagnitude;if((p-path[k-1]-run*(d>0?Mathf.Clamp01(Vector3.Dot(p-path[k-1],run)/d):0)).sqrMagnitude<r*r)return true;}
                }
                return false;
            }
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,count),part=>{for(int n=part.Item1;n<part.Item2;n++)
            {
                int best=-1;float near=float.PositiveInfinity;for(int i=0;i<ties.Count;i++){float d=(points[n]-ties[i].centre).sqrMagnitude;if(d<near){near=d;best=i;}}
                if(best<0)continue;var t=ties[best];bool cut=t.cut;if(!cut)shared[n]=true;float a=Vector3.Dot(points[n]-t.centre,t.along),s=1-Mathf.Abs(a)/(cut?2*half:half);if(s<=0)continue;
                var axis=t.centre+t.along*a;var off=points[n]-axis;float r=off.magnitude,w=t.amount*s*s*(3-2*s),waist=Mathf.SmoothStep(0,1,1-Mathf.Abs(a)/half)*t.amount;
                // A cut stump lies beside the wound ends of the uncut branches: fat nearer to one of those is theirs and keeps covering it.
                if(cut&&UncutNearer(points[n],r)){shared[n]=true;continue;}
                // Beside the waist the fat stays over the vessel's full width (a quarter over its mean radius clears the flat side).
                float to=Mathf.Lerp(1.25f*t.radius/Mathf.Lerp(1,ratio,t.amount),(cut?1:1.45f)*t.radius,waist);if(r<=to)continue; // uncut: clear of the waist too, or its coarse triangles cut the vessel into facets (N423); the thread is laid on the fat
                if(!cut)w*=1-Mathf.SmoothStep(0,1,(r-cord/2)/(cord/2));
                points[n]=axis+off*(Mathf.Lerp(r,to,w)/r);moved=true;
            }});
            if(!moved)return;fat.SetVertices(points,0,count);fat.RecalculateNormals();
            // The sheet between uncut branches keeps its own shading: at its coarse spacing the short steep dip turned the light into dark
            // bands and white streaks far wider than the tie. A cut stump's sheath is shaded as it is drawn.
            if(Array.IndexOf(shared,true)>=0){var shade=fat.normals;for(int n=0;n<count;n++)if(shared[n])shade[n]=fatNormals[n];fat.normals=shade;}fat.RecalculateBounds();
        }
        // Mean display radius of the tube ring nearest the given arc fraction (test and audit aid).
        public float VesselRadiusAt(int branch,float fraction)
        {
            var mesh=vessels[branch].GetComponent<MeshFilter>().sharedMesh;int sides=(int)F("pedicle.tube_sides","count"),rings=(int)F("pedicle.tube_segments","count")+1;var vertices=mesh.vertices;
            var line=HilarVesselLine(branch);float total=0;for(int i=1;i<line.Length;i++)total+=Vector3.Distance(line[i-1],line[i]);
            int best=0;float bestError=float.PositiveInfinity,arc=0;
            for(int k=0;k<rings;k++){if(k>0)arc+=Vector3.Distance(line[k-1],line[k]);float error=Mathf.Abs(arc/total-fraction);if(error<bestError){bestError=error;best=k*sides;}}
            if(addedRings.TryGetValue(branch,out var added))foreach(var a in added){float error=Mathf.Abs(a.arc/total-fraction);if(error<bestError){bestError=error;best=a.first;}}
            var centre=Vector3.zero;for(int j=0;j<sides;j++)centre+=vertices[best+j];centre/=sides;float radius=0;for(int j=0;j<sides;j++)radius+=Vector3.Distance(vertices[best+j],centre);return radius/sides;
        }
        // Ring centres of the rendered patient-side tube plus the hilum; differs from HilarVesselLine where the support lift raised the tube.
        Vector3[] TubeCentreline(int branch)
        {
            var mesh=vessels[branch].GetComponent<MeshFilter>().sharedMesh;int sides=(int)F("pedicle.tube_sides","count"),rings=(int)F("pedicle.tube_segments","count")+1;var vertices=mesh.vertices;
            if(sides<3||vertices.Length<rings*sides)return HilarVesselLine(branch);
            var line=new Vector3[rings+1];for(int k=0;k<rings;k++){var c=Vector3.zero;for(int j=0;j<sides;j++)c+=vertices[k*sides+j];line[k]=c/sides;}line[rings]=PedicleHilum(branch);return line;
        }
        void VesselFrameAt(int branch,float fraction,out Vector3 point,out Vector3 tangent)
        {
            var line=HilarVesselLine(branch);float total=0;for(int i=1;i<line.Length;i++)total+=Vector3.Distance(line[i-1],line[i]);float target=fraction*total;tangent=Vector3.forward;point=line[line.Length-1];
            for(int i=1;i<line.Length;i++){float length=Vector3.Distance(line[i-1],line[i]);if(target<=length||i==line.Length-1){point=Vector3.Lerp(line[i-1],line[i],length>0?Mathf.Clamp01(target/length):0);if(length>0)tangent=(line[i]-line[i-1])/length;return;}target-=length;}
        }
        // Dissection windows come from the session each frame; the perivascular fat lobes part as the window grows.
        readonly float[] dissectWindows=new float[SurgerySession.HilarBranchCount];
        public void ShowDissection(float[] windows){bool changed=false;for(int b=0;b<dissectWindows.Length&&b<windows.Length;b++)if(dissectWindows[b]!=windows[b]){dissectWindows[b]=windows[b];changed=true;}if(changed)UpdateVascularControls();}
        public float DissectionGap(int branch)
        {
            if(!HilarBranchReady(branch)||stage!=8)return 0;int state=ControlDone(branch);float window=F("hilar.dissect_window_min","m");
            return state>(int)HilarSubstep.Dissect?window:state==(int)HilarSubstep.Dissect?Mathf.Min(dissectWindows[branch],window):0;
        }
        // The knot being pulled: a loop that cinches with tension, plus the live pinch in PinchVessel.
        int tiePreviewBranch=-1;float tiePreviewFraction,tiePreviewTension;
        public void SetTiePreview(int branch,float fraction,float tension)
        {
            if(branch==tiePreviewBranch&&fraction==tiePreviewFraction&&tension==tiePreviewTension)return;
            bool same=tiePreviewBranch<0||tiePreviewBranch==branch;tiePreviewBranch=branch;tiePreviewFraction=fraction;tiePreviewTension=Mathf.Clamp01(tension);if(same)UpdateKnotPreview(branch);else UpdatePedicles();UpdateVascularControls();
        }
        // Every drawn vessel, fat, ligature, clamp and pad value against a full rebuild of the same state, with every support height sampled; empty when equal.
        internal string HilarPictureDifferenceForTest()
        {
            var parts=new List<MeshFilter>();foreach(var v in vessels)parts.AddRange(v.GetComponentsInChildren<MeshFilter>(true));
            (Vector3[],Vector3[],Color[],Vector2[],int[],Bounds) Read(MeshFilter f){var m=f.sharedMesh;return (m.vertices,m.normals,m.colors,m.uv,m.triangles,m.bounds);}
            var before=parts.ConvertAll(Read);everyFloorSample=true;try{UpdatePedicles();}finally{everyFloorSample=false;}
            List<(string name,Matrix4x4 frame,Vector3[] points)> Controls()
            {
                var drawn=new List<(string,Matrix4x4,Vector3[])>();foreach(var list in new[]{ties,clamps})foreach(var g in list)
                {
                    foreach(var f in g.GetComponentsInChildren<MeshFilter>(true))drawn.Add((g.name+" / "+f.name,f.transform.localToWorldMatrix,f.sharedMesh.isReadable?f.sharedMesh.vertices:Array.Empty<Vector3>()));
                    foreach(var l in g.GetComponentsInChildren<LineRenderer>(true)){var points=new Vector3[l.positionCount];l.GetPositions(points);drawn.Add((g.name+" / "+l.name,l.transform.localToWorldMatrix,points));}
                }
                return drawn;
            }
            var shown=Controls();DropPads();UpdateVascularControls();var redrawn=Controls();if(shown.Count!=redrawn.Count)return "number of ligatures, clamps and pads";
            for(int i=0;i<shown.Count;i++)if(shown[i].name!=redrawn[i].name||!shown[i].frame.Equals(redrawn[i].frame)||!shown[i].points.AsSpan().SequenceEqual(redrawn[i].points))return redrawn[i].name;
            for(int i=0;i<parts.Count;i++)
            {
                var a=before[i];var b=Read(parts[i]);string what=!a.Item1.AsSpan().SequenceEqual(b.Item1)?"vertices":!a.Item2.AsSpan().SequenceEqual(b.Item2)?"normals":!a.Item3.AsSpan().SequenceEqual(b.Item3)?"colours":!a.Item4.AsSpan().SequenceEqual(b.Item4)?"coordinates":!a.Item5.AsSpan().SequenceEqual(b.Item5)?"triangles":!a.Item6.Equals(b.Item6)?"bounds":null;
                if(what!=null)return parts[i].name+" "+what;
            }
            return "";
        }
        public string TiePreviewForTest=>tiePreviewBranch+"/"+tiePreviewFraction+"/"+tiePreviewTension;
        public void ClearTiePreview(){if(tiePreviewBranch<0)return;int branch=tiePreviewBranch;tiePreviewBranch=-1;UpdateKnotPreview(branch);UpdateVascularControls();}
        public int VisibleCutFaceCount{get;private set;}
        // A slack loop is a circle around the vessel; as it tightens it comes to lie on the vessel's own ring, sunk a quarter of its width into the tissue.
        // A tied loop carries its knot on the uppermost point, with two short ends once they are cut (hilar.knot_tag_min).
        GameObject LigatureLoop(string name,int branch,int slot,bool knot,bool ends)
        {
            if(!tieRings.TryGetValue((branch,slot),out var tie))return null;
            var ring=tie.ring;int sides=ring.Length,samples=(int)F("ligation.loop_samples","count");float width=F("ligation.thread_width","m"),widest=0;var centre=Vector3.zero;foreach(var p in ring)centre+=p/sides;foreach(var p in ring)widest=Mathf.Max(widest,Vector3.Distance(p,centre));
            float slack=Mathf.Max(F("ligation.loop_radius","m"),widest+width);var loop=Line(name,centre,centre,width,thread);var line=loop.GetComponent<LineRenderer>();line.positionCount=samples;line.loop=true;var top=centre;
            for(int n=0;n<samples;n++)
            {
                float at=(float)n*sides/samples;int j=(int)at;var p=Vector3.Lerp(ring[j%sides],ring[(j+1)%sides],at-j)-centre;p=centre+p.normalized*Mathf.Lerp(slack*(1+.16f*Mathf.Sin(n*4*Mathf.PI/samples+branch*1.9f+slot)),p.magnitude+width/4,tie.amount); /* a thread lies loose, no hoop (N424) */ line.SetPosition(n,p);if(n==0||p.y>top.y)top=p;
            }
            if(!knot){if(ends)LooseEnds(loop.transform,name,ring,centre,top,width,branch,slot);return loop;}
            // The loop gathers the fat over the vessel as well: its upper half runs over that fat. On the vessel alone it lay hidden under the
            // sheet, and only knot and ends showed, as an arc laid on top (N344).
            FatNear(centre,5*F("ligation.loop_radius","m"));
            for(int n=0;n<samples;n++){var p=line.GetPosition(n);if(p.y<centre.y)continue;float over=FatOverNear(p,Vector3.up,2*F("ligation.loop_radius","m"));if(over>0)line.SetPosition(n,p+Vector3.up*(over+width/4));}
            var along=Vector3.Cross((ring[0]-centre).normalized,(ring[sides/4]-centre).normalized).normalized;var up=(top-centre).normalized;var across=Vector3.Cross(along,up).normalized;// The knot is tied on the outside of what the loop gathers: where fat lies over the vessel, knot and tails sit on the fat.
            var seat=top+up*(width/2+FatOverNear(top,up,2*F("ligation.loop_radius","m")));
            var bump=Shape(name+" knot",PrimitiveType.Sphere,seat,new Vector3(2.6f,1.8f,2f)*width,thread);bump.transform.rotation=Quaternion.LookRotation(along,up);bump.transform.SetParent(loop.transform,true);
            // Several throws one on the other: two turns of thread show on the knot.
            var turns=Line(name+" throws",seat,seat,width,thread);turns.transform.SetParent(loop.transform,true);var coil=turns.GetComponent<LineRenderer>();coil.positionCount=17;
            for(int n=0;n<17;n++){float a=n/16f*4*Mathf.PI;coil.SetPosition(n,seat+(across*((n/16f-.5f)*2.4f)+up*(Mathf.Cos(a)*.9f)+along*Mathf.Sin(a))*width);}
            // The ends leave the knot to both sides, each its own way, and sink onto the tissue. Alike on both sides they read as one arc (N344).
            float tag=F("hilar.knot_tag_min","m");
            if(ends)foreach(float side in new[]{-1f,1f})
            {
                var end=Line(name+" end "+side,seat,seat,width,thread);end.transform.SetParent(loop.transform,true);var l=end.GetComponent<LineRenderer>();
                float own=Mathf.Sin(branch*2.3f+slot*4.1f+side*1.7f),turn=(side>0?25:55)+20*own;var way=(across*side*Mathf.Cos(turn*Mathf.Deg2Rad)+along*Mathf.Sin(turn*Mathf.Deg2Rad)).normalized;
                // Two directions of half the tag each, run together as one curve: a cut thread bends, it has no corner.
                var bend=seat+(way*.85f+up*.5f).normalized*tag*.5f;var tip=bend+(way+Vector3.Cross(way,up)*(.5f*own)-up*.25f).normalized*tag*.5f;const int bends=8;l.positionCount=bends+1;
                for(int n=0;n<=bends;n++){float t=(float)n/bends;l.SetPosition(n,(1-t)*(1-t)*seat+2*(1-t)*t*bend+t*t*tip);}
            }
            return loop;
        }
        // A passed thread that no hand holds has two long ends: they leave the crossing to both sides and lie on the tissue. Without them it
        // hung over the vessel as a closed hoop (N424). Hidden while the hands hold the ends (ShowTieTails draws those).
        readonly List<GameObject> looseEnds=new List<GameObject>();
        void LooseEnds(Transform loop,string name,Vector3[] ring,Vector3 centre,Vector3 top,float width,int branch,int slot)
        {
            var along=Vector3.Cross((ring[0]-centre).normalized,(ring[ring.Length/4]-centre).normalized).normalized;/* of unit arms: normalized gives zero below 1e-5 */var across=Vector3.Cross(along,Vector3.up).normalized;float length=7*F("ligation.loop_radius","m");
            FatNear(centre,1.5f*length);looseEnds.RemoveAll(o=>o==null);
            foreach(float side in new[]{-1f,1f})
            {
                var end=Line(name+" loose end "+side,top,top,width,thread);end.transform.SetParent(loop,true);var l=end.GetComponent<LineRenderer>();float own=Mathf.Sin(branch*2.3f+slot*4.1f+side*1.7f);const int parts=14;l.positionCount=parts+1;
                for(int n=0;n<=parts;n++)
                {
                    float t=(float)n/parts;var q=top+across*(side*length*t)+along*(length*(.35f*own*t*t+.05f*Mathf.Sin(t*5+own*3)));
                    float rest=PedicleSupportHeight(q)+width;var low=new Vector3(q.x,rest,q.z);rest+=FatOverNear(low,Vector3.up,length);q.y=Mathf.Lerp(top.y,rest,Mathf.SmoothStep(0,1,2.5f*t));if(q.y<rest)q.y=rest;l.SetPosition(n,q);
                }
                // A thread spans a step (the edge of the fat, the rim of the clamp) instead of dropping down it in a corner.
                for(int pass=0;pass<2;pass++)for(int n=1;n<=parts;n++){int at=pass==0?n:parts-n,from=pass==0?n-1:parts-n+1;var q=l.GetPosition(at);var was=l.GetPosition(from);float level=new Vector2(q.x-was.x,q.z-was.z).magnitude;q.y=Mathf.Max(q.y,was.y-.5f*level);l.SetPosition(at,q);}
                bool held=tieTails[0]!=null&&tieTails[0].gameObject.activeSelf;end.SetActive(!held);looseEnds.Add(end);
            }
        }
        // How far the drawn fat reaches over a point, along up and no further than reach; 0 where none lies over it.
        float FatOver(Vector3 from,Vector3 up,float reach)
        {
            if(ligament==null||!ligament.activeSelf)return 0;var fat=ligament.GetComponent<MeshFilter>().sharedMesh;if(fat==null)return 0;
            // Every knot asks at every redraw: up to 38 000 triangles for each of eight knots took 16 ms at stage 9 (N511).
            int crossings=SurfaceRayKernel.Crossings(fat,Matrix4x4.identity,ligament.transform.InverseTransformPoint(from),ligament.transform.InverseTransformDirection(up),false,surfaceRayHits);
            if(crossings<0){FatNear(from,float.PositiveInfinity);return FatOverNear(from,up,reach);}
            float over=0;int drawn=(int)fat.GetIndexCount(0)/3;for(int i=0;i<crossings;i++){var hit=surfaceRayHits[i];if(hit.triangle<drawn&&hit.distance>over&&hit.distance<=reach)over=hit.distance;}return over;
        }
        // The triangles of the fat whose first corner lies within r of a point, for several FatOverNear there: the sheet has thousands.
        void FatNear(Vector3 at,float r)
        {
            tieFatCount=0;if(ligament==null||!ligament.activeSelf)return;var fat=ligament.GetComponent<MeshFilter>().sharedMesh;if(fat==null)return;
            fat.GetVertices(tieFatPoints);fat.GetTriangles(tieFatTriangles,0);at=ligament.transform.InverseTransformPoint(at);if(tieFatCorners.Length<tieFatTriangles.Count)tieFatCorners=new Vector3[tieFatTriangles.Count];
            for(int i=0;i<tieFatTriangles.Count;i+=3)if((tieFatPoints[tieFatTriangles[i]]-at).sqrMagnitude<r*r)for(int k=0;k<3;k++)tieFatCorners[tieFatCount++]=tieFatPoints[tieFatTriangles[i+k]];
        }
        float FatOverNear(Vector3 from,Vector3 up,float reach)=>tieFatCount==0?0:SurfaceRayKernel.Furthest(tieFatCorners,tieFatCount,ligament.transform.InverseTransformPoint(from),ligament.transform.InverseTransformDirection(up),reach);
        Vector3[] tieFatCorners=System.Array.Empty<Vector3>();int tieFatCount;
        readonly List<Vector3> tieFatPoints=new List<Vector3>();readonly List<int> tieFatTriangles=new List<int>();
        // The cut end of a drawn vessel: its own last ring, the wall turned out as a rounded lip and the closed lumen sunk between it. An artery has the
        // thicker wall; a vein falls flat to a slit. A round disc of the nominal calibre stood out past the narrower, flattened tube (N41, 2026-12-27).
        readonly Dictionary<(int branch,bool atEnd),Mesh> cutFaceMeshes=new Dictionary<(int,bool),Mesh>();
        GameObject CutFace(string name,int branch,Mesh tube,bool atEnd,Vector3 outward)
        {
            int sides=(int)F("pedicle.tube_sides","count"),first=atEnd?(int)F("pedicle.tube_segments","count")*sides:0;var ring=new List<Vector3>();tube.GetVertices(ring);ring=ring.GetRange(first,sides);
            bool vein=branch%2==1;var centre=Vector3.zero;foreach(var p in ring)centre+=p/sides;float radius=0;foreach(var p in ring)radius+=Vector3.Distance(p,centre)/sides;
            float wall=F("hilar.cut_wall_share","ratio")*(vein?.5f:1);var v=new List<Vector3>();var walls=new List<int>();var lumen=new List<int>();
            void Ring(float size,float lift,bool slit)
            {
                for(int j=0;j<sides;j++){var from=ring[j]-centre;if(slit&&vein)from-=Vector3.Project(from,(ring[sides/4]-centre).normalized)*.6f;v.Add(centre+from*size+outward*(radius*(lift+.08f*Mathf.Sin(3*2*Mathf.PI*j/sides+branch))));}
            }
            void Band(int from,int to,List<int> t){for(int j=0;j<sides;j++){int n=(j+1)%sides;t.AddRange(new[]{from+j,from+n,to+j,from+n,to+n,to+j});}}
            Ring(1,-.08f,false);Ring(1-wall/2,.28f,false);Ring(1-wall,.2f,true);Band(0,sides,walls);Band(sides,2*sides,walls);
            Ring(1-wall,.2f,true);Ring((1-wall)/2,.1f,true);Band(3*sides,4*sides,lumen);v.Add(centre+outward*radius*.1f);for(int j=0;j<sides;j++)lumen.AddRange(new[]{4*sides+j,4*sides+(j+1)%sides,v.Count-1});
            // The ring runs one way round whatever the direction of the tube; the face looks outward.
            if(Vector3.Dot(Vector3.Cross(ring[sides/4]-centre,ring[sides/2]-centre),outward)<0)foreach(var t in new[]{walls,lumen})t.Reverse();
            if(!cutFaceMeshes.TryGetValue((branch,atEnd),out var mesh))cutFaceMeshes[(branch,atEnd)]=mesh=new Mesh{name=name};mesh.Clear();mesh.subMeshCount=2;mesh.SetVertices(v);mesh.SetTriangles(walls,0);mesh.SetTriangles(lumen,1);mesh.RecalculateNormals();mesh.RecalculateBounds();
            var face=new GameObject(name);face.transform.SetParent(transform,false);face.AddComponent<MeshFilter>().sharedMesh=mesh;face.AddComponent<MeshRenderer>().sharedMaterials=new[]{vein?veinWallMat:arteryWallMat,bloodMat};return face;
        }
        Vector3 PedicleOrigin(int i)
        {
            var a=new Vector3(F("pedicle.start_x","m"),F("pedicle.start_y","m"),F("pedicle.start_z","m")+PedicleSpread(i)*F("pedicle.start_z_step","m")+(existing.Available?existing.FieldZ:0));
            if(existing.Available){float patient=existing.PatientHeight(a.x,a.z);if(float.IsFinite(patient))a.y=patient-F("layer.depth_step","m")*4;}
            return a;
        }
        // A divided branch's patient-side end: beside its own wound-side origin (same z) on the in-situ hilar line (pedicle.target_x, where
        // the stage-7 branches reach the organ in its bed), at the origins' omentum level (layer.depth_step*4 under the skin), so the stump
        // lies in the omentum inside the opening. Existing geometry only, no new distance. The in-situ targets' own z spread
        // (pedicle.target_step) put the golden's last stump beyond the visible opening, under intact skin, so z stays the origin's.
        Func<float,float,float> omentumTop; // height of the omentum over the bowel
        Vector3 StumpBedPoint(int i)
        {
            var origin=PedicleOrigin(i);var p=new Vector3(F("pedicle.target_x","m"),origin.y,origin.z);
            if(existing.Available){float patient=existing.PatientHeight(p.x,p.z);if(float.IsFinite(patient))p.y=patient-F("layer.depth_step","m")*4;}
            // Nothing holds a cut end and no blood fills it, so it lies down on the omentum, each its own way and at its own length. All four
            // stood in a row at one height over the bowel (N146).
            float width=F("pedicle.width","m");p.z+=2*width*(PedicleSpread(i)-1+Mathf.PerlinNoise(i*3.7f,.5f)-.5f);p.x-=2*width*Mathf.PerlinNoise(i*2.3f,7.5f);
            // As low as it goes with its whole outer half, where the ties are, clear of the omentum. The sheet is a coarse grid that
            // bridges the dips between the loops, so the highest place within two vessel widths counts.
            if(omentumTop!=null){origin.y-=F("hilar.stump_dive","m");float low=float.NegativeInfinity;for(float s=.5f;s<=1;s+=.125f){var q=Vector3.Lerp(origin,p,s);for(int dx=-2;dx<=2;dx++)for(int dz=-2;dz<=2;dz++)low=Mathf.Max(low,origin.y+(omentumTop(q.x+dx*width,q.z+dz*width)+1.5f*width-origin.y)/s);}p.y=Mathf.Min(p.y,low);}
            return p;
        }
        internal float SpleenTetherTension{get;private set;}
        Vector3[] PedicleOrigins(){var origins=new Vector3[vessels.Count];for(int i=0;i<origins.Length;i++)origins[i]=PedicleOrigin(i);return origins;}
        // In-situ hilar attachments for a rigid spleen position; the grip-local deformation is not part of the tether.
        Vector3[] SpleenAttachments(Vector3 position){var points=new Vector3[vessels.Count];for(int i=0;i<points.Length;i++)points[i]=PedicleHilum(i)-spleen.transform.position+position;return points;}
        // Largest stretch of a hilar branch as the spleen lies now, relative to its rest length.
        internal float SpleenTetherStrainForTest(){var origins=PedicleOrigins();var ends=SpleenAttachments(spleen.transform.position);var rest=PedicleRestLengths();float most=float.NegativeInfinity;for(int i=0;i<origins.Length;i++)most=Mathf.Max(most,Vector3.Distance(origins[i],ends[i])/rest[i]-1);return most;}
        internal float SpleenTetherSlack=>spleenTetherSlack;
        float[] spleenTetherRestLengths;bool spleenTetherRestRisen;
        // Branch lengths with the spleen lying where nothing pulls on it: its operative position, turned with the CT block as it is shown. Without
        // that turn (22 degrees in the Pharaoh) the first branch counted as stretched past its limit at rest, and a pull away from it moved nothing.
        // Measured once before and once after the rise into the opening, never from a held spleen.
        float[] PedicleRestLengths()
        {
            if(spleenTetherRestLengths!=null&&spleenTetherRestRisen==SpleenRisesIntoOpening&&spleenTetherRestLengths.Length==vessels.Count)return spleenTetherRestLengths;
            var origins=PedicleOrigins();var lengths=new float[origins.Length];
            for(int i=0;i<lengths.Length;i++)
            {
                float z=F("pedicle.target_z","m")+PedicleSpread(i)*F("pedicle.target_step","m")-F("spleen.operative_z","m");
                var rest=OperativeSpleenPosition()+CtBlockTurn*SpleenSectionPoint(z,true,true);
                lengths[i]=Vector3.Distance(origins[i],rest);
            }
            spleenTetherRestRisen=SpleenRisesIntoOpening;return spleenTetherRestLengths=lengths;
        }
        // shortcut: straight-line hilar branch strain is an engineering teaching limit, replace with measured attachment mechanics.
        internal Vector3 TetherSpleenOffset(Vector3 offset,float displacementScale)
        {
            spleen.GetComponent<MeshFilter>().sharedMesh.GetVertices(spleenSectionVertices);
            if(displacementScale<=0)throw new ArgumentException("Invalid spleen displacement scale");
            return TissueTether.Limit(PedicleOrigins(),SpleenAttachments(spleenDragOrigin),PedicleRestLengths(),offset*displacementScale,spleenTetherSlack,spleenTetherMaximum,out _)/displacementScale;
        }
        float PedicleSupportHeight(Vector3 point)=>PedicleSupport()(point);
        // The same height with its inputs read once: the ligament fat asks for it about 40000 times per rebuild, and the profile lookups and pad
        // raycasts of each call made one rebuild take 40-70 ms (#225). Take it fresh for each rebuild. With anyThread the pad's height is read from
        // its triangles instead of a physics ray, so worker threads can call it. The two agree only to float rounding, so the vessel lines keep
        // the ray: the fat's evenly spaced stations lie on the edge of its smoothing window, and 1e-8 m in a line moved a ring by up to 1.5 mm.
        Func<Vector3,float> PedicleSupport()
        {
            float fieldZ=existing.FieldZ,far=F("camera.far_clip","m"),top=supportSurface.position.y+far,apertureX=F("drape.aperture_x","m"),apertureZ=F("drape.aperture_z","m"),width=F("pedicle.width","m");Func<float,float,float,float> patient=existing.PatientHeightAbove;
            var bounds=supportPadCollider.bounds;
            float Pad(Vector3 p)
            {
                if(p.x<bounds.min.x||p.x>bounds.max.x||p.z<bounds.min.z||p.z>bounds.max.z)return float.NegativeInfinity;
                return supportPadCollider.Raycast(new Ray(new Vector3(p.x,top,p.z),Vector3.down),out var hit,far+far)?hit.point.y:float.NegativeInfinity;
            }
            return point=>
            {
                float z=point.z-fieldZ,onPad=Pad(point);
                // Inside the drape aperture only the pad supports a point: the pad edge reaches into the aperture, and with no support there the
                // ligament fat lay up to 4.75 mm under a pad crest and the pad showed through it (Pharaoh stage 9, #232 review).
                if(Mathf.Abs(point.x)<=apertureX&&Mathf.Abs(z)<=apertureZ)return Mathf.Max(point.y,onPad+width);
                return Mathf.Max(procedureVisuals.ClothHeight(point.x,z,patient),onPad)+width;
            };
        }
        bool everyFloorSample; // self-test: draw without the shortcuts, to compare
        // The support height for the ligament fat, half a vessel width lower, on any thread: the pad's height is read from its triangles. The caller
        // names the height it already has (need): a surface that cannot reach it is not sampled, and the result is then only known to be lower.
        Func<Vector3,float,float> FatFloor()
        {
            const float slack=1e-5f; // well above float rounding at these heights, so nothing that could count is skipped
            bool every=everyFloorSample;float fieldZ=existing.FieldZ,apertureX=F("drape.aperture_x","m"),apertureZ=F("drape.aperture_z","m"),width=F("pedicle.width","m"),half=width/2;Func<float,float,float,float> patient=existing.PatientHeightAbove;var pad=supportPad.activeInHierarchy?PadSurface():null;
            float Pad(Vector3 p,float floor)=>pad!=null?pad.HeightAbove(p.x,p.z,floor):float.NegativeInfinity;
            return (point,need)=>
            {
                float z=point.z-fieldZ,enough=every?float.NegativeInfinity:need+half-width-slack;
                if(Mathf.Abs(point.x)<=apertureX&&Mathf.Abs(z)<=apertureZ)return Mathf.Max(point.y,Pad(point,every?enough:Mathf.Max(enough,point.y-width-slack))+width)-half;
                float onPad=Pad(point,enough);return Mathf.Max(procedureVisuals.ClothHeightAbove(point.x,z,every?enough:Mathf.Max(enough,onPad)-slack,patient),onPad)+width-half;
            };
        }
        SurfaceProjection padSurface;Matrix4x4 padSurfaceAt;
        // The support pad's upper surface as triangles, so its height can be read off the main thread; read again only when the pad has moved.
        SurfaceProjection PadSurface()
        {
            var at=supportPad.transform.localToWorldMatrix;if(padSurface!=null&&padSurfaceAt==at)return padSurface;
            // Cells of about one triangle: the pad is a fine mesh, and the skin's cell size put many of its triangles in every cell.
            var filter=supportPad.GetComponent<MeshFilter>();var size=supportPad.GetComponent<Renderer>().bounds.size;padSurfaceAt=at;padSurface=new SurfaceProjection(Mathf.Sqrt(size.x*size.z/(filter.sharedMesh.GetIndexCount(0)/3)));padSurface.Add(filter);return padSurface;
        }
        // The three authored pedicles spanned two profile steps; any branch count is spread evenly over that same span.
        static float PedicleSpread(int branch)=>branch*2f/(SurgerySession.HilarBranchCount-1);
        public HilarRules HilarRules=>new HilarRules{exposeTensionMin=F("hilar.expose_tension_min","ratio"),exposeTensionMax=F("hilar.expose_tension_max","ratio"),tissueTearTension=F("hilar.tissue_tear_tension","ratio"),dissectWindowMin=F("hilar.dissect_window_min","m"),dissectVesselClearance=F("hilar.dissect_vessel_clearance","m"),tieTensionMin=F("hilar.tie_tension_min","ratio"),tieTensionMax=F("hilar.tie_tension_max","ratio"),ligatureSpacingMin=F("hilar.ligature_spacing_min","m"),cuffLengthMin=F("hilar.cuff_length_min","m")};
        // shortcut: hilar-design H1 maps the existing click/stroke to in-range measurements; H2-H5 replace these with measured tension, window, clearance and placement.
        public HilarAttempt IdealHilarAttempt(HilarSubstep step,int tool)
        {
            var rules=HilarRules;int branch=ActiveHilarBranch;bool geometry=(stage==8||stage==9)&&branch>=0&&branch<vesselPaths.Count&&vesselPaths[branch].Length>0;
            // Ties sit at the displayed patient-side loops; the default cut is the displayed division point.
            float position=!geometry?(step==HilarSubstep.TieFirst?HilarBranch.DefaultFirstTie:step==HilarSubstep.TieSecond?HilarBranch.DefaultSecondTie:HilarBranch.DefaultCut)
                :step==HilarSubstep.TieFirst?VesselFractionOf(branch,PatientSidePoint(branch,F("ligation.loop_spacing","m"),out _)):step==HilarSubstep.TieSecond?VesselFractionOf(branch,PatientSidePoint(branch,F("ligation.loop_spacing","m")*2,out _)):HilarDivisionFraction(branch);
            return new HilarAttempt{tool=tool,tension=step==HilarSubstep.Expose?(rules.exposeTensionMin+rules.exposeTensionMax)/2:(rules.tieTensionMin+rules.tieTensionMax)/2,window=rules.dissectWindowMin,vesselClearance=rules.dissectVesselClearance,splenicSide=true,encircled=true,clampPerpendicular=true,
                position=position,vesselLength=geometry?HilarVesselLength(branch):0};
        }
        public float HilarVesselLength(int branch){var line=HilarVesselLine(branch);float total=0;for(int i=1;i<line.Length;i++)total+=Vector3.Distance(line[i-1],line[i]);return total;}
        // Arc fraction of the line point nearest to a world position.
        float VesselFractionOf(int branch,Vector3 point)
        {
            var line=HilarVesselLine(branch);float total=0,bestArc=0,best=float.PositiveInfinity;
            for(int i=1;i<line.Length;i++){var d=line[i]-line[i-1];float length=d.magnitude,s=length>0?Mathf.Clamp01(Vector3.Dot(point-line[i-1],d)/(length*length)):0;float distance=Vector3.Distance(point,line[i-1]+d*s);if(distance<best){best=distance;bestArc=total+s*length;}total+=length;}
            return total>0?bestArc/total:0;
        }
        public bool HilarGeometryReady(int branch)=>branch>=0&&branch<vesselPaths.Count&&vesselPaths[branch].Length>0;
        public float HilarTieFraction(int branch,int loop)=>VesselFractionOf(branch,PatientSidePoint(branch,F("ligation.loop_spacing","m")*loop,out _));
        // Ties and seals are stored as fractions of the branch when they were made, and the loops are drawn at those fractions. The branch bow
        // follows exposure tension, so the authored end of the path can drift toward the drawn loops (on the Pharaoh the 5 mm cuff read as 1.5 mm,
        // below hilar.cuff_length_min, issue #178). The division point keeps the authored spacing past the drawn patient-side loop or seal start.
        public float HilarDivisionFraction(int branch)
        {
            float end=VesselFractionOf(branch,vesselPaths[branch][vesselPaths[branch].Length-1]);var model=session!=null?session.Hilar(branch):null;if(model==null)return end;
            float stored=model.Sealed?model.FirstTie:Mathf.Max(model.FirstTie,model.SecondTie);return stored<0?end:Mathf.Clamp01(stored+end-HilarTieFraction(branch,1));
        }
        public float HilarTieFractionForTest(int branch,int loop)=>HilarTieFraction(branch,loop);
        public bool CanReleaseVascular(Vector2 screen,int action)=>Vector2.Distance(screen,TargetScreenPoint(action))<F("ligation.release_radius","px");
        public bool CanReleaseForceps(Vector2 screen,int target)
        {if(stage!=7)return PointerInField(screen);if(target==0)return Vector2.Distance(screen,SupportScreenPoint)<F("target.acquire_radius","px");return PointerInField(screen)||Vector2.Distance(screen,SupportScreenPoint)<F("target.acquire_radius","px");}
        public bool PediclesConnected
        {
            get
            {
                if(distalVessels.Count!=vessels.Count||vesselPaths.Count!=vessels.Count)return false;
                int sides=(int)F("pedicle.tube_sides","count"),segments=(int)F("pedicle.tube_segments","count");float tolerance=F("needle.float_tolerance","m");
                for(int i=0;i<vessels.Count;i++)
                {
                    if(BranchCut(i)||!distalVessels[i].activeInHierarchy)return false;
                    var vertices=distalVessels[i].GetComponent<MeshFilter>().sharedMesh.vertices;var path=vesselPaths[i];if(sides<1||vertices.Length<(segments+1)*sides||path.Length==0)return false;
                    var start=Vector3.zero;var end=Vector3.zero;for(int j=0;j<sides;j++){start+=vertices[j];end+=vertices[segments*sides+j];}start/=sides;end/=sides;
                    float join=Vector3.Distance(start,path[path.Length-1]),tip=Vector3.Distance(end,PedicleEnd(i));
                    if(!float.IsFinite(join)||!float.IsFinite(tip)||join>tolerance||tip>tolerance)return false;
                }
                return true;
            }
        }
        internal void CheckPedicleConnectionAudit()
        {
            if(!PediclesConnected)throw new InvalidOperationException("Pedicle fixture is not connected");
            var mesh=distalVessels[0].GetComponent<MeshFilter>().sharedMesh;var original=mesh.vertices;int sides=(int)F("pedicle.tube_sides","count"),segments=(int)F("pedicle.tube_segments","count");
            try
            {
                foreach(int ring in new[]{0,segments})
                {var moved=(Vector3[])original.Clone();for(int i=0;i<sides;i++)moved[ring*sides+i]+=Vector3.up*F("pedicle.width","m");mesh.vertices=moved;if(PediclesConnected)throw new InvalidOperationException("Pedicle audit missed a disconnected ring");}
            }
            finally{mesh.vertices=original;mesh.RecalculateBounds();}
            if(!PediclesConnected)throw new InvalidOperationException("Pedicle audit did not restore its fixture");
        }
        internal void CheckPedicleSurfaceAnchors()
        {
            int stations=(int)F("spleen.mesh_stations","count"),sides=(int)F("spleen.mesh_sides","count");float tolerance=F("needle.float_tolerance","m");
            Vector3 Ring(int k)=>k==0?spleenSectionVertices[0]:k==stations?spleenSectionVertices[spleenSectionVertices.Count-1]:spleenSectionVertices[1+(k-1)*sides+sides/2];
            for(int branch=0;branch<vessels.Count;branch++)
            {
                var anchor=spleen.transform.InverseTransformPoint(PedicleHilum(branch));float best=float.PositiveInfinity;
                for(int k=0;k<stations;k++){var a=Ring(k);var delta=Ring(k+1)-a;float u=delta.sqrMagnitude==0?0:Mathf.Clamp01(Vector3.Dot(anchor-a,delta)/delta.sqrMagnitude);best=Mathf.Min(best,Vector3.Distance(anchor,a+u*delta));}
                if(!float.IsFinite(best)||best>tolerance)throw new InvalidOperationException("Pedicle hilum is detached from the spleen surface");
                float z=F("pedicle.target_z","m")+PedicleSpread(branch)*F("pedicle.target_step","m")-F("spleen.operative_z","m");var medial=SpleenSectionPoint(z,true);var span=SpleenSectionPoint(z,false)-medial;
                var tip=spleen.transform.InverseTransformPoint(PedicleEnd(branch));float fraction=Vector3.Dot(tip-medial,span)/span.sqrMagnitude;
                if(!float.IsFinite(fraction)||fraction<=0||fraction>=0.5f||Vector3.Distance(tip,medial+fraction*span)>tolerance)throw new InvalidOperationException("Pedicle tip is not inside the teaching spleen section");
            }
        }
        Vector3 PatientSidePoint(int branch,float back,out Vector3 tangent)
        {
            var path=vesselPaths[branch];
            for(int i=path.Length-1;i>0;i--){var delta=path[i]-path[i-1];float length=delta.magnitude;if(length==0)continue;if(back<=length){tangent=delta/length;return Vector3.Lerp(path[i],path[i-1],back/length);}back-=length;}
            tangent=Vector3.forward;return path[0];
        }
        // Whether a world point lies inside the teaching spleen section mesh: the section ring at the point's station (interpolated
        // between the stations either side, as SpleenSectionPoint does) taken as a polygon in the spleen's local x-y plane.
        // InsideSpleenSection for many points, safe to call from worker threads: the spleen's pose and mesh counts are read once.
        Func<Vector3,bool> SpleenSectionTest(){var turn=Quaternion.Inverse(spleen.transform.rotation);var at=spleen.transform.position;var shape=SpleenSectionShape();
            // A point beside the organ's own box is in no section.
            var box=new Bounds(spleenSectionVertices[0],Vector3.zero);foreach(var q in spleenSectionVertices)box.Encapsulate(q);box.Expand(2e-5f);if(everyFloorSample)box.size=Vector3.positiveInfinity;
            return world=>{var p=turn*(world-at);return box.Contains(p)&&SpleenSection(p,shape,out _,out _);};
        }
        bool InsideSpleenSection(Vector3 world)
        {
            return SpleenSection(Quaternion.Inverse(spleen.transform.rotation)*(world-spleen.transform.position),SpleenSectionShape(),out _,out _);
        }
        // Fat opacity (red) by its distance from the organ's surface: 0 on it, 1 from the contact distance on. On the lateral side, where the
        // sheet comes in, only fat lying over the organ fades; beside and under the border it keeps its strength.
        // Runs at every rebuild while the spleen moves: the lookups are read once, fat outside the organ's bounds plus the contact
        // distance is skipped (it is 1 either way), and the rest runs in parallel.
        Color[] FatOverSpleen(List<Vector3> fat,Matrix4x4 toWorld,float contact)
        {
            if(fatShade.Length!=fat.Count)fatShade=new Color[fat.Count];var colours=fatShade;if(SpleenRemoved){Array.Fill(colours,Color.white);return colours;}
            var shape=SpleenSectionShape();var toSpleen=Matrix4x4.TRS(spleen.transform.position,spleen.transform.rotation,Vector3.one).inverse*toWorld;
            var near=new Bounds(spleenSectionVertices[0],Vector3.zero);foreach(var q in spleenSectionVertices)near.Encapsulate(q);near.Expand(2*contact);
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,fat.Count),part=>{for(int i=part.Item1;i<part.Item2;i++)
            {
                var p=toSpleen.MultiplyPoint3x4(fat[i]);float opacity=1;
                if(p.x>=near.min.x&&p.x<=near.max.x&&p.y>=near.min.y&&p.y<=near.max.y)
                {
                    if(SpleenSection(p,shape,out float height,out float distance))opacity=0;
                    else if(!((height<0||float.IsInfinity(height))&&p.x>0))opacity=Mathf.SmoothStep(0,1,distance/contact);
                }
                colours[i]=new Color(opacity,1,1,1);
            }});
            return colours;
        }
        (int stations,int sides,float length) SpleenSectionShape()
        {
            int stations=(int)F("spleen.mesh_stations","count"),sides=(int)F("spleen.mesh_sides","count");
            if(stations<2||sides<3||spleenSectionVertices.Count!=2+(stations-1)*sides)throw new InvalidOperationException("Unexpected teaching spleen topology");
            return (stations,sides,F("spleen.scale.z","m"));
        }
        // p: in the organ's own axes. height: above the organ's upper face along its own up axis, infinite beside the organ.
        // distance: to the section outline.
        bool SpleenSection(Vector3 p,(int stations,int sides,float length) shape,out float height,out float distance)
        {
            height=distance=float.PositiveInfinity;var (stations,sides,length)=shape;
            float position=p.z/length+0.5f;if(position<=0||position>=1)return false;
            position=SpleenCapsule.StationPosition(position,stations);int lo=Mathf.Min(Mathf.FloorToInt(position),stations-1),hi=lo+1;
            float from=SpleenCapsule.StationAt(lo,stations),u=Mathf.Clamp01((p.z/length+0.5f-from)/(SpleenCapsule.StationAt(hi,stations)-from));
            Vector3 R(int k,int j)=>k==0?spleenSectionVertices[0]:k==stations?spleenSectionVertices[spleenSectionVertices.Count-1]:spleenSectionVertices[1+(k-1)*sides+j];
            bool inside=false;
            for(int j=0,i=sides-1;j<sides;i=j++){var a=Vector3.Lerp(R(lo,i),R(hi,i),u);var b=Vector3.Lerp(R(lo,j),R(hi,j),u);if((a.y>p.y)!=(b.y>p.y)&&p.x<(b.x-a.x)*(p.y-a.y)/(b.y-a.y)+a.x)inside=!inside;if((a.x>p.x)!=(b.x>p.x))height=Mathf.Min(height,p.y-Mathf.Lerp(a.y,b.y,(p.x-a.x)/(b.x-a.x)));Vector2 ab=b-a,ap=p-a;distance=Mathf.Min(distance,(ap-ab*Mathf.Clamp01(Vector2.Dot(ap,ab)/Mathf.Max(ab.sqrMagnitude,1e-12f))).magnitude);}
            return inside;
        }
        // Supported branches reach the organ at its hilar (medial) edge at mid-height; the click markers stay raised (PedicleTarget).
        Vector3 SpleenSectionPoint(float z,bool medial,bool restPose=false)
        {
            int stations=(int)F("spleen.mesh_stations","count"),sides=(int)F("spleen.mesh_sides","count");
            if(stations<2||sides<2||sides%2!=0||spleenSectionVertices.Count!=2+(stations-1)*sides)throw new InvalidOperationException("Unexpected teaching spleen topology");
            float t=Mathf.Clamp01(z/F("spleen.scale.z","m")+0.5f);int lo=Mathf.Min(Mathf.FloorToInt(SpleenCapsule.StationPosition(t,stations)),stations-1),hi=lo+1;
            float from=SpleenCapsule.StationAt(lo,stations),u=Mathf.Clamp01((t-from)/(SpleenCapsule.StationAt(hi,stations)-from));
            Vector3 Ring(int index)
            {
                int vertex=index==0?0:index==stations?spleenSectionVertices.Count-1:1+(index-1)*sides+(medial?sides/2:0);
                return restPose?spleenMotion.RestVertex(vertex):spleenSectionVertices[vertex];
            }
            return Vector3.Lerp(Ring(lo),Ring(hi),u);
        }
        Vector3 PedicleHilum(int i,float alongHilum=0)
        {
            var target=new Vector3(F("pedicle.target_x","m"),F("pedicle.target_y","m"),F("pedicle.target_z","m")+PedicleSpread(i)*F("pedicle.target_step","m")+alongHilum);
            var local=SpleenSectionPoint(target.z-F("spleen.operative_z","m"),true);
            return (SpleenRemoved?SupportedSpleenPosition:spleen.transform.position)+(SpleenRemoved?SpleenRest:spleen.transform.rotation)*local;
        }
        // Cut end of the stub that stays on the spleen: three display vessel widths from the hilum, where the clamp grips it, the way the
        // branch came from the wound. Measured from the end inside the organ, as before, it never came out of the capsule and the clamp held nothing.
        Vector3 OrganStubEnd(int i)
        {
            var hilum=PedicleHilum(i);var from=i<dividedExits.Count&&dividedExits[i].HasValue?dividedExits[i].Value:PedicleOrigin(i);
            var end=hilum+(from-hilum).normalized*F("pedicle.width","m")*3;end.y=Mathf.Max(end.y,PedicleSupportHeight(end)+F("pedicle.width","m")/2);return end;
        }
        internal bool OrganStubOutsideForTest(int i)=>distalVessels[i].activeInHierarchy&&distalVessels[i].GetComponent<MeshRenderer>().enabled&&!InsideSpleenSection(OrganStubEnd(i));
        // Each branch ends inside the organ at its hilar (medial) side, so it enters the spleen instead of crossing over it.
        Vector3 PedicleEnd(int i,float alongHilum=0)
        {
            var target=new Vector3(F("pedicle.target_x","m"),F("pedicle.target_y","m"),F("pedicle.target_z","m")+PedicleSpread(i)*F("pedicle.target_step","m")+alongHilum);
            float z=target.z-F("spleen.operative_z","m");var medial=SpleenSectionPoint(z,true);var lateral=SpleenSectionPoint(z,false);
            var local=Vector3.Lerp(medial,(medial+lateral)/2,F("pedicle.hilum_depth","ratio"));
            return (SpleenRemoved?SupportedSpleenPosition:spleen.transform.position)+(SpleenRemoved?SpleenRest:spleen.transform.rotation)*local;
        }
        // redraw: false when the caller redraws the scene in the same frame, as ShowAction at the end of a stitch gesture or SetStage at a border does (#236).
        public void ClearGesture(bool finishFreeOrgan=false,bool finishSpleen=false,int finishMembrane=-1,bool redraw=true){ClearTiePreview();softTissue?.Release();bool deferSpleenFollow=finishSpleen&&stage==6&&spleenOmentumFollow&&spleenAnchorBound&&spleenMotion.Suspended;if(deferSpleenFollow)spleenOmentumPending=true;else spleenOmentumPending=spleenOmentumAttempted=spleenOmentumBound=false;int followIndex=freeOrganFilter!=null&&stomachMotion.Exists(m=>m.Filter==freeOrganFilter)?1:freeOrganFilter!=null&&bowelMotion.Exists(m=>m.Filter==freeOrganFilter)?2:-1;bool deferFollow=finishFreeOrgan&&organOmentumPrototype&&stomachLiverContact!=null&&followIndex>=0&&organQueued[followIndex];if(deferFollow){pendingOmentumFilter=freeOrganFilter;pendingOmentumIndex=followIndex;}else{pendingOmentumFilter=null;pendingOmentumIndex=-1;organOmentumAttempted=organOmentumBound=false;}organPartialLimited=false;InvalidateOrganWork();void ReleaseOrgans(List<TissueOrganMotion> motions,int index){bool finish=finishFreeOrgan&&freeOrganFilter!=null&&motions.Exists(m=>m.Filter==freeOrganFilter);if(index>=0&&stomachLiverContact!=null){if(finish)organReleaseAfter[index]=true;else if(!organReleaseAfter[index]){organQueued[index]=false;foreach(var motion in motions)if(!motion.ReleasePending)motion.Release();}}else foreach(var motion in motions)if(finish)motion.ReleaseAfterStep();else if(!motion.ReleasePending)motion.Release();}ReleaseOrgans(stomachMotion,1);ReleaseOrgans(bowelMotion,2);ReleaseOrgans(liverMotion,0);if(kidneyPair!=null)kidneyPair.Release(finishFreeOrgan&&freeOrganFilter==kidneyPair.Filter);freeOrganFilter=null;skinSutureProgress=0;ActiveClosure?.EndStroke();if(redraw){ActiveClosure?.CancelPreview();if(stage>=11)RenderState();}procedureVisuals?.ReleaseExploration(finishMembrane,deferFollow||deferSpleenFollow?1:-1);explorationMotionFault=spleenMotionFault=stomachAnchorBound=bowelAnchorBound=spleenAnchorBound=false;if(redraw)procedureVisuals?.Apply(stage,!home&&!complete,Interaction,incisionMask,session.CompletedInStage(6),skin.GetFloat("_Open"));if(gesture!=null)Destroy(gesture);gesture=null;if(stage==6){if(finishSpleen)spleenMotion.ReleaseAfterStep();else if(!spleenMotion.ReleasePending)spleenMotion.Release();}if(stage==7){if(finishSpleen)spleenMotion.ReleaseAfterStep();else if(!spleenMotion.ReleasePending)spleenMotion.Release();if(!spleenSettling){if(!SpleenSupported&&!SpleenRemoved&&!home&&Vector3.Distance(spleen.transform.position,OperativeSpleenPosition())>F("needle.float_tolerance","m"))spleenPoseReturning=true;else ResetSpleenPose();}UpdateSpleenTarget();UpdatePedicles();}}
        // UpdateGuideTargetsIfChanged keeps the stage 6 exploration targets, and the spleen targets while the spleen is still, current once per frame.
        // Reuse them instead of repeating the guide search on every UI frame (about 5 ms exploration, 8 ms spleen per call at stage 6).
        int spleenTargetFrame=-1;internal bool SpleenTargetFollowed{get;private set;}Matrix4x4 spleenTargetView,spleenTargetProjection;
        Vector2 GuideStartScreenPoint(int action)
        {
            // A moved spleen's target was found again in this frame, after the last move (FinishSpleenFollow). A second search finds the same point as
            // long as the first one found any, and the view is still the same.
            SpleenTargetFollowed=!spleenFollowPending&&spleenTargetFrame==Time.frameCount&&!SpleenGuideSearching&&spleenGuideTriangles[stage==6?0:SpleenSupported?2:1]>=0&&spleenTargetView.Equals(cameraView.worldToCameraMatrix)&&spleenTargetProjection.Equals(cameraView.projectionMatrix);
            bool current=stage==6&&action<2||(!SpleenMotionActive||SpleenTargetFollowed)&&(stage==6&&action==2||stage==7);
            if(current&&!home&&!complete&&!anatomy)
                for(int i=0;i<targets.Count;i++)
                    if(targets[i]!=null&&targetIds[i]==action&&(stage==6||action==0&&!SpleenSupported||action==1&&SpleenSupported))return cameraView.WorldToScreenPoint(targets[i].transform.position);
            return TargetScreenPoint(action);
        }
        internal float GuideStartReuseErrorForTest(){int action=session.CompletedActions;return Vector2.Distance(GuideStartScreenPoint(action),TargetScreenPoint(action));}
        public Vector2[] StepGuidePath(out string startLabel,out string endLabel)
        {
            startLabel=endLabel="";
            if(home||complete||session.IsReviewOpen||!session.ShowGuides||session.IsChecklistStage||session.CanAdvance)return Array.Empty<Vector2>();
            if(session.FreeSutureMode)return Array.Empty<Vector2>();
            int action=session.CompletedActions;startLabel="시작";endLabel="끝 · 놓기";
            if(stage==3&&session.PreparationConfirmation!=null)
            {
                startLabel="최종 준비 · 왼쪽 패널에서 상태 확인";endLabel="";
                return new[]{SweepScreenPoint(true,Interaction.Prep[0].Points.Length-1)};
            }
            if(stage==3||stage==5)
            {
                bool prep=stage==3;var path=prep?Interaction.Prep[action]:Interaction.Incision[action];var result=new Vector2[path.Points.Length];
                for(int i=0;i<result.Length;i++)result[i]=SweepScreenPoint(prep,i);
                startLabel=prep?"시작 · 절개선 머리 쪽":"시작 · 머리 쪽";endLabel=prep?"끝 · 바깥쪽":"끝 · 꼬리 쪽";return result;
            }
            // The bleeding end, and nothing else, while a vessel bleeds in stage 10 (N849).
            if(stage==10&&session.HemostasisActive){int site=session.BleedingSite;if(site<0||!StumpReady(site))return Array.Empty<Vector2>();startLabel=session.HemostasisCue;endLabel="";return new[]{StumpScreenPoint(site)};}
            if(stage>=11&&ActiveClosure!=null){var guide=ActiveClosure.Guide();var points=new Vector2[guide.Length];for(int i=0;i<points.Length;i++)points[i]=cameraView.WorldToScreenPoint(guide[i]);startLabel=ActiveClosure.Label;endLabel=guide.Length>1?"놓기":"";return points;}
            if(stage>=11)return new[]{SutureScreenPoint(action,false),SutureScreenPoint(action,true)};
            var start=GuideStartScreenPoint(action);
            if(stage==6&&action<2&&explorationGuideTriangles[action]<0)return Array.Empty<Vector2>();
            if(stage==4){bool clamp=SurgerySession.IsClampAction(action);startLabel=clamp?"클램프 집기":"여기서 시작";endLabel=clamp?"모서리에 물리기":"펼쳐 놓기";return new[]{start,DrapeEndScreenPoint(action)};}
            if(stage==7){startLabel=action==0?"비장 잡기":"비장 혈관 쪽 잡기";endLabel=action==0?"수술포에 놓기":"지지부에서 확인";return new[]{start,SupportScreenPoint};}
            if((stage==8||stage==9)&&session.ExpectedTool!=0&&session.ExpectedTool!=7&&HilarGuide(action,out var hilarPath,out startLabel,out endLabel))return hilarPath;
            if(stage==6||stage==8&&session.ExpectedTool!=0)
            {
                // A suggested accepted mouse movement, not a new surgical accuracy tolerance.
                float travel=(StrokeTravelPixels+F("ligation.release_radius","px"))/2;
                foreach(var direction in new[]{Vector2.up,Vector2.down,Vector2.left,Vector2.right})
                {var end=start+direction*travel;if(stage==8?CanReleaseVascular(end,action):CanReleaseForceps(end,action)){startLabel="잡기";endLabel="움직인 뒤 놓기";return new[]{start,end};}}
            }
            startLabel=stage==9&&session.ExpectedTool==7?"클릭 · 자르기":"클릭 · 확인";endLabel="";return new[]{start};
        }
        // Screen x of the left and right end of the drape window: the skin in it stays free of guide labels.
        internal IEnumerable<Vector2> WindowScreenRim{get{foreach(var p in procedureVisuals.WindowRim)yield return cameraView.WorldToScreenPoint(p);}}
        internal Vector2 WindowScreenSides{get{float left=float.PositiveInfinity,right=float.NegativeInfinity;foreach(var p in WindowScreenRim){float x=p.x;left=Mathf.Min(left,x);right=Mathf.Max(right,x);}return new Vector2(left,right);}}
        public void VerifyStepGuide()
        {
            var path=StepGuidePath(out var first,out var last);
            bool hidden=home||complete||session.IsReviewOpen||!session.ShowGuides||session.IsChecklistStage||session.CanAdvance;
            if(hidden){if(path.Length!=0)throw new InvalidOperationException("Step guide leaked into hidden/completed state.");return;}
            foreach(var point in path)if(!float.IsFinite(point.x)||!float.IsFinite(point.y))throw new InvalidOperationException("Non-finite step guide projection.");
            if(path.Length==0||string.IsNullOrEmpty(first))throw new InvalidOperationException("Current step has no instruction marker.");
            if(stage==3&&session.PreparationConfirmation!=null)
            {
                if(path.Length!=1||first!="최종 준비 · 왼쪽 패널에서 상태 확인"||!string.IsNullOrEmpty(last)||path[0]!=SweepScreenPoint(true,Interaction.Prep[0].Points.Length-1))throw new InvalidOperationException("Final preparation guide must request panel confirmation, not another scrub.");
                return;
            }
            bool drag=stage==3||stage==4||stage==5||stage==6||stage==7||stage>=11&&session.ActiveSuture.phase!=SuturePhase.Contact&&session.ActiveSuture.phase!=SuturePhase.Cut||stage==8&&session.ExpectedTool!=0||stage==9&&session.ExpectedTool==6;
            if(drag&&(path.Length<2||path[0]==path[path.Length-1]||string.IsNullOrEmpty(last)))throw new InvalidOperationException("Drag step lacks both endpoints: "+stage+" action="+session.CompletedActions);
            int action=session.CompletedActions;
            if(stage==3||stage==5){bool prep=stage==3;if(path[0]!=SweepScreenPoint(prep,0)||path[path.Length-1]!=SweepScreenPoint(prep,(prep?Interaction.Prep[action]:Interaction.Incision[action]).Points.Length-1))throw new InvalidOperationException("Sweep guide differs from actual input path.");}
            else if(stage>=11){if(path[0]!=SutureScreenPoint(action,false)||path[path.Length-1]!=SutureScreenPoint(action,true))throw new InvalidOperationException("Suture guide does not join paired edges.");}
            else if(stage==4)
            {
                if(path[1]!=DrapeEndScreenPoint(action))throw new InvalidOperationException("Drape unfold destination differs.");
                // Clamps are credited by release at the corner, not by unfold travel.
                if(!SurgerySession.IsClampAction(action)&&(!PointerInField(path[1])||(ScreenFieldPoint(path[1])-ScreenFieldPoint(path[0])).magnitude<DrapeUnfoldDistance*DrapeCompletionRatio))throw new InvalidOperationException("Drape guide would not complete the required unfolding travel: action="+action+" direction="+session.Preparation.fullDrapeDirection+" inField="+PointerInField(path[1])+" start="+ScreenFieldPoint(path[0])+" end="+ScreenFieldPoint(path[1])+" required="+(DrapeUnfoldDistance*DrapeCompletionRatio));
                if(action==session.DrapeNames.Length-1)
                {
                    var delta=ScreenFieldPoint(path[1])-ScreenFieldPoint(path[0]);
                    if(!PreparationReadiness.AcceptFullDirection(session.Preparation.fullDrapeDirection,delta.x,delta.z,session.FullDrapeFirstSide))throw new InvalidOperationException("Full drape guide would be rejected by the current direction gate.");
                }
            }
            else if(stage==7){if(path[1]!=SupportScreenPoint)throw new InvalidOperationException("Organ guide does not reach support pad.");}
            else if((stage==8||stage==9)&&drag){if(!HilarGuideAccepted(path))throw new InvalidOperationException("Hilar guide would be rejected: stage="+stage+" action="+action);}
            else if(stage==6){if(Vector2.Distance(path[0],path[1])<=StrokeTravelPixels||!(stage==8?CanReleaseVascular(path[1],action):CanReleaseForceps(path[1],action)))throw new InvalidOperationException("Suggested drag would be rejected.");}
            else if(path.Length!=1||!string.IsNullOrEmpty(last))throw new InvalidOperationException("Click-only step falsely requests a drag.");
        }
        public void MoveInstrument(Vector2 screen,int selected)
        {
            long start=OrganGrabLog?System.Diagnostics.Stopwatch.GetTimestamp():0;
            MoveInstrument(screen,selected,session!=null?session.PointerPressed:UnityEngine.InputSystem.Mouse.current!=null&&UnityEngine.InputSystem.Mouse.current.leftButton.isPressed);
            if(OrganGrabLog)moveTicks+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
        }
        // Least angle at which forceps with the tip inside the open wound pass over its edge, the sponge there and the drape (N165). 0 outside the wound.
        int rimFrame=-1; // a press moves the instrument several times in one frame; the tilt turns once
        float PitchOverRim(Vector3 tip,Vector3 trail)
        {
            float fieldZ=existing.Available?existing.FieldZ:0;bool Inside(Vector3 p)=>Mathf.Abs(p.x)<procedureVisuals.OpenHalfWidth(p.z-fieldZ,StageRetraction);
            trail.y=0;if(procedureVisuals==null||!Inside(tip)||trail==Vector3.zero)return 0;var along=Quaternion.AngleAxis(F("hand.approach_yaw","deg"),Vector3.up)*trail.normalized;
            float near=0,far=F("cut.half_length","m")*2;if(Inside(tip+along*far))return 0;
            for(int i=0;i<16;i++){float middle=(near+far)/2;if(Inside(tip+along*middle))near=middle;else far=middle;}
            float pitch=0,over=F("hand.minimum_clearance","m"),step=F("hand.hover_lift","m");const int samples=8;
            for(int i=0;i<samples;i++){float reach=far+step*i;var p=tip+along*reach;float top=HandSurface(p).y+Mathf.Min(over,reach*.3f); // the arms lie together at the tips: no clearance there yet
                pitch=Mathf.Max(pitch,Mathf.Atan2(top-tip.y,reach));}
            return pitch;
        }
        // Cranial-to-caudal midline approach: the blade tip sits on the cut and the handle rises toward the
        // caudal end, parallel to the incision; the hand's approach yaw is cancelled for the scalpel only.
        Vector3 ToolTrailDirection(Vector3 handPoint,int selected)
        {
            if(stage!=5||selected!=4)return cameraView.transform.position-handPoint;
            return Quaternion.AngleAxis(-F("hand.approach_yaw","deg"),Vector3.up)*Vector3.back;
        }
        static readonly string[] HapticToolIds={"confirm","clipper","povidone-swab","drape","scalpel","forceps","ligature","scissors","needle-holder","alcohol-swab"};
        public void MoveInstrument(Vector2 screen,int selected,bool pressed)
        {
            if(home||complete||stage>=11&&session.CanAdvance&&!(skinPointerBound&&selected==5)){HideInstrument();return;}
            long probeStart=MeasureInstrumentForTest||OrganGrabLog?System.Diagnostics.Stopwatch.GetTimestamp():0;
            operativeHand.SupportOrigin=null;
            if(stage>=11&&(selected==8||selected==7&&session.ActiveSuture.phase==SuturePhase.Cut)&&ActiveClosure!=null){ActiveClosure.SetCutPointer(!session.FreeSutureMode&&selected==7&&ActiveClosure.NearCutTail(screen,cameraView,AcquireRadiusPixels,out var cutPoint)?cutPoint:(Vector3?)null);if(session.FreeSutureMode&&TryFreeSuturePoint(screen,session.ActiveSuture.phase==SuturePhase.Drive?session.ActiveSuture.depth:0,out var freePoint))ActiveClosure.SetFreePointer(freePoint);long selectStart=System.Diagnostics.Stopwatch.GetTimestamp();operativeHand.Select(selected);Profile(7,selectStart);PoseSupportHand(pressed,true);return;}
            bool spleenContact=(stage==6||stage==7)&&selected==5&&spleenAnchorBound&&spleenMotion.Active;
            var handFound=skinPointerBound&&selected==5?SkinDragPoint(screen,out var handPoint):stage>=11&&stage<=13&&selected==5?PointerOnSkin(screen,out handPoint):PointerOnPlane(screen,out handPoint);
            Vector3 explorationPoint=default;bool explorationContact=stage==6&&selected==5&&procedureVisuals.TryExplorationContact(out explorationPoint);
            if(explorationContact){handPoint=explorationPoint;handFound=true;}
            Vector3 freeOrganPoint=default;bool freeOrganContact=stage==6&&selected==5&&TryFreeOrganContact(out freeOrganPoint);
            if(freeOrganContact){handPoint=freeOrganPoint;handFound=true;}
            if(skinPointerBound&&selected==5){handPoint=skinClosure.SkinPullContact;handFound=true;}
            if(spleenContact){handPoint=SpleenGrabPoint();handFound=true;}
            // Hilar stages work on the exteriorised spleen: the hand follows the pointer at the active vessel's height, not the skin.
            Vector3 hilarPoint=default;bool hilarContact=!anatomy&&!skinPointerBound&&!spleenContact&&HilarPointer(screen,out hilarPoint);if(hilarContact){handPoint=hilarPoint;handFound=true;}
            // The gauze lies on the open end it presses: held at the height of the vessel, the stump stood out through it (N822). Display only; the press is judged from the pointer.
            bool onStump=selected==SurgerySession.Gauze&&pressed&&session.PressedVessel is int held&&held>=0&&held<vesselPaths.Count&&vesselPaths[held].Length>1&&(stage==10||hilarContact&&BranchCut(held));if(onStump){handPoint=StumpPoint(session.PressedVessel);handFound=true;}
            bool lavage=LavagePointer(screen,selected,out var lavagePoint);if(lavage){handPoint=lavagePoint;handFound=true;}
            long probeContact=MeasureInstrumentForTest||OrganGrabLog?System.Diagnostics.Stopwatch.GetTimestamp():0;
            if(OrganGrabLog)contactTicks+=(probeContact-probeStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if(operativeHand!=null&&selected>0&&handFound)
            {
                if(!spleenContact&&!explorationContact&&!freeOrganContact&&!hilarContact&&!onStump&&!lavage&&(!skinPointerBound||selected!=5))handPoint=HandSurface(handPoint);
                operativeHand.Select(selected,stage==8&&NextHilar%HilarBranch.ControlSubsteps==(int)HilarSubstep.Clamp);
                long probeSelect=MeasureInstrumentForTest?System.Diagnostics.Stopwatch.GetTimestamp():0;
                // The free tips hover, so they need less. Crossing the edge changes the angle at once; the hand follows within a fraction of a second.
                float leastPitch=(selected==5||selected==SurgerySession.SuctionTip)&&stage<11?PitchOverRim(handPoint+Vector3.up*(pressed?0:F("hand.hover_lift","m")),ToolTrailDirection(handPoint,selected)):0;
                if(rimFrame!=Time.frameCount)operativeHand.LeastPitch=Mathf.MoveTowards(operativeHand.LeastPitch,leastPitch,4*Mathf.Min(Time.unscaledDeltaTime,1/60f)); // rad/s, at most 4 degrees in a slow frame: display choice
                rimFrame=Time.frameCount;
                operativeHand.UpdatePose(handPoint,Vector3.up,ToolTrailDirection(handPoint,selected),pressed,false,Time.unscaledDeltaTime);SurgeryHaptics.Contact(pressed,spleenContact?"spleen":explorationContact?"exploration-membrane":freeOrganContact?"organ":"skin",selected<HapticToolIds.Length?HapticToolIds[selected]:null,handPoint,freeOrganContact&&FreeOrganContactBlocked||spleenContact&&SpleenLimitBlocked||skinPointerBound&&selected==5&&skinClosure.SkinPullAtLimit);
                long probePose=MeasureInstrumentForTest?System.Diagnostics.Stopwatch.GetTimestamp():0;
                PoseSupportHand(pressed);
                if(MeasureInstrumentForTest){long probeSupport=System.Diagnostics.Stopwatch.GetTimestamp();double scale=1000.0/System.Diagnostics.Stopwatch.Frequency;Debug.Log("DCL_INSTRUMENT_COMPONENT_PROBE contactMs="+((probeContact-probeStart)*scale).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" selectMs="+((probeSelect-probeContact)*scale).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" poseMs="+((probePose-probeSelect)*scale).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" supportMs="+((probeSupport-probePose)*scale).ToString("F2",System.Globalization.CultureInfo.InvariantCulture));}
            }
            else HideInstrument();
            if(toolAsset==null)return;var bridge=toolAsset.GetComponent<InstrumentVisualBridge>();if(bridge==null)return;var ray=cameraView.ScreenPointToRay(screen);var plane=new Plane(Vector3.up,V("tool.plane_position","m"));if(plane.Raycast(ray,out float d))bridge.MoveTip(ray.GetPoint(d),selected);
        }
        int supportAuditRevision=-1;
        // The place the hand is laid on, not the point that touches: as the belly closes, the touching point goes from the palm to a finger of the same hand.
        internal float? SupportPlaceForTest=>supportHand.Shown?supportHand.SupportTargetForTest.z:(float?)null;internal float SupportPathOffsetForTest=>F("hand.support_path_offset","m");
        void PoseSupportHand(bool pressed,bool holder=false)
        {
            operativeHand.SupportOrigin=null;supportHand.Tying=operativeHand.Tying=false;operativeHand.RefreshFade(pressed);
            if(skinRetentionDisplay&&skinClosure!=null&&skinClosure.HasSkinPull)
            {
                if(skinClosure.FrozenSkinPull){supportHand.SetRetainedOpacity(pressed);operativeHand.SupportOrigin=supportHand.Wrist;return;}
                if(!skinClosure.TrySkinPullNormal(out var pullNormal))throw new InvalidOperationException("Retained skin contact normal unavailable");
                var pullPoint=skinClosure.SkinPullContact;float pullHeight=existing.PatientHeight(pullPoint.x,pullPoint.z);if(!float.IsFinite(pullHeight))throw new InvalidOperationException("Retained skin surface unavailable");pullPoint.y=pullHeight;
                if(skinRetentionApproach==Vector3.zero){var toward=Vector3.ProjectOnPlane(cameraView.transform.position-pullPoint,pullNormal);if(toward==Vector3.zero)throw new InvalidOperationException("Retained hand approach unavailable");skinRetentionApproach=Quaternion.AngleAxis(-F("hand.approach_yaw","deg"),pullNormal)*toward.normalized;}
                supportHand.Select(1);supportHand.UpdateSupportPose(pullPoint,pullNormal,skinRetentionApproach,pressed,false,existing.PatientHeight,null,existing.PatientHeightAbove);float contactError=Vector3.Distance(supportHand.SupportWitness,skinClosure.SkinPullContact);if(!float.IsFinite(contactError)||contactError>F("needle.float_tolerance","m"))throw new InvalidOperationException("Retained hand does not reach the selected skin contact");operativeHand.SupportOrigin=supportHand.Wrist;return;
            }
            if(stage>=11&&ActiveClosure!=null)ActiveClosure.SetSurgeonFrame(cameraView.transform.right);
            Vector3 target=default,normal=default;int revision=0;string attachment=null;long targetStart=System.Diagnostics.Stopwatch.GetTimestamp();bool supportTarget=stage>=11&&!home&&!complete&&!anatomy&&ActiveClosure!=null&&ActiveClosure.TrySupportTarget(out target,out normal,out revision,out attachment)&&attachment.StartsWith("thread-tail/",StringComparison.Ordinal);Profile(4,targetStart);
            // Beside a stitch that is drawn together the left hand has nothing in it yet: pinching the air over the skin it looked wrong (N553), so it is
            // shown only on a thread tail. The skin patch of TrySupportTarget is where the tissue forceps will take hold.
            if(supportTarget)
            {
                supportHand.Tying=operativeHand.Tying=true;operativeHand.RefreshFade(pressed);
                // Holding a thread tail, the forearm comes
                // from the surgeon's left (between the camera side and the surgeon's left, in both guided and free modes): clear of the right hand
                // on the other tail, and its cut end lies over the drape at the lower left instead of over the incision (Windows SCREEN 247).
                var approach=(Vector3.ProjectOnPlane(cameraView.transform.position-target,Vector3.up).normalized-Vector3.ProjectOnPlane(cameraView.transform.right,Vector3.up).normalized).normalized;
                long supportStart=System.Diagnostics.Stopwatch.GetTimestamp();supportHand.Select(1);var projection=existing.PatientProjection;supportHand.UpdateSupportPose(target,normal,approach,pressed,true,null,projection==null?null:(object)(projection,projection.ChangeRevision),null);Profile(5,supportStart);
                operativeHand.SupportOrigin=supportHand.Wrist;
                if(holder){long holderStart=System.Diagnostics.Stopwatch.GetTimestamp();ActiveClosure.PoseHolder(operativeHand,cameraView.transform.position,pressed);Profile(6,holderStart);}
                float error=Vector3.Distance(supportHand.SupportWitness,target);
                if(!float.IsFinite(error)||error>F("needle.float_tolerance","m"))throw new InvalidOperationException("Original support witness lost accepted skin target");
                if(supportAuditRevision!=revision&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySutureSampleCapture")>=0)
                    Debug.Log("DCL_SUPPORT_CONTACT revision="+revision+" attachment="+attachment+" target="+target.ToString("R")+" normal="+normal.ToString("R")+" indexWitness="+supportHand.SupportWitness.ToString("R")+" errorMetres="+error.ToString("R")+" frame="+Time.frameCount+" realtime="+Time.realtimeSinceStartupAsDouble.ToString("R"));
                if(supportAuditRevision!=revision&&holder&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySutureSampleCapture")>=0)
                    Debug.Log("DCL_BILATERAL_POSE revision="+revision+" leftWrist="+supportHand.Wrist.ToString("R")+" leftForearm="+supportHand.Forearm.ToString("R")+" leftThumb="+supportHand.ThumbWitness.ToString("R")+" rightWrist="+operativeHand.Wrist.ToString("R")+" rightForearm="+operativeHand.Forearm.ToString("R")+" rightTip="+operativeHand.WorkingTip.ToString("R")+" rightAxis="+operativeHand.WorkingDirection.ToString("R")+" frame="+Time.frameCount);
                supportAuditRevision=revision;return;
            }
            if(holder){long holderStart=System.Diagnostics.Stopwatch.GetTimestamp();ActiveClosure.PoseHolder(operativeHand,cameraView.transform.position,pressed);Profile(6,holderStart);}
            // Two-hand tie: the right hand pulls one ligature end under the pointer, the left hand pulls the other end the opposite way across the knot.
            if(HandTieKnot(out var knot,out var across)){var left=KnotSupportEnd(knot,across,operativeHand.WorkingTip);supportHand.Select(6);supportHand.UpdatePose(left,Vector3.up,cameraView.transform.position-left,pressed,false,Time.unscaledDeltaTime);operativeHand.SupportOrigin=supportHand.Wrist;ShowTieTails(knot,operativeHand.WorkingTip,supportHand.WorkingTip);return;}
            // Scissors on a finished knot: both tails lie straight across the vessel at the tie reach so the tag can be cut.
            if(KnotTailsForScissors(out knot,out across)){float reach=F("hilar.tie_pull_full","m")*KnotSupportTension;ShowTieTails(knot,knot+across*(knotFinishSide*reach),knot-across*(knotFinishSide*reach));}else HideTieTails();
            // The assist hand keeps hold of the retracted spleen at the exposure grip until the branch is ligated.
            if(SupportHandHoldingSpleen){var hold=TargetWorldPoint(ActiveHilarBranch*HilarBranch.ControlSubsteps);supportHand.Select(5);supportHand.UpdatePose(hold,Vector3.up,cameraView.transform.position-hold,true,false,Time.unscaledDeltaTime);return;}
            // From the open belly on (stage 6) the left hand is shown only when it holds the spleen, skin or a tail: resting, it hung over the drape in a pinch
            // with nothing in it (N262), covered the wound, and lay across the clamp left on a vessel, whose rings then stood in its palm (N500).
            // In stages 6 and 7 its fingertips sank into the drape beside the retractor (N576).
            if(stage>=6&&!auditingSupport){supportHand.Hide();return;}
            var screen=new Vector2(Screen.width*F("hand.support_screen.x","ratio"),Screen.height*F("hand.support_screen.y","ratio"));
            if(!PointerOnPlane(screen,out var point)){supportHand.Hide();return;}
            // From far away (overview) that place of the screen lies beside the table: no hand on the floor.
            point=HandSurface(point);if(existing.Available&&point.y<existing.WorkingTableBounds.min.y){supportHand.Hide();return;}supportHand.Select(1);
            supportHand.UpdatePose(point,Vector3.up,cameraView.transform.position-point,pressed,false,Time.unscaledDeltaTime);
        }
        Vector3 HandSurface(Vector3 point)
        {
            float surface=stage>=4&&Mathf.Abs(point.x)>=F("drape.aperture_x","m")?procedureVisuals.ClothHeight(point.x,point.z-(existing.Available?existing.FieldZ:0)):existing.PatientHeight(point.x,point.z);
            if(float.IsFinite(surface))point.y=surface;return point;
        }
        // Review log: for each light on the held tool, the angle between the tool's flat face and the direction that would mirror that light into the camera.
        internal Vector2 HeldTipOffset(Vector2 pointer)=>operativeHand==null?Vector2.zero:(Vector2)cameraView.WorldToScreenPoint(operativeHand.WorkingTip)-pointer;
        internal string HeldToolLighting()
        {
            var report="";if(operativeHand==null||!operativeHand.ToolInHand)return " no tool in the hand";var tip=operativeHand.WorkingTip;var face=operativeHand.ToolFace;var view=(cameraView.transform.position-tip).normalized;
            foreach(var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if(!light.isActiveAndEnabled)continue;var to=light.type==LightType.Directional?-light.transform.forward:(light.transform.position-tip).normalized;
                report+=" "+light.name.Replace(' ','_')+"("+light.type+",i="+light.intensity.ToString("F1")+") face-to-light="+Vector3.Angle(face,to).ToString("F0")+" face-to-half="+Vector3.Angle(face,(to+view).normalized).ToString("F0")+" along-shaft="+(90-Vector3.Angle(operativeHand.ToolShaft,(to+view).normalized)).ToString("F0");
            }
            return report+" face-to-camera="+Vector3.Angle(face,view).ToString("F0");
        }
        internal void CaptureHeldGrip(string label)=>operativeHand?.CaptureGripShot(label);
        public OperativeToolHand.GripMode? ToggleGrip()=>operativeHand==null?null:operativeHand.ToggleGrip();
        public void SelectTool(int tool){SurgeryHaptics.StopAll();ActiveClosure?.SetTool(tool);if(!SkinRetentionActive)supportHand?.Hide();operativeHand?.Select(tool,stage==8&&NextHilar%HilarBranch.ControlSubsteps==(int)HilarSubstep.Clamp);if(toolAsset!=null){var b=toolAsset.GetComponent<InstrumentVisualBridge>();if(b!=null)b.Select(tool);}if(stage==8&&knotFinishBranch>=0)UpdateVascularControls();}

        // The knot being hand-tied: the active branch's pending tie (or a passed religation), only while the hands hold the prepared ligature.
        bool HandTieKnot(out Vector3 knot,out Vector3 across)
        {
            knot=across=default;if(stage<8||stage>9||home||complete||anatomy||session==null||session.SelectedTool!=6)return false;int branch=ActiveHilarBranch,loop;
            // A tied knot still taking throws keeps both hands on its ends.
            if(stage==8&&knotFinishBranch>=0){branch=knotFinishBranch;loop=knotFinishLoop;}
            else
            {
                if(!HilarBranchReady(branch))return false;
                if(session.Hilar(branch).Bleeding){if(!session.ReligationPassed(branch))return false;loop=1;}
                else{if(stage!=8)return false;var step=(HilarSubstep)(NextHilar%HilarBranch.ControlSubsteps);if(step!=HilarSubstep.TieFirst&&step!=HilarSubstep.TieSecond)return false;loop=step==HilarSubstep.TieFirst?1:2;}
            }
            return KnotFrame(branch,tiePreviewBranch==branch?tiePreviewFraction:HilarTieFraction(branch,loop),out knot,out across);
        }
        bool KnotTailsForScissors(out Vector3 knot,out Vector3 across)
        {knot=across=default;return stage==8&&!home&&!complete&&!anatomy&&session!=null&&session.SelectedTool==7&&knotFinishBranch>=0&&KnotFrame(knotFinishBranch,HilarTieFraction(knotFinishBranch,knotFinishLoop),out knot,out across);}
        readonly LineRenderer[] tieTails=new LineRenderer[2];
        internal int VisibleTieTailCount{get{int n=0;foreach(var t in tieTails)if(t!=null&&t.gameObject.activeSelf)n++;return n;}}
        internal bool HandTieHeldForTest=>HandTieKnot(out _,out _)&&supportHand!=null&&supportHand.HoldingTool&&supportHand.SelectedTool==6;
        void ShowTieTails(Vector3 knot,Vector3 right,Vector3 left)
        {
            foreach(var e in looseEnds)if(e!=null)e.SetActive(false);
            for(int i=0;i<2;i++){if(tieTails[i]==null)tieTails[i]=Line("Hand tie thread "+(i==0?"right":"left"),knot,knot,F("ligation.thread_width","m"),thread).GetComponent<LineRenderer>();tieTails[i].gameObject.SetActive(true);tieTails[i].SetPosition(0,knot);tieTails[i].SetPosition(1,i==0?right:left);}
        }
        void HideTieTails(){foreach(var t in tieTails)if(t!=null)t.gameObject.SetActive(false);foreach(var e in looseEnds)if(e!=null)e.SetActive(true);}
        public void HideInstrument(){SurgeryHaptics.Release();HideTieTails();operativeHand?.Hide();if(!SkinRetentionActive)supportHand?.Hide();}

        public void VerifyClosureThreadContact()
        {
            if(stage<11||(session.ActiveSuture.phase!=SuturePhase.Knot&&session.ActiveSuture.phase!=SuturePhase.Cut))throw new InvalidOperationException("Thread contact check requires a tying/cut phase");
            string label=session.ActiveSuture.phase==SuturePhase.Knot?"Thread supported between both hands":"Pending cut thread tails";
            LineRenderer line=null;foreach(var candidate in GetComponentsInChildren<LineRenderer>())if(candidate.name==label){if(line!=null)throw new InvalidOperationException("Duplicate active thread");line=candidate;}
            if(line==null||line.positionCount!=3)throw new InvalidOperationException("Missing rendered thread endpoints");
            var left=line.GetPosition(0);var right=line.GetPosition(session.ActiveSuture.phase==SuturePhase.Cut&&session.SelectedTool==7?1:2);
            float tolerance=F("needle.float_tolerance","m");
            foreach(bool pressed in new[]{true,false})
            {
                PoseSupportHand(pressed,true);
                if(Vector3.Distance(left,supportHand.SupportWitness)>tolerance||Vector3.Distance(right,operativeHand.WorkingTip)>tolerance)throw new InvalidOperationException("Original hand/tool detached from displayed thread");
                if(!supportHand.Transparent||!operativeHand.Transparent)throw new InvalidOperationException("Tying contact lost original hand fade");
            }
        }

        public void VerifyHandPresentation()
        {
            // Exercise every authored instrument, including empty FBX tips and the clamp substitution.
            foreach(int tool in new[]{2,4,5,7,8,9})operativeHand.Select(tool);
            operativeHand.Select(5,true);
            MoveInstrument(SweepScreenPoint(false,0),4,false);
            var left=supportHand.GripPosition;var right=operativeHand.GripPosition;
            var end=SweepScreenPoint(false,Interaction.Incision[0].Points.Length-1);
            MoveInstrument(end,4,false);
            if(supportHand.GripPosition!=left||operativeHand.GripPosition==right)throw new InvalidOperationException("Left hand followed cursor or right hand stayed fixed.");
            MoveInstrument(end,4,true);
            if(supportHand.GripPosition!=left||!supportHand.Transparent||!operativeHand.Transparent||supportHand.Opacity!=F("hand.pressed_alpha","ratio")||operativeHand.Opacity!=F("hand.pressed_alpha","ratio")||!operativeHand.InstrumentOpaque)throw new InvalidOperationException("Pressed hands did not fade, faded the held instrument, or moved the fixed left hand.");
            MoveInstrument(end,4,false);
            if(supportHand.Opacity!=F("hand.hover_alpha","ratio")||operativeHand.Opacity!=F("hand.hover_alpha","ratio"))throw new InvalidOperationException("Released hand did not return to hover opacity.");
            MoveInstrument(end,4,true);HideInstrument();
            if(supportHand.Transparent||operativeHand.Transparent||supportHand.Opacity!=1||operativeHand.Opacity!=1||HoldingTool||SupportingHandVisible)throw new InvalidOperationException("UI hide did not restore opaque hidden hands.");
            int previousStage=stage;bool previousHome=home,previousAnatomy=anatomy;float previousProgress=skinSutureProgress;
            var previousMethod=session.SkinSuture.method;var previousPhase=session.SkinSuture.phase;
            try
            {
                stage=13;home=false;anatomy=false;session.SkinSuture.method=SutureMethod.Intradermal;
                int checks=0;
                foreach(var phase in new[]{SuturePhase.PullThrough,SuturePhase.Approximate})
                    foreach(float progress in new[]{0f,.5f,1f,0f,.5f,1f})
                    {
                        session.SkinSuture.phase=phase;skinSutureProgress=progress;RenderState();operativeHand.Select(8);
                        operativeHand.SupportOrigin=null;skinClosure.PoseHolder(operativeHand,cameraView.transform.position,true);
                        var originalTip=operativeHand.WorkingTip;var originalAxis=operativeHand.WorkingDirection;
                        PoseSupportHand(true,true);
                        if(Vector3.Distance(originalTip,operativeHand.WorkingTip)>F("needle.float_tolerance","m")||Vector3.Distance(originalAxis,operativeHand.WorkingDirection)>F("needle.float_tolerance","m"))throw new InvalidOperationException("Bilateral rig roll changed original needle/tool registration");
                        if(!skinClosure.TrySupportTarget(out var target,out _,out _,out _)||Vector3.Distance(target,skinClosure.Anchor(0,false))<=F("needle.float_tolerance","m"))throw new InvalidOperationException("Support must follow its accepted skin triangle beside the needle path");
                        if(SupportingHandVisible)throw new InvalidOperationException("An empty left hand is shown beside a stitch that is drawn together");checks++;
                    }
                // On a thread tail the left hand is there: it holds the tail, back of the hand up, faded so that the knot stays in view.
                foreach(var phase in new[]{SuturePhase.Knot,SuturePhase.Cut})
                {
                    session.SkinSuture.phase=phase;skinSutureProgress=1;RenderState();PoseSupportHand(true,true);
                    if(!SupportingHandVisible||!skinClosure.TrySupportTarget(out var tail,out var up,out _,out _)||Vector3.Distance(tail,supportHand.SupportWitness)>F("needle.float_tolerance","m"))throw new InvalidOperationException("Left hand does not hold the thread tail in "+phase);
                    if(Vector3.Dot(supportHand.SupportDorsal,up)<=0)throw new InvalidOperationException("Palm of the left hand faces up on the thread tail in "+phase+": "+Vector3.Dot(supportHand.SupportDorsal,up));
                    if(!supportHand.Transparent||supportHand.Opacity!=F("hand.tying_alpha","ratio"))throw new InvalidOperationException("Left hand on the thread tail lost its fade in "+phase);checks++;
                }
                session.SkinSuture.phase=SuturePhase.Contact;RenderState();
                if(skinClosure.TrySupportTarget(out _,out _,out _,out _))throw new InvalidOperationException("Contact support leaked outside Pull/Approx");
                skinClosure.Apply(session.SkinSuture,0,false);
                if(skinClosure.TrySupportTarget(out _,out _,out _,out _))throw new InvalidOperationException("Hidden skin retained support target");
                Debug.Log("DCL_SUPPORT_CONTACT_CHECK PASS poses="+checks+" empty-hand-hidden=true tail-held=true preview-cancel-retry=true eligibility=true");
            }
            finally{stage=previousStage;home=previousHome;anatomy=previousAnatomy;skinSutureProgress=previousProgress;session.SkinSuture.method=previousMethod;session.SkinSuture.phase=previousPhase;RenderState();}
            PoseSupportHand(false);
            if(supportHand.GripPosition!=left)throw new InvalidOperationException("Generic support position changed after contact mode");HideInstrument();
        }

        // Sweep calls this on every prep/incision drag step: reuse the pixel buffers (every element is rewritten below) and read the
        // prep count once, instead of a fresh mask-sized array and a per-pixel count lookup each call (code optimisation S3, 2026-11-23).
        Color[] cutPixels,stainPixels;
        // Stations of the incision that the last drawn mask shows open.
        internal int DrawnIncisionStations=>cutPixels==null?0:Array.FindAll(cutPixels,p=>p.r>0).Length;
        void UpdateMasks()
        {
            preparedSkinChanged=false;
            if(cutPixels==null||cutPixels.Length!=incisionMask.height)cutPixels=new Color[incisionMask.height];
            var cut=cutPixels;for(int i=0;i<cut.Length;i++)cut[cut.Length-1-i]=new Color(Interaction.CutDepth(i),0,0,1);incisionMask.SetPixels(cut);incisionMask.Apply(false);
            if(stainPixels==null||stainPixels.Length!=prepMask.width*prepMask.height)stainPixels=new Color[prepMask.width*prepMask.height];
            var stain=stainPixels;int passes=ProcedureInteraction.PrepPasses,completed=session.CompletedInStage(3),pass=Mathf.Min(completed,passes-1);
            // Even passes paint povidone, odd passes rinse it; the stain shows povidone not yet rinsed by the following pass.
            for(int i=0;i<stain.Length;i++){bool covered=false;if(completed>=passes)covered=Interaction.PrepPaint[passes-2][i]&&!Interaction.PrepPaint[passes-1][i];else if(pass%2==0)covered=Interaction.PrepPaint[pass][i]||(pass>0&&Interaction.PrepPaint[pass-2][i]&&!Interaction.PrepPaint[pass-1][i]);else covered=Interaction.PrepPaint[pass-1][i]&&!Interaction.PrepPaint[pass][i];stain[i]=covered?Color.white:Color.black;}
            prepMask.SetPixels(stain);prepMask.Apply(false);
        }
        void UpdateVascularControls()
        {
            foreach(var g in ties)Discard(g);ties.Clear();foreach(var g in clamps)Discard(g);clamps.Clear();int cutFaces=0;VisibleCutFaceCount=0;if(home||complete||stage!=8)DropPads();
            if(cavityFill!=null){cavityFill.SetActive(!home&&!complete&&stage>=6);procedureVisuals.ShowCavityDish(!cavityFill.activeSelf);}
            if(home||complete||stage<8||stage>10)return;
            // Guided dissection: show the safe spreading band (clearance..reach from the vessel surface) beside the active branch.
            if(stage==8&&session.ShowGuides&&done.Count<session.RequiredActions&&NextHilar%HilarBranch.ControlSubsteps==(int)HilarSubstep.Dissect&&HilarBranchReady(ActiveHilarBranch))
            {
                // Only beside the place to spread: along the whole vessel the four lines read as scratches in the fat (N346).
                float aim=F("ligation.loop_spacing","m")*1.5f,reach=F("ligation.loop_spacing","m")*2;var place=PatientSidePoint(ActiveHilarBranch,aim,out _);
                var whole=HilarVesselLine(ActiveHilarBranch);var wide=VesselHalfWidths(ActiveHilarBranch,whole.Length);var line=new List<Vector3>();var radii=new List<float>();
                for(int i=1;i<whole.Length;i++)for(int k=i==1?0:1;k<=8;k++){var q=Vector3.Lerp(whole[i-1],whole[i],k/8f);if(Vector3.Distance(q,place)<reach){line.Add(q);radii.Add(Mathf.Lerp(wide[i-1],wide[i],k/8f));}}
                float near=F("hilar.dissect_vessel_clearance","m"),far=F("hilar.dissect_reach","m");
                // Thin edge lines only, so the band does not hide the vessel.
                foreach(float side in new[]{-1f,1f})foreach(float edge in new[]{near,far})
                {
                    var path=new List<Vector3>();
                    for(int i=0;i<line.Count;i++)
                    {
                        var tangent=line[Mathf.Min(i+1,line.Count-1)]-line[Mathf.Max(i-1,0)];tangent.y=0;var p=line[i]+Vector3.Cross(Vector3.up,tangent).normalized*side*(radii[i]+edge);
                        if(!InsideSpleenSection(p)){path.Add(p);continue;}
                        // The vessel goes on into the organ; the guide ends at its surface, or it read as a thread run through the spleen (#225).
                        if(i>0){Vector3 outside=path[i-1],inside=p;for(int k=0;k<12;k++){var middle=(outside+inside)/2;if(InsideSpleenSection(middle))inside=middle;else outside=middle;}path.Add(outside);}
                        break;
                    }
                    if(path.Count<2)continue;float over=FatOver(path[path.Count/2],Vector3.up,far);for(int i=0;i<path.Count;i++)path[i]+=Vector3.up*over; // on the fat, where it is seen
                    var band=Line("Dissection band "+side+"/"+edge,line[0],line[0],F("suture.width","m"),targetMat);var renderer=band.GetComponent<LineRenderer>();renderer.positionCount=path.Count;renderer.SetPositions(path.ToArray());
                    clamps.Add(band);
                }
            }
            padSheet.Clear();
            for(int branch=0;branch<vessels.Count;branch++)
            {
                int state=stage>8?HilarBranch.ControlSubsteps:ControlDone(branch);var p=PedicleHilum(branch);
                if(state>(int)HilarSubstep.Clamp&&!SpleenRemoved)clamps.Add(PlaceOrganClamp(branch,p));
                // Loops follow the branch model so a religated early division shows its single tie.
                var model=session.Hilar(branch);bool branchDivided=BranchCut(branch);float suture=F("suture.width","m"),vesselRadius=VesselSectionAt(branch,1).x;
                // A sealed branch shows one coagulated band between the seal ends instead of two ligature loops.
                if(model.Sealed)
                {
                    Vector3 SealEnd(int end){float at=end==0?model.FirstTie:model.SecondTie;Vector3 centre;if(branchDivided||!HilarBranchReady(branch))centre=PatientSidePoint(branch,F("ligation.loop_spacing","m")*(end+1),out _);else VesselFrameAt(branch,at,out centre,out _);return centre;}
                    // The band spans the whole vessel width (not the pinched calibre), or the tube itself hides it.
                    clamps.Add(Line("Vessel seal band "+branch,SealEnd(0),SealEnd(1),VesselSectionAt(branch,(model.FirstTie+model.SecondTie)/2).x*2+suture,sealMat));
                }
                for(int tie=0;tie<2&&!model.Sealed;tie++)
                {
                    // Tied loops lie on the constricted tube, before and after the cut; a passed loop that is not yet tied stays slack.
                    // While the hands still hold the ends of a tied knot, its short cut ends are not drawn.
                    bool tied=(tie==0?model.FirstTie:model.SecondTie)>=0,held=KnotThreadHeld&&knotFinishBranch==branch&&knotFinishLoop==tie+1;
                    var loop=LigatureLoop((tied?"Patient-side ligature ":"Passed ligature ")+branch+" / "+tie,branch,tie,tied,!held);if(loop!=null)(tied?ties:clamps).Add(loop);
                }
                {var loop=LigatureLoop("Knot preview "+branch,branch,2,false,tiePreviewTension<=0);if(loop!=null)clamps.Add(loop);}
                // Perivascular fat beside the working end parts as the dissection window opens; it is gone once the branch is divided.
                if(stage==8&&HilarBranchReady(branch)&&!branchDivided)
                {
                    float gap=DissectionGap(branch),lobe=F("hilar.fat_lobe_length","m");var centre=PatientSidePoint(branch,F("ligation.loop_spacing","m")*1.5f,out var tangent);var across=Vector3.Cross(Vector3.up,tangent).normalized;
                    // Each side is a short run of uneven lobules along the vessel, inner edges on the vessel wall, instead of one smooth
                    // ellipsoid that read as a flat pill (Windows memo on #165, user 2026-12-04). Sizes vary per lobule and the run is
                    // mirrored between sides so the two banks do not match; lobules overlap so each side reads as one lumpy mass, not beads. Display only.
                    // Each side's lobules are merged into one mesh drawn with a depth prepass, so the overlaps and back faces between them
                    // do not show through the translucent fat and the side reads as one lumpy mass (Windows verdict on #166, 2026-12-05).
                    // The lobules are joined by a smooth union (FatPadMesh) so the side reads as one mass with soft creases, not stacked ovals with
                    // dark seams (Windows SCREEN-CHECK-302 on #169: the right-hand group still read as 2-3 ovals). The inner edges stay on the
                    // dissection window, so the gap to the trunk is unchanged.
                    float[] along={-0.24f,0f,0.22f},wide={1f,0.75f,0.9f},tall={1f,1.25f,0.8f};var turn=Quaternion.LookRotation(tangent,Vector3.up);
                    foreach(float side in new[]{-1f,1f})
                    {
                        // The shape is built in the pad's own frame, and again only when its sizes change: eight of these took 22 ms at every step of a pull.
                        var from=(vesselRadius,lobe);if(!padMeshes.TryGetValue((branch,side),out var kept)||!kept.from.Equals(from))
                        {
                            if(kept.mesh!=null)Destroy(kept.mesh);
                            var centres=new Vector3[3];var radii=new Vector3[3];
                            for(int i=0;i<3;i++){int k=side<0?i:2-i;float w=vesselRadius*2*wide[k];centres[i]=new Vector3(side*w/2,0,along[i]*lobe);radii[i]=new Vector3(w/2,vesselRadius*0.6f*tall[k],lobe*0.275f);}
                            kept=(from,FatPadMesh(centres,radii,vesselRadius*0.3f,Matrix4x4.identity,vesselRadius*0.1f,vesselRadius*0.5f,branch*7.31f+side*3.17f));padMeshes[(branch,side)]=kept;
                        }
                        var mesh=kept.mesh;
                        var pad=new GameObject("Perivascular fat "+branch+"/"+side);pad.transform.SetParent(transform,false);var at=centre+across*side*(vesselRadius+gap/2);long begun=System.Diagnostics.Stopwatch.GetTimestamp();float sink=PadSink(mesh,at,turn,vesselRadius*0.1f,out float covered);if(TieFitLog)Debug.Log("DCL_FAT_PAD "+branch+"/"+side+" covered="+covered.ToString("0.00")+" sink="+(sink*1000).ToString("0.00")+"mm took="+((System.Diagnostics.Stopwatch.GetTimestamp()-begun)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("0.00")+"ms");
                        pad.transform.SetPositionAndRotation(at+Vector3.down*sink,turn);pad.AddComponent<MeshFilter>().sharedMesh=mesh;var r=pad.AddComponent<MeshRenderer>();r.sharedMaterial=FatPad(SealCloseActive);if(SealCloseActive)r.shadowCastingMode=ShadowCastingMode.Off;
                        r.enabled=FatPadShown(r,SealCloseActive);clamps.Add(pad);
                    }
                }
                if(branchDivided&&vesselPaths.Count>branch&&vesselPaths[branch].Length>1)
                {
                    var path=vesselPaths[branch];var stumpEnd=path[path.Length-1];var stumpTangent=(stumpEnd-path[path.Length-2]).normalized;clamps.Add(CutFace("Cut face patient "+branch,branch,vessels[branch].GetComponent<MeshFilter>().sharedMesh,true,stumpTangent));cutFaces++;
                    if(!SpleenRemoved){var stubEnd=OrganStubEnd(branch);clamps.Add(CutFace("Cut face organ "+branch,branch,distalVessels[branch].GetComponent<MeshFilter>().sharedMesh,false,(stubEnd-PedicleHilum(branch)).normalized));cutFaces++;}
                }
                VisibleCutFaceCount=cutFaces;
            }
            if(TieFitLog)for(int i=0;i<ties.Count;i++)Debug.Log("DCL_TIE_FIT stage="+(stage)+" "+ties[i].name+" "+TieFit(i));
        }
        // -surgeryTieFit: development review only. How each drawn ligature lies on the vessel and the fat, in millimetres.
        static readonly bool TieFitLog=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTieFit")>=0;
        string TieFit(int index)
        {
            var line=ties[index].GetComponent<LineRenderer>();var points=new Vector3[line.positionCount];line.GetPositions(points);int branch=int.Parse(ties[index].name.Split(' ')[2]);float thread=F("ligation.thread_width","m")/2;
            var centre=Vector3.zero;foreach(var q in points)centre+=q/points.Length;float radius=0;foreach(var q in points)radius+=Vector3.Distance(q,centre)/points.Length;
            // Closest distance from each thread point to a mesh surface, and whether the point lies inside it (ray parity straight out from the loop).
            void Against(MeshFilter filter,out float least,out float mean,out float most,out int inside)
            {
                var v=filter.sharedMesh.vertices;var t=filter.sharedMesh.triangles;var frame=filter.transform;for(int i=0;i<v.Length;i++)v[i]=frame.TransformPoint(v[i]);
                least=float.PositiveInfinity;mean=0;most=0;inside=0;
                foreach(var q in points)
                {
                    float best=float.PositiveInfinity;int hits=0;var ray=(q-centre).normalized;
                    for(int i=0;i<t.Length;i+=3)
                    {
                        Vector3 A=v[t[i]],B=v[t[i+1]],C=v[t[i+2]];if((A-q).sqrMagnitude>0.0009f)continue;
                        var closest=TieClosest(q,A,B,C);best=Mathf.Min(best,Vector3.Distance(q,closest));
                        var e1=B-A;var e2=C-A;var h=Vector3.Cross(ray,e2);float det=Vector3.Dot(e1,h);if(Mathf.Abs(det)<1e-14f)continue;var o=q-A;float u=Vector3.Dot(o,h)/det;var k=Vector3.Cross(o,e1);float w=Vector3.Dot(ray,k)/det;if(u>=0&&w>=0&&u+w<=1&&Vector3.Dot(e2,k)/det>0)hits++;
                    }
                    best-=thread;least=Mathf.Min(least,best);most=Mathf.Max(most,best);mean+=best/points.Length;inside+=hits%2;
                }
            }
            Against(vessels[branch].GetComponent<MeshFilter>(),out float v0,out float v1,out float v2,out int vi);Against(ligament.GetComponent<MeshFilter>(),out float f0,out float f1,out float f2,out int fi);
            var tube=TubeCentreline(branch);float off=float.PositiveInfinity,tubeRadius=0;int ring=0;for(int i=0;i+1<tube.Length;i++){float d=Vector3.Distance(tube[i],centre);if(d<off){off=d;ring=i;}}
            {int sides=(int)F("pedicle.tube_sides","count");var v=vessels[branch].GetComponent<MeshFilter>().sharedMesh.vertices;if(v.Length>=(ring+1)*sides)for(int j=0;j<sides;j++)tubeRadius+=Vector3.Distance(vessels[branch].transform.TransformPoint(v[ring*sides+j]),tube[ring])/sides;}
            string M(float x)=>(x*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture);
            return "loop-radius="+M(radius)+" vessel-radius="+M(tubeRadius)+" centre-off="+M(off)+" gap-vessel="+M(v0)+"/"+M(v1)+"/"+M(v2)+" in-vessel="+vi+" gap-fat="+M(f0)+"/"+M(f1)+"/"+M(f2)+" in-fat="+fi+" of="+points.Length+" read-radius="+M(VesselRadiusAt(branch,ties[index].name.EndsWith("0")?session.Hilar(branch).FirstTie:session.Hilar(branch).SecondTie));
        }
        static Vector3 TieClosest(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            Vector3 ab=b-a,ac=c-a,ap=p-a;float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);if(d1<=0&&d2<=0)return a;
            var bp=p-b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);if(d3>=0&&d4<=d3)return b;float vc=d1*d4-d3*d2;if(vc<=0&&d1>=0&&d3<=0)return a+ab*(d1/(d1-d3));
            var cp=p-c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);if(d6>=0&&d5<=d6)return c;float vb=d5*d2-d1*d6;if(vb<=0&&d2>=0&&d6<=0)return a+ac*(d2/(d2-d6));
            float va=d3*d6-d5*d4;if(va<=0&&d4-d3>=0&&d5-d6>=0)return b+(c-b)*((d4-d3)/(d4-d3+(d5-d6)));float s=1/(va+vb+vc);return a+ab*(vb*s)+ac*(vc*s);
        }
        public void Pan(Vector2 delta){float metresPerPixel=2*distance*Mathf.Tan(cameraView.fieldOfView*Mathf.Deg2Rad/2)/Screen.height;focus-=(cameraView.transform.right*delta.x+cameraView.transform.up*delta.y)*metresPerPixel;UpdateCamera();}
        // Camera orbit as (yaw, elevation, distance); input traces store it with every pointer event.
        internal Vector3 CameraOrbit{get=>new Vector3(yaw,elevation,distance);set{if(!float.IsFinite(value.x)||!float.IsFinite(value.y)||!float.IsFinite(value.z)||value.z<=0)throw new ArgumentException("Invalid camera orbit");yaw=value.x;elevation=value.y;distance=value.z;UpdateCamera();}}
        public void Orbit(float x,float y){yaw+=x*F("camera.orbit_x","deg_per_px");elevation=Mathf.Clamp(elevation-y*F("camera.orbit_y","deg_per_px"),F("camera.min_elevation","deg"),F("camera.max_elevation","deg"));UpdateCamera();}
        public void Zoom(float scroll){distance=Mathf.Clamp(distance-scroll*F("camera.zoom_step","m"),F("camera.min_distance","m"),F("camera.max_distance","m"));if(closureFocusStitch>=0&&ClosureFollows)ShiftClosureFocus();UpdateCamera();}
        public void SetView(string view){if(SealCloseActive)EndSealClose(false);yaw=view=="overview"?F("camera.overview_yaw","deg"):F("camera.operative_yaw","deg");bool exploring=!home&&!complete&&stage>=6&&stage<=10;elevation=view=="overview"?F("camera.overview_elevation","deg"):F(exploring?"camera.exploration_elevation":"camera.operative_elevation","deg");distance=view=="overview"?(existing!=null&&existing.Available?F("camera.overview_distance","m"):F("camera.fallback_distance","m")):exploring||!home&&stage>=11&&stage<=13?F(exploring?"camera.exploration_distance":"camera.closure_distance","m")*(view=="detail"?F("camera.detail_distance","m")/F("camera.operative_distance","m"):1):view=="detail"?F("camera.detail_distance","m"):F("camera.operative_distance","m");focus=existing!=null&&existing.Available?new Vector3(0,FocusY(),existing.FieldZ):V("camera.fallback_focus","m");if(!home&&stage>=7&&stage<=9)focus=Vector3.Lerp(focus,SupportedSpleenPosition,F("camera.support_focus_blend","ratio"));
            // The Pharaoh field climbs toward the xiphoid, so its wound wall faces the camera and fills more of the view; its non-overview views from the opened abdomen (stage 6) on stand back (issue #178).
            if(view!="overview"&&!home&&stage>=6&&PharaohShown)distance*=F("camera.pharaoh_view_distance_ratio","ratio");
            // Exploration views (user 2026-11-20 "D 진행", cavity depth review D): during the retracted-wound stages 6-10 the operative and
            // close views stand nearer and steeper, so the desktop preview shows the wound large enough to read its depth (the stage-6
            // veil read as a plate at camera.operative_distance). VR is unaffected: the head is the camera there.
            // Hilar close-up: millimetre ligature spacing and cuff need the active pedicle near the camera.
            currentView=view;orbitShift=Vector3.zero;hilarFocusBranch=-1;if(view=="detail"&&!anatomy&&HilarBranchReady(ActiveHilarBranch)){focus=hilarFocusAt=HilarBranchCentre(ActiveHilarBranch);distance=F("camera.hilar_detail_distance","m");hilarFocusBranch=ActiveHilarBranch;}
            // Stage-10 close-up (issue #225 user decision "열어서 보여주기": the hemostasis check must show the ligated stumps): centre on the
            // stumps' mean point at the hilar close-up distance. Before, the detail view kept the field centre and the stumps sat small at the wound edge. User 2026-12-14 "위치·각도 고치기": the view also turns across the stump line (StumpViewYaw).
            else if(view=="detail"&&!anatomy&&StumpReady(0)){var sum=Vector3.zero;int count=0;for(int b=0;b<vesselPaths.Count;b++)if(StumpReady(b)){sum+=StumpPoint(b);count++;}focus=sum/count;distance=F("camera.hilar_detail_distance","m");StumpViewYaw();}
            // Closure close-up centres the active stitch's whole gesture (entry to the end of the second pull) in all three axes, so its markers clear the right-hand and top panels whatever the patient body height (V59 skin sits above camera.focus_y).
            // As near as the hilar close-up: a stitch 8 mm wide was hardly larger than in the ordinary view (N178).
            closureFocusStitch=-1;closureFocusShift=Vector3.zero;closeWork=CloseWork.None;if(ClosureFollows){distance=Mathf.Min(distance,F("camera.hilar_detail_distance","m"));focus=closureFocusApplied=ClosureFocus(done.Count);closureFocusStitch=done.Count;}
            detailFit=false;operativeDrop=0;bool cutting=!home&&!complete&&!anatomy&&stage==5;if((exploring||cutting)&&view=="detail"&&hilarFocusBranch<0&&(anatomy||!StumpReady(0)))FitWoundDetail(); // stage 5: the drape window filled less than a third of the width (N167)
            else if(exploring&&view=="operative"&&stage==10)FitWoundDetail(); // tray and wound together: sliding the picture down for the tray cut the golden's wound at the lower edge (N245)
            else if(exploring&&view=="operative")DropBelowStageBar();
            // Stages 11 and 12: the wound took under half of the width above an empty lower half (N218). Not stage 13: its knot view stands back for the hands, and the picture would jump at every knot.
            else if(view=="operative"&&!home&&!complete&&!anatomy&&(stage==11||stage==12))FitWoundDetail();
            // Exam mode follows no stitch: the learner may start anywhere, so the near view holds the whole wound, clear of the tool list (N190) and
            // in the middle of the free picture: it hung at the upper edge above an empty lower half, its left end at the border (N361).
            else if(view=="detail"&&!anatomy&&ActiveClosure!=null&&session.FreeSutureMode)FitWoundDetail(1,true);
            else if(view=="operative"&&cutting)FitWoundDetail(F("camera.incision_fit_fill","ratio")); // stage 5: the skin to cut lay small above an empty lower half (N236)
            UpdateCamera();
            if(view=="detail"&&stage==10&&exploring&&!anatomy&&hilarFocusBranch<0&&StumpReady(0))SlideRowClearOfConsole(false);} // the tool list covered a third of the golden opening (N198)
        // Stage 6-10 close view (user 2026-12-21 "환자 세션 왼쪽 끝 안짤리게 해결", #269/#290): the distance and lens shift are fitted to the
        // wound itself. Both wound ends and both side edges (cut.half_length/half_width plus camera.detail_fit_rim, on the skin surface) are
        // projected; the camera stands at the nearest distance where they fit between camera.detail_fit_margin and the console's left edge
        // (the full width when no console is laid out), and the image shifts so the wound is centred in that band. The fit uses the live
        // viewport, so 16:10, 4:3, the compact console and either patient frame the same way; the far rim sits at the top of the free band below the
        // stage bar, so the room behind the drape stays out of the frame and the wound keeps its height when the pad joins at stage 7 (#293). The anatomy
        // (lesion) view frames the same wound. Hilar and stump close-ups keep their own framing.
        // The fit re-runs whenever the window size, console edge or stage-bar bottom changes (TickCameraFollow): the first SetView of a
        // stage can run before the UI is laid out (#295 Mac verify: the first fit at 1440x900 saw no console).
        bool detailFit,detailFitMiddle;float detailFitFill=1;Vector2 detailFitShift;Vector4 detailFitLayout;
        Vector4 DetailFitLayout=>new Vector4(Screen.width,Screen.height,SurgeryUI.ConsoleScreenLeft,SurgeryUI.StageBarScreenBottom);
        void FitWoundDetail(float fill=1,bool middle=false) // fill below 1 stands back: the wound takes that part of the free picture, in its middle; middle: half way up the free picture, not at its top
        {
            float margin=F("camera.detail_fit_margin","ratio");var points=WoundFramePoints();if(currentView=="operative")points.AddRange(TrayCorners());
            float right=Mathf.Clamp(SurgeryUI.ConsoleScreenLeft/Mathf.Max(1,Screen.width),2*margin+0.1f,1)-margin,band=right-margin;
            // The header and stage bar cover the top of the view (#295 Mac verify: the far lip sat under them), so the band stops at the stage bar's bottom.
            float top=FreeTop,height=Mathf.Max(top-margin,0.1f);
            detailFit=true;detailFitShift=Vector2.zero;detailFitLayout=DetailFitLayout;float minX=0,maxX=0,operative=distance*F("camera.operative_distance","m")/F("camera.detail_distance","m");
            for(int pass=0;pass<4;pass++)
            {
                UpdateCamera();minX=maxX=float.NaN;float minY=float.NaN,maxY=float.NaN;
                foreach(var p in points){var v=cameraView.WorldToViewportPoint(p);if(v.z<=0)continue;minX=float.IsNaN(minX)?v.x:Mathf.Min(minX,v.x);maxX=float.IsNaN(maxX)?v.x:Mathf.Max(maxX,v.x);minY=float.IsNaN(minY)?v.y:Mathf.Min(minY,v.y);maxY=float.IsNaN(maxY)?v.y:Mathf.Max(maxY,v.y);}
                float scale=Mathf.Max((maxX-minX)/band,(maxY-minY)/height)/fill;
                if(!float.IsFinite(scale)||scale<=0)break;distance*=scale;
            }
            // Lens shift is in sensor units; with the square sensor and vertical gate fit one unit moves the image by 1/aspect of the viewport
            // width horizontally and by the full viewport height vertically.
            float maxV=float.NaN,minV=float.NaN;foreach(var p in points){var v=cameraView.WorldToViewportPoint(p);if(v.z<=0)continue;maxV=float.IsNaN(maxV)?v.y:Mathf.Max(maxV,v.y);minV=float.IsNaN(minV)?v.y:Mathf.Min(minV,v.y);}
            if(middle)top=(margin+top+maxV-minV)/2;else if(fill<1)top-=(1-fill)*height/2;detailFitFill=fill;detailFitMiddle=middle;
            detailFitShift=new Vector2(((minX+maxX)/2-(margin+band/2))*cameraView.aspect,float.IsFinite(maxV)?maxV-top:0);
            Debug.Log("DCL_DETAIL_FIT distance="+distance.ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+" shift="+detailFitShift.x.ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+","+detailFitShift.y.ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+" aspect="+cameraView.aspect.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" band="+margin.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"-"+right.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" top="+top.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" operative="+operative.ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+" wound="+minX.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"-"+maxX.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
        }
        // Highest viewport y clear of the header and the stage bar.
        float FreeTop=>1-F("camera.detail_fit_margin","ratio")-Mathf.Clamp01(SurgeryUI.StageBarScreenBottom/Mathf.Max(1,Screen.height));
        // The operative view keeps its distance: it only moves the image down until the far lip is clear of the stage bar, or until the wound or
        // the pad with the spleen reaches the bottom margin (N89: a fifth of the golden wound lay behind the bar in every window size).
        float operativeDrop;
        void DropBelowStageBar()
        {
            operativeDrop=0;detailFitLayout=DetailFitLayout;UpdateCamera();float low=1,high=0;
            foreach(var p in WoundFramePoints(false)){var v=cameraView.WorldToViewportPoint(p);if(v.z<=0)return;low=Mathf.Min(low,v.y);}
            // The pad itself, not the box around it: the box reaches lower on the Pharaoh's slope and left the retractor behind the stage bar in stage 8 (N222).
            if(SupportVisible){var pad=supportPad.transform;foreach(var p in supportPad.GetComponent<MeshFilter>().sharedMesh.vertices){var v=cameraView.WorldToViewportPoint(pad.TransformPoint(p));if(v.z<=0)return;low=Mathf.Min(low,v.y);}}
            // The top is the edge of the drape window, all the skin there is to see. The frame points stand 3 cm above the skin and beyond that edge; with
            // them the Pharaoh went down further than needed and the rings of the front hemostats left the picture (N104).
            float ax=F("drape.aperture_x","m"),az=F("drape.aperture_z","m"),fieldZ=existing!=null&&existing.Available?existing.FieldZ:0;
            for(int i=0;i<24;i++){float t=i*Mathf.PI/12,x=ax*Mathf.Cos(t),z=fieldZ+az*Mathf.Sin(t),y=existing!=null&&existing.Available?existing.PatientHeight(x,z):float.NaN;var v=cameraView.WorldToViewportPoint(new Vector3(x,float.IsFinite(y)?y:focus.y,z));if(v.z<=0)return;high=Mathf.Max(high,v.y);}
            // The frame of the retractor stood behind the stage bar (N202). Only before the hemostats are on: their rings need the lower edge (N104).
            if(stage<=8&&!anatomy&&retractor!=null)high=Mathf.Max(high,retractor.TopIn(cameraView));
            operativeDrop=Mathf.Clamp(high-FreeTop,0,Mathf.Max(0,low-F("camera.detail_fit_margin","ratio")));
        }
        // What the views of stages 6-10 have to show: both wound ends, both side edges and the support pad.
        IEnumerable<Vector3> TrayCorners(){if(specimenTray==null||!specimenTray.activeInHierarchy)yield break;var b=specimenTray.GetComponent<Renderer>().bounds;for(int k=0;k<8;k++)yield return new Vector3((k&1)==0?b.min.x:b.max.x,(k&2)==0?b.min.y:b.max.y,(k&4)==0?b.min.z:b.max.z);}
        List<Vector3> WoundFramePoints(bool pad=true)
        {
            float half=F("cut.half_length","m")+F("camera.detail_fit_rim","m"),side=F("cut.half_width","m")+F("camera.detail_fit_rim","m");
            float fieldZ=existing!=null&&existing.Available?existing.FieldZ:0;
            Vector3 Skin(float x,float z){float y=existing!=null&&existing.Available?existing.PatientHeight(x,fieldZ+z):float.NaN;return new Vector3(x,float.IsFinite(y)?y:focus.y,fieldZ+z);}
            var points=new List<Vector3>{Skin(0,-half),Skin(0,half)};
            // Side edges at the middle and the quarter lengths, lifted by the rim: the retracted lip stands above the skin and, once the pad
            // joins the fit, the far lip is what binds the top of the frame.
            float rise=F("camera.detail_fit_rim","m");foreach(float z in new[]{-half/2,0,half/2})foreach(float x in new[]{-side,side})points.Add(Skin(x,z)+Vector3.up*rise);
            // The shown support pad (from stage 6) carries the exteriorised spleen beside the wound: fit its bounds too, or a near wide-window
            // fit drops pad and spleen below the frame (#292 regression: the Pharaoh regrab self-test at aspect 1.93 found no visible spleen).
            if(pad&&SupportVisible){var b=supportPad.GetComponent<Renderer>().bounds;for(int k=0;k<8;k++)points.Add(new Vector3((k&1)==0?b.min.x:b.max.x,(k&2)==0?b.min.y:b.max.y,(k&4)==0?b.min.z:b.max.z));}
            return points;
        }
        // The Pharaoh's deep keel puts its field skin far above the CT-frame camera.focus_y, so its focus sits the default patient's skin-to-focus
        // depth below its own field skin (issue #178). Other patients keep camera.focus_y.
        bool ExteriorShown=>patientAsset!=null&&patientAsset.name==PharaohPatient.RootName;  // exported exterior shown (Pharaoh, or the golden since issue #125)
        bool PharaohShown=>PatientChoice.IsPharaoh&&ExteriorShown;  // Pharaoh-only camera keys; the golden keeps camera.focus_y framing
        float FocusY(){if(PharaohShown){float skin=existing.PatientHeight(0,existing.FieldZ);if(float.IsFinite(skin))return skin-F("camera.pharaoh_focus_depth","m");}return F("camera.focus_y","m");}
        string currentView="operative";Vector3 hilarFocusAt; // where the close view was centred: a vessel cut since then has another centre
        int hilarFocusBranch=-1,closureFocusStitch=-1;Vector3 closureFocusShift,closureFocusApplied;
        bool ClosureFollows=>currentView=="detail"&&!home&&!anatomy&&!complete&&stage>=11&&ActiveClosure!=null&&!session.FreeSutureMode&&done.Count<session.RequiredActions;
        // Closure close-up focus (#225, INTEG-432): the view starts on the stitch at the right-hand end of the row and holds while the active
        // stitch moves left, until it reaches camera.closure_follow_left of the view width; from there the view follows it. Centring every
        // stitch left half the frame on empty drape once the last stitches were due. The hold uses the live zoom and window shape, so a
        // zoomed-in or 4:3 view starts to follow earlier. When the learner has turned the row the other way round, the view follows from the start.
        internal Vector3 ClosureFocus(int stitch)
        {
            var centre=ActiveClosure.GestureCentre(stitch);float rightZ=(Quaternion.Euler(elevation,yaw,0)*Vector3.right).z,side=F("camera.operative_yaw","deg")>0?-1:1,first=centre.z;
            for(int i=0;i<session.RequiredActions;i++){float z=ActiveClosure.GestureCentre(i).z;if((z-first)*side>0)first=z;}
            float width=2*distance*Mathf.Tan(F("camera.fov","deg")*Mathf.Deg2Rad/2)*cameraView.aspect;
            float hold=rightZ*side>0?Mathf.Max(0,width*(0.5f-F("camera.closure_follow_left","ratio"))+F("camera.operative_lateral","m")):0;
            centre.z=Mathf.MoveTowards(first,centre.z,Mathf.Max(0,Mathf.Abs(centre.z-first)-hold));return centre;
        }
        // After each stitch only the focus slides on to the next stitch (ClosureFocus); the learner's orbit, zoom and pan stay.
        void FollowClosureStitch()
        {
            // Hilar close-up (user 2026-11-28 "C"): when the active branch changes, the focus slides to the next branch's centre the same way.
            if(hilarFocusBranch>=0&&hilarFocusBranch!=ActiveHilarBranch)
            {
                if(currentView=="detail"&&!anatomy&&HilarBranchReady(ActiveHilarBranch)&&HilarBranchReady(hilarFocusBranch)){var next=HilarBranchCentre(ActiveHilarBranch);closureFocusShift+=next-hilarFocusAt;hilarFocusAt=next;hilarFocusBranch=ActiveHilarBranch;}
                return;
            }
            if(closureFocusStitch<0||closureFocusStitch==done.Count)return;
            if(!ClosureFollows){closureFocusStitch=-1;if(done.Count>=session.RequiredActions)SlideRowClearOfConsole();return;}
            ShiftClosureFocus();
        }
        // Slides from the closure focus last applied, not from the previous stitch's focus at the live zoom: zooming in shrinks the hold, and
        // the difference has to be taken back or the active stitch stays off to the left. The learner's pan stays as an offset.
        // The height counts too: the belly rises towards the last Pharaoh stitch, whose pull otherwise ended behind the title bar (2026-12-26).
        // The last stitch done, the tool list opens by itself for the next layer and covered the end of the golden wound (N78).
        // standBack false: the distance is kept for the tied ends, and the wound slides only as far as its left end allows.
        void SlideRowClearOfConsole(bool standBack=true)
        {
            float margin=F("camera.detail_fit_margin","ratio"),limit=SurgeryUI.ConsoleScreenLeft/Mathf.Max(1,Screen.width)-margin;if(limit>=1-margin)return; // no console laid out
            // The close view of the stitches is nearer than the whole wound (N178): the view first stands back until the wound fits, then slides.
            float near=distance,left=0,right=0;UpdateCamera(); // out of the wide knot view of the last stitch first
            for(int pass=0;pass<3;pass++)
            {
                left=1;right=0;foreach(var p in WoundFramePoints()){var v=cameraView.WorldToViewportPoint(p);if(v.z<=0){distance=near;UpdateCamera();return;}left=Mathf.Min(left,v.x);right=Mathf.Max(right,v.x);}
                float need=(right-left)/(limit-margin);if(!standBack||pass==2||need<=1)break;distance*=need;UpdateCamera();
            }
            float over=right>limit?standBack?right-limit:Mathf.Clamp(left-margin,0,right-limit):Mathf.Min(0,left-margin);
            closureFocusShift+=cameraView.transform.right*(over*2*distance*Mathf.Tan(cameraView.fieldOfView*Mathf.Deg2Rad/2)*cameraView.aspect);
            orbitShift.z+=distance-near;distance=near;UpdateCamera();
        }
        void ShiftClosureFocus(){var target=ClosureFocus(done.Count);closureFocusShift+=target-closureFocusApplied;closureFocusApplied=target;closureFocusStitch=done.Count;}
        // Breathing (#225, user 2026-12-13 "아주 작게 넣기"): display-only rise and caudal slide of the abdomen, applied in the vertex
        // stage of the breathing shaders (DCLLit.hlsl DCLBreathOffset). CPU meshes, colliders and judgments never move. The session
        // passes idle=false while the learner acts or a judgment runs, and in self-tests and batch runs, so the gain fades to zero
        // there. The wave keeps a pause at end-expiration, like the ultrasound guide's.
        float breathPeriod,breathRise,breathSlide,breathTime,breathGain;Vector4 breathCentre;
        static readonly int BreathId=Shader.PropertyToID("_DCLBreath"),BreathCentreId=Shader.PropertyToID("_DCLBreathCentre");
        const float breathFadeSeconds=0.4f; // ponytail: fixed fade time constant; registry input if users want it tunable
        internal bool KnotFinishing=>knotFinishBranch>=0;
        internal float BreathGain=>breathGain;
        // -surgeryBreathPeak: development review only. Holds the field at peak inspiration with full gain, also in batch and self-test
        // runs, so a headless shot (-surgerySealerShot) shows the largest offset against held instruments and shadows.
        static readonly bool BreathPeak=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryBreathPeak")>=0;
        internal void TickBreathing(float step,bool idle)
        {
            if(BreathPeak){idle=true;breathGain=1;breathTime=breathPeriod/2-step;}
            breathTime+=step;breathGain+=((idle?1:0)-breathGain)*(1-Mathf.Exp(-step/breathFadeSeconds));if(!idle&&breathGain<1e-3f)breathGain=0;
            if(breathCentre.w==0&&organs!=null)
            {
                // Field centre and falloff radius: the CT organ bounds, so the whole abdomen moves and the limbs and head stay still.
                var renderers=organs.GetComponentsInChildren<Renderer>(true);if(renderers.Length==0)return;
                var bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
                breathCentre=new Vector4(bounds.center.x,bounds.center.y,bounds.center.z,1/Mathf.Max(1e-3f,bounds.extents.magnitude));
            }
            float wave=breathPeriod>0?Mathf.Pow(0.5f-0.5f*Mathf.Cos(breathTime*2*Mathf.PI/breathPeriod),2)*breathGain:0;
            Shader.SetGlobalVector(BreathId,(transform.up*breathRise-transform.forward*breathSlide)*wave);Shader.SetGlobalVector(BreathCentreId,breathCentre);
        }
        const float closureFollowSeconds=0.25f; // ponytail: fixed camera ease time constant; registry input if users want it tunable
        Vector3 orbitShift; // yaw, elevation and distance still to go
        // A stage that follows without a button (session flow): the view stays where it is when the first target of stage 9 is well inside it, and
        // otherwise moves from there to the view of the new stage in the way it follows the stitches.
        internal void EaseViewFrom(Vector3 orbit,Vector3 from,string view)
        {
            var toOrbit=CameraOrbit;var to=focus;yaw=orbit.x;elevation=orbit.y;distance=orbit.z;focus=from;UpdateCamera();
            if(stage==9&&view!="detail"&&TargetInFreeView(NextHilar)){currentView=view;return;}
            orbitShift=new Vector3(Mathf.DeltaAngle(orbit.x,toOrbit.x),toOrbit.y-orbit.y,toOrbit.z-orbit.z);closureFocusShift+=to-from;
        }
        bool TargetInFreeView(int action)
        {
            var at=TargetScreenPoint(action);float margin=0.1f*Screen.height; // a tenth of the picture kept free at each side: display choice
            return at.x>margin&&at.x<Mathf.Min(Screen.width,SurgeryUI.ConsoleScreenLeft)-margin&&at.y>margin&&at.y<Screen.height-margin;
        }
        // The close view follows the hands for two pieces of work, and comes back after each. The learner's own zoom and pan stay.
        // Pull: the needle holder rose out of the window at the top at the abdominal wall, hand and all: the view stands back and looks higher (N382).
        // Tie: the thread round the vessel was about 40 px of a 1600 px window: the view comes nearer, the vessel low in it, because the thread is pulled upwards (N389).
        enum CloseWork{None,Pull,Tie}
        CloseWork closeWork;float workDistance;Vector3 workFocus;
        CloseWork CloseWorkNow()
        {
            if(ClosureFollows){var phase=session.ActiveSuture.phase;return phase==SuturePhase.PullThrough||phase==SuturePhase.Approximate?CloseWork.Pull:CloseWork.None;}
            if(stage!=8||currentView!="detail"||home||anatomy||complete||hilarFocusBranch<0||!HilarBranchReady(ActiveHilarBranch))return CloseWork.None;
            var step=(HilarSubstep)(NextHilar%HilarBranch.ControlSubsteps);return step>=HilarSubstep.PassFirst&&step<=HilarSubstep.TieSecond?CloseWork.Tie:CloseWork.None;
        }
        void FollowCloseWork()
        {
            if(SealCloseActive)return;var work=CloseWorkNow();if(work==closeWork)return;
            if(closeWork!=CloseWork.None){orbitShift.z-=Mathf.Min(workDistance,(distance+orbitShift.z)/2);closureFocusShift-=workFocus;} // never past the point looked at, wherever the learner zoomed
            closeWork=work;if(work==CloseWork.None)return;
            // Display choices: share of the distance; how far above the lower edge the stitch stays, and where in the free picture the tie lies.
            const float back=1.3f,near=.65f,low=.15f,tieHeight=.28f,jaws=.05f;
            var at=focus;float was=distance,settled=distance+orbitShift.z;focus+=closureFocusShift;distance=settled*(work==CloseWork.Pull?back:near);workDistance=distance-settled;UpdateCamera();
            Vector2 over=default;float depth=distance;
            if(work==CloseWork.Pull)
            {
                Vector3 View(Vector3 point)=>cameraView.WorldToViewportPoint(point);Vector3 topAt=ActiveClosure.PullTop,stitchAt=ActiveClosure.Anchor(done.Count,false);
                // The needle of the abdominal wall spans the open wound and is drawn out higher than the window: stand back as far as both ends need, at most to 2.4 times the distance. The jaws and the needle stand a little over the point they hold: headroom, or they lay behind the stage bar (N852).
                float need=Mathf.Clamp((View(topAt).y-View(stitchAt).y)/Mathf.Max(.1f,FreeTop-jaws-low),1,2.4f/back);if(need>1){distance*=need;depth=distance;workDistance=distance-settled;UpdateCamera();}
                var top=View(topAt);var stitch=View(stitchAt);if(top.z>0&&stitch.z>0)over.y=Mathf.Clamp(top.y-(FreeTop-jaws),0,Mathf.Max(0,stitch.y-low));
            }
            else
            {
                var tie=cameraView.WorldToViewportPoint(VesselPointAt(ActiveHilarBranch,HilarTieFraction(ActiveHilarBranch,0)));float right=Mathf.Clamp01(SurgeryUI.ConsoleScreenLeft/Mathf.Max(1,Screen.width));
                if(tie.z>0){depth=tie.z;over=new Vector2(tie.x-right/2,tie.y-FreeTop*tieHeight);}
            }
            float span=2*depth*Mathf.Tan(cameraView.fieldOfView*Mathf.Deg2Rad/2);workFocus=cameraView.transform.right*(over.x*span*cameraView.aspect)+cameraView.transform.up*(over.y*span);
            focus=at;distance=was;UpdateCamera();orbitShift.z+=workDistance;closureFocusShift+=workFocus;
        }
        // held: nothing slides under a pointer that is drawing.
        public void TickCameraFollow(float step,bool held=false)
        {
            TickSealClose(step);TickLavage(step);TickBloodLevel();if(held)return;FollowCloseWork();
            if(orbitShift!=Vector3.zero)
            {
                var turn=orbitShift*(1-Mathf.Exp(-step/closureFollowSeconds));if((orbitShift-turn).magnitude<1e-3f)turn=orbitShift;
                orbitShift-=turn;CameraOrbit+=turn;
            }
            if(detailFit&&!SealCloseActive&&DetailFitLayout!=detailFitLayout){FitWoundDetail(detailFitFill,detailFitMiddle);UpdateCamera();}
            else if(currentView=="operative"&&!home&&!complete&&stage>=6&&stage<=9&&DetailFitLayout!=detailFitLayout){DropBelowStageBar();UpdateCamera();}
            if(closureFocusShift==Vector3.zero)return;var move=closureFocusShift*(1-Mathf.Exp(-step/closureFollowSeconds));
            if((closureFocusShift-move).magnitude<1e-4f)move=closureFocusShift;focus+=move;closureFocusShift-=move;UpdateCamera();
        }
        internal Vector3 CameraFocus{get=>focus;set{if(!float.IsFinite(value.x)||!float.IsFinite(value.y)||!float.IsFinite(value.z))throw new ArgumentException("Invalid camera focus");focus=value;UpdateCamera();}}
        internal string CurrentView=>currentView;
        internal Vector3 ClosureGestureCentre(int stitch)=>ActiveClosure.GestureCentre(stitch);
        internal Vector2 ClosureGestureScreen(int stitch)=>cameraView.WorldToScreenPoint(ActiveClosure.GestureCentre(stitch));
        internal float ClosureFollowLeft=>F("camera.closure_follow_left","ratio");
        internal Vector2 ClosurePullEndScreen(int stitch)=>cameraView.WorldToScreenPoint(ActiveClosure.PullEnd(stitch));
        // -surgeryOrganLook <organ|spleen> [yawDeg] [elevationDeg]: development-only close camera on one organ for appearance review.
        internal void LookAtOrgan(string id,float lookYaw,float lookElevation)
        {
            var renderers=new List<Renderer>();if(id=="spleen")renderers.Add(spleen.GetComponent<Renderer>());else foreach(var f in organDisplay.SelectedFilters(id))renderers.Add(f.GetComponent<Renderer>());
            var bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
            // Only the reviewed organ stays drawn (development view; the next state refresh restores the others).
            foreach(var id2 in referenceOrgans.Keys)foreach(var f in organDisplay.SelectedFilters(id2)){var r=f.GetComponent<Renderer>();if(r!=null&&!renderers.Contains(r))r.enabled=false;}
            if(bowelLoops!=null&&id!="bowel")bowelLoops.Host.GetComponent<Renderer>().enabled=false;
            focus=bounds.center;distance=bounds.extents.magnitude*2.5f;if(float.IsFinite(lookYaw))yaw=lookYaw;if(float.IsFinite(lookElevation))elevation=lookElevation;currentView="organ-look";UpdateCamera();
        }
        // The action in work of the vessel in work, and how far one vessel is in stage 8 (SurgerySession.NextHilarAction).
        int NextHilar=>session!=null&&(stage==8||stage==9)?session.NextHilarAction(done,stage):done.Count;
        // Cut through: in stage 8 only a cut made there, later any. Every place that draws a vessel, its fat or its ties asks here.
        bool BranchCut(int branch)=>session!=null&&(stage>8||stage==8&&session.Hilar(branch).CutEarly)&&session.Hilar(branch).Cut>=0;
        int ControlDone(int branch)=>HilarBranch.DoneIn(done,branch,HilarBranch.ControlSubsteps);
        int ActiveHilarBranch=>stage==8?NextHilar/HilarBranch.ControlSubsteps:stage==9?NextHilar/HilarBranch.DivisionSubsteps:-1;
        // The unfinished vessel a touch is clearly meant for instead of the one in work; -1 when it is none.
        internal int VesselTouched(Vector2 screen,int action,Func<int,bool> open)
        {
            int current=action<0?-1:ActiveHilarBranch,touched=-1;float reach=F("target.acquire_radius","px"),own=action<0?float.PositiveInfinity:Mathf.Min(VesselScreenDistance(current,screen,out _),Vector2.Distance(screen,TargetScreenPoint(action))),nearest=reach; // action below 0: no vessel is in work
            for(int b=0;b<vesselPaths.Count;b++){if(b==current||!open(b))continue;float d=VesselScreenDistance(b,screen,out _);if(d<=nearest){nearest=d;touched=b;}}
            return touched>=0&&(own>reach||nearest*2<own)?touched:-1;
        }
        // The learner reached for a vessel already in view, so the close view stays where it is.
        internal void KeepHilarView(){if(hilarFocusBranch>=0)hilarFocusBranch=ActiveHilarBranch;}
        // Stage 8-9 guides show each substep's measured gesture, so the suggested movement is the one that is accepted.
        (int key,Matrix4x4 view,int width,int height,Vector3 offset,bool supported,Vector3 spleen) hilarGuideKey,hilarGuideMissKey;Vector2[] hilarGuidePath;string hilarGuideStart,hilarGuideEnd;
        bool HilarGuide(int action,out Vector2[] path,out string start,out string end)
        {
            int branch=ActiveHilarBranch;path=null;start=end=null;if(!HilarBranchReady(branch))return false;var model=session.Hilar(branch);
            int key=action*4+(model.Bleeding?1:0)+(session.ReligationPassed(branch)?2:0);var cache=(key,cameraView.worldToCameraMatrix,Screen.width,Screen.height,exposureOffset,SpleenSupported,supportedSpleenPosition);
            if(hilarGuidePath!=null&&cache==hilarGuideKey){path=hilarGuidePath;start=hilarGuideStart;end=hilarGuideEnd;return true;}
            if(cache==hilarGuideMissKey)return false; // an unsolvable state is remembered too, so the search runs once per state, not per frame
            var rules=HilarRules;float across=StrokeTravelPixels/2+2;Vector2? stop=null;Vector2 from=default;
            if(model.Bleeding)
            {
                float fraction=HilarTieFraction(branch,1);if(model.Cut>=0)fraction=Mathf.Min(fraction,model.Cut/2);var at=VesselScreenPointForTest(branch,fraction);
                if(!session.ReligationPassed(branch)){var n=VesselNormalForTest(branch,at)*across;from=at-n;stop=at+n;start="실을 혈관 아래로";end="반대편에 놓기";}
                else{from=at;stop=TieDrag(branch,at,Mathf.Lerp(rules.tieTensionMin,rules.tieTensionMax,0.25f),Mathf.Lerp(rules.tieTensionMin,rules.tieTensionMax,0.75f));start="실 잡기";end="당겨 조이기";}
            }
            else if(stage==8)
            {
                var step=(HilarSubstep)(action%HilarBranch.ControlSubsteps);from=TargetScreenPoint(action);
                switch(step)
                {
                    case HilarSubstep.Expose:stop=ExposureDrag(from,Mathf.Lerp(rules.exposeTensionMin,rules.exposeTensionMax,0.25f),Mathf.Lerp(rules.exposeTensionMin,rules.exposeTensionMax,0.75f));start="비장 혈관 쪽 잡기";end="당겨서 놓기";break;
                    case HilarSubstep.Dissect:if(SafeDissectStroke(branch,out from,out var spread))stop=spread;start="띠 안에서 잡기";end="혈관 따라 벌리기";break;
                    case HilarSubstep.Clamp:stop=from+VesselNormalForTest(branch,from)*(StrokeTravelPixels+1);start="겸자 대기";end="혈관과 수직으로";break;
                    case HilarSubstep.PassFirst:case HilarSubstep.PassSecond:{var n=VesselNormalForTest(branch,from)*across;stop=from+n;from-=n;start="실을 혈관 아래로";end="반대편에 놓기";break;}
                    case HilarSubstep.TieFirst:case HilarSubstep.TieSecond:stop=TieDrag(branch,from,Mathf.Lerp(rules.tieTensionMin,rules.tieTensionMax,0.25f),Mathf.Lerp(rules.tieTensionMin,rules.tieTensionMax,0.75f));start="실 잡기";end="당겨 조이기";break;
                }
            }
            if(!stop.HasValue){hilarGuideMissKey=cache;return false;}
            path=new[]{from,stop.Value};hilarGuideKey=cache;hilarGuidePath=path;hilarGuideStart=start;hilarGuideEnd=end;return true;
        }
        bool HilarGuideAccepted(Vector2[] path)
        {
            int branch=ActiveHilarBranch;var model=session.Hilar(branch);var rules=HilarRules;Vector2 a=path[0],b=path[1];
            bool InBand(bool ok,float value,float low,float high)=>ok&&value>=low&&value<=high;
            if(model.Bleeding)return session.ReligationPassed(branch)?InBand(TryTieTension(branch,a,b,out float t),t,rules.tieTensionMin,rules.tieTensionMax):LigatureEncircles(branch,a,b);
            switch((HilarSubstep)(NextHilar%HilarBranch.ControlSubsteps))
            {
                case HilarSubstep.Expose:return InBand(TryExposureTension(a,b,out float tension,out _),tension,rules.exposeTensionMin,rules.exposeTensionMax);
                case HilarSubstep.Dissect:return TryDissectStroke(branch,a,a,out _,out _)&&TryDissectStroke(branch,a,b,out float clearance,out _)&&clearance>=rules.dissectVesselClearance;
                case HilarSubstep.Clamp:return Vector2.Distance(a,b)>=StrokeTravelPixels&&ClampPerpendicular(branch,a,b);
                case HilarSubstep.PassFirst:case HilarSubstep.PassSecond:return LigatureEncircles(branch,a,b);
                case HilarSubstep.TieFirst:case HilarSubstep.TieSecond:return InBand(TryTieTension(branch,a,b,out float pull),pull,rules.tieTensionMin,rules.tieTensionMax);
            }
            return false;
        }
        // Shortest drag on the 2 px length grid whose tension is in [low, high]. Tension grows with length along a direction
        // (tether and knot pulls), so each direction gallops to the first length at or above `low` and then bisects, instead of
        // walking every 2 px step: a guide state cost about 290 measurements (3.5 s per frame in the step guide).
        public static int GuideMeasures; // -surgeryFrameProfile: tension measurements made by the guide searches this frame
        Vector2? DragInBand(Vector2 start,float low,float high,Func<Vector2,Vector2,float?> measure)
        {
            const float step=2,limit=2400;float first=StrokeTravelPixels+1;int steps=Mathf.FloorToInt((limit-first)/step);
            Vector2? best=null;float bestLength=float.PositiveInfinity;
            for(int direction=0;direction<8;direction++)
            {
                float angle=direction*Mathf.PI/4;var dir=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                bool Reached(int k){GuideMeasures++;var v=measure(start,start+dir*(first+k*step));return v.HasValue&&v>=low;}
                int lo=-1,hi=-1;
                for(int k=0,span=1;k<=steps;k=Math.Min(k+span,steps)+(k==steps?1:0),span*=2){if(Reached(k)){hi=k;break;}lo=k;}
                if(hi<0)continue;
                while(hi-lo>1){int mid=(lo+hi)/2;if(Reached(mid))hi=mid;else lo=mid;}
                float length=first+hi*step;var end=start+dir*length;GuideMeasures++;var value=measure(start,end);
                if(value.HasValue&&value>=low&&value<=high&&length<bestLength){bestLength=length;best=end;}
            }
            return best;
        }
        // Shortest drags whose measured tension falls in [low, high]; also used by the self-tests.
        public Vector2? ExposureDrag(Vector2 start,float low,float high)
        {
            if(!ExposureAnchors(out var origins,out var attachments,out var lengths))return null;
            return DragInBand(start,low,high,(a,b)=>ExposureTensionAt(a,b,origins,attachments,lengths,out float t)?t:(float?)null);
        }
        public Vector2? TieDrag(int branch,Vector2 start,float low,float high)
        {
            if(!HilarBranchReady(branch))return null;float height=VesselHeightUnder(branch,start),full=F("hilar.tie_pull_full","m");
            return DragInBand(start,low,high,(a,b)=>PointerAtHeight(a,height,out var p)&&PointerAtHeight(b,height,out var q)?Mathf.Clamp01(Vector3.Distance(p,q)/full):(float?)null);
        }
        // Spreading stroke along the working end, inside the clearance..reach band, with margin from the vessel.
        public bool SafeDissectStroke(int branch,out Vector2 start,out Vector2 end)
        {
            var rules=HilarRules;start=end=default;
            for(float offset=rules.dissectVesselClearance*2;offset<=rules.dissectWindowMin*2;offset+=rules.dissectVesselClearance/2)
                if(DissectStrokeForTest(branch,offset,rules.dissectWindowMin*0.6f,out start,out end)&&Vector2.Distance(start,end)>=1&&TryDissectStroke(branch,start,start,out _,out _)&&TryDissectStroke(branch,start,end,out float clearance,out _)&&clearance>=rules.dissectVesselClearance*1.5f)return true;
            return false;
        }
        bool HilarPointer(Vector2 screen,out Vector3 point){point=default;int branch=ActiveHilarBranch;return HilarBranchReady(branch)&&PointerAtHeight(screen,VesselHeightUnder(branch,screen),out point);}
        public float MetresPerPixelAt(Vector3 point){var a=cameraView.WorldToScreenPoint(point);var b=cameraView.WorldToScreenPoint(point+cameraView.transform.up*0.001f);float px=Vector2.Distance(a,b);return px>0?0.001f/px:float.PositiveInfinity;}
        public float ActiveHilarMetresPerPixel=>HilarBranchReady(ActiveHilarBranch)?MetresPerPixelAt(PedicleHilum(ActiveHilarBranch)):float.PositiveInfinity;
        void UpdateCamera()
        {
            visibilityAudit?.Invalidate("UpdateCamera");if(cameraView==null)return;
            // Reframe raised tying hands without moving the surgeon camera or changing the registered grip.
            bool tying=stage==13&&!home&&!complete&&!anatomy&&done.Count<session.RequiredActions&&(session.ActiveSuture.phase==SuturePhase.Knot||session.ActiveSuture.phase==SuturePhase.Cut);
            // Exploration views (stages 6-10, outside the overview) shift the image left by camera.exploration_shift_x so the nearer
            // wound and its grab markers clear the right-hand menu panel (user 2026-11-20 "화면 왼쪽으로 이동"); the camera pose and
            // focus are unchanged. The close view, magnified further, shifts by camera.exploration_detail_shift_x;
            // the hilar close-up keeps its centred pedicle framing (a shift pushed the spleen off the left edge).
            // The post-seal close view takes the close shift too, so the spleen and band clear the right-hand menu (user 2026-12-02).
            // The draping stage takes the same shift: at 1024x768 the caudal drape and its two towel clamps started under that menu (#225 review).
            bool shifted=!tying&&!home&&!complete&&(stage>=6&&stage<=10||session.IsDrapeStage||stage==5&&detailFit)&&currentView!="overview"&&hilarFocusBranch<0;
            // So does the operative view of the closure: the first stitch, about 1 cm from the end of the wound, lay under that menu on the golden (2026-12-25).
            // Down by the tying shift as well: in a wide or small window the last stitch was pulled to a point under the stage bar.
            bool closing=stage>=11&&stage<=13&&!home&&!complete&&!anatomy&&(currentView=="operative"||detailFit);float closureShift=closing?F("camera.exploration_shift_x","ratio"):0;
            // The result page has its card on the left: the same shift the other way keeps the head end of the golden's wound out from under it (N135).
            bool result=complete&&!home&&!anatomy&&currentView!="overview";
            // The whole-body view, on every stage: the patient stands clear of that menu too, or of the result card (N183).
            bool whole=!tying&&!home&&!anatomy&&currentView=="overview";
            const float resultDrop=.15f; // part of the window height: the closed wound and the tray stood in the upper half above empty cloth (N299)
            cameraView.usePhysicalProperties=tying||shifted||closing||result||whole;
            cameraView.sensorSize=Vector2.one;cameraView.gateFit=Camera.GateFitMode.Vertical;
            cameraView.fieldOfView=F(tying?"camera.closure_fov":"camera.fov","deg");
            cameraView.lensShift=closing&&detailFit?detailFitShift:tying||closing?new Vector2(closureShift,F("camera.closure_shift_y","ratio")):shifted?detailFit&&(currentView=="detail"&&!SealCloseActive||stage==5||stage==10&&currentView=="operative")?detailFitShift:new Vector2(F(currentView=="detail"||SealCloseActive?"camera.exploration_detail_shift_x":"camera.exploration_shift_x","ratio"),currentView=="operative"&&stage>=6&&!SealCloseActive?operativeDrop:0):result||whole?new Vector2((complete?-1:1)*F("camera.exploration_shift_x","ratio"),result?resultDrop:0):Vector2.zero;
            const float wide=1.6f; // width to height of the window the whole-body distance was chosen in; a narrower one stands back
            const float resultWide=1.75f; // the same for the closed wound beside the result card: at 1024x768 its last stitches ran off the window (N191)
            float away=whole||result?distance*Mathf.Max(1,(whole?wide:resultWide)/cameraView.aspect):distance;
            Vector3 offset=Quaternion.Euler(elevation,yaw,0)*new Vector3(0,0,-away);cameraView.transform.position=focus+offset;cameraView.transform.LookAt(focus,Vector3.up);cameraView.transform.position-=cameraView.transform.right*(UltrasoundFraming?0:home?(existing!=null&&existing.Available?F("camera.home_lateral","m"):F("camera.fallback_lateral","m")):F("camera.operative_lateral","m"));existing?.UpdateCameraOcclusion(cameraView.transform.position,focus);
        }
    }
    // -surgeryOrganGrabLog: main-thread wall time per player-loop phase, marked at the start of each phase.
    // phase 0 = Initialization..PreUpdate (includes FixedUpdate and the vsync wait), 1 = Update, 2 = PreLateUpdate, 3 = PostLateUpdate (rendering submit).
    static class PhaseClock
    {
        internal static readonly double[] Ms=new double[4];static long last;static int phase;static bool installed;
        static void Mark(int next){long now=System.Diagnostics.Stopwatch.GetTimestamp();if(last!=0)Ms[phase]+=(now-last)*1000.0/System.Diagnostics.Stopwatch.Frequency;last=now;phase=next;}
        internal static void Install()
        {
            if(installed)return;installed=true;var loop=UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
            for(int i=0;i<loop.subSystemList.Length;i++)
            {
                var type=loop.subSystemList[i].type;
                int p=type==typeof(UnityEngine.PlayerLoop.Initialization)?0:type==typeof(UnityEngine.PlayerLoop.Update)?1:type==typeof(UnityEngine.PlayerLoop.PreLateUpdate)?2:type==typeof(UnityEngine.PlayerLoop.PostLateUpdate)?3:-1;
                if(p<0)continue;var subs=new List<UnityEngine.LowLevel.PlayerLoopSystem>(loop.subSystemList[i].subSystemList??new UnityEngine.LowLevel.PlayerLoopSystem[0]);
                subs.Insert(0,new UnityEngine.LowLevel.PlayerLoopSystem{type=typeof(PhaseClock),updateDelegate=()=>Mark(p)});loop.subSystemList[i].subSystemList=subs.ToArray();
            }
            UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(loop);
        }
    }
}
