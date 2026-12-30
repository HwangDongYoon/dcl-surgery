using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery
{
    // Skin anchors use uploaded patient triangles; deep layers reuse the rendered wound-surface function.
    public sealed class SutureClosureView : IDisposable
    {
        readonly Transform root;readonly Material steel,thread;readonly SutureClosure model;readonly SutureSkinBridge skin;
        readonly SutureSkinBridge.Attachment[] entry,exit,support;readonly SutureSkinBridge.Attachment?[] supportPlus,supportMinus;readonly int count;readonly float fieldZ,z0,z1,halfLength,halfWidth,threadWidth,seamRise,seamHalfWidth,seamDent,cutContactRadius,floatTolerance;
        static readonly bool profileEnabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySkinProfile")>=0;
        // The learner makes the guided stitches; the ones between them are filled in at the spacing of docs/ct-splenectomy/SUTURE_STANDARD.md.
        readonly Func<float,bool,Vector3> layerPoint;readonly Func<float,float> openHalfWidth;readonly float spacing,tagMin,tagMax,tagSpread;SutureSkinBridge.Attachment[][] fillEntry,fillExit;int[] stitchAt;float[][] fillZ;
        readonly List<GameObject> visuals=new List<GameObject>();readonly Action<SutureSkinBridge> rebuildProjection;readonly Func<int,bool,Vector3> layerAnchor;readonly Func<FreeSutureBite,float> deepGap;
        SutureClosureState state;int done;float preview;bool visible;
        Vector3 freeSupportDirection=Vector3.left;
        FreeSutureBite freeStroke;Vector3 freeOrigin;Vector3? freePointer;int appliedRevision=-1;
        int appliedDone=-1;SuturePhase appliedPhase;SutureMethod appliedMethod;bool appliedVisible,appliedFree;float appliedPreview;Vector3[] strokeGuide;Vector3 needleEntry,needleExit;int needleStitch=-1,selectedTool=-1;
        SutureSkinBridge.Attachment[] edgeLeft,edgeRight;int boundaryCount,boundarySamples,boundaryRevision=-1;
        Vector3[] pendingLeft,pendingRight,boundaryLeft,boundaryRight;Color[] pendingEdges,boundaryEdges;Vector2 pendingRange,boundaryRange;
        public SuturePhase Phase=>state.phase;
        public string Label=>layerAnchor!=null?model.Label(state.phase).Replace("피부 가장자리","조직 가장자리"):model.Label(state.phase);
        public float Progress=>preview;
        public int AcceptedSkinRevision=>skin?.AcceptedRevision??0;
        internal (int uploaded,int total) SkinUploadAudit=>skin==null?(0,0):skin.UploadAudit;
        internal int LinkedPullCount=>skin?.LinkedPullCount??0;
        internal int PullMatchingCount=>skin?.PullMatchingCount??0;
        internal bool LinkedPullVerticesMatch()=>skin!=null&&skin.LinkedPullVerticesMatch();
        internal void SetBoundaryValidation(int count){boundaryCount=count;}
        void ValidateBoundaryCandidate(IReadOnlyDictionary<MeshFilter,Vector3[]> candidate)
        {
            if(boundaryCount>2049||!TryCandidateEdgeCurves(boundaryCount,candidate,out var left,out var right)||!Soften(left)||!Soften(right)||!WoundBoundaryResampler.TryPrepareKnots(left,right,out var range,out var edges))
                throw new InvalidOperationException("Skin wound boundary cannot be represented completely; candidate upload rejected");
            pendingLeft=left;pendingRight=right;pendingEdges=edges;pendingRange=range;
        }
        // The edge is read off the skin's triangles, which are coarser than the gap is wide: its width jumped by 1 to 2 mm every 4 to 6 mm, and beside a pulled
        // stitch the gap opened as a diamond (N790). Evened out over about 3.5 mm; the ends stay. Both sides alike, so they cannot cross.
        // Three running means over the edge mirrored at its ends: the shape of a bell 3.5 mm wide, at a cost that does not grow with the window.
        float[] softened;
        bool Soften(Vector3[] edge)
        {
            int last=edge.Length-1;float wide=0.0035f*last/(2*halfLength);int r=Mathf.Min(Mathf.RoundToInt(Mathf.Sqrt(wide*wide+0.25f)-0.5f),last-1);if(r<1)return true;
            if(softened==null||softened.Length!=edge.Length)softened=new float[edge.Length];var x=softened;
            float At(int i)=>i<0?2*x[0]-x[-i]:i>last?2*x[last]-x[2*last-i]:x[i];
            for(int pass=0;pass<3;pass++)
            {
                for(int i=0;i<=last;i++)x[i]=edge[i].x;
                double sum=0;for(int i=1-r;i<=r+1;i++)sum+=At(i);
                for(int i=1;i<last;i++){edge[i].x=(float)(sum/(2*r+1));sum+=At(i+r+1)-At(i-r);}
            }
            return true;
        }
        internal bool TryAcceptedBoundary(out Vector3[] left,out Vector3[] right,out Color[] edges,out Vector2 range)
        {left=boundaryLeft;right=boundaryRight;edges=boundaryEdges;range=boundaryRange;return left!=null&&right!=null&&edges!=null;}
        public bool HasSkinPull=>skin!=null&&skin.HasPull;
        internal bool FrozenSkinPull=>skin!=null&&skin.PullFrozen;
        internal bool CanFreezeSkinPull=>skin!=null&&skin.CanFreezePull;
        internal bool SkinFramesValid=>skin!=null&&skin.OwnsCurrentFrames;
        internal void FreezeSkinPull()=>skin.FreezePull();
        internal bool SkinPullReleased=>skin!=null&&skin.PullReleased;
        internal bool SkinPullAtLimit=>skin!=null&&skin.PullAtLimit;
        public Vector3 SkinPullContact=>skin!=null?skin.PullContact:throw new InvalidOperationException("No skin contact");
        internal bool TrySkinPullNormal(out Vector3 normal){normal=default;return skin!=null&&skin.TryPullContactNormal(out normal);}
        public bool PullAuditValid=>skin!=null&&skin.PullAuditValid;
        public void EndPullAudit()=>skin?.EndPullAudit();
        public (float maximum,bool finite) PullMeshAudit()=>skin==null?(0,true):skin.PullMeshAudit();
        public (float maximum,bool finite) PullAllMeshAudit()=>skin==null?(0,true):skin.PullAllMeshAudit();
        internal float PullNormalsMaxError()=>skin==null?float.PositiveInfinity:skin.PullNormalsMaxError();
        public bool BeginSkinPull(Vector3 point,float step){bool started=skin!=null&&skin.BeginPull(point,step);if(started)appliedRevision=-1;return started;}
        public void MoveSkinPull(Vector3 point)=>skin?.MovePull(point);
        internal bool PullReleasePending=>skin!=null&&skin.PullReleasePending;
        internal Vector3[] PullVerticesForTest()=>skin?.PullVerticesForTest();
        public void ReleaseSkinPull(bool finish=false)=>skin?.ReleasePull(finish);
        public void ResetSkinPull(){skin?.ResetPull();appliedRevision=-1;}
        public void StepSkinPull(float step){skin?.StepPull(step);appliedRevision=-1;}
        public Vector3? PulledSurfacePoint(float x,float z)
        {if(skin==null||!skin.HasPull||!skin.TryBind(x,z,out var attachment))return null;return skin.Position(attachment);}
        public SutureClosureView(Transform parent,IEnumerable<MeshFilter> filters,SurgeryProfile profile,float z,int stitches,Material needleMaterial,Material threadMaterial,Action<SutureSkinBridge> rebuild,Func<int,bool,Vector3> tissueAnchor=null,SurfaceProjection currentProjection=null,Func<FreeSutureBite,float> deepGap=null,int[][] sourceIds=null,Func<float,bool,Vector3> tissuePoint=null,Func<float,float> openHalfWidth=null,float needleDepth=0)
        {
            root=new GameObject("Suture layer").transform;root.SetParent(parent,false);steel=needleMaterial;steel.SetFloat("_Rod",0.35f);steel.SetFloat("_RodShade",.7f); /* a polished round needle with a line of light, not a flat grey strip (N329) */ // two layers in view may draw threads of the same name
            thread=threadMaterial;count=stitches;fieldZ=z;rebuildProjection=rebuild;model=new SutureClosure(profile,needleDepth);
            z0=profile.Get("suture.z_start","m");z1=profile.Get("suture.z_end","m");halfLength=profile.Get("cut.half_length","m");halfWidth=profile.Get("cut.half_width","m")*profile.Get("closure.skin_initial","ratio");threadWidth=profile.Get("suture.width","m");
            floatTolerance=profile.Get("needle.float_tolerance","m");cutContactRadius=profile.Get("exam.cut_contact_radius","m");seamRise=profile.Get("closure.seam_rise","m");seamHalfWidth=profile.Get("closure.seam_half_width","m");seamDent=profile.Get("closure.seam_dent","m");holeColor=new Color(profile.Get("closure.skin_blood_color.r","linear_rgb"),profile.Get("closure.skin_blood_color.g","linear_rgb"),profile.Get("closure.skin_blood_color.b","linear_rgb"));layerAnchor=tissueAnchor;this.deepGap=deepGap;if(layerAnchor==null)skin=new SutureSkinBridge(filters,profile,fieldZ,stitches*2+2,currentProjection,sourceIds);entry=new SutureSkinBridge.Attachment[count];exit=new SutureSkinBridge.Attachment[count];support=new SutureSkinBridge.Attachment[count];supportPlus=new SutureSkinBridge.Attachment?[count];supportMinus=new SutureSkinBridge.Attachment?[count];
            layerPoint=tissuePoint;this.openHalfWidth=openHalfWidth;spacing=SutureStandard.Spacing(profile);(tagMin,tagMax)=SutureStandard.TagRange(profile,layerAnchor==null);tagSpread=profile.Get("suture.tag_spread","deg");
            BindMethod(SutureMethod.Interrupted);
        }
        void BindFills(int[] order)
        {
            stitchAt=new int[count];fillZ=new float[count-1][];for(int i=0;i<count;i++)stitchAt[order!=null?order[i]:i]=i;
            if(skin!=null){fillEntry=new SutureSkinBridge.Attachment[count-1][];fillExit=new SutureSkinBridge.Attachment[count-1][];PlaceFills();}
        }
        // The belly slopes, so the number of stitches follows the length of the tissue and not of the picture from above. Fixed once per row.
        // The deep layers have no surface to measure before their stage is shown.
        void PlaceFills()
        {
            Vector3 Middle(float z)=>skin!=null?(skin.Position(skin.Bind(-(Width(z)+model.Bite),z+fieldZ))+skin.Position(skin.Bind(Width(z)+model.Bite,z+fieldZ)))/2:(layerPoint(z,false)+layerPoint(z,true))/2;
            for(int r=0;r<count-1;r++)
            {
                float from=Mathf.Lerp(z0,z1,(float)r/(count-1)),to=Mathf.Lerp(z0,z1,(r+1f)/(count-1)),length=0;
                for(int i=1;i<=FillSamples;i++)length+=Vector3.Distance(Middle(Mathf.Lerp(from,to,(i-1f)/FillSamples)),Middle(Mathf.Lerp(from,to,(float)i/FillSamples)));
                fillZ[r]=SutureStandard.Between(from,to,length,spacing);if(skin==null)continue;
                fillEntry[r]=Array.ConvertAll(fillZ[r],z=>skin.Bind(-(Width(z)+model.Bite),z+fieldZ));fillExit[r]=Array.ConvertAll(fillZ[r],z=>skin.Bind(Width(z)+model.Bite,z+fieldZ));
            }
        }
        // Free (examination) stitches stand where the learner put them; FreeFills fills in between two that hold both edges.
        int FillCount(int slot)=>state.free||state.method==SutureMethod.Intradermal||slot<0||slot>=count-1||fillZ[slot]==null?0:fillZ[slot].Length;
        Vector3 FillPoint(int slot,int i,bool opposite)=>skin!=null?skin.Position((opposite?fillExit:fillEntry)[slot][i]):Uneven(fillZ[slot][i],opposite,spacing/2,slot*64+i);
        // No hand sets two stitches alike: each stitch of the filled row leans its own way, its two holes up to a sixth of the spacing before and after its place, so the spacing itself stays even (N233).
        // In a deep layer each hole also lies up to a seventh nearer to the cut edge or farther from it: turns of one length looked like printed hatching (N566).
        static float Vary(int stitch)=>2*Mathf.Repeat(Mathf.Sin((stitch+1)*12.9898f)*43758.547f,1)-1;
        Vector3 Uneven(float z,bool opposite,float aside,int stitch)
        {
            z+=(opposite?-spacing:spacing)*0.17f*Vary(stitch);return TissueAt!=null?TissueAt(z,opposite,aside*(1+0.14f*Vary(stitch*3+(opposite?1000:2000)))):layerPoint(z,opposite);
        }
        void Run(List<Vector3> path,int slot,Action<Vector3> dive)
        {
            foreach(var (a,b) in state.free?FreeFills(slot,slot+1):Fills(slot))
            {path.AddRange(Along(path[path.Count-1],a,model.ThreadLift));if(TissueAt!=null){deepHoles.Add((a,b));dive(b);}else path.AddRange(Arc(a,b,-model.Depth,FillSamples));}
        }
        List<(Vector3 entry,Vector3 exit)> Fills(int slot){var row=new List<(Vector3,Vector3)>();for(int i=0;i<FillCount(slot);i++)row.Add((FillPoint(slot,i,false),FillPoint(slot,i,true)));return row;}
        // The learner sets a few guide stitches; the row between two of them runs on in the learner's own bite, slant and depth of hold. A stitch that
        // missed an edge or never came out has no such row beside it, so the fault stays in view.
        List<(Vector3 entry,Vector3 exit)> FreeFills(int i,int j)
        {
            var row=new List<(Vector3,Vector3)>();var from=FreeBite(i);var to=FreeBite(j);
            if(state.method==SutureMethod.Intradermal||i>=done||j>=done||from==null||to==null||!EngagesEdges(from)||!EngagesEdges(to))return row;
            Vector3 Rest(int k,bool opposite)=>skin!=null?(opposite?exit[k]:entry[k]).Rest:Anchor(k,opposite);
            bool Point(bool opposite,float t,out Vector3 point)
            {
                Vector3 a=Rest(i,opposite),b=Rest(j,opposite);float z=Mathf.Lerp(a.z,b.z,t)-fieldZ;point=default;
                // In a deep layer a filled hole lies on the tissue, as far from the cut edge as the learner's holes on its two sides, in passing from one to the other.
                float asideFrom=opposite?from.exitAside:from.entryAside,asideTo=opposite?to.exitAside:to.entryAside;
                if(skin==null&&TissueAt!=null&&asideFrom>=0&&asideTo>=0){point=Uneven(z,opposite,Mathf.Lerp(asideFrom,asideTo,t),i*64+Mathf.RoundToInt(t*63));return true;}
                // Each hole keeps to its own side: one right at the cut edge lies at x = 0, and the sign of that put the row beside it on the other side (N158).
                if(skin==null){point=layerPoint(z,opposite)+Vector3.Lerp(a-layerPoint(a.z-fieldZ,opposite),b-layerPoint(b.z-fieldZ,opposite),t);return true;}
                float x=Mathf.Sign(a.x)*(Width(z)+Mathf.Lerp(Mathf.Abs(a.x)-Width(a.z-fieldZ),Mathf.Abs(b.x)-Width(b.z-fieldZ),t));
                if(!skin.TryBind(x,z+fieldZ,out var at))return false;point=skin.Position(at);return true;
            }
            foreach(float t in SutureStandard.Between(0,1,Vector3.Distance(Rest(i,false),Rest(j,false)),spacing))if(Point(false,t,out var a)&&Point(true,t,out var b))row.Add((a,b));
            return row;
        }
        // Independent stitches may be set in any order, so their row is filled in when the last one is tied; before that it would lie where the next belongs.
        IEnumerable<(Vector3 entry,Vector3 exit)> FreeRow()
        {
            if(done<count)yield break;var order=new List<int>();for(int i=0;i<count;i++)order.Add(i);order.Sort((a,b)=>(FreeBite(a)?.entry.z??0).CompareTo(FreeBite(b)?.entry.z??0));
            for(int k=0;k+1<count;k++)foreach(var stitch in FreeFills(order[k],order[k+1]))yield return stitch;
        }
        // The thread of a deep running line follows the tissue from one turn to the next. A straight line ran through the fat where an examination
        // leaves about 5 cm between the turns (2026-12-25), and under the small humps of the fascia where they are 8 mm apart (2026-12-26).
        Vector3[] Along(Vector3 from,Vector3 to,float height)
        {
            if(layerPoint==null||state.method!=SutureMethod.Continuous)return Arc(from,to,height);
            // From the height of one hole to that of the other: a hole nearer to the edge lies lower than the layer beside it, and the thread fell into it as a hook (N425).
            float drop=from.y-layerPoint(from.z-fieldZ,from.x>0).y,land=to.y-layerPoint(to.z-fieldZ,to.x>0).y;
            var path=new Vector3[(state.free?4:1)*FillSamples+1];
            for(int i=0;i<path.Length;i++){float t=(float)i/(path.Length-1);var p=Vector3.Lerp(from,to,t);if(i>0&&i<path.Length-1)p.y=Mathf.Lerp(layerPoint(p.z-fieldZ,from.x>0).y,layerPoint(p.z-fieldZ,to.x>0).y,t)+Mathf.Lerp(drop,land,t)+height*Mathf.Sqrt(Mathf.Sin(Mathf.PI*t));p.z+=threadWidth*0.9f*Mathf.Sin(from.z*1700)*Mathf.Sin(Mathf.PI*t);path[i]=p;} // a turn bends a little, it is not a rod
            return path;
        }
        // How far across the wound the holes of the tied examination stitches lie from their place in the tissue as it is drawn now (N117). apart: a stitch that
        // was set beside its place on purpose.
        internal string HolesOffEach{get;private set;}="";
        internal float HolesOffEdge(int apart)
        {
            float worst=0;HolesOffEach="";if(layerPoint==null||!state.free)return 0;
            for(int i=0;i<done;i++)if(i!=apart&&FreeBite(i) is FreeSutureBite bite&&EngagesEdges(bite))foreach(bool side in new[]{false,true}){var p=Anchor(i,side);float off=Mathf.Abs(p.x-layerPoint(p.z-fieldZ,p.x>0).x);HolesOffEach+=" "+(i+1)+(side?"right=":"left=")+(off*1000).ToString("F2");worst=Mathf.Max(worst,off);}
            return worst;
        }
        // How far the drawn running line of a deep layer leaves the tissue between two turns: above both edges of the wound and both of the holes it runs between, or below them all.
        // The holes are those of the stitches, not the ends of the drawn line, so a line that floats as a whole is found too; lift raises the line to prove that.
        internal float ThreadOffTissue(float lift=0)
        {
            float worst=0;if(layerPoint==null||state.method!=SutureMethod.Continuous)return 0;
            var turns=Row();foreach(var obj in visuals)
            {
                if(!obj.activeSelf||!obj.name.ToLowerInvariant().Contains("retained continuous strand"))continue;var line=obj.GetComponent<LineRenderer>();if(line.positionCount<2)continue;
                float first=HoleHeight(turns,line.GetPosition(0)),last=HoleHeight(turns,line.GetPosition(line.positionCount-1));
                for(int i=0;i<line.positionCount;i++)
                {
                    var p=line.GetPosition(i);p.y+=lift;if(turns.Exists(t=>p.z>=Mathf.Min(t.entry.z,t.exit.z)-0.001f&&p.z<=Mathf.Max(t.entry.z,t.exit.z)+0.001f))continue; // inside a turn it runs in the tissue
                    float a=layerPoint(p.z-fieldZ,false).y,b=layerPoint(p.z-fieldZ,true).y;worst=Mathf.Max(worst,p.y-Mathf.Max(a,b,first,last),Mathf.Min(a,b,first,last)-p.y);
                }
            }
            return worst;
        }
        // How far the thread of a buried layer stands above the skin where skin lies over it, and which line that is. Every drawn line counts, knots and tails too.
        internal (float over,string where) ThreadOverSkin()
        {
            float worst=float.NegativeInfinity;string where="none";if(SkinOver==null)return (worst,where);
            foreach(var obj in visuals)
            {
                if(!obj.activeSelf||!obj.TryGetComponent<LineRenderer>(out var line)||line.sharedMaterial!=thread||Loose(line.name))continue;
                for(int i=0;i<line.positionCount;i++)
                {
                    var p=line.GetPosition(i);float skinAt=SkinOver(p.x,p.z,Knotted(line.name));if(!float.IsFinite(skinAt))continue;
                    float over=p.y+threadWidth/2-skinAt;if(over>worst){worst=over;where=$"{line.name}[{i}/{line.positionCount}] x={p.x*1000:F1} z={(p.z-fieldZ)*1000:F1} mm";}
                }
            }
            return (worst,where);
        }
        // The height of the hole beside which a drawn line begins or ends.
        static float HoleHeight(List<(Vector3 entry,Vector3 exit)> turns,Vector3 at)
        {
            float best=float.PositiveInfinity,height=at.y;
            foreach(var (a,b) in turns)foreach(var hole in new[]{a,b}){float d=new Vector2(hole.x-at.x,hole.z-at.z).sqrMagnitude;if(d<best){best=d;height=hole.y;}}
            return height;
        }
        const int FillSamples=8;
        // The whole row as it lies in the tissue now, from one end of the wound to the other.
        internal List<(Vector3 entry,Vector3 exit)> Row()
        {
            var row=new List<(Vector3,Vector3)>();
            for(int slot=0;slot<count;slot++){row.Add((Anchor(stitchAt[slot],false),Anchor(stitchAt[slot],true)));if(!state.free)row.AddRange(Fills(slot));else if(state.method==SutureMethod.Continuous&&slot+1<count)row.AddRange(FreeFills(slot,slot+1));}
            if(state.free&&state.method==SutureMethod.Interrupted)row.AddRange(FreeRow());return row;
        }
        // The row as it stands, with stitch i as one that never came out, and the filled stitches on its two sides. The view keeps its own copy of the bites.
        internal (int whole,int broken,int beside) RowWithoutStitchForTest(int i)
        {
            var bite=FreeBite(i);var order=new List<int>();for(int k=0;k<count;k++)order.Add(k);if(state.method==SutureMethod.Interrupted)order.Sort((a,b)=>(FreeBite(a)?.entry.z??0).CompareTo(FreeBite(b)?.entry.z??0));
            int at=order.IndexOf(i),whole=Row().Count,beside=(at>0?FreeFills(order[at-1],i).Count:0)+(at<count-1?FreeFills(i,order[at+1]).Count:0);bool was=bite.emerged;bite.emerged=false;
            try{return (whole,Row().Count,beside);}finally{bite.emerged=was;}
        }
        // One line per filled stitch: tail, knot, thread over the wound, thread through the tissue, tail.
        void FillStitch(Vector3 a,Vector3 b,int seed)
        {
            var knot=a+Vector3.up*model.ThreadLift;Vector3 one=TagEnd(a,b,-1,seed),two=TagEnd(a,b,1,seed);var path=Tag(knot,one,-1,seed);
            for(int i=0;i<=2*FillSamples;i++){float angle=2*Mathf.PI*i/FillSamples;path.Add(knot+new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),Mathf.Sin(angle))*threadWidth);}
            path.AddRange(Over(a,b,2*FillSamples+1));path.AddRange(Arc(b,a,-model.Depth,FillSamples));path.Add(knot);var last=Tag(knot,two,1,seed);last.Reverse();path.AddRange(last);
            Line("Filled independent stitch",path,threadWidth,thread);crossings.Add((a.z+b.z)/2-fieldZ);holes.Add(new Vector4(a.x,a.z-fieldZ,b.x,b.z-fieldZ));
        }
        // The thread lies on the skin, not in it. Where the flank is round, the skin between the two holes is higher than an arc from hole to hole (N98).
        // The number of points is odd, so that one lies on the seam, where the skin is highest.
        Vector3[] Over(Vector3 a,Vector3 b,int samples=0)
        {
            var points=Arc(a+Vector3.up*threadWidth,b+Vector3.up*threadWidth,model.ThreadLift,samples);
            if(SkinUnder!=null)for(int i=0;i<points.Length;i++){float y=SkinUnder(points[i].x,points[i].z);if(float.IsFinite(y))points[i].y=Mathf.Max(points[i].y,y+threadWidth);}
            return points;
        }
        internal Func<float,float,float> SkinUnder; // height of the drawn skin, for the row on it and for loose thread that lies on it
        // How deep the crossing of any finished stitch lies in the skin, in the middle half between its holes (negative: it lies on the skin), and how many were looked at.
        internal (float under,int stitches,string where) CrossingUnderSkin()
        {
            float worst=float.NegativeInfinity;int seen=0;string where="none";
            foreach(var obj in visuals)
            {
                if(!obj.activeSelf||!obj.TryGetComponent<LineRenderer>(out var line)||!line.name.StartsWith("Filled independent")&&!line.name.StartsWith("Locked independent"))continue;
                var top=new float[5];for(int k=0;k<5;k++)top[k]=float.NegativeInfinity;
                for(int i=0;i+1<line.positionCount;i++)for(int k=0;k<5;k++)
                {
                    var a=line.GetPosition(i);var b=line.GetPosition(i+1);float x=(k-2)*model.Bite/4;if((a.x-x)*(b.x-x)>0||a.x==b.x)continue;
                    var p=Vector3.Lerp(a,b,(x-a.x)/(b.x-a.x));top[k]=Mathf.Max(top[k],p.y-SkinUnder(p.x,p.z));
                }
                seen++;foreach(float over in top)if(float.IsFinite(over)&&-over>worst){worst=-over;where=line.name+$" z={(line.GetPosition(0).z-fieldZ)*1000:F1} mm";}
            }
            return (worst,seen,where);
        }
        // Both tails lie beside the wound on the knot's side and lean the same way, so they stay clear of the next stitch. In a deep layer
        // they lean over the wound instead: beside it, near the wound tip, they came out through the skin.
        // Scissors and hands do not repeat themselves: every tail has its own length within the documented range and its own turn about the
        // knot (N14). The turn comes from the number of the stitch, so a tail keeps its shape while the tissue moves.
        // The whole knot of a skin stitch lies turned one way or the other, and each tail bends: equal straight ends in a row read as twigs (N247).
        // A deep knot is not turned: its tails must stay over the wound. The bend is taken off the reach, so the thread itself keeps its length.
        // Both ends of a skin knot bend the same way: bent towards each other they crossed and closed a loop (N313).
        float BendAside(int side,int seed)=>0.22f*Vary(seed*4+11+(layerAnchor==null?0:side));
        const int TagSteps=6;static float Bow(int step){float t=(float)step/TagSteps;return 4*t*(1-t);}
        float BendLength(int side,int seed){float b=BendAside(side,seed),sum=0;for(int i=1;i<=TagSteps;i++){float d=b*(Bow(i)-Bow(i-1));sum+=Mathf.Sqrt(1f/(TagSteps*TagSteps)+d*d);}return sum;}
        // The tail from its end to just before the knot, in one even bow: with a single point in between it had an elbow.
        List<Vector3> Tag(Vector3 knot,Vector3 end,int side,int seed){var along=end-knot;var aside=Vector3.Cross(Vector3.up,along).normalized*(along.magnitude*BendAside(side,seed));var tag=new List<Vector3>();for(int i=TagSteps;i>0;i--){var p=knot+along*((float)i/TagSteps)+aside*Bow(i);p.y=TagHeight(p,knot,(float)i/TagSteps,side,seed);tag.Add(p);}return tag;}
        // A cut end lies down on the skin, up to a millimetre off it. Straight out from the knot it stood in the air over the falling flank and
        // its shadow lay apart from it (N328).
        float TagHeight(Vector3 p,Vector3 knot,float along,int side,int seed)
        {
            if(layerAnchor!=null||SkinUnder==null)return p.y;float y=SkinUnder(p.x,p.z),under=SkinUnder(knot.x,knot.z);if(!float.IsFinite(y)||!float.IsFinite(under))return p.y;
            return y+Mathf.Lerp(Mathf.Max(knot.y-under,threadWidth),threadWidth*(1.7f+0.7f*Vary(seed*5+side)),Mathf.Min(1,2*along));
        }
        Vector3 TagEnd(Vector3 knot,Vector3 other,int side,int seed)
        {
            float R(int salt)=>Mathf.Repeat(Mathf.Sin((seed*4+side+salt)*12.9898f)*43758.547f,1);
            // On the skin the tails point away from the line, each stitch within its own strip: turned along the line they crossed the tails of the
            // next stitch and formed triangles with them (N313). The length stays, so they can still be taken out.
            if(layerAnchor==null)
            {
                float turn=(3+10*Vary(seed*7+3)+side*(5+9*R(2)))*Mathf.Deg2Rad,flat=0.9f;
                float reach=Mathf.Lerp(tagMin,tagMax,R(500))/BendLength(side,seed);var end=knot+new Vector3((knot.x<other.x?-flat:flat)*Mathf.Cos(turn),0.35f*(0.4f+R(1)),flat*Mathf.Sin(turn)).normalized*reach;
                for(int i=0;i<3;i++){end.y=TagHeight(end,knot,1,side,seed);end=knot+(end-knot).normalized*reach;}return end; // the reach is measured down the slope
            }
            var lean=new Vector3(knot.x<other.x?0.8f:-0.8f,0.35f*(0.4f+R(1)),0.35f+0.15f*side).normalized;
            return knot+Vector3.up*model.ThreadLift+Quaternion.AngleAxis(tagSpread*(2*R(2)-1),Vector3.up)*lean*(Mathf.Lerp(tagMin,tagMax,R(500))/BendLength(side,seed));
        }
        void BindMethod(SutureMethod method)
        {
            if(layerAnchor!=null){BindFills(null);needleStitch=-1;return;}
            // Interrupted skin stitches go centre first, then the middle of the longest gap left (surgery lecture, user 2026-12-04); stitch i sits
            // at slot order[i] of the evenly spaced row. Continuous and intradermal lines run end to end.
            var order=method==SutureMethod.Interrupted?SutureClosure.CentreFirstOrder(count):null;BindFills(order);
            for(int i=0;i<count;i++)
            {
                float a=Mathf.Lerp(z0,z1,method==SutureMethod.Intradermal?(float)i/count:(float)(order!=null?order[i]:i)/(count-1));
                float b=method==SutureMethod.Intradermal?Mathf.Lerp(z0,z1,(float)(i+1)/count):a;
                float side=method==SutureMethod.Intradermal&&i%2!=0?1:-1;
                entry[i]=skin.Bind(side*(Width(a)+model.Bite),a+fieldZ);
                float supportZ=(a+b<z0+z1?Mathf.Max(a,b)+model.SupportPathOffset:Mathf.Min(a,b)-model.SupportPathOffset)+fieldZ;
                support[i]=skin.Bind(SupportX(a,supportZ-fieldZ),supportZ);
                // Bites across the incision lay the holder hand along it on the surgeon's right of the stitch, so the support patch goes
                // to the surgeon's left z side (TrySupportTarget); the mid-ward patch of the second half lay under the holder hand.
                supportPlus[i]=supportMinus[i]=null;
                if(method!=SutureMethod.Intradermal)
                {
                    if(model.InDrapeWindow(a+model.SupportPathOffset)&&skin.TryBind(SupportX(a,a+model.SupportPathOffset),a+model.SupportPathOffset+fieldZ,out var plus))supportPlus[i]=plus;
                    if(model.InDrapeWindow(a-model.SupportPathOffset)&&skin.TryBind(SupportX(a,a-model.SupportPathOffset),a-model.SupportPathOffset+fieldZ,out var minus))supportMinus[i]=minus;
                }
                exit[i]=skin.Bind((method==SutureMethod.Intradermal?side:1)*(Width(b)+model.Bite),b+fieldZ);
            }
            needleStitch=-1;
        }
        // The left hand steadies skin that shows in the drape window. At the full offset it pressed on skin under the cloth beside the window, so the
        // hand stood in an empty pinch over the drape (seen on the pictures of PR 574).
        float SupportX(float stitch,float z)=>Mathf.Max(Width(stitch)+model.Bite,Mathf.Min(Width(stitch)+model.Bite+model.SupportOffset,model.DrapeWindowHalf(z)-0.008f));
        float Width(float z)=>WoundOutline.HalfWidth(z,halfWidth,halfLength);
        internal float RestOpeningHalfWidth(float z)=>Width(z);
        FreeSutureBite FreeBite(int index)=>index==done&&freeStroke!=null?freeStroke:state?.Bite(index);
        public Vector3 Anchor(int index,bool opposite)
        {
            var bite=FreeBite(index);
            if(state!=null&&state.free&&bite!=null&&layerAnchor!=null)
            {var point=opposite&&bite.emerged?bite.actualExit:bite.entry;float amount=index<done?bite.approximation:state.phase>=SuturePhase.Approximate?(state.phase==SuturePhase.Approximate?preview:bite.approximation):0;
             // The holes ride on the tissue: each keeps its distance from the cut edge, however far the stitches beside it have closed the gap already (N117).
             float aside=opposite?bite.exitAside:bite.entryAside;if(EngagesEdges(bite))if(TissueAt!=null&&aside>=0)point=Vector3.Lerp(point,TissueAt(point.z-fieldZ,opposite,aside),amount);else point.x=Drawn(point.x,point.z,model.Approximation*amount);return point;}
            return layerAnchor!=null?layerAnchor(index,opposite):skin.Position(opposite?exit[index]:entry[index]);
        }
        // The tissue moves inwards as far as its cut edge does, so a hole beside the edge keeps its distance from the line.
        float Drawn(float x,float z,float amount)=>Mathf.Sign(x)*Mathf.Max(Mathf.Abs(x)*(1-amount),Mathf.Abs(x)-(openHalfWidth!=null?openHalfWidth(z-fieldZ):Mathf.Abs(x))*amount);
        void BindFree()
        {
            if(skin==null||state==null||!state.free)return;
            for(int i=0;i<count;i++)
            {var b=FreeBite(i);if(b==null)continue;entry[i]=skin.Bind(b.entry.x,b.entry.z);var realized=b.emerged?b.actualExit:b.entry;exit[i]=skin.Bind(realized.x,realized.z);float a=b.entry.z-fieldZ,c=b.exit.z-fieldZ;float z=a+c<z0+z1?Mathf.Max(a,c)+model.SupportPathOffset:Mathf.Min(a,c)-model.SupportPathOffset;support[i]=skin.Bind(SupportX(a,z),z+fieldZ);}
        }
        public bool CanChoose(Vector3 point)
        {if(skin==null)return true;return skin.TryBind(point.x,point.z,out _)&&Mathf.Abs(point.x)>=Width(point.z-fieldZ)*Opening(point.z-fieldZ);}
        public void SetFreePointer(Vector3 point){if(freePointer==point)return;freePointer=point;if(state!=null&&state.free)Draw();}
        public void BeginFree(Vector3 point)
        {freeOrigin=point;freeStroke=state.phase==SuturePhase.Contact?new FreeSutureBite{entry=point,exit=point,tip=point,direction=Vector3.right,depth=state.depth,entryAside=Aside(point)}:state.Bite(done)?.Copy();BindFree();Draw();}
        // The place in a deep layer beside a hole of the row, that far from the cut edge, as the tissue lies now.
        internal Func<float,bool,float,Vector3> TissueAt;
        float Aside(Vector3 p)=>layerPoint!=null?Mathf.Max(0,Mathf.Abs(p.x)-Mathf.Abs(layerPoint(p.z-fieldZ,p.x>0).x)+spacing/2):-1;
        // Tissue between the needle holes of this layer and the inner face of the wall, at a place under the pointer.
        internal Func<Vector3,float> TissueLeft;
        // Height of the skin that lies over a buried layer at a place. Where the wound is open: NaN, or the level of the skin across it when asked for.
        internal Func<float,float,bool,float> SkinOver;bool settled;readonly List<(LineRenderer line,Vector3[] laid)> tied=new List<(LineRenderer line,Vector3[] laid)>();
        internal List<Vector3> TiedPointsForTest(){var points=new List<Vector3>();foreach(var (line,_) in tied)if(line.gameObject.activeInHierarchy&&line.enabled)for(int i=0;i<line.positionCount;i++)points.Add(line.GetPosition(i));return points;}
        // Drawn again since the last Bury.
        internal bool Relaid{get;private set;}
        // Every point is measured from where the stitch laid it, so it goes down as the tissue closes over it and comes back as that opens again. The row
        // itself is not drawn again for that: during a pull that cost 8 to 14 ms in every frame, growing with each stitch (N71, 2026-12-27).
        // within: only the points between these two z, the others stay as they are drawn.
        internal void Bury(Vector2? within=null)
        {
            Relaid=false;if(SkinOver==null||!visible)return;
            foreach(var (line,laid) in tied)
            {
                bool Moves(Vector3 p)=>!within.HasValue||p.z>=within.Value.x&&p.z<=within.Value.y;
                if(!Array.Exists(laid,Moves))continue;
                string name=line.name;var points=new Vector3[laid.Length];if(within.HasValue)line.GetPositions(points);
                for(int i=0;i<laid.Length;i++)if(Moves(laid[i]))points[i]=Buried(name,laid[i]);line.SetPositions(points);
            }
        }
        // Tied thread of a buried layer stays under the skin beside the wound. At the wound tips a knot is higher than the tissue over it, and an
        // examination stitch lies at the height of the wound edge while the flank falls away beside it.
        // Knots and cut tails stay below the skin in the opening too: a tail that stands up there is seen in front of the skin behind it. The turns there
        // lie open on the tissue.
        static bool Knotted(string name)=>name.Contains("knot")||name.Contains("tails");
        // A learner's uncut tail or a strand that never came out of the tissue does stand above the skin.
        static bool Loose(string name)=>name.StartsWith("Uncut",StringComparison.Ordinal)||name.StartsWith("Loose",StringComparison.Ordinal);
        Vector3 Buried(string name,Vector3 p){float skinAt=SkinOver(p.x,p.z,Knotted(name));if(float.IsFinite(skinAt))p.y=Mathf.Min(p.y,skinAt-1.5f*threadWidth);return p;}
        public void MoveFree(Vector3 point,float depth)
        {
            if(freeStroke==null)return;var b=freeStroke;var delta=point-b.tip;
            if(state.phase==SuturePhase.Contact)b.exit=point;
            else if(state.phase==SuturePhase.Drive)
            {b.depth=depth;b.maximumDepth=Mathf.Max(b.maximumDepth,depth);if(TissueLeft!=null&&depth>TissueLeft(point))b.pastWall=true;if(delta.sqrMagnitude>0)b.direction=delta.normalized;}
            freePointer=point;b.tip=point;preview=state.phase==SuturePhase.Contact?0:Mathf.Clamp01(Vector3.Distance(point,freeOrigin)/model.PullDistance);
            BindFree();Draw();
        }
        public FreeSutureBite FinishFree(Vector3 point,float depth)
        {
            if(freeStroke==null)return null;MoveFree(point,depth);var b=freeStroke.Copy();
            if(state.phase==SuturePhase.Contact){b.tip=b.entry;b.direction=b.exit-b.entry;if(b.direction==Vector3.zero)b.direction=Vector3.right;}
            else if(state.phase==SuturePhase.Drive){b.driven=true;b.exitError=Vector3.Distance(b.tip,b.exit);b.exitObserved=true;b.actualExit=b.tip;b.exitAside=Aside(b.tip);b.emerged=b.maximumDepth>floatTolerance&&depth<=floatTolerance;}
            else if(state.phase==SuturePhase.PullThrough)b.pull=preview;
            else if(state.phase==SuturePhase.Approximate){b.approximation=preview;float z=(b.entry.z+b.exit.z)/2-fieldZ;b.residualGap=skin!=null?Opening(z)*Width(z)*2:deepGap!=null?deepGap(b):throw new InvalidOperationException("Deep tissue gap measurement unavailable");}
            else if(state.phase==SuturePhase.Knot)b.tail=b.tip;
            else if(state.phase==SuturePhase.Cut){b.cut=true;b.cutError=Vector3.Distance(point,KnotPoint(done));}
            return b;
        }
        Vector3 FreeNeedle(float fraction)
        {
            var b=FreeBite(done);var origin=Vector3.zero;var end=Vector3.right*(model.Bite*2);
            var tip=model.NeedlePoint(origin,end,0,0);var tangent=model.NeedleTangent(origin,end,0,0);
            var rotation=Quaternion.FromToRotation(tangent,b.direction==Vector3.zero?Vector3.right:b.direction);
            return (freePointer??b.tip)+rotation*(model.NeedlePoint(origin,end,0,fraction)-tip);
        }
        public void Apply(SutureClosureState value,int completed,bool show,float amount=0)
        {
            if(appliedRevision==value.revision&&freeStroke==null&&(!HasSkinPull||FrozenSkinPull)&&appliedDone==completed&&appliedPhase==value.phase&&appliedMethod==value.method&&appliedVisible==show&&appliedPreview==amount)return;
            Relaid=true;
            bool profile=profileEnabled&&HasSkinPull;long profileStart=profile?System.Diagnostics.Stopwatch.GetTimestamp():0,skinEnd=profileStart;
            var previousState=state;int previousDone=done,previousNeedleStitch=needleStitch;float previousPreview=preview;bool previousVisible=visible;var previousNeedleEntry=needleEntry;var previousNeedleExit=needleExit;
            if(value.method!=appliedMethod||value.free!=appliedFree||value.free&&freeStroke==null)BindMethod(value.method);
            if(!show||!previousVisible||completed!=previousDone)skin?.ForgetValid();
            state=value.Copy();done=completed;preview=Mathf.Clamp01(amount);visible=show;BindFree();
            var drivers=new List<SutureSkinBridge.Driver>();
            if(visible&&skin!=null)
            {
                for(int i=0;i<done;i++)drivers.Add(Approximation(i,state.free&&state.Bite(i)!=null?state.Bite(i).approximation:1,true));
                if(done<count)
                {
                    if(state.phase>=SuturePhase.Approximate)drivers.Add(Approximation(done,state.phase==SuturePhase.Approximate?preview:state.free&&FreeBite(done)!=null?FreeBite(done).approximation:1,false));
                    float contact=model.ContactAmount(state.phase,preview);
                    if(contact>0)drivers.Add(new SutureSkinBridge.Driver("contact/"+done,entry[done],exit[done],Vector3.down*model.Dimple,Vector3.zero,model.RadiusZ,contact,false));
                }
            }
            Action<IReadOnlyDictionary<MeshFilter,Vector3[]>> validate=visible&&skin!=null&&boundaryCount>1?ValidateBoundaryCandidate:null;
            Vector3 heldEntry=default,heldExit=default;bool hasHeld=false;
            try
            {
                if(!state.free&&visible&&done<count&&!(state.phase<=SuturePhase.Drive&&(preview==0||state.phase==SuturePhase.Contact))&&needleStitch!=done&&skin!=null)
                {
                    var held=new List<SutureSkinBridge.Driver>();for(int i=0;i<done;i++)held.Add(Approximation(i,1,true));
                    held.Add(new SutureSkinBridge.Driver("contact/"+done,entry[done],exit[done],Vector3.down*model.Dimple,Vector3.zero,model.RadiusZ,1,false));
                    skin.Apply(held,null,candidate=>{validate?.Invoke(candidate);heldEntry=skin.CandidatePosition(entry[done],candidate);heldExit=skin.CandidatePosition(exit[done],candidate);hasHeld=true;},false);
                }
                // Phase changes that keep the same drivers (knot, cut, lock) recompose the same mesh; the accepted mesh and boundary stand (H112).
                bool unchanged=skin!=null&&skin.MatchesCommitted(drivers)&&(validate==null||boundaryLeft!=null&&boundarySamples==boundaryCount&&boundaryRevision==skin.AcceptedRevision);
                if(!unchanged)
                {
                    skin?.Apply(drivers,null,validate);
                    if(validate!=null){boundaryLeft=pendingLeft;boundaryRight=pendingRight;boundaryEdges=pendingEdges;boundaryRange=pendingRange;boundarySamples=boundaryCount;boundaryRevision=skin.AcceptedRevision;}
                }
            }
            catch(Exception e)
            {
                state=previousState;done=previousDone;preview=previousPreview;visible=previousVisible;
                if(previousState!=null&&previousState.method!=value.method)BindMethod(previousState.method);
                needleStitch=previousNeedleStitch;needleEntry=previousNeedleEntry;needleExit=previousNeedleExit;
                throw new InvalidOperationException("Skin response rejected phase="+value.phase+" retained="+completed+" method="+value.method+" upload=UNKNOWN acceptedCacheUnchanged=true",e);
            }
            if(profile)skinEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            // Preset bites are bound from the start, so the current and next stitch's fields solve in the background before their release.
            // ponytail: free (trial) bites are chosen by the learner and still solve on release; prewarm them once both ends are placed if that path matters.
            if(skin!=null&&visible&&!state.free)PrewarmNext();
            // "Next stage" ties all remaining stitches at once and needs only their approximation; they wait behind the two above.
            if(skin!=null&&visible&&!state.free)for(int i=done+2;i<count;i++)skin.Prewarm(new[]{Approximation(i,1,false)},true);
            if(visible&&(state.phase==SuturePhase.PullThrough||state.phase==SuturePhase.Approximate||HasSkinPull&&!FrozenSkinPull))skin?.HoldLaterSolves();if(!visible)skin?.DropWaitingSolves();
            if(!state.free&&visible&&done<count)
            {
                if(state.phase<=SuturePhase.Drive&&(preview==0||state.phase==SuturePhase.Contact))
                {needleEntry=Anchor(done,false);needleExit=Anchor(done,true);needleStitch=done;}
                else if(needleStitch!=done)
                {
                    // Reconstruct the held bite without uploading an intermediate patient mesh.
                    if(skin!=null){if(!hasHeld)throw new InvalidOperationException("Held needle candidate missing");needleEntry=heldEntry;needleExit=heldExit;}
                    else{needleEntry=Anchor(done,false);needleExit=Anchor(done,true);}needleStitch=done;
                }
            }
            else needleStitch=-1;
            long projectionStart=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;if(skin!=null){rebuildProjection(skin);skin.ProjectionRefreshed();}long projectionEnd=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;Draw();
            if(profile){double unit=1000.0/System.Diagnostics.Stopwatch.Frequency;Debug.Log("DCL_SKIN_CLOSURE_PROFILE skinMs="+((skinEnd-profileStart)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" otherMs="+((projectionStart-skinEnd)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" projectionMs="+((projectionEnd-projectionStart)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" drawMs="+((System.Diagnostics.Stopwatch.GetTimestamp()-projectionEnd)*unit).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));}
            appliedFree=value.free;appliedRevision=value.revision;appliedDone=done;appliedPhase=value.phase;appliedMethod=value.method;appliedVisible=show;appliedPreview=amount;
        }
        void PrewarmNext(){for(int i=done;i<Mathf.Min(done+2,count);i++)skin.Prewarm(new[]{new SutureSkinBridge.Driver("contact/"+i,entry[i],exit[i],Vector3.down*model.Dimple,Vector3.zero,model.RadiusZ,1,false),Approximation(i,1,false)});} // contact is needed first
        // Before this layer is shown, once the layer under it is tied: a learner who takes the needle holder and goes straight for the skin met the
        // first field half solved, and that frame took 0.3 to 0.4 s on Windows (issue 236). The fields are found by their place in the skin at rest,
        // the pull and the reach, so another suture method or bite asks for others.
        internal void PrewarmFirst(){if(skin!=null&&!visible&&state!=null&&!state.free)PrewarmNext();}
        bool EngagesEdges(FreeSutureBite b)=>b.emerged&&(state.method==SutureMethod.Intradermal?!b.ActualAcross:b.ActualAcross);
        SutureSkinBridge.Driver Approximation(int i,float amount,bool locked)
        {var a=entry[i].Rest;var b=exit[i].Rest;if(state.free&&FreeBite(i)!=null&&!EngagesEdges(FreeBite(i)))amount=0;var da=Vector3.right*(-Mathf.Sign(a.x)*Width(a.z-fieldZ)*model.Approximation);var db=Vector3.right*(-Mathf.Sign(b.x)*Width(b.z-fieldZ)*model.Approximation);return new SutureSkinBridge.Driver("skin/"+i,entry[i],exit[i],da,db,model.RadiusZ,amount,locked);}
        public float Opening(float z)
        {
            if(!visible)return 1;return MeasuredOpening(z);
        }
        // Every stitch holds both skin edges together. Guided stitches always do; a free one may miss an edge or be pulled only part of the way.
        internal bool EdgesHeld()
        {
            if(state==null)return false;if(!state.free)return true;
            for(int i=0;i<count;i++){var b=FreeBite(i);if(b==null||!b.emerged||!b.ActualAcross||b.approximation<0.99f)return false;}
            return true;
        }
        internal float WidestGap(){float widest=0;for(int i=1;i<200;i++){float z=Mathf.Lerp(-halfLength,halfLength,i/200f);widest=Mathf.Max(widest,MeasuredOpening(z)*2*Width(z));}return widest;}
        internal float MeasuredOpening(float z)
        {
            float w=Width(z);if(w==0)return 1;
            var edges=SkinEdges(z);return Mathf.Clamp01((edges.right-edges.left)/(2*w));
        }
        internal (float left,float right) SkinEdges(float z)
        {float w=Width(z);var a=skin.Bind(-w,z+fieldZ);var b=skin.Bind(w,z+fieldZ);return (skin.Position(a).x,skin.Position(b).x);}
        internal bool TrySkinEdgePositions(float z,out Vector3 left,out Vector3 right)
        {
            left=right=default;float w=Width(z);
            if(skin==null||!skin.TryBind(-w,z+fieldZ,out var a)||!skin.TryBind(w,z+fieldZ,out var b))return false;
            left=skin.Position(a);right=skin.Position(b);
            return float.IsFinite(left.x)&&float.IsFinite(left.y)&&float.IsFinite(left.z)&&float.IsFinite(right.x)&&float.IsFinite(right.y)&&float.IsFinite(right.z)&&left.x<=right.x;
        }
        internal SutureSkinBridge SkinForTest=>skin;
        internal bool TryCurrentEdgeCurves(int count,out Vector3[] left,out Vector3[] right)=>TryEdgeCurves(count,null,out left,out right);
        internal bool TryCandidateEdgeCurves(int count,IReadOnlyDictionary<MeshFilter,Vector3[]> candidate,out Vector3[] left,out Vector3[] right)
        {if(candidate==null){left=right=null;return false;}return TryEdgeCurves(count,candidate,out left,out right);}
        bool TryEdgeCurves(int count,IReadOnlyDictionary<MeshFilter,Vector3[]> candidate,out Vector3[] left,out Vector3[] right)
        {
            left=right=null;if(skin==null||!skin.OwnsCurrentFrames||count<2)return false;
            if(edgeLeft==null||edgeLeft.Length!=count)
            {
                var a=new SutureSkinBridge.Attachment[count];var b=new SutureSkinBridge.Attachment[count];
                for(int i=0;i<count;i++)
                {
                    float z=Mathf.Lerp(-halfLength,halfLength,(float)i/(count-1)),w=Width(z);
                    if(!skin.TryBind(-w,z+fieldZ,out a[i])||!skin.TryBind(w,z+fieldZ,out b[i]))return false;
                }
                edgeLeft=a;edgeRight=b;
            }
            var l=new Vector3[count];var r=new Vector3[count];
            for(int i=0;i<count;i++)
            {
                l[i]=candidate==null?skin.Position(edgeLeft[i]):skin.CandidatePosition(edgeLeft[i],candidate);r[i]=candidate==null?skin.Position(edgeRight[i]):skin.CandidatePosition(edgeRight[i],candidate);
                if(!float.IsFinite(l[i].x)||!float.IsFinite(l[i].y)||!float.IsFinite(l[i].z)||!float.IsFinite(r[i].x)||!float.IsFinite(r[i].y)||!float.IsFinite(r[i].z)||l[i].x>r[i].x||i>0&&(l[i].z<=l[i-1].z||r[i].z<=r[i-1].z))return false;
            }
            left=l;right=r;return true;
        }
        internal string EdgeStationAudit(int count)
        {
            bool cached=TryCurrentEdgeCurves(count,out var cachedLeft,out var cachedRight);int missing=0,crossedZ=0,mismatches=0;bool hasPrevious=false;Vector3 previousLeft=default,previousRight=default;
            for(int i=0;i<count;i++)
            {
                float z=Mathf.Lerp(-halfLength,halfLength,(float)i/(count-1));
                if(!TrySkinEdgePositions(z,out var left,out var right)){missing++;continue;}
                if(cached&&(!left.Equals(cachedLeft[i])||!right.Equals(cachedRight[i])))mismatches++;
                if(hasPrevious&&(left.z<=previousLeft.z||right.z<=previousRight.z))crossedZ++;
                previousLeft=left;previousRight=right;hasPrevious=true;
            }
            float error=0;Vector2 uncovered=default;bool resampled=cached&&WoundBoundaryResampler.TryPrepare(cachedLeft,cachedRight,count,out _,out _,out error,out uncovered);
            return "stations="+count+" missing="+missing+" nonmonotonic="+crossedZ+" cached="+cached+" mismatches="+mismatches+" uniformBaseline="+resampled+(resampled?" uniformBaselineError="+error.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" uniformBaselineUncovered="+uncovered.ToString("R"):"");
        }
        internal string OpeningAudit()
        {
            var samples=new[]{z0,(z0+z1)/2,z1};var rows=new List<string>();
            foreach(float z in samples){var edges=SkinEdges(z);rows.Add("z="+z.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",mask="+Opening(z).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",actual="+MeasuredOpening(z).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",left="+edges.left.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",right="+edges.right.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",width="+(2*Width(z)).ToString("R",System.Globalization.CultureInfo.InvariantCulture));}
            return string.Join(";",rows);
        }
        Vector3 KnotPoint(int index)=>Anchor(index,state.method!=SutureMethod.Interrupted&&index==count-1);
        public void BeginStroke(){strokeGuide=Guide();}
        public void EndStroke(){skin?.ForgetValid();strokeGuide=null;freeStroke=null;freePointer=null;cutPointer=null;appliedRevision=-1;}
        // Centre of one stitch's whole guided gesture: entry, exit, then the two pulls along +x.
        public Vector3 GestureCentre(int index){var a=Anchor(index,false);var end=Anchor(index,true)+Vector3.right*model.PullDistance*2;return (a+end)/2;}
        public Vector3 PullEnd(int index)=>Anchor(index,true)+Vector3.right*model.PullDistance*2;
        public Vector3[] Guide()
        {
            if(strokeGuide!=null)return strokeGuide;
            if(done>=count)return Array.Empty<Vector3>();var a=Anchor(done,false);var b=Anchor(done,true);
            switch(state.phase)
            {
                case SuturePhase.Contact:return new[]{a};
                case SuturePhase.Cut:return new[]{KnotPoint(done)};
                case SuturePhase.Drive:return new[]{a,b};
                case SuturePhase.PullThrough:return new[]{b,b+Vector3.right*model.PullDistance};
                case SuturePhase.Approximate:return new[]{b+Vector3.right*model.PullDistance,b+Vector3.right*model.PullDistance*2};
                default:return new[]{b+Vector3.right*model.PullDistance*2,KnotPoint(done)};
            }
        }
        public float StrokeProgress(Vector2 pointer,Camera camera)
        {
            var path=Guide();if(path.Length==1)return 1;
            Vector2 a=camera.WorldToScreenPoint(path[0]),b=camera.WorldToScreenPoint(path[1]);
            return model.StrokeProgress(Vector2.Dot(pointer-a,b-a)/(b-a).sqrMagnitude);
        }
        public bool AtEnd(Vector2 pointer,Camera camera,float acquire)
        {if(!state.free&&state.phase==SuturePhase.Cut)return NearCutTail(pointer,camera,acquire,out _);var path=Guide();return path.Length>0&&Vector2.Distance(pointer,camera.WorldToScreenPoint(path[path.Length-1]))<acquire&&(path.Length==1||StrokeProgress(pointer,camera)>=1);}
        public void Preview(float amount)=>Apply(state,done,visible,amount);
        public void CancelPreview()=>Apply(state,done,visible);
        Vector3[] Arc(Vector3 a,Vector3 b,float lift,int samples=0)
        {
            var points=new Vector3[samples>0?samples:model.Samples];
            for(int i=0;i<points.Length;i++){float t=(float)i/(points.Length-1);points[i]=Vector3.Lerp(a,b,t)+Vector3.up*(Mathf.Sin(t*Mathf.PI)*lift);}
            return points;
        }
        // Loose thread is limp: between two held points it sags to the side as much as up, and the end that nothing holds lies on the skin in a soft bend (N118).
        Vector3[] Limp(Vector3 a,Vector3 b,float slack)
        {
            var points=Arc(a,b,0.4f*slack);for(int i=0;i<points.Length;i++)points[i]+=Vector3.forward*(Mathf.Sin((float)i/(points.Length-1)*Mathf.PI)*0.9f*slack);return points;
        }
        // Where a thread that leaves a deep hole first meets the skin beside the wound: it climbs the wall to there and goes over the edge.
        bool Rim(Vector3 from,Vector3 to,out Vector3 rim)
        {
            rim=to;if(SkinOver==null)return false;float reach=Vector2.Distance(new Vector2(from.x,from.z),new Vector2(to.x,to.z));
            for(float s=0.001f;s<reach;s+=0.001f)
            {
                var p=Vector3.Lerp(from,to,s/reach);float y=SkinOver(p.x,p.z,false);if(!float.IsFinite(y))continue;
                if(p.y>=y+threadWidth)return false;rim=new Vector3(p.x,y+threadWidth,p.z);return true;
            }
            return false;
        }
        Vector3 OnSkin(Vector3 p){float y=SkinOver!=null?SkinOver(p.x,p.z,false):float.NaN;if(float.IsFinite(y))p.y=Mathf.Max(p.y,y+threadWidth);return p;}
        // The hole lies half a bite beside the edge, so the way up keeps that far towards the open wound: straight, it ran inside the fat.
        Vector3[] Climb(Vector3 a,Vector3 b)
        {
            var points=Arc(a,b,2*threadWidth);var open=Vector3.left*(Mathf.Sign(a.x+b.x)*model.Bite/2);
            for(int i=0;i<points.Length;i++)points[i]+=open*Mathf.Sin((float)i/(points.Length-1)*Mathf.PI);return points;
        }
        // From a hole to the eye of the needle. A straight line there went through the fat and came out in the middle of the skin (N383).
        List<Vector3> Lead(Vector3 hole,Vector3 eye,float slack)
        {
            var path=new List<Vector3>();var from=hole;if(Rim(hole,eye,out var rim)){path.AddRange(Climb(hole,rim));from=rim;}
            int start=path.Count;path.AddRange(Limp(from,eye,slack));if(start>0)
            {
                // A slack thread bends over the edge, a drawn one has its corner there.
                float bend=0.5f*Mathf.Clamp01(slack/model.Slack);
                for(int pass=0;pass<12;pass++)for(int i=start-model.Samples/4;i<path.Count-1;i++)path[i]=Vector3.Lerp(path[i],(path[i-1]+path[i+1])*0.5f,bend);
            }
            for(int i=Mathf.Max(start,1);i<path.Count;i++)path[i]=OnSkin(path[i]);return path;
        }
        Vector3[] LooseEnd(Vector3 hole,float length)
        {
            // Out of a deep layer the end climbs the wall and lies on the skin; it lay in the wall (N384).
            if(Rim(hole,hole+Vector3.left*length,out var rim))
            {
                var over=new List<Vector3>();float left=Mathf.Max(length-Vector3.Distance(hole,rim),0.4f*length);const int parts=24;
                for(int i=parts;i>0;i--){float t=(float)i/parts;var p=rim+new Vector3(-t,0,0.3f*Mathf.Sin(t*4.2f)*t)*left;float y=SkinOver(p.x,p.z,false);if(float.IsFinite(y))p.y=y+threadWidth;over.Add(p);}
                over.AddRange(Climb(rim,hole));return over.ToArray();
            }
            var points=new Vector3[model.Samples];
            for(int i=0;i<points.Length;i++)
            {
                float t=1-(float)i/(points.Length-1);var p=hole+new Vector3(-t,0,0.3f*Mathf.Sin(t*4.2f)*t)*length;float y=SkinUnder!=null?SkinUnder(p.x,p.z):float.NaN;
                if(float.IsFinite(y))p.y=Mathf.Lerp(hole.y,y+threadWidth,Mathf.Clamp01(5*t));points[i]=p;
            }
            return points;
        }
        // Only the last part runs to a point: narrowing over the whole length, the needle was thinner than its thread (N279).
        static readonly AnimationCurve NeedleTaper=new AnimationCurve(new Keyframe(0,.05f,0,4),new Keyframe(.25f,1,0,0),new Keyframe(1,1,0,0));
        LineRenderer Line(string name,IReadOnlyList<Vector3> points,float width,Material material)
        {
            var obj=new GameObject(name);obj.transform.SetParent(root,false);visuals.Add(obj);var line=obj.AddComponent<LineRenderer>();line.useWorldSpace=true;line.sharedMaterial=material;line.positionCount=points.Count;line.widthMultiplier=width;line.numCapVertices=3;line.generateLightingData=true;line.shadowCastingMode=ShadowCastingMode.Off;
            bool under=settled&&material==thread&&!Loose(name);if(material==thread&&!under||material==steel)line.shadowCastingMode=ShadowCastingMode.On; // what lies free throws a shadow: without it the thread looked drawn on the picture (N280)
            if(under)tied.Add((line,points.ToArray()));for(int i=0;i<points.Count;i++)line.SetPosition(i,under?Buried(name,points[i]):points[i]);
            if(material==thread&&!under&&ShadeSkin!=null)Shade(points,width);
            return line;
        }
        // The thread is thinner than a cell of the shadow map, so none of its shadow reached the skin (N712). Drawn instead: a dark line where the lamp
        // throws it on the skin, full where the thread lies on it, gone where it floats 1.5 cm above (from 3 cm it fell on the edge of the drape) or passes over the open wound.
        internal Func<float,float,float> ShadeSkin;internal Func<Vector3> LampWay;static Material shadeMaterial;
        void Shade(IReadOnlyList<Vector3> points,float width)
        {
            const float gone=0.015f;var run=new float[points.Count];for(int i=1;i<run.Length;i++)run[i]=run[i-1]+Vector3.Distance(points[i-1],points[i]);
            float length=run[run.Length-1];var way=LampWay();if(length<=0||way.y>-0.2f)return;int parts=Mathf.Clamp(Mathf.CeilToInt(length/0.002f),4,60);
            var at=new Vector3[parts+1];var wide=new Keyframe[parts+1];var on=new bool[parts+1];bool any=false;int k=1;
            for(int i=0;i<=parts;i++)
            {
                float s=length*i/parts;while(k<run.Length-1&&run[k]<s)k++;var p=Vector3.Lerp(points[k-1],points[k],Mathf.InverseLerp(run[k-1],run[k],s));
                float y=ShadeSkin(p.x,p.z),above=float.IsFinite(y)&&p.y>y-0.0015f?Mathf.Max(p.y-y,0):gone;bool lies=above<gone;var q=lies?p-way*(above/way.y):p;y=ShadeSkin(q.x,q.z);lies&=float.IsFinite(y);
                if(lies)q.y=y+0.0004f;at[i]=q;any|=on[i]=lies;wide[i]=new Keyframe((float)i/parts,lies?1-above/gone:0);
            }
            if(!any)return;
            // A point without shade waits at its neighbour that has one: left in the air, it drew a long thin wedge from there to the skin.
            for(int i=0;i<=parts;i++)if(!on[i])for(int d=1;d<=parts;d++){int near=i-d>=0&&on[i-d]?i-d:i+d<=parts&&on[i+d]?i+d:-1;if(near>=0){at[i]=at[near];break;}}
            // The turns of a knot threw a scribble: smoothed along the line they are one soft spot.
            for(int pass=0;pass<4;pass++)for(int i=1;i<parts;i++)if(on[i-1]&&on[i]&&on[i+1])at[i]=(at[i-1]+2*at[i]+at[i+1])/4;
            for(int i=1;i<parts;i++)if(on[i]){float y=ShadeSkin(at[i].x,at[i].z);if(float.IsFinite(y))at[i].y=y+0.0004f;else wide[i].value=0;}
            var obj=new GameObject("Thread shade");obj.transform.SetParent(root,false);visuals.Add(obj);var line=obj.AddComponent<LineRenderer>();line.useWorldSpace=true;line.shadowCastingMode=ShadowCastingMode.Off;
            line.sharedMaterial=shadeMaterial??=new Material(Shader.Find("Sprites/Default")){name="Thread shade"};line.startColor=line.endColor=new Color(0.16f,0.03f,0.02f,0.5f);
            line.positionCount=at.Length;line.SetPositions(at);line.widthMultiplier=1.8f*width;line.widthCurve=new AnimationCurve(wide);
        }
        public void SetTool(int tool){if(selectedTool==tool)return;selectedTool=tool;if(state!=null)Draw();}
        public string AuditState()
        {
            LineRenderer Find(string label)=>visuals.Select(o=>o.GetComponent<LineRenderer>()).FirstOrDefault(l=>l.name==label);
            string Point(LineRenderer line,int index)=>line==null?"absent":line.GetPosition(index<0?line.positionCount-1:index).ToString("R");
            var needle=Find("Rigid curved needle driven through skin");var active=Find("Eye to tissue holes and free thread");var retained=Find("One retained continuous strand");
            return "method="+state.method+" phase="+state.phase+" done="+done+" progress="+preview.ToString("R")+" skinRevision="+AcceptedSkinRevision+
                " cacheEntry="+needleEntry.ToString("R")+" cacheExit="+needleExit.ToString("R")+
                " actualEntry="+(done<count?Anchor(done,false).ToString("R"):"absent")+" actualExit="+(done<count?Anchor(done,true).ToString("R"):"absent")+
                " previousExit="+(done>0?Anchor(done-1,true).ToString("R"):"absent")+
                " needleTip="+Point(needle,0)+" needleEye="+Point(needle,-1)+" activeStart="+Point(active,0)+" retainedEnd="+Point(retained,-1);
        }
        // Where tied thread crosses the seam: the skin shader draws the dents under it and the low ridge between (N160).
        readonly List<float> crossings=new List<float>();static readonly float[] seamStitch=new float[64];
        // Where the thread goes into the skin and comes out: a small hollow with a red point (N326).
        readonly List<Vector4> holes=new List<Vector4>();static readonly Vector4[] seamHoles=new Vector4[64];readonly Color holeColor;
        // The deep layers draw theirs in the materials of the tissue the row runs through (N526).
        readonly List<(Vector3 a,Vector3 b)> deepHoles=new List<(Vector3,Vector3)>();readonly Vector4[] deepHoleArray=new Vector4[96];internal Material[] HoleTissue;
        void ShowDeepHoles()
        {
            if(HoleTissue==null)return;int n=Mathf.Min(deepHoles.Count,deepHoleArray.Length/2);var field=Vector3.forward*fieldZ;
            for(int i=0;i<n;i++){deepHoleArray[2*i]=deepHoles[i].a-field;deepHoleArray[2*i+1]=deepHoles[i].b-field;}
            foreach(var m in HoleTissue){m.SetVectorArray("_Holes",deepHoleArray);m.SetFloat("_HoleCount",n);m.SetColor("_HoleColor",holeColor*0.6f);}
        }
        // The thread in hand as the wall of the wound sees it: its way through the tissue (w 1) and the first 18 mm on from its hole (w falls to 0): the hole lies beside the edge, so the wall is pierced there. Where the open wall is
        // pierced the thread draws it in and it is red; the fat had no mark at all, so the thread broke off in the middle of the wall (N900).
        internal Material[] PulledTissue;readonly Vector4[] strandArray=new Vector4[16];bool strandShown;
        void ShowPulled(Vector3[] inside,IReadOnlyList<Vector3> led)
        {
            if(PulledTissue==null||skin!=null||inside==null&&!strandShown)return;int n=0;strandShown=inside!=null; // both deep layers share the fat: only the one that drew a thread takes it away
            void Add(Vector3 p,float w){p.z-=fieldZ;strandArray[n++]=new Vector4(p.x,p.y,p.z,w);}
            if(inside!=null)
            {
                for(int k=0;k<=9;k++)Add(inside[k*(inside.Length-1)/9],1);
                float run=0;for(int i=1;i<led.Count&&n<16&&run<0.02f;i++){run+=Vector3.Distance(led[i-1],led[i]);if(run>=0.003f*(n-9))Add(led[i],Mathf.Max(0,1-run/0.008f));}
            }
            foreach(var m in PulledTissue){m.SetVectorArray("_Strand",strandArray);m.SetFloat("_StrandCount",n);m.SetColor("_HoleColor",holeColor*0.6f);}
        }
        // The stitch in hand has its two holes from the moment the needle is out, and the pulled thread draws the tissue up at the second (N656).
        Vector4 openHoles;float openPull;
        void OpenHoles()
        {
            openPull=-1;var bite=FreeBite(done);if(done>=count||state.phase<SuturePhase.PullThrough||state.method==SutureMethod.Intradermal||state.free&&bite?.emerged!=true)return;
            var a=Anchor(done,false);var b=Anchor(done,true);if(skin==null){if(TissueAt!=null)deepHoles.Add((a,b));return;}
            openHoles=new Vector4(a.x,a.z-fieldZ,b.x,b.z-fieldZ);openPull=state.phase>=SuturePhase.Knot?0:state.free?Mathf.Clamp01(bite.pull):state.phase==SuturePhase.PullThrough?preview:1;
        }
        void ShowSeam()
        {
            if(skin==null){ShowDeepHoles();return;}int n=Mathf.Min(crossings.Count,seamStitch.Length);for(int i=0;i<n;i++){seamStitch[i]=crossings[i];seamHoles[i]=holes[i];}
            Shader.SetGlobalVector("_SeamOpen",openHoles);Shader.SetGlobalFloat("_SeamOpenPull",visible?openPull+1:0);Shader.SetGlobalFloatArray("_SeamStitch",seamStitch);Shader.SetGlobalVectorArray("_SeamHoles",seamHoles);Shader.SetGlobalColor("_SeamHoleColor",holeColor);Shader.SetGlobalFloat("_SeamReach",spacing);Shader.SetGlobalVector("_SeamForm",new Vector4(n,seamRise,seamHalfWidth,seamDent));
        }
        void Draw()
        {
            foreach(var obj in visuals){obj.SetActive(false);Remove(obj);}visuals.Clear();tied.Clear();crossings.Clear();holes.Clear();deepHoles.Clear();ShowPulled(null,null);if(!visible){ShowSeam();return;}if(fillZ[0]==null)PlaceFills();settled=SkinOver!=null;
            var continuous=new List<Vector3>();int segments=0;
            void DrawSegment(){if(continuous.Count==0)return;Line(segments++==0?"One retained continuous strand":"Retained continuous strand segment "+segments,continuous,threadWidth,thread);}
            // A turn that holds both edges of a deep layer runs inside closed tissue, so the drawn thread ends in one hole and starts again in the other.
            // Drawn on through the tissue it came out beside the holes as hooks, and the sharp bend at a hole made whole crossings thin or left them out (N425).
            void Dive(Vector3 exit){DrawSegment();continuous.Clear();continuous.Add(exit);}
            for(int i=0;i<done;i++)
            {
                var free=state.Bite(i);
                if(state.free&&free!=null&&!free.emerged)
                {
                    DrawSegment();continuous.Clear();
                    if(state.method==SutureMethod.Interrupted||i==0||i==count-1)Line("Loose strand without observed needle exit "+i,Arc(Anchor(i,false),free.tail,model.Slack),threadWidth,thread);
                    continue;
                }
                var a=Anchor(i,false);var b=Anchor(i,true);float height=state.method==SutureMethod.Intradermal?-(state.free&&state.Bite(i)!=null?state.Bite(i).maximumDepth:model.Depth):model.ThreadLift;
                // A running line crosses the wound inside the tissue and comes back over it to the next entry.
                bool under=state.method==SutureMethod.Continuous&&TissueAt!=null&&(!state.free||free!=null&&EngagesEdges(free));
                var stitch=Arc(a,b,state.method==SutureMethod.Continuous?-(state.free&&free!=null?free.maximumDepth:model.Depth):height);
                if(state.method==SutureMethod.Interrupted)
                {
                    var loop=new List<Vector3>(Arc(a,b,-(state.free&&state.Bite(i)!=null?state.Bite(i).maximumDepth:model.Depth)));loop.AddRange(Over(b,a));
                    Line("Locked independent skin stitch "+i,loop,threadWidth,thread);crossings.Add((a.z+b.z)/2-fieldZ);holes.Add(new Vector4(a.x,a.z-fieldZ,b.x,b.z-fieldZ));
                    Knot(a,1,"Retained independent knot "+i);
                    RetainedTails(a,i,"Independent cut thread tails "+i);
                }
                else{if(continuous.Count>0){if(state.method==SutureMethod.Continuous)Run(continuous,i-1,Dive);continuous.AddRange(Along(continuous[continuous.Count-1],a,height));}if(under){deepHoles.Add((a,b));Dive(b);}else continuous.AddRange(stitch);}
            }
            if(state.free&&state.method==SutureMethod.Interrupted){int k=100;foreach(var (a,b) in FreeRow())FillStitch(a,b,k++);}
            else if(state.method==SutureMethod.Interrupted)for(int r=0;r<count-1;r++)if(stitchAt[r]<done&&stitchAt[r+1]<done)for(int i=0;i<FillCount(r);i++)FillStitch(FillPoint(r,i,false),FillPoint(r,i,true),100+20*r+i);
            OpenHoles();ShowSeam();
            bool hasContinuous=segments>0||continuous.Count>0;DrawSegment();
            if(hasContinuous)
            {
                if(!state.free||state.Bite(0)?.emerged==true)Knot(Anchor(0,false),1,"Continuous starting anchor knot");
                if(done==count&&(!state.free||state.Bite(count-1)?.emerged==true))
                {
                    Knot(KnotPoint(count-1),1,"Continuous terminal knot");
                    if(!state.free||state.Bite(count-1).cut)RetainedTails(KnotPoint(count-1),count-1,"Continuous cut thread tails");
                }
            }
            settled=false;var pending=FreeBite(done);
            if(done<count&&state.method!=SutureMethod.Interrupted&&(state.phase==SuturePhase.Knot||state.phase==SuturePhase.Cut)&&(!state.free||pending?.emerged==true))
            {
                var a=Anchor(done,false);var b=Anchor(done,true);
                float height=state.method==SutureMethod.Intradermal?-(state.free?pending.maximumDepth:model.Depth):model.ThreadLift;
                var pendingStrand=new List<Vector3>();
                if(continuous.Count>0&&(!state.free||state.Bite(done-1)?.emerged==true))pendingStrand.AddRange(Along(continuous[continuous.Count-1],a,height));
                pendingStrand.AddRange(Arc(a,b,state.method==SutureMethod.Continuous?-(state.free?pending.maximumDepth:model.Depth):height));Line("Pending continuous stitch",pendingStrand,threadWidth,thread);
            }
            if(done>=count||state.phase==SuturePhase.Contact&&selectedTool!=8||state.free&&FreeBite(done)==null)return;
            if(state.phase==SuturePhase.Knot)
            {
                var knot=KnotPoint(done)+Vector3.up*model.ThreadLift;
                Line("Thread supported between both hands",new[]{ThreadTail(true),knot,ThreadTail(false)},threadWidth,thread);
                Knot(KnotPoint(done),preview,"Current knot loop reduction");return;
            }
            if(state.phase==SuturePhase.Cut)
            {
                // The scissors own the free tails; the parked needle is no longer in the field.
                var knot=KnotPoint(done);Knot(knot,1,"Current knot loop reduction");CutTails(knot,"Pending cut thread tails",state.free?(Vector3?)null:ThreadTail(true));
                if(state.free)Line("Supported free tail before cut",new[]{ThreadTail(true),knot+Vector3.up*model.ThreadLift},threadWidth,thread);return;
            }
            if(state.free&&FreeBite(done)!=null)
            {
                var b=FreeBite(done);var points=new Vector3[model.Samples];for(int i=0;i<points.Length;i++)points[i]=FreeNeedle((float)i/(points.Length-1));
                Line("Rigid curved needle driven through skin",points,model.NeedleWidth,steel).widthCurve=NeedleTaper;
                var freeStrand=new List<Vector3>();
                if(state.method!=SutureMethod.Interrupted&&done>0&&state.Bite(done-1)?.emerged==true&&continuous.Count>0)
                    freeStrand.AddRange(Arc(continuous[continuous.Count-1],Anchor(done,false),state.method==SutureMethod.Intradermal?-b.maximumDepth:model.ThreadLift));
                if(state.phase>=SuturePhase.PullThrough&&b.emerged)
                {
                    var exit=Anchor(done,true);
                    freeStrand.AddRange(Arc(Anchor(done,false),exit,-b.maximumDepth));
                    var way=Lead(exit,points[points.Length-1],model.Slack*(1-b.pull));freeStrand.AddRange(way);ShowPulled(Arc(Anchor(done,false),exit,-b.maximumDepth),way);
                }
                else freeStrand.AddRange(Lead(Anchor(done,false),points[points.Length-1],model.Slack*(1-b.pull)));
                LeaveNeedle(freeStrand,points,1-b.pull);Line("Eye to tissue holes and free thread",freeStrand,threadWidth,thread);return;
            }
            var start=Anchor(done,false);var end=Anchor(done,true);float drive=state.phase==SuturePhase.Contact?0:state.phase==SuturePhase.Drive?preview:1;
            var needle=new Vector3[model.Samples];for(int i=0;i<needle.Length;i++)needle[i]=state.free&&FreeBite(done)!=null?FreeNeedle((float)i/(needle.Length-1)):model.NeedlePoint(needleEntry,needleExit,drive,(float)i/(needle.Length-1));
            Vector3 shift=state.phase>=SuturePhase.PullThrough?PullShift(state.phase==SuturePhase.PullThrough?preview:state.phase==SuturePhase.Approximate?1+preview:2):Vector3.zero;
            if(!state.free)
            {
                // Out of the tissue it takes its real size about the holder's jaws, so the hand stays where it is (N390).
                var jaws=model.NeedlePoint(needleEntry,needleExit,drive,model.GripFraction);
                float size=state.phase<SuturePhase.PullThrough?1:Mathf.Lerp(1,model.NeedleScale(needleEntry,needleExit),state.phase==SuturePhase.PullThrough?4*preview:1);
                for(int i=0;i<needle.Length;i++)needle[i]=jaws+(needle[i]-jaws)*size+shift;
            }
            var shaft=Line("Rigid curved needle driven through skin",needle,model.NeedleWidth,steel);shaft.widthCurve=NeedleTaper;
            var eye=needle[needle.Length-1];
            float slack=state.phase<=SuturePhase.Drive?model.Slack:state.phase==SuturePhase.PullThrough?model.Slack*(1-preview):0;
            bool continuing=state.method!=SutureMethod.Interrupted&&done>0;
            float enters=model.EyeEntryDrive(needleEntry,needleExit);
            // Until the eye reaches the tissue the thread runs from the eye to the last stitch, or to the skin beside the needle. Led through the
            // entry point from the start, it seemed to hang from the tip as well (N330). It slides to the entry point as the needle goes in.
            var led=start;
            if(drive<enters)
            {
                var from=start+Vector3.forward*(start.z<fieldZ?0.02f:-0.02f);if(continuing)from=Vector3.Lerp(Anchor(done-1,true),start,0.05f);
                else if(SkinUnder!=null&&SkinUnder(from.x,from.z) is var y&&float.IsFinite(y))from.y=y+threadWidth;
                led=Vector3.Lerp(from,start,drive/enters);
            }
            var strand=new List<Vector3>(continuing?Arc(Anchor(done-1,true),led,state.method==SutureMethod.Intradermal?-model.Depth*Mathf.Clamp01(drive/enters):model.ThreadLift):LooseEnd(led,model.PullDistance+model.Bite));
            if(state.phase==SuturePhase.Drive&&drive>=enters)
            {
                for(int i=0;i<model.Samples;i++)strand.Add(model.NeedlePoint(needleEntry,needleExit,Mathf.Lerp(enters,drive,(float)i/(model.Samples-1)),1));
            }
            else if(state.phase>=SuturePhase.PullThrough)
            {var way=Lead(end,eye,slack);strand.AddRange(Arc(start,end,-model.Depth));strand.AddRange(way);ShowPulled(Arc(start,end,-model.Depth),way);LeaveNeedle(strand,needle,slack/model.Slack);}
            else
            {
                int loose=strand.Count+1;strand.AddRange(Lead(led,eye,slack*(1-Mathf.Clamp01(drive/enters))));
                // Thread lying loose has no corner; it gets one at the entry point as the needle takes it in.
                for(int pass=0;pass<20;pass++)for(int i=1;i<strand.Count-1;i++)strand[i]=Vector3.Lerp(strand[i],(strand[i-1]+strand[i+1])*0.5f,0.5f*(1-Mathf.Clamp01(drive/enters)));
                LeaveNeedle(strand,needle,1-Mathf.Clamp01(drive/enters));for(int i=Mathf.Min(loose,strand.Count);i<strand.Count-1;i++)strand[i]=OnSkin(strand[i]);
            }
            Line("Eye to tissue holes and free thread",strand,threadWidth,thread);
            if(state.phase>=SuturePhase.Knot)Knot(KnotPoint(done),state.phase==SuturePhase.Knot?preview:1,"Current knot loop reduction");
        }
        // The thread is swaged into the end of the needle: it comes out along the needle and bends from there. Led straight to the end it met the
        // needle at a right angle, like a wire (N491). loose: 1 hanging, 0 pulled tight (then it turns in a short bend: a wide one folded back on itself in the short thread).
        void LeaveNeedle(List<Vector3> strand,Vector3[] needle,float loose)
        {
            int last=strand.Count-1;if(last<2)return;var eye=needle[needle.Length-1];var along=(eye-needle[needle.Length-2]).normalized;loose=Mathf.Clamp01(loose);
            float whole=0;for(int i=0;i<last;i++)whole+=Vector3.Distance(strand[i],strand[i+1]);float reach=Mathf.Min(.45f*whole,model.Bite*Mathf.Lerp(.4f,3,loose)),run=0;int at=last;while(at>1&&run<reach){run+=Vector3.Distance(strand[at],strand[at-1]);at--;}
            var from=strand[at];var way=(strand[at]-strand[at-1]).normalized;strand.RemoveRange(at+1,last-at);const int bends=12;
            for(int i=1;i<=bends;i++){float t=(float)i/bends,u=1-t;strand.Add(u*u*u*from+3*u*u*t*(from+way*(run*Mathf.Lerp(.4f,.35f,loose)))+3*u*t*t*(eye+along*(run*Mathf.Lerp(.45f,.6f,loose)))+t*t*t*eye);}
        }
        void RetainedTails(Vector3 anchor,int index,string label)
        {var b=state.Bite(index);if(state.free&&b!=null&&b.cutError>cutContactRadius)Line("Uncut tail after missed scissors contact "+index,new[]{anchor+Vector3.up*model.ThreadLift,b.tail},threadWidth,thread);else{var other=Anchor(index,Vector3.Distance(anchor,Anchor(index,false))<floatTolerance);var knot=anchor+Vector3.up*model.ThreadLift;Vector3 one=TagEnd(anchor,other,-1,index),two=TagEnd(anchor,other,1,index);var tails=Tag(knot,one,-1,index);tails.Add(knot);var last=Tag(knot,two,1,index);last.Reverse();tails.AddRange(last);Line(label,tails,threadWidth,thread);}}
        // heldLeft: during guided Cut the left hand keeps the left tail lifted where it held it for the knot, so the scissors reach
        // the knot below and outside the hand instead of passing between its fingers (task win-cut-scissors-hand-20261127).
        // surgery lecture (user 2026-12-04): the scissors may cut anywhere along the drawn guided tails (as CutTails draws them); the tag left
        // is the horizontal distance from the knot. The scissors follow the hovered tail point (cutPointer).
        Vector3? cutPointer;
        public Vector3 CurrentKnot=>KnotPoint(done);
        public Vector3 SurgeonLeftDirection=>SurgeonLeft;
        Vector3[] CutTailPoints(){var point=KnotPoint(done)+Vector3.up*model.ThreadLift;return new[]{ThreadTail(true),point,point-SurgeonLeft*model.Bite};}
        public bool NearCutTail(Vector2 screen,Camera camera,float acquire,out Vector3 point)
        {
            point=default;if(state.free||done>=count||state.phase!=SuturePhase.Cut||camera==null)return false;
            var tail=CutTailPoints();float best=float.PositiveInfinity;
            for(int i=0;i+1<tail.Length;i++)
            {
                Vector3 a3=camera.WorldToScreenPoint(tail[i]),b3=camera.WorldToScreenPoint(tail[i+1]);if(a3.z<=0||b3.z<=0)continue;
                Vector2 a=a3,b=b3,ab=b-a;float u=ab.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(screen-a,ab)/ab.sqrMagnitude):0;float d=Vector2.Distance(screen,a+ab*u);
                if(d<best){best=d;point=Vector3.Lerp(tail[i],tail[i+1],u);}
            }
            return best<=acquire;
        }
        public float CutTag(Vector3 point){var d=point-KnotPoint(done);d.y=0;return d.magnitude;}
        public void SetCutPointer(Vector3? point)=>cutPointer=point;
        internal Vector3 CutTailPointForTest(float metres){var tail=CutTailPoints();var d=tail[0]-tail[1];float h=new Vector2(d.x,d.z).magnitude;return tail[1]+d*(h>0?metres/h:0);}
        void CutTails(Vector3 anchor,string label,Vector3? heldLeft=null)
        {var point=anchor+Vector3.up*model.ThreadLift;Line(label,new[]{heldLeft??point+SurgeonLeft*model.Bite,point,point-SurgeonLeft*model.Bite},threadWidth,thread);}
        Vector3 ThreadTail(bool left)
        {
            var knot=KnotPoint(done)+Vector3.up*model.ThreadLift;
            // Tails follow the surgeon's own left/right (camera frame), so the left hand holds the left tail and the right hand the right one.
            if(left)return knot+SurgeonLeft*model.TieSpan+Vector3.up*model.TieLift;
            if(state.free&&FreeBite(done)!=null)return freePointer??FreeBite(done).tip;
            return state.phase==SuturePhase.Knot?Vector3.Lerp(Anchor(done,true)-SurgeonLeft*model.PullDistance*2+Vector3.up*model.TieLift,knot-SurgeonLeft*model.TieSpan+Vector3.up*model.TieLift,preview):knot-SurgeonLeft*model.TieSpan+Vector3.up*model.TieLift;
        }
        Vector3 SurgeonLeft=>freeSupportDirection;
        void Knot(Vector3 anchor,float seated,string label)
        {
            var points=new Vector3[model.Samples];float radius=Mathf.Lerp(model.Bite,threadWidth,seated);
            for(int i=0;i<points.Length;i++){float t=(float)i/(points.Length-1),angle=2*Mathf.PI*t;points[i]=anchor+new Vector3(Mathf.Cos(angle)*radius,model.ThreadLift+Mathf.Sin(angle)*threadWidth,Mathf.Sin(angle)*radius);}
            Line(label,points,threadWidth,thread);
        }
        public void SetSurgeonFrame(Vector3 right)
        {
            var lateral=Vector3.ProjectOnPlane(right,Vector3.up).normalized;
            if(lateral==Vector3.zero||!float.IsFinite(lateral.x)||!float.IsFinite(lateral.z))throw new ArgumentException("Finite horizontal surgeon frame required");
            var left=-lateral;if(freeSupportDirection==left)return;freeSupportDirection=left;
            // The visible strand and both pinches share these endpoints.
            if(state!=null&&(state.phase==SuturePhase.Knot||state.phase==SuturePhase.Cut))Draw();
        }
        public bool TrySupportTarget(out Vector3 point,out Vector3 normal,out int revision,out string attachment)
        {
            point=normal=Vector3.zero;revision=AcceptedSkinRevision;attachment=null;
            if(!visible||done>=count)return false;
            if(state.phase==SuturePhase.Knot||state.phase==SuturePhase.Cut)
            {point=ThreadTail(true);normal=Vector3.up;attachment="thread-tail/"+done;return true;}
            if(state.phase!=SuturePhase.PullThrough&&state.phase!=SuturePhase.Approximate)return false;
            if(layerAnchor!=null)
            {
                // Use the same exterior support patch as skin closure, clear of the held needle corridor.
                var supportEntry=Anchor(done,false);var supportExit=Anchor(done,true);point=supportExit;point.x+=model.SupportOffset;
                point.z=supportEntry.z+supportExit.z<z0+z1+2*fieldZ?Mathf.Max(supportEntry.z,supportExit.z)+model.SupportPathOffset:Mathf.Min(supportEntry.z,supportExit.z)-model.SupportPathOffset;
                normal=Vector3.up;attachment="layer-support-skin/"+done;return true;
            }
            var a=(state.method!=SutureMethod.Intradermal?(SurgeonLeft.z>0?supportPlus[done]:supportMinus[done]):null)??support[done];point=skin.Position(a);
            var corner=skin.Corner(a,0);normal=Vector3.Cross(skin.Corner(a,1)-corner,skin.Corner(a,2)-corner);float length=normal.magnitude;
            // Triangle cross products are square metres; Unity's vector cutoff discards small valid faces.
            if(!float.IsFinite(length)||length==0)throw new InvalidOperationException("Degenerate accepted support triangle");normal/=length;
            if(Vector3.Dot(normal,Vector3.up)<0)normal=-normal;
            if(normal==Vector3.zero||!float.IsFinite(point.x)||!float.IsFinite(point.y)||!float.IsFinite(point.z))throw new InvalidOperationException("Invalid accepted support triangle");
            attachment=a.Filter.name+"/entry/"+done+"/triangle/"+a.Anchor.Triangle;return true;
        }
        // Guided pull-through/approximation draws the needle out to the side and up (needle.pull_rise), so the holder hand stays above the skin.
        Vector3 PullShift(float travel)=>(Vector3.right+Vector3.up*model.PullRise)*(model.PullDistance*travel);
        // Where the needle holder ends when the stitch is drawn together.
        internal Vector3 PullTop=>model.NeedlePoint(needleEntry,needleExit,1,model.GripFraction)+PullShift(2);
        public void PoseHolder(OperativeToolHand holder,Vector3 toward,bool pressed)
        {
            if(!visible||done>=count)return;
            if(state.free&&FreeBite(done)==null){holder.Hide();return;}
            if(state.phase==SuturePhase.Knot){var point=ThreadTail(false);holder.UpdateThreadPose(point,toward,pressed);return;}
            if(state.phase==SuturePhase.Cut){var point=state.free&&FreeBite(done)!=null?(freePointer??FreeBite(done).tip):selectedTool==7?cutPointer??KnotPoint(done)+Vector3.up*model.ThreadLift:ThreadTail(false);holder.UpdateThreadPose(point,toward,pressed);return;}
            if(state.free&&FreeBite(done)!=null)
            {var freeGrasp=FreeNeedle(model.GripFraction);var freeTangent=FreeNeedle(model.GripFraction)-FreeNeedle(Mathf.Max(0,model.GripFraction-1f/model.Samples));holder.UpdateNeedlePose(freeGrasp,freeTangent,Vector3.up,toward,pressed);return;}
            var a=Anchor(done,false);var b=Anchor(done,true);float drive=state.phase==SuturePhase.Contact?0:state.phase==SuturePhase.Drive?preview:1;
            var grasp=model.NeedlePoint(needleEntry,needleExit,drive,model.GripFraction);float pull=state.phase==SuturePhase.PullThrough?preview:state.phase==SuturePhase.Approximate?1+preview:state.phase>=SuturePhase.Knot?2:0;
            grasp+=PullShift(pull);var tangent=model.NeedleTangent(needleEntry,needleExit,drive,model.GripFraction);
            var plane=Vector3.Cross(needleExit-needleEntry,Vector3.up).normalized;float sweep=Vector3.SignedAngle(model.NeedleTangent(needleEntry,needleExit,0,model.GripFraction),model.NeedleTangent(needleEntry,needleExit,1,model.GripFraction),plane);
            holder.UpdateNeedlePose(grasp,tangent,plane,toward,pressed,Mathf.Clamp01(drive),sweep);
        }
        static void Remove(UnityEngine.Object obj){if(SurgeryWorld.AuditActionsForTest&&obj is GameObject replaced)SurgeryWorld.discarded.Add(replaced);if(Application.isPlaying)UnityEngine.Object.Destroy(obj);else UnityEngine.Object.DestroyImmediate(obj);}
        public void Dispose(){skin?.Dispose();foreach(var obj in visuals)Remove(obj);visuals.Clear();}
    }
}
