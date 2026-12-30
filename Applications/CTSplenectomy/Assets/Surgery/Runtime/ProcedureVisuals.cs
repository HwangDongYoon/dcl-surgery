using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using DCL.SoftTissue;

namespace DCL.Surgery
{
    // Finite cloth footprints follow the patient; hidden historical drapes are not support geometry.
    // With drape physics (SurgeryWorld) each sheet keeps its fabric size and settles as cloth (ClothDrape, SettleDrapes); without it the
    // sheets are laid on a sampled height field whose projected dimensions are not conserved fabric arc lengths (geometry checks only).
    // ClothHeight stays a top-down height field either way: after a settle it is resampled from the settled sheets.
    public sealed class ProcedureVisuals
    {
        readonly Transform parent;readonly Func<float,float,float> patientHeight,tableHeight;Func<float,float,float> body;  // body: the coat with the tie bands over it, once the drapes are settled
        readonly Material cloth;readonly Material[] tissues;
        internal Material Cloth=>cloth; // the Mayo stand cover is the same cloth
        readonly int stations,woundStations;readonly float top,wrinkle,fieldZ,apertureX,apertureZ,clearance,stackStep,edgeDropSlope,depthStep,cutWidth,cutLength,bevel;
        readonly GameObject[] drapes=new GameObject[5],walls=new GameObject[4],beds=new GameObject[3];
        readonly GameObject omentum,peritoneum,cavity,bowelOmentum;bool bowelOmentumBuilt;float omentumWidthScale=1,peritoneumWidthScale=1;int omentumColumns=3,peritoneumColumns=3;readonly float retraction;float dishDepth,rimBlend=1;readonly float[][] coverDrop=new float[2][];readonly float omentumX,peritoneumX,retainedMembraneWidth,retainedOmentumInset,retainedOmentumLift;
        TissueOrganMotion[] explorationMotion;float motionTolerance,explorationFixedStep,membraneLocalRadius,membraneLocalStrength,membraneLocalSoftStart;int membraneLocalIterations;readonly float[] explorationDamping=new float[2];bool explorationFault,explorationVisible,snapExploration;int explorationCompleted;readonly float[] retainedFold=new float[2];
        int explorationContact=-1,contactA,contactB,contactC;Vector3 contactWeights,contactRest;
        static readonly bool auditWound=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryWoundAudit")>=0;
        int previousCoverage=-1;float previousOpening=-1;Func<float,float> localClosure;
        Func<float,float,Vector3?> pulledSurfacePoint;bool woundFullyBound;
        Vector3[] sutureLeft,sutureRight;
        int ActiveWoundStations=>sutureLeft!=null?sutureLeft.Length-1:woundStations;
        internal void SetSutureEdges(Vector3[] left,Vector3[] right){if(left!=sutureLeft||right!=sutureRight)InvalidateWound();sutureLeft=left;sutureRight=right;}
        Vector3 SutureEdge(float z,bool right)
        {
            var points=right?sutureRight:sutureLeft;float station=Mathf.Clamp01((z+cutLength)/(2*cutLength))*(points.Length-1);int a=Mathf.FloorToInt(station),b=Mathf.Min(a+1,points.Length-1);return Vector3.Lerp(points[a],points[b],station-a);
        }
        public void SetPulledSurfaceSampler(Func<float,float,Vector3?> sampler){pulledSurfacePoint=sampler;}
        public void InvalidateWound(){previousOpening=float.NaN;}
        // Sampled support response; it is not a cloth simulation.
        internal void SetDrapePatientProjection(Func<SurfaceProjection> projection){foreach(var drape in drapes)foreach(var f in drape.GetComponentsInChildren<MeshFilter>())f.GetComponent<ClothUnfold>().BindPatientProjection(projection);}
        // Test: with nearly no displacement allowed, cloth points over risen skin take the path of points that jump. Returns how many did.
        internal int JumpDrapePointsForTest()
        {
            float limit=edgeLimit;int before=ClothUnfold.PointsJumped;
            try{SetDrapeDisplacementLimit(1e-6f);RefreshDrapeSupport(true,null);CatchUpDrapes();return ClothUnfold.PointsJumped-before;}finally{SetDrapeDisplacementLimit(limit);RefreshDrapeSupport(true,null);}
        }
        internal void SetDrapeDisplacementLimit(float limit){edgeLimit=limit;foreach(var drape in drapes)foreach(var f in drape.GetComponentsInChildren<MeshFilter>())f.GetComponent<ClothUnfold>().SetDisplacementLimit(limit);}
        // The full sheet as it is on screen: unlike DrapeVerticesForTest it does not bring a sheet that lags to the skin first.
        // The outermost point of the full sheet on that side (+1, -1: x) within band of world z.
        internal Vector3 FullDrapeHem(float side,float z,float band)
        {
            var hem=new Vector3(0,0,z);foreach(var f in drapes[4].GetComponentsInChildren<MeshFilter>(true))foreach(var v in f.sharedMesh.vertices){var p=f.transform.TransformPoint(v);if(Mathf.Abs(p.z-z)<band&&side*p.x>side*hem.x)hem=new Vector3(p.x,p.y,z);}
            return hem;
        }
        // Points of the full sheet beyond x and z (world): its side at the head end.
        internal List<Vector3> FullDrapeBeyond(float x,float z)
        {
            var points=new List<Vector3>();foreach(var f in drapes[4].GetComponentsInChildren<MeshFilter>(true)){var m=f.transform.localToWorldMatrix;foreach(var v in f.sharedMesh.vertices){var p=m.MultiplyPoint3x4(v);if(p.x>x&&p.z>z)points.Add(p);}}
            return points;
        }
        // Heights of the full drape as drawn now, beside a wound at z, on a 1 cm grid; negative infinity off the cloth. The height grid of the cloth is
        // too coarse where the drape falls to its hem: a cable laid on it went into the drawn cloth there.
        internal Func<float,float,float> FullDrapeDrawn(float z,float halfX,float halfZ)
        {
            var drawn=new List<(Vector3[],int[])>();foreach(var f in drapes[4].GetComponentsInChildren<MeshFilter>(true)){var v=f.sharedMesh.vertices;for(int i=0;i<v.Length;i++)v[i]=f.transform.TransformPoint(v[i]);drawn.Add((v,f.sharedMesh.triangles));}
            return Heights(drawn,z,halfX,halfZ,.01f);
        }
        static Func<float,float,float> Heights(List<(Vector3[] v,int[] t)> surfaces,float z,float halfX,float halfZ,float cell)
        {
            int nx=Mathf.CeilToInt(2*halfX/cell)+1,nz=Mathf.CeilToInt(2*halfZ/cell)+1;float x0=-halfX,z0=z-halfZ;var top=new float[nx*nz];Array.Fill(top,float.NegativeInfinity);
            foreach(var (v,t) in surfaces)
            {
                for(int i=0;i<t.Length;i+=3)
                {
                    Vector3 a=v[t[i]],b=v[t[i+1]],c=v[t[i+2]];float area=(b.x-a.x)*(c.z-a.z)-(c.x-a.x)*(b.z-a.z);if(Mathf.Abs(area)<1e-12f)continue;
                    int i0=Mathf.Max(0,Mathf.CeilToInt((Mathf.Min(a.x,Mathf.Min(b.x,c.x))-x0)/cell)),i1=Mathf.Min(nx-1,Mathf.FloorToInt((Mathf.Max(a.x,Mathf.Max(b.x,c.x))-x0)/cell)),k0=Mathf.Max(0,Mathf.CeilToInt((Mathf.Min(a.z,Mathf.Min(b.z,c.z))-z0)/cell)),k1=Mathf.Min(nz-1,Mathf.FloorToInt((Mathf.Max(a.z,Mathf.Max(b.z,c.z))-z0)/cell));
                    for(int k=k0;k<=k1;k++)for(int ix=i0;ix<=i1;ix++)
                    {
                        float x=x0+ix*cell,zz=z0+k*cell,u=((x-a.x)*(c.z-a.z)-(c.x-a.x)*(zz-a.z))/area,w=((b.x-a.x)*(zz-a.z)-(x-a.x)*(b.z-a.z))/area;
                        if(u>=0&&w>=0&&u+w<=1)top[k*nx+ix]=Mathf.Max(top[k*nx+ix],a.y+u*(b.y-a.y)+w*(c.y-a.y));
                    }
                }
            }
            return (x,worldZ)=>
            {
                float fx=(x-x0)/cell,fz=(worldZ-z0)/cell;int ix=Mathf.FloorToInt(fx),k=Mathf.FloorToInt(fz);if(ix<0||k<0||ix+1>=nx||k+1>=nz)return float.NegativeInfinity;fx-=ix;fz-=k;
                float a=top[k*nx+ix],b=top[k*nx+ix+1],c=top[(k+1)*nx+ix],d=top[(k+1)*nx+ix+1];
                return float.IsNegativeInfinity(Mathf.Min(Mathf.Min(a,b),Mathf.Min(c,d)))?Mathf.Max(Mathf.Max(a,b),Mathf.Max(c,d)):Mathf.Lerp(Mathf.Lerp(a,b,fx),Mathf.Lerp(c,d,fx),fz);
            };
        }
        internal Vector3[] FullDrapeAsDrawnForTest=>drapes[4].GetComponentsInChildren<MeshFilter>(true).SelectMany(f=>f.sharedMesh.vertices).ToArray();
        internal Vector3[] DrapeVerticesForTest{get{CatchUpDrapes();return drapes.SelectMany(d=>d.GetComponentsInChildren<MeshFilter>(true)).SelectMany(f=>f.sharedMesh.vertices).ToArray();}}
        internal static System.Diagnostics.Stopwatch DrawQuartersClockForTest;
        void DrawQuarters(bool on){DrawQuartersClockForTest?.Start();for(int i=0;i<4;i++)foreach(var r in drapes[i].GetComponentsInChildren<Renderer>(true)){r.enabled=on;if(on)r.GetComponent<ClothUnfold>().CatchUp();}DrawQuartersClockForTest?.Stop();}
        // Test, with the quarter drapes off: turn them on as Apply does. Returns how many of their points were behind the skin; each must then lie as a full refresh lays it.
        internal int DrawQuartersForTest(out double milliseconds)
        {
            var quarters=drapes.Take(4).SelectMany(d=>d.GetComponentsInChildren<ClothUnfold>(true)).ToArray();if(quarters.Any(q=>q.GetComponent<Renderer>().enabled))throw new InvalidOperationException("The quarter drapes are drawn already");
            Vector3[] Points()=>quarters.SelectMany(q=>{var m=q.GetComponent<MeshFilter>().sharedMesh;return m.vertices.Concat(m.normals).Append(m.bounds.min).Append(m.bounds.max);}).ToArray();
            int Different(Vector3[] a,Vector3[] b){int n=0;for(int i=0;i<a.Length;i++)if(!a[i].Equals(b[i]))n++;return n;}
            var hidden=Points();bool check=ClothUnfold.CheckHeights;ClothUnfold.CheckHeights=false;var clock=System.Diagnostics.Stopwatch.StartNew();DrawQuarters(true);milliseconds=clock.Elapsed.TotalMilliseconds;ClothUnfold.CheckHeights=check;var shown=Points();
            foreach(var q in quarters)q.RefreshSupport();int wrong=Different(shown,Points());DrawQuarters(false);
            if(wrong>0)throw new InvalidOperationException(wrong+" values of the quarter drapes differ from a full refresh when they are drawn again");return Different(hidden,shown);
        }
        // Once, after the sheets are laid: at the start of the drape stage it would hold up that frame.
        internal void DrawFullDrape(Hem hem,float rounding){foreach(var f in drapes[4].GetComponentsInChildren<ClothUnfold>(true))f.DrawFine(parent,hem,rounding,patientHeight);}
        internal void CheckDrawnDrapeForTest(){foreach(var f in drapes[4].GetComponentsInChildren<ClothUnfold>(true))f.CheckFine();}
        internal void CatchUpFullDrape(){foreach(var f in drapes[4].GetComponentsInChildren<MeshFilter>())f.GetComponent<ClothUnfold>().CatchUp();}
        // Reads and tests of every sheet: those that are not drawn are brought to the skin as it lies now.
        internal void CatchUpDrapes(){foreach(var drape in drapes)foreach(var f in drape.GetComponentsInChildren<MeshFilter>(true))f.GetComponent<ClothUnfold>().CatchUp();}
        internal void RefreshDrapeSupport(bool full,Rect? area,Func<float,float,bool> changedBins=null){MeasureEdgeMove();foreach(var drape in drapes)foreach(var f in drape.GetComponentsInChildren<MeshFilter>())f.GetComponent<ClothUnfold>().RefreshSupportIn(full,area,changedBins);}
        public void SetLocalClosure(Func<float,float> field){if(localClosure!=field)previousOpening=-1;localClosure=field;localClosureKey=null;if(field!=null)previousOpening=-1;}
        // A keyed field rebuilds the wound only when its key changes (the deep-layer field reads live suture state).
        public void SetLocalClosure(Func<float,float> field,object key){if(localClosure!=field||!Equals(key,localClosureKey))previousOpening=-1;localClosure=field;localClosureKey=key;}object localClosureKey;
        readonly float hemRound,quarterFoldWidth;
        internal int ClothHeightRevision{get;private set;} // raised by each writer of clothHeights
        float[] clothHeights,spanHeights;float clothX,clothZ;int clothNX,clothNZ;MeshCollider clothPointer;
        public ProcedureVisuals(Transform root,Material clothMaterial,Material[] accessMaterials,int meshStations,int incisionStations,Vector2 extent,Vector2 centralExtent,float surface,float foldWrinkle,float z,Vector2 aperture,float depth,Vector2 exploration,Vector2 cut,float edgeBevel,float surfaceClearance,float layerClearance,int heightIterations,float fallbackHeight,float cavityDepth,Func<float,float,float> patient,Func<float,float,float> table,float freeEdgeSlope,float retainedWidth,float omentumInset,float omentumLift,float sagPerPass,float quarterFold=0,ClothDrape.Settings? physics=null,ClothDrape.Cache clothCache=null,float woundRetraction=1,float windowEdgeGap=0,float windowEdgeBlend=0,Vector3[] bodyExtras=null,float hemRounding=0)
        {
            if(!(hemRounding>=0))throw new ArgumentException("Invalid drape hem rounding");hemRound=hemRounding;quarterFoldWidth=quarterFold;
            if(!(windowEdgeGap>=0)||!(windowEdgeBlend>=0))throw new ArgumentException("Invalid drape window edge");edgeGap=windowEdgeGap;edgeBlend=physics.HasValue?windowEdgeBlend:0;
            if(!float.IsFinite(woundRetraction)||woundRetraction<1)throw new ArgumentException("Invalid wound retraction");retraction=woundRetraction;
            parent=root;cloth=clothMaterial;tissues=accessMaterials;stations=meshStations;woundStations=incisionStations;
            top=surface;wrinkle=foldWrinkle;fieldZ=z;apertureX=aperture.x;apertureZ=aperture.y;depthStep=depth;cutWidth=cut.x;cutLength=cut.y;bevel=edgeBevel;clearance=surfaceClearance;stackStep=layerClearance;patientHeight=patient;tableHeight=table;edgeDropSlope=freeEdgeSlope;
            if(!float.IsFinite(retainedWidth)||retainedWidth<=0||retainedWidth>=1||!float.IsFinite(omentumInset)||omentumInset<=0||omentumInset>1||!float.IsFinite(omentumLift)||omentumLift<0)throw new ArgumentException("Invalid retained membrane display");retainedMembraneWidth=retainedWidth;retainedOmentumInset=omentumInset;retainedOmentumLift=omentumLift;omentumX=exploration.x;peritoneumX=exploration.y;if(!float.IsFinite(sagPerPass)||sagPerPass<0)throw new ArgumentException("Invalid drape sag");StartupPhase.Mark("pv_setup");BuildClothHeightfield(new Vector2(Mathf.Max(centralExtent.x,apertureX+2*extent.x),Mathf.Max(centralExtent.y,apertureZ+2*extent.y)),heightIterations,fallbackHeight,sagPerPass);StartupPhase.Mark("pv_cloth_heightfield");
            for(int i=0;i<5;i++)
            {
                drapes[i]=New("Conforming drape "+i);float yOffset=clearance+i*stackStep;sheetDrape=i;
                if(i==0)Patch(drapes[i],-apertureX-2*extent.x,-apertureX,-extent.y,extent.y,yOffset,cloth);
                if(i==1)Patch(drapes[i],apertureX,apertureX+2*extent.x,-extent.y,extent.y,yOffset,cloth);
                if(i==2)Patch(drapes[i],-extent.x,extent.x,apertureZ,apertureZ+2*extent.y,yOffset,cloth);
                if(i==3)Patch(drapes[i],-extent.x,extent.x,-apertureZ-2*extent.y,-apertureZ,yOffset,cloth);
                if(i==4)Fenestrated(drapes[i],centralExtent,yOffset);
                // Two extra cloth layers where the upper folds of a quarter drape lie along the window edge.
                if(i<4&&quarterFold>0)
                {
                    float fold=yOffset+stackStep/2;
                    if(i==0)Patch(drapes[i],-apertureX-quarterFold,-apertureX,-extent.y,extent.y,fold,cloth,true);
                    if(i==1)Patch(drapes[i],apertureX,apertureX+quarterFold,-extent.y,extent.y,fold,cloth,true);
                    if(i==2)Patch(drapes[i],-extent.x,extent.x,apertureZ,apertureZ+quarterFold,fold,cloth,true);
                    if(i==3)Patch(drapes[i],-extent.x,extent.x,-apertureZ-quarterFold,-apertureZ,fold,cloth,true);
                }
            }
            StartupPhase.Mark("pv_patches");
            if(physics.HasValue)SettleDrapes(physics.Value,clothCache,bodyExtras??Array.Empty<Vector3>());
            StartupPhase.Mark("pv_settle");
            edgeSheet=sheets.Find(s=>s.ring);edgeMove=new float[edgeSheet.n-1];edgeSkin=new float[edgeSheet.n-1];for(int b=0;b<edgeSkin.Length;b++)edgeSkin[b]=patientHeight(edgeSheet.vertices[b].x,edgeSheet.vertices[b].z);
            foreach(var sheet in sheets)
            {
                var unfold=sheet.obj.GetComponent<ClothUnfold>();unfold.Initialize(sheet.vertices,sheet.x0,sheet.x1,patientHeight,(x,z)=>ClothHeight(x,z-fieldZ),tableHeight,clearance);
                unfold.FollowEdge(sheet.vertices,EdgeColumn,(x,z)=>1-WindowWeight(4,x,z),column=>{int c=(int)column;return Mathf.Lerp(edgeMove[c%edgeMove.Length],edgeMove[(c+1)%edgeMove.Length],column-c);});
                // Every drape is laid at the window and unfolds outwards; its upper folds go with the first part of it.
                unfold.UnfoldAlongGrid(sheet.n,sheet.ring||sheet.drape==2?sheet.n:sheet.drape==3?-sheet.n:sheet.drape==0?-1:1,sheet.fold?quarterFold/(2*(sheet.drape<2?extent.x:extent.y)):1);
                if(sheet.ring)unfold.UnfoldBySide(ringEdge,ringHem,1.5f*quarterFold);
            }
            StartupPhase.Mark("pv_unfold");
            BuildClothPointer();
            StartupPhase.Mark("pv_cloth_pointer");
            for(int i=0;i<walls.Length;i++){walls[i]=New("Connected wound wall "+i);MeshHost(walls[i],tissues[i]);}
            for(int i=0;i<beds.Length;i++){beds[i]=New("Unopened access layer "+(i+1));MeshHost(beds[i],tissues[i+1]);}
            peritoneum=New("Curved peritoneal veil");Membrane(peritoneum,tissues[3],depthStep*3);
            StartupPhase.Mark("pv_walls_beds_peritoneum");
            omentum=New("Curved omental veil");Membrane(omentum,new Material(tissues[1]),depthStep*4);
            bowelOmentum=New("Omentum over the bowel loops");Membrane(bowelOmentum,new Material(tissues[1]),depthStep*4);foreach(var sheet in new[]{omentum,bowelOmentum})sheet.GetComponent<Renderer>().shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;/* clear film: its triangles, also the faded ones, threw a toothed shadow on the liver (N487) */bowelOmentum.SetActive(false);
            StartupPhase.Mark("pv_omenta");
            cavity=New("Concave peritoneal display backdrop");MeshHost(cavity,new Material(tissues[3]){name="Cavity backdrop"});dishDepth=cavityDepth;Cavity(); // own material copy: it takes the deep cavity shade (SurgeryWorld.FitOrganCeiling)
            StartupPhase.Mark("pv_cavity");
        }
        readonly List<(GameObject obj,Vector3[] vertices,float x0,float x1,int n,Func<float,float,bool> pinned,Func<float,float,float> layout,bool fold,bool ring,int drape)> sheets=new List<(GameObject,Vector3[],float,float,int,Func<float,float,bool>,Func<float,float,float>,bool,bool,int)>();int sheetDrape;
        // Drapes settle in laying order: the left and right quarters, then the cranial and caudal quarters, then the fenestrated sheet.
        // Each falls onto the patient and table raised by its layer offset and onto every earlier sheet raised by one ply; the two quarters
        // of a pair lie on opposite sides of the window and never touch, so they settle at the same time. A quarter's fold strip lies one
        // half ply over its settled sheet. The cloth height field the pointer, pad, clamps and spleen floor read is then resampled from the
        // settled sheets. A sheet whose 99th-percentile edge stretch exceeds the limit stops the scene build.
        // Version of the passes SettleDrapes runs on a settled sheet (Lift, Unpeak, Separate, OpenRim, relift, QuadShortfall). It is part of the drape cache key.
        const string DrapePasses="drape-passes.11";
        // The window edge of every drape lies on the skin (closure round, 2026-12-23): towel clamps hold it down there in live surgery. The laid
        // height field bridges the flank and adds the layer offsets, so the edge stood off the skin and the far side of the window looked
        // under the cloth at the table. The clamped edge is laid windowEdgeGap over the skin, and the
        // clearance the cloth settles with grows from there to its normal value over windowEdgeBlend outside the window. The fenestrated sheet
        // also stops riding on the quarter drapes towards its edge: they are not drawn once it is laid, and on a steep flank their height grid,
        // one cell wider than the cloth, held it up in a ridge along the edge.
        readonly float edgeGap,edgeBlend;
        float WindowDistance(int drape,float x,float z)
        {
            z-=fieldZ;if(drape<4){float dx=Mathf.Max(0,Mathf.Abs(x)-apertureX),dz=Mathf.Max(0,Mathf.Abs(z)-apertureZ);return Mathf.Sqrt(dx*dx+dz*dz);}
            float r=Mathf.Sqrt(x*x+z*z),e=Mathf.Sqrt(x*x/(apertureX*apertureX)+z*z/(apertureZ*apertureZ));return e<=1?0:r*(1-1/e);
        }
        // 0 at the window edge, 1 from windowEdgeBlend outwards: how much of a drape's normal clearance and ply gap applies.
        float WindowWeight(int drape,float x,float z)=>edgeBlend>0?Mathf.SmoothStep(0,1,WindowDistance(drape,x,z)/edgeBlend):1;
        float Offset(int drape,float x,float z)=>Mathf.Lerp(edgeGap,clearance+drape*stackStep,WindowWeight(drape,x,z));
        // How far the skin under each vertex of the clamped window edge has risen or sunk since the drape was laid. A jump beyond the
        // displacement limit is another surface under the point (the wound), not a move of the skin.
        (GameObject obj,Vector3[] vertices,float x0,float x1,int n,Func<float,float,bool> pinned,Func<float,float,float> layout,bool fold,bool ring,int drape) edgeSheet;float[] edgeMove,edgeSkin;float edgeLimit=float.PositiveInfinity;
        void MeasureEdgeMove(){for(int b=0;b<edgeMove.Length;b++){float move=patientHeight(edgeSheet.vertices[b].x,edgeSheet.vertices[b].z)-edgeSkin[b];edgeMove[b]=float.IsFinite(move)&&Mathf.Abs(move)<=edgeLimit?move:0;}}
        // Position of a point around the oval window, in vertices of the window edge.
        float EdgeColumn(float x,float z)=>EdgeColumn(x,z,edgeMove.Length);
        float EdgeColumn(float x,float z,int columns)=>Mathf.Repeat(Mathf.Atan2(x/apertureX,(z-fieldZ)/apertureZ)/(2*Mathf.PI),1)*columns;
        // How far the hem of the fenestrated drape stands off the skin where it bridges a dip, at each vertex of the window edge and in between.
        float[] hemRise;float HemRise(float x,float z){if(hemRise==null)return 0;int m=hemRise.Length;float c=EdgeColumn(x,z,m);int i=(int)c;return Mathf.Lerp(hemRise[i%m],hemRise[(i+1)%m],c-i);}
        // Largest height of the fenestrated drape's window edge over the skin, both as shown now, less what the hem bridges.
        internal float WindowEdgeStandoff{get{var ring=sheets.Find(s=>s.ring);var shown=ring.obj.GetComponent<MeshFilter>().sharedMesh.vertices;float worst=0;for(int b=0;b<ring.n;b++){var p=shown[b];float skin=patientHeight(p.x,p.z);if(float.IsFinite(skin))worst=Mathf.Max(worst,p.y-skin-HemRise(p.x,p.z));}return worst;}}
        // Largest difference between the vertical moves of two neighbouring points of the fenestrated drape since it was laid: a jagged step in the cloth.
        internal float DrapeFollowStep{get{var ring=sheets.Find(s=>s.ring);var shown=ring.obj.GetComponent<MeshFilter>().sharedMesh.vertices;float Move(int i)=>shown[i].y-ring.vertices[i].y;float worst=0;for(int i=0;i<shown.Length;i++){if(i%ring.n>0)worst=Mathf.Max(worst,Mathf.Abs(Move(i)-Move(i-1)));if(i>=ring.n)worst=Mathf.Max(worst,Mathf.Abs(Move(i)-Move(i-ring.n)));}return worst;}}
        void SettleDrapes(ClothDrape.Settings settings,ClothDrape.Cache cache,Vector3[] extras)
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();const float margin=0.1f;float worst=0,worstP99=0;int lifted=0,cached=0,unpeaked=0,relifted=0,covered=0,opened=0;
            // What the cloth lies on: the coat and whatever is fastened over it (limb tie bands showed through the caudal drape, #334 review).
            var worn=new ClothDrape.HeightGrid(-clothX-margin,fieldZ-clothZ-margin,clothX+margin,fieldZ+clothZ+margin,settings.cell);worn.Raise(extras);
            float Body(float x,float z){float y=patientHeight(x,z),w=worn.Sample(x,z);return ClothDrape.HeightGrid.Supported(w)?Mathf.Max(y,w):y;}body=Body;
            var support=new ClothDrape.HeightGrid(-clothX-margin,fieldZ-clothZ-margin,clothX+margin,fieldZ+clothZ+margin,settings.cell);support.Fill((x,z)=>Body(x,z));
            // Cloth is simulated at points drape.cloth.sim_spacing apart, so the straight span between two of them cuts up to half that far inside a
            // right-angled edge. The table is that much wider for the cloth, which keeps its rounded corners from standing through (#298 Mac verify).
            var table=new ClothDrape.HeightGrid(-clothX-margin,fieldZ-clothZ-margin,clothX+margin,fieldZ+clothZ+margin,settings.cell);table.Fill((x,z)=>tableHeight(x,z));
            string passes=FormattableString.Invariant($"{DrapePasses} clearance={clearance:R} step={stackStep:R} edge={edgeGap:R}/{edgeBlend:R} hem={hemRound:R} patient={support.Hash()} table={table.Hash()}");var keys=new List<string>();
            table.Widen(settings.spacing/2);support.Max(table);var bare=new ClothDrape.HeightGrid(support);support.Tent(settings.tentWidth,settings.tentSlope);
            // The tent grows from nothing at the clamped window edge, like the clearance: the narrow, high belly of a sighthound counts as a narrow part,
            // and its tent held the cloth beside the edge up to 2 cm over that edge, in a ridge around the window (N811, tent_check: 949 of 1017 cells).
            float Untent(int i,float x,float z){float w=WindowWeight(i,x,z);return w<1?(w-1)*(support.Sample(x,z)-bare.Sample(x,z)):0;}
            var cover=new ClothDrape.HeightGrid(-clothX-margin,fieldZ-clothZ-margin,clothX+margin,fieldZ+clothZ+margin,settings.cell);
            var settled=new List<(Vector3[] v,Vector3[] nr)>();int separated=0;
            var folds=new Dictionary<GameObject,(Vector3[] quarter,Vector3 first,Vector3 last)>();  // corners as laid flat, before the settle moves them
            foreach(var sheet in sheets)if(sheet.fold){var quarter=sheets.Find(q=>q.drape==sheet.drape&&!q.fold).vertices;folds[sheet.obj]=(quarter,quarter[0],quarter[quarter.Length-1]);}
            foreach(var round in new[]{new[]{0,1},new[]{2,3},new[]{4}})
            {
                var runs=new List<(int drape,int sheet,ClothDrape.Pending run)>();
                try
                {
                    foreach(int i in round){var layer=support.Layer((x,z)=>Offset(i,x,z)+Untent(i,x,z)+(i==4?HemRise(x,z)*(1-WindowWeight(i,x,z)):0),cover,settings.ply,(x,z)=>i==4?WindowWeight(i,x,z):1);for(int k=0;k<sheets.Count;k++)if(sheets[k].drape==i&&!sheets[k].fold)runs.Add((i,k,ClothDrape.Begin(sheets[k].vertices,sheets[k].pinned,sheets[k].layout,layer,settings,cache,FormattableString.Invariant($"{passes} drape={i} ring={sheets[k].ring}"))));}
                    foreach(var (i,k,run) in runs)
                    {
                        if(run.Cached)cached++;keys.Add(run.KeyName);var (max,p99)=run.Complete(sheets[k].ring?edgeBlend:0);worst=Mathf.Max(worst,max);worstP99=Mathf.Max(worstP99,p99);
                        if(!(p99<=settings.strainLimit))throw new InvalidOperationException($"Drape {i} stretched {p99:F4} (99th percentile) beyond {settings.strainLimit:F4}");
                        if(run.Cached){SetCloth(sheets[k].obj,sheets[k].vertices,sheets[k].ring?sheets[k].n:0);continue;}
                        // The rise over the patient or table is always met; over an earlier drape only where it is small, since a drape hanging
                        // beside another's skirt sees the skirt's top in the height grid.
                        var v=sheets[k].vertices;
                        var ringSheet=sheets[k].ring;lifted+=ClothDrape.Lift(v,sheets[k].n,j=>{float floor=Mathf.Max(Body(v[j].x,v[j].z),tableHeight(v[j].x,v[j].z)),y=cover.Sample(v[j].x,v[j].z),need=float.IsFinite(floor)?floor+Offset(i,v[j].x,v[j].z)-v[j].y:0,under=y+settings.ply-v[j].y;if(ringSheet&&float.IsFinite(floor))under=Mathf.Lerp(need,under,WindowWeight(i,v[j].x,v[j].z));return ClothDrape.HeightGrid.Supported(y)&&under<=4*settings.ply?Mathf.Max(need,under):need;},ringSheet);
                        // Ring columns fan out towards the hem; drop one-column fins that hang free somewhere, down to what lies under them. Cloth below an earlier drape's
                        // top hangs beside that drape's skirt (as in the lift above): how low it may go is not known there, so it stays.
                        if(ringSheet)unpeaked+=ClothDrape.Unpeak(v,sheets[k].n,j=>{float floor=Mathf.Max(Body(v[j].x,v[j].z),tableHeight(v[j].x,v[j].z)),y=cover.Sample(v[j].x,v[j].z);floor=float.IsFinite(floor)?floor+Offset(i,v[j].x,v[j].z):float.NegativeInfinity;return ClothDrape.HeightGrid.Supported(y)?Mathf.Max(floor,y+settings.ply):floor;},true);
                        var pin=sheets[k].pinned;separated+=ClothDrape.Separate(v,sheets[k].n,ringSheet,settled,settings.ply,j=>pin(v[j].x,v[j].z),j=>ringSheet?WindowWeight(i,v[j].x,v[j].z):1);  // flank overlap: out of every earlier round's sheets (issue #200)
                        if(ringSheet)opened+=ClothDrape.OpenRim(v,sheets[k].n);
                        // Separate moves along the earlier sheet's normal, which on the flank points partly down, so it can push a vertex back
                        // under the patient (Pharaoh, drape 4 at 0.2 mm under, after drape.cloth.iterations 80, #232). Only such vertices are
                        // lifted again, to the same clearance as above; nowhere else is the separated cloth moved.
                        relifted+=ClothDrape.Lift(v,sheets[k].n,j=>{float floor=Body(v[j].x,v[j].z);return float.IsFinite(floor)&&v[j].y<floor?floor+Offset(i,v[j].x,v[j].z)-v[j].y:0;},ringSheet);
                        // Then between vertices: Pharaoh toe pads, narrower than the grid, stood through the caudal drape (#298 Mac verify), and so did a
                        // rounded corner of the wider table through the golden's full drape (2026-12-23).
                        var shortfall=ClothDrape.QuadShortfall(v,sheets[k].n,(x,z)=>Mathf.Max(Body(x,z),tableHeight(x,z))+Offset(i,x,z));covered+=ClothDrape.Lift(v,sheets[k].n,j=>shortfall[j],ringSheet);
                        if(edgeBlend>0)for(int j=0;j<v.Length;j++)if(pin(v[j].x,v[j].z))v[j].y=sheets[k].layout(v[j].x,v[j].z);  // the lifts above also raise the clamped edge
                        run.Store();SetCloth(sheets[k].obj,v,sheets[k].ring?sheets[k].n:0);
                    }
                }
                finally{foreach(var r in runs)r.run.Dispose();}
                foreach(var (i,k,_) in runs)cover.Raise(sheets[k].vertices);
                foreach(var (i,k,_) in runs)settled.Add((sheets[k].vertices,ClothDrape.GridNormals(sheets[k].vertices,sheets[k].n)));
            }
            FinishQuarters(settings,folds,Body);
            spanHeights=(float[])clothHeights.Clone();
            for(int iz=0;iz<clothNZ;iz++)for(int ix=0;ix<clothNX;ix++)
            {
                float x=Mathf.Lerp(-clothX,clothX,(float)ix/(clothNX-1)),z=Mathf.Lerp(-clothZ,clothZ,(float)iz/(clothNZ-1)),y=cover.Sample(x,z+fieldZ);
                if(ClothDrape.HeightGrid.Supported(y))clothHeights[iz*clothNX+ix]=y-clearance-(drapes.Length-1)*stackStep-Wrinkle(x,z);
            }
            ClothHeightRevision++;
            Debug.Log($"DCL_CLOTH_SETTLE sheets={sheets.Count} maxStrain={worst:F4} p99Strain={worstP99:F4} lifted={lifted} hemRise={(hemRise==null?0:Mathf.Max(hemRise)):F4} cached={cached} ms={clock.ElapsedMilliseconds} unpeaked={unpeaked} separated={separated} relifted={relifted} covered={covered} opened={opened} edgeStandoff={WindowEdgeStandoff:F4} keys={string.Join(",",keys)}");
        }
        // Heights of the four laid quarter drapes with their folds, as drawn; negative infinity off the cloth.
        internal Func<float,float,float> QuarterDrapesLaid{get;private set;}
        // The quarter drapes as drawn, once everything is settled: the full drape and the height field were laid on the settled cloth and do not change.
        void FinishQuarters(ClothDrape.Settings settings,Dictionary<GameObject,(Vector3[] quarter,Vector3 first,Vector3 last)> folds,Func<float,float,float> Body)
        {
            Func<float,float,float> Laid(int count){var laid=new List<(Vector3[],int[])>();foreach(var s in sheets)if(s.drape<count)laid.Add((s.vertices,s.obj.GetComponent<MeshFilter>().sharedMesh.triangles));return Heights(laid,fieldZ,clothX,clothZ,settings.cell);}
            Func<float,float,float> under=null;
            for(int d=0;d<4;d++)
            {
                var laid=sheets.Find(s=>s.drape==d&&!s.fold);var q=laid.vertices;int n=laid.n;if(d==2)under=Laid(2);
                // Point i along the edge, k rows in from the hem (or, from the window line, k rows out).
                int At(int k,int i,bool hem){bool last=(d==1||d==2)==hem;int row=last?n-1-k:k;return d<2?i*n+row:row*n+i;}
                float Spacing(bool hem)=>(q[At(0,n/2,hem)]-q[At(1,n/2,hem)]).magnitude;
                // Cloth is simulated coarser than it is drawn, so a hem pulled in between the legs turned in sharp corners there, like torn paper.
                int reach=Mathf.Max(1,Mathf.RoundToInt(hemRound/Spacing(true)));var was=(Vector3[])q.Clone();
                for(int k=0;k<reach;k++)for(int i=1;i<n-1;i++)
                {
                    int m=Mathf.Min(reach,Mathf.Min(i,n-1-i));var sum=Vector3.zero;float total=0;for(int j=-m;j<=m;j++){float w=m+1-Mathf.Abs(j);sum+=w*was[At(k,i+j,true)];total+=w;}
                    q[At(k,i,true)]=Vector3.Lerp(sum/total,was[At(k,i,true)],(float)k/reach);
                }
                var low=ClothDrape.QuadShortfall(q,n,(x,z)=>Mathf.Max(Body(x,z),tableHeight(x,z)));ClothDrape.Lift(q,n,j=>low[j],false);
                {
                    // The head and tail drapes are clamped down on the side drapes at the window corners. Settled, their edge stood up to 8 mm over
                    // them beside its clamped part, an open mouth; it lies down on them there. Where it hangs beside their skirts it stays.
                    float near=4*settings.ply;int rows=Mathf.Min(n-1,Mathf.CeilToInt(quarterFoldWidth/Spacing(false)));const int soft=2;
                    float Gap(Vector3 a){float y=Mathf.Max(under==null?float.NegativeInfinity:under(a.x,a.z)+stackStep,Mathf.Max(Body(a.x,a.z)+edgeGap,tableHeight(a.x,a.z)));return float.IsFinite(y)?Mathf.Max(0,a.y-y):float.PositiveInfinity;}
                    // How far each point may go down, here and halfway to its neighbours. The clamped part of the edge does not move and does not count.
                    var room=new float[rows*n];
                    System.Threading.Tasks.Parallel.For(0,room.Length,r=>
                    {
                        int k=r/n,i=r%n;var here=q[At(k,i,false)];if(laid.pinned(here.x,here.z)){room[r]=float.PositiveInfinity;return;}
                        float gap=Gap(here);for(int dk=-1;dk<=1;dk++)for(int di=-1;di<=1;di++)if(k+dk>=0&&i+di>=0&&i+di<n){var next=q[At(k+dk,i+di,false)];if(!laid.pinned(next.x,next.z))gap=Mathf.Min(gap,Gap((here+next)/2));}
                        // Whether it lies near enough to go down is asked square to the sheet: on the steep flank the way straight down is several times longer.
                        Vector3 along=q[At(k,Mathf.Min(i+1,n-1),false)]-q[At(k,Mathf.Max(i-1,0),false)],across=q[At(k+1,i,false)]-q[At(Mathf.Max(k-1,0),i,false)];
                        float apart=gap*Mathf.Abs(Vector3.Cross(along,across).normalized.y)/near;
                        room[r]=apart>=2?0:gap*(1-Mathf.Clamp01(apart-1));
                    });
                    // The least of the neighbours, then their mean: a smooth sheet that nowhere goes lower than it may.
                    float[] Over(float[] from,bool mean){var to=new float[from.Length];for(int k=0;k<rows;k++)for(int i=0;i<n;i++){float least=float.PositiveInfinity,sum=0;int count=0;for(int dk=-soft;dk<=soft;dk++)for(int di=-soft;di<=soft;di++){int kk=k+dk,ii=i+di;if(kk<0||kk>=rows||ii<0||ii>=n)continue;float f=from[kk*n+ii];if(float.IsInfinity(f))continue;least=Mathf.Min(least,f);sum+=f;count++;}to[k*n+i]=count==0||float.IsInfinity(from[k*n+i])?float.PositiveInfinity:mean?sum/count:least;}return to;}
                    var down=Over(Over(room,false),true);
                    for(int r=0;r<down.Length;r++)if(!float.IsInfinity(down[r]))q[At(r/n,r%n,false)].y-=down[r]*Mathf.SmoothStep(1,0,(float)(r/n)/rows);
                    // The lamp shone under the side drapes' edge, half a millimetre over the skin, and drew it on the table as a thin bright line (N185).
                    // The edge itself is pressed into the skin by one ply gap; half a millimetre left a broken line, as casters shrink in the shadow map.
                    if(d<2)for(int i=0;i<n;i++){int a=At(0,i,false);float skin=Body(q[a].x,q[a].z);if(q[a].y-skin<near)q[a].y=skin-settings.ply;}
                }
                SetCloth(laid.obj,q);
                foreach(var sheet in sheets)if(sheet.fold&&sheet.drape==d)
                {
                    // The fold is the quarter's own fabric turned over: every point of the strip rides on the quarter's point it was laid on, along
                    // the triangles drawn there. Left at its place in the field, it stayed on the skin where the quarter's free edge slid off or
                    // arched up, with a dark wall or an open hole between the two.
                    var v=sheet.vertices;var (quarter,first,last)=folds[sheet.obj];var normal=ClothDrape.GridNormals(quarter,n);
                    for(int j=0;j<v.Length;j++)
                    {
                        float fx=Mathf.Clamp01((v[j].x-first.x)/(last.x-first.x))*(n-1),fz=Mathf.Clamp01((v[j].z-first.z)/(last.z-first.z))*(n-1);int ix=Mathf.Min((int)fx,n-2),iz=Mathf.Min((int)fz,n-2),a=iz*n+ix;fx-=ix;fz-=iz;
                        Vector3 On(Vector3[] g)=>fx+fz<=1?g[a]+fx*(g[a+1]-g[a])+fz*(g[a+n]-g[a]):g[a+n+1]+(1-fx)*(g[a+n]-g[a+n+1])+(1-fz)*(g[a+1]-g[a+n+1]);
                        // The two plies meet at the crease and part from there, no further than the distance from it.
                        float crease=Mathf.Max(0,sheet.drape<2?Mathf.Abs(v[j].x)-apertureX:Mathf.Abs(v[j].z-fieldZ)-apertureZ);
                        v[j]=On(quarter)+On(normal).normalized*Mathf.Min(stackStep/2,crease);
                        // Between two quarter points the straight line can cut through a convex body.
                        float floor=Mathf.Max(Body(v[j].x,v[j].z),tableHeight(v[j].x,v[j].z));if(floor>v[j].y)v[j].y=floor;
                    }
                    SetCloth(sheet.obj,v);
                }
            }
            QuarterDrapesLaid=Laid(4);
        }
        // ring: an n-by-n ring grid whose first and last columns are the same fabric line; the lift and the normals treat them as one.
        static void SetCloth(GameObject obj,Vector3[] v,int ring=0)
        {
            for(int r=0;r<ring;r++){int a=r*ring,b=a+ring-1;float y=Mathf.Max(v[a].y,v[b].y);v[a].y=v[b].y=y;}
            var mesh=obj.GetComponent<MeshFilter>().sharedMesh;mesh.vertices=v;mesh.RecalculateNormals();
            if(ring>0){var normals=mesh.normals;for(int r=0;r<ring;r++){int a=r*ring,b=a+ring-1;normals[a]=normals[b]=(normals[a]+normals[b]).normalized;}mesh.normals=normals;}
            mesh.RecalculateBounds();
        }
        GameObject New(string name){var g=new GameObject(name);g.transform.SetParent(parent,false);return g;}
        static void MeshHost(GameObject host,Material material){host.AddComponent<MeshFilter>().sharedMesh=new Mesh{name=host.name};host.AddComponent<MeshRenderer>().sharedMaterial=material;}
        float Patient(float x,float z){float y=patientHeight(x,z+fieldZ);return float.IsFinite(y)?y:top;}
        void BuildClothHeightfield(Vector2 extent,int iterations,float fallbackHeight,float sag)
        {
            clothX=extent.x;clothZ=extent.y;clothNX=stations+1;clothNZ=stations*2+1;clothHeights=new float[clothNX*clothNZ];var minimum=new float[clothHeights.Length];var next=new float[clothHeights.Length];
            float cellX=2*clothX/(clothNX-1),cellZ=2*clothZ/(clothNZ-1);var tables=new float[minimum.Length];
            // Rows are independent (the height callbacks only read the projections), so they run in parallel (start-up stage 3).
            System.Threading.Tasks.Parallel.For(0,clothNZ,iz=>
            {
                float z=Mathf.Lerp(-clothZ,clothZ,(float)iz/(clothNZ-1));int first=-1,last=-1;
                for(int ix=0;ix<clothNX;ix++)
                {
                    float x=Mathf.Lerp(-clothX,clothX,(float)ix/(clothNX-1));int index=iz*clothNX+ix;float patient=float.NegativeInfinity;
                    // Cover the neighbouring half-cell, so the cloth bridges small surface protrusions.
                    for(int zz=-1;zz<=1;zz++)for(int xx=-1;xx<=1;xx++){float y=patientHeight(x+xx*cellX/2,z+fieldZ+zz*cellZ/2);if(float.IsFinite(y))patient=Mathf.Max(patient,y);}
                    minimum[index]=patient;tables[index]=tableHeight(x,z+fieldZ);
                    if(float.IsFinite(tables[index])){if(first<0)first=ix;last=ix;}
                }
                for(int ix=0;ix<clothNX;ix++)
                {
                    int index=iz*clothNX+ix;float support=tables[index];
                    // Free lateral edges hang from the actual tabletop; no hidden old cloth or guessed table height.
                    if(!float.IsFinite(support)){int edge=ix<first?first:last;support=edge>=0?tables[iz*clothNX+edge]-Mathf.Abs(ix-edge)*cellX*edgeDropSlope:fallbackHeight;}
                    minimum[index]=Mathf.Max(minimum[index],support);clothHeights[index]=minimum[index];
                }
            });
            // Each pass pulls unsupported cloth down by sag (V61, user request 2026-11-18: the drape hangs between the relaxed limbs
            // instead of tenting over them); cells resting on the patient or table stay at their support.
            for(int pass=0;pass<iterations;pass++){var from=clothHeights;var to=next;System.Threading.Tasks.Parallel.For(0,clothNZ,iz=>{for(int ix=0;ix<clothNX;ix++){float sum=0;int count=0;for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){int x=Mathf.Clamp(ix+dx,0,clothNX-1),z=Mathf.Clamp(iz+dz,0,clothNZ-1);sum+=from[z*clothNX+x];count++;}int index=iz*clothNX+ix;to[index]=Mathf.Max(minimum[index],sum/count-sag);}});var swap=clothHeights;clothHeights=next;next=swap;}
            ClothHeightRevision++;
        }
        public float ClothHeight(float x,float z,int layer=4)=>ClothHeightWithPatient(x,z,out _,out _,layer);
        // ClothHeight for many points: patientAbove(x, world z, y) gives the larger of y and the patient surface there.
        internal float ClothHeight(float x,float z,Func<float,float,float,float> patientAbove,int layer=4)=>patientAbove(x,z+fieldZ,ClothGrid(x,z))+clearance+layer*stackStep+Wrinkle(x,z);
        // The same where it lies above need; elsewhere no higher than need, and the patient under it is not sampled.
        internal float ClothHeightAbove(float x,float z,float need,Func<float,float,float,float> patientAbove,int layer=4)
        {
            float wave=Wrinkle(x,z);return patientAbove(x,z+fieldZ,Mathf.Max(ClothGrid(x,z),need-clearance-layer*stackStep-wave))+clearance+layer*stackStep+wave;
        }
        // The laid full drape beside its window (z in the world; negative infinity inside the window), and its upper bound over an xz box. Only reads
        // arrays, so many points may ask at once. A few millimetres above the drawn cloth, see DrapeTop.
        internal float FullDrapeTop(float x,float worldZ)
        {float z=worldZ-fieldZ;return x*x/(apertureX*apertureX)+z*z/(apertureZ*apertureZ)<=1?float.NegativeInfinity:ClothGrid(x,z)+clearance+4*stackStep+Wrinkle(x,z);}
        internal float FullDrapeMax(float minX,float maxX,float minZ,float maxZ)
        {
            int Cell(float v,float half,int n,int more)=>Mathf.Clamp(Mathf.FloorToInt((v/half+1)/2*(n-1))+more,0,n-1);
            int x0=Cell(minX,clothX,clothNX,0),x1=Cell(maxX,clothX,clothNX,1),z0=Cell(minZ-fieldZ,clothZ,clothNZ,0),z1=Cell(maxZ-fieldZ,clothZ,clothNZ,1);float most=float.NegativeInfinity;
            for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)most=Mathf.Max(most,clothHeights[z*clothNX+x]);
            return most+clearance+4*stackStep+wrinkle;
        }
        float ClothGrid(float x,float z)
        {
            float fx=Mathf.Clamp01((x/clothX+1)/2)*(clothNX-1),fz=Mathf.Clamp01((z/clothZ+1)/2)*(clothNZ-1);int ix=Mathf.FloorToInt(fx),iz=Mathf.FloorToInt(fz),nx=Mathf.Min(ix+1,clothNX-1),nz=Mathf.Min(iz+1,clothNZ-1);
            return Mathf.Lerp(Mathf.Lerp(clothHeights[iz*clothNX+ix],clothHeights[iz*clothNX+nx],fx-ix),Mathf.Lerp(clothHeights[nz*clothNX+ix],clothHeights[nz*clothNX+nx],fx-ix),fz-iz);
        }
        internal float ClothHeightWithPatient(float x,float z,out float patient,out float patientZ,int layer=4)
        {
            float y=ClothGrid(x,z);patientZ=z+fieldZ;patient=patientHeight(x,patientZ);if(float.IsFinite(patient))y=Mathf.Max(y,patient);
            return y+clearance+layer*stackStep+Wrinkle(x,z);
        }
        float Wrinkle(float x,float z)=>wrinkle*(1+Mathf.Sin(x/apertureX*Mathf.PI)*Mathf.Sin(z/apertureZ*Mathf.PI))/2;
        void BuildClothPointer()
        {
            var obj=New("Cloth surface pointer projection");obj.layer=LayerMask.NameToLayer("Ignore Raycast");clothPointer=obj.AddComponent<MeshCollider>();
            var v=new List<Vector3>();var t=new List<int>();
            for(int z=0;z<clothNZ;z++)for(int x=0;x<clothNX;x++)
            {
                float xx=Mathf.Lerp(-clothX,clothX,(float)x/(clothNX-1)),zz=Mathf.Lerp(-clothZ,clothZ,(float)z/(clothNZ-1));
                float y=ClothHeight(xx,zz);
                // A drape in the hand spans the belly: inside the window and over windowEdgeBlend around it the drag is measured on that span, not on
                // the edge laid down on the flank, which drops behind the Pharaoh's belly 4 cm from the midline, short of the unfolding travel.
                if(spanHeights!=null)y=Mathf.Lerp(Mathf.Max(y,spanHeights[z*clothNX+x]+clearance+4*stackStep+Wrinkle(xx,zz)),y,WindowWeight(4,xx,zz+fieldZ));
                v.Add(new Vector3(xx,y,zz+fieldZ));
                if(x>0&&z>0){int a=(z-1)*clothNX+x-1,b=a+1,c=a+clothNX,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}
            }
            var mesh=new Mesh{name="Continuous cloth input surface"};mesh.SetVertices(v);mesh.SetTriangles(t,0);mesh.RecalculateBounds();clothPointer.sharedMesh=mesh;Physics.SyncTransforms();
        }
        public bool TryClothPoint(Ray ray,out Vector3 point)
        {if(clothPointer.Raycast(ray,out var hit,float.MaxValue)){point=hit.point;return true;}point=default;return false;}
        // Moist laparotomy pad folded in two plies (user decision 2026-11-17 "soft edges" and "folded thickness"): rounded, slightly
        // irregular outline; the folded edge faces the wound and rolls over as a half round; on the other three sides the upper ply
        // stops short of the lower one, so both ply edges show. Every edge drops to the drape as a cloth side. Footprint, centre and
        // the spleen support pose are unchanged; the pad rests on the drawn drape (see DrapeTop).
        // Triangle indices of the pad's flat top (both row and column at full thickness), for overlays such as the blood stain.
        internal int[] SupportPadTop{get;private set;}=Array.Empty<int>();
        public GameObject CreateSupportPad(Vector3 centre,Vector3 extent,Material material,float gradientStep,float thickness,float inset,float cornerRadius,float wobble,float wave,float bridge,float bridgeAlong,out Pose pose)
        {
            if(!(bridge>=0)||!(bridgeAlong>=0))throw new ArgumentException("Invalid support pad bridge span");
            if(!(thickness>0)||!(inset>=0)||inset>=extent.x||inset>=extent.z||!(cornerRadius>=0)||cornerRadius>Mathf.Min(extent.x,extent.z)||!(wobble>=0)||!(wave>0))throw new ArgumentException("Invalid support pad shape");
            var host=New("Moist pad on active conforming drape");MeshHost(host,material);var probes=DrapeProbes();
            float fold=centre.x<0?1:-1,lower=thickness/2,radius=thickness/2;const int roll=6,turn=3;
            // The edge of a ply is as round as the ply is thick. As an upright wall it was a grey line drawn along the pad (N536). 
            void Edge(List<(float,float)> to,float at,float extentHere,float from,float up){for(int k=1;k<=turn;k++){float angle=Mathf.PI/2*k/turn;to.Add((at+lower/extentHere*(1-Mathf.Cos(angle)),from+(up-from)*Mathf.Sin(angle)));}}
            // Columns run across the pad from the open edge (a=-1) to the folded edge (a=1); rows run along it. h = height above the drape.
            var side=new List<(float a,float h)>{(-1,0)};float step=-1+inset/extent.x,ply=lower/extent.x;Edge(side,-1,extent.x,0,lower);
            for(int k=1,part=0;k<=stations;k++){float a=Mathf.Lerp(-1,1,(float)k/stations);if(part==0&&a>=step){side.Add((step,lower));Edge(side,step,extent.x,lower,thickness);part=1;}if(a<=-1+ply||a>=step&&a<=step+ply)continue;side.Add((a,part>0?thickness:lower));}
            var cols=new List<(float a,float h,float bulge)>();foreach(var (a,h) in side)cols.Add((a,h,0));
            for(int k=1;k<=roll;k++){float angle=Mathf.PI*k/roll;cols.Add((1,radius+radius*Mathf.Cos(angle),radius*Mathf.Sin(angle)));}
            // Rows: the same on both short sides.
            var half=new List<(float b,float h)>{(-1,0)};float lo=-1+inset/extent.z;ply=lower/extent.z;Edge(half,-1,extent.z,0,lower);
            for(int k=1,part=0;k<=stations;k++){float b=Mathf.Lerp(-1,1,(float)k/stations);if(part==0&&b>=lo){half.Add((lo,lower));Edge(half,lo,extent.z,lower,thickness);part=1;}if(b<=-1+ply||b>=lo&&b<=lo+ply)continue;if(b>0)break;half.Add((b,part>0?thickness:lower));}
            var rows=new List<(float b,float h)>(half);for(int k=half.Count-1;k>=0;k--)if(half[k].b<0)rows.Add((-half[k].b,half[k].h));
            var v=new List<Vector3>();var t2=new List<int>();var top=new List<int>();var above=new List<float>();int nx=cols.Count;
            for(int r=0;r<rows.Count;r++)for(int c=0;c<nx;c++)
            {
                var (a,hx,bulge)=cols[c];var (b,hz)=rows[r];float px=a*extent.x,pz=b*extent.z;
                // At the fold both plies are one cloth and end together: towards it the step between their ends closes. Kept up to the fold it was a gap in the corner (N905).
                float end=extent.z-Mathf.Abs(pz),both=inset+lower,near=1-Mathf.SmoothStep(0,1,(1-a)*extent.x/(2.5f*cornerRadius));
                if(near>0)pz=Mathf.Sign(pz)*(extent.z-end+near*(1-lower/both)*(end<both?end:both*(1-Mathf.SmoothStep(0,1,(end-both)/cornerRadius))));
                float sx=Mathf.Sign(px),sz=Mathf.Sign(pz),cx=sx*(extent.x-cornerRadius),cz=sz*(extent.z-cornerRadius),dx=px-cx,dz=pz-cz;
                if(dz*sz>0)bulge*=1-Mathf.SmoothStep(0,1,dz*sz/cornerRadius); // the roll of the fold runs out round the corner: ending there at its full 2 mm it left a notch in the outline (N905)
                if(dx*sx>0&&dz*sz>0){float l2=Mathf.Sqrt(dx*dx+dz*dz),linf=Mathf.Max(Mathf.Abs(dx),Mathf.Abs(dz));px=cx+dx*linf/l2;pz=cz+dz*linf/l2;}
                float noise=Mathf.PerlinNoise((centre.x+px)/wave,(centre.z+pz)/wave);
                // Each side's irregularity runs out towards the corner: both together pulled the corner's middle in and left a second nick there (N905).
                if(a<0)px+=Mathf.Pow(-a,6)*(1-Mathf.Pow(b,6))*wobble*noise;pz-=sz*Mathf.Pow(Mathf.Abs(b),6)*(1-Mathf.Pow(Mathf.Max(a,0),6)/2)*wobble*noise;
                float x=centre.x+fold*(px+bulge),z=centre.z+pz;v.Add(new Vector3(x,DrapeTop(x,z,probes)+Mathf.Min(hx,hz),z));above.Add(Mathf.Min(hx,hz));
                if(r>0&&c>0){int i0=(r-1)*nx+c-1,i1=i0+1,i2=i0+nx,i3=i2+1;if(fold>0)t2.AddRange(new[]{i0,i2,i1,i1,i2,i3});else t2.AddRange(new[]{i0,i1,i2,i1,i3,i2});if(cols[c-1].h==thickness&&hx==thickness&&rows[r-1].h==thickness&&hz==thickness)top.AddRange(t2.GetRange(t2.Count-6,6));}
            }
            // 3x3 grid max (dilate) or mean (blur) of a per-vertex field; repeated dilate-then-blur never lowers a value.
            float[] Grid(float[] field,bool blur)
            {
                var next=new float[field.Length];
                for(int r=0;r<rows.Count;r++)for(int c=0;c<nx;c++){float m=blur?0:float.MinValue;int n=0;for(int dr=-1;dr<=1;dr++)for(int dc=-1;dc<=1;dc++){int rr=r+dr,cc=c+dc;if(rr<0||cc<0||rr>=rows.Count||cc>=nx)continue;float x=field[rr*nx+cc];if(blur)m+=x;else m=Mathf.Max(m,x);n++;}next[r*nx+c]=blur?m/n:m;}
                return next;
            }
            // A soaked pad is stiffer than the drape's small wrinkles: under its plies the drape height is replaced by its local mean, so
            // the pad top no longer copies each wrinkle as grey stripes (#242 item 1). The mean is a separable Gaussian in metres over
            // each grid line's station positions: sigma = support.bridge_span/2 across (x, toward the folded edge under the hilar fat)
            // and support.bridge_span_along/2 along (z). The stripes vary along z, so only the along sigma must be wide (#251 Mac
            // review); a wide across sigma lifted the pad's folded-edge rows into the fat over the curved drape (black dashes, #251
            // re-review), so across stays at the #249 value. Along the pad each station weighs by its share of the line (half the gap
            // to each neighbour), so the duplicated edge and step rows count once; index-space passes over-weighted them and creased
            // the golden pad corner (#249/#251 Mac reviews). Across, each column weighs one, as in #249: the six roll columns at the
            // folded edge then pin that edge to the drape under the roll, and share weights there let the edge rise into the hilar fat
            // on the Pharaoh patient (dark dashes, #251). A mean keeps the pad's mean height (an upper envelope lifted it into the
            // supported spleen and failed the spleen guide self-test). The plies (4 mm) are thicker than the wrinkles, and any drape
            // crest left above the pad is still raised through by the face passes below. Cloth edges (zero height) still drop to the drape itself.
            if(bridge>0||bridgeAlong>0)
            {
                var drapeY=new float[v.Count];for(int k=0;k<v.Count;k++)drapeY[k]=v[k].y-above[k];
                float[] Line(float[] field,bool alongRows,float sigma)
                {
                    int n=alongRows?rows.Count:nx;var pos=new float[n];var share=new float[n];
                    for(int i=0;i<n;i++)pos[i]=alongRows?rows[i].b*extent.z:cols[i].a*extent.x;
                    for(int i=0;i<n;i++)share[i]=alongRows?(pos[Mathf.Min(i+1,n-1)]-pos[Mathf.Max(i-1,0)])/2:1;
                    var next=new float[field.Length];
                    for(int r=0;r<rows.Count;r++)for(int c=0;c<nx;c++)
                    {
                        int at=alongRows?r:c;float m=0,w=0;
                        for(int j=0;j<n;j++){float d=(pos[j]-pos[at])/sigma,g=share[j]*Mathf.Exp(-0.5f*d*d);m+=g*field[alongRows?j*nx+c:r*nx+j];w+=g;}
                        next[r*nx+c]=w>0?m/w:field[r*nx+c];
                    }
                    return next;
                }
                if(bridge>0)drapeY=Line(drapeY,false,bridge/2);if(bridgeAlong>0)drapeY=Line(drapeY,true,bridgeAlong/2);
                for(int k=0;k<v.Count;k++)if(above[k]>0)v[k]=new Vector3(v[k].x,drapeY[k]+above[k],v[k].z);
            }
            // The pad bridges the folds of a settled drape: wherever the drape rises above a pad face between its vertices, the face's
            // vertices are raised by the difference plus one ply (a few passes, since a raised vertex also moves its neighbouring faces).
            var ground=new float[v.Count];for(int k=0;k<v.Count;k++)ground[k]=v[k].y;
            for(int pass=0;pass<3;pass++)
            {
                var raise=new float[v.Count];bool any=false;
                for(int k=0;k<t2.Count;k+=3){var c=(v[t2[k]]+v[t2[k+1]]+v[t2[k+2]])/3;float deficit=DrapeTop(c.x,c.z,probes)-c.y;if(deficit>0){any=true;for(int j=0;j<3;j++)raise[t2[k+j]]=Mathf.Max(raise[t2[k+j]],deficit+stackStep);}}
                if(!any)break;for(int k=0;k<v.Count;k++)if(raise[k]>0)v[k]+=Vector3.up*raise[k];
            }
            // Face-wise raises leave steps that shade as squares (Mac review 2026-12-14). Smooth the total raise over the grid by
            // dilate-then-box-blur (3x3 each, twice): every blurred value is at least the original, so the drape clearance holds.
            var lifted=new float[v.Count];for(int k=0;k<v.Count;k++)lifted[k]=v[k].y-ground[k];
            for(int it=0;it<2;it++)lifted=Grid(Grid(lifted,false),true);
            for(int k=0;k<v.Count;k++)v[k]=new Vector3(v[k].x,ground[k]+lifted[k],v[k].z);
            // Where the drape climbs toward the wound (Pharaoh), the face raises above lift the roll's lower stations more than its top;
            // the roll then folded up over its top and its underside, lit from below, showed as a dark blue-grey sliver along the pad's
            // folded edge (#242). No roll station is left above both the roll's drawn profile under its first station and one ply above
            // the drape, so the roll keeps its curl where it can and never dips into the drape.
            for(int r=0;r<rows.Count;r++){int start=r*nx+nx-roll-1;for(int k=1;k<=roll;k++){int i=start+k;v[i]=new Vector3(v[i].x,Mathf.Min(v[i].y,Mathf.Max(v[start].y+above[i]-above[start],DrapeTop(v[i].x,v[i].z,probes)+stackStep)),v[i].z);}}
            // The floor above is per vertex, but the drape margin check samples face centres; on a convex drape a roll face can still
            // dip under between its vertices (golden after #259, -0.85 mm, #261 Mac review). Re-run the face raise on roll faces only.
            for(int pass=0;pass<3;pass++)
            {
                var raise=new float[v.Count];bool any=false;
                for(int k=0;k<t2.Count;k+=3){if(t2[k]%nx<nx-roll&&t2[k+1]%nx<nx-roll&&t2[k+2]%nx<nx-roll)continue;var c=(v[t2[k]]+v[t2[k+1]]+v[t2[k+2]])/3;float deficit=DrapeTop(c.x,c.z,probes)-c.y;if(deficit>0){any=true;for(int j=0;j<3;j++)raise[t2[k+j]]=Mathf.Max(raise[t2[k+j]],deficit+stackStep);}}
                if(!any)break;for(int k=0;k<v.Count;k++)if(raise[k]>0)v[k]+=Vector3.up*raise[k];
            }
            // Each border vertex shares its place with the ply edge above it. On a steep drape the mean above can leave that edge lower: the border
            // then stood up as a white flap at the pad corner.
            void Under(int border,int ply){if(v[border].y>v[ply].y)v[border]=new Vector3(v[border].x,v[ply].y,v[border].z);}
            for(int c=0;c<nx;c++){Under(c,nx+c);Under((rows.Count-1)*nx+c,(rows.Count-2)*nx+c);}for(int r=0;r<rows.Count;r++)Under(r*nx,r*nx+1);
            SupportPadTop=top.ToArray();SetMesh(host,v,t2);
            float relativeZ=centre.z-fieldZ,y=ClothHeight(centre.x,relativeZ)+extent.y,ddx=(ClothHeight(centre.x+gradientStep,relativeZ)-ClothHeight(centre.x-gradientStep,relativeZ))/(2*gradientStep),ddz=(ClothHeight(centre.x,relativeZ+gradientStep)-ClothHeight(centre.x,relativeZ-gradientStep))/(2*gradientStep);pose=new Pose(new Vector3(centre.x,y,centre.z),Quaternion.FromToRotation(Vector3.up,new Vector3(-ddx,1,-ddz).normalized));DropProbes(probes);return host;
        }
        List<MeshCollider> DrapeProbes()
        {CatchUpDrapes();var probes=new List<MeshCollider>();foreach(var drape in drapes)foreach(var f in drape.GetComponentsInChildren<MeshFilter>()){var c=f.gameObject.AddComponent<MeshCollider>();c.sharedMesh=f.sharedMesh;probes.Add(c);}Physics.SyncTransforms();return probes;}
        static void DropProbes(List<MeshCollider> probes){foreach(var c in probes)UnityEngine.Object.DestroyImmediate(c);}
        // Height of the drawn drape. ClothHeight stacks four plies and clearances on the table grid and stands 4 to 10 mm above it: the pad set
        // on that floated over the field. Just past the window edge the nearest drape outward counts, one ply per step.
        float DrapeTop(float x,float z,List<MeshCollider> probes)
        {
            float px=x;
            for(int step=0;step<8;step++,px+=Mathf.Sign(x)*stackStep)
            {float y=float.NegativeInfinity;var ray=new Ray(new Vector3(px,top+1,z),Vector3.down);foreach(var c in probes)if(c.Raycast(ray,out var hit,2))y=Mathf.Max(y,hit.point.y);if(float.IsFinite(y))return y;}
            return ClothHeight(x,z-fieldZ);
        }
        // Lowest pad height above the drawn drape over every pad triangle centre; negative means the drape shows through the pad.
        internal float SupportPadDrapeMargin(GameObject pad)
        {
            var probes=DrapeProbes();var mesh=pad.GetComponent<MeshFilter>().sharedMesh;var vertices=mesh.vertices;var indices=mesh.triangles;float margin=float.PositiveInfinity;
            try{for(int i=0;i<indices.Length;i+=3){var p=pad.transform.TransformPoint((vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3);margin=Mathf.Min(margin,p.y-DrapeTop(p.x,p.z,probes));}}
            finally{DropProbes(probes);}
            return margin;
        }
        public float WoundWidth=>walls[0].GetComponent<MeshFilter>().sharedMesh.bounds.size.x;
        internal string WoundSurfaceWorst()
        {float error=-1;int at=-1;var vertices=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;for(int i=0;i<vertices.Length;i+=2){var p=vertices[i];float e=Mathf.Abs(p.y-Patient(p.x,p.z-fieldZ));if(e>error){error=e;at=i;}}
         if(at<0)return "none";var q=vertices[at];float d=0.002f,sx=(Patient(q.x+d,q.z-fieldZ)-Patient(q.x-d,q.z-fieldZ))/(2*d),sz=(Patient(q.x,q.z-fieldZ+d)-Patient(q.x,q.z-fieldZ-d))/(2*d);
         return $"vertex={at}/{vertices.Length} p=({q.x:F4},{q.y:F4},{q.z:F4}) patient={Patient(q.x,q.z-fieldZ):F4} slope=({sx:F2},{sz:F2}) pulled={pulledSurfacePoint!=null}";}
        internal float WoundSurfaceMaxError()
        {float error=0;var vertices=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;for(int i=0;i<vertices.Length;i+=2){var p=vertices[i];error=Mathf.Max(error,Mathf.Abs(p.y-Patient(p.x,p.z-fieldZ)));}return error;}
        internal (float error,float planar,int sampled,float shaderGap) PulledWallAudit(ProcedureInteraction state,float opening)
        {
            var vertices=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;float error=0,planar=0,shaderGap=0;int sampled=0,count=ActiveWoundStations+1;
            for(int side=-1;side<=1;side+=2)for(int i=0;i<count;i++)
            {
                float z=Mathf.Lerp(-cutLength,cutLength,(float)i/ActiveWoundStations),x=side*Width(z,Depth(state,z),opening);var point=pulledSurfacePoint?.Invoke(x,z+fieldZ);if(!point.HasValue)continue;
                var actual=vertices[(side<0?0:count*2)+i*2];error=Mathf.Max(error,Vector3.Distance(actual,point.Value));planar=Mathf.Max(planar,Vector2.Distance(new Vector2(x,z+fieldZ),new Vector2(point.Value.x,point.Value.z)));float actualZ=actual.z-fieldZ;float shaderX=side*Width(actualZ,Depth(state,actualZ),opening);shaderGap=Mathf.Max(shaderGap,Mathf.Abs(actual.x-shaderX));sampled++;
            }
            return (error,planar,sampled,shaderGap);
        }
        // shortcut: this is a projected edge mask, not cut topology; replace when the patient mesh supports real incision edges.
        internal bool TryWoundBoundary(Texture2D texture,out Vector2 range)
        {
            range=default;var v=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;int count=ActiveWoundStations+1;
            if(!woundFullyBound||texture==null||texture.width!=1||texture.height<2||v.Length!=count*4)return false;
            for(int side=0;side<2;side++)for(int i=0;i<count;i++)
            {var p=v[side*count*2+i*2];if(!float.IsFinite(p.x)||!float.IsFinite(p.z)||(i>0&&p.z<=v[side*count*2+(i-1)*2].z))return false;}
            float lo=Mathf.Min(v[0].z,v[count*2].z),hi=Mathf.Max(v[(count-1)*2].z,v[count*2+(count-1)*2].z);if(!(hi>lo))return false;
            float X(int side,float z)
            {
                int offset=side*count*2;if(z<=v[offset].z)return v[offset].x;if(z>=v[offset+(count-1)*2].z)return v[offset+(count-1)*2].x;
                int a=0,b=count-1;while(b-a>1){int m=(a+b)/2;if(v[offset+m*2].z<z)a=m;else b=m;}
                var p=v[offset+a*2];var q=v[offset+b*2];return Mathf.Lerp(p.x,q.x,(z-p.z)/(q.z-p.z));
            }
            for(int side=0;side<2;side++)for(int i=0;i<count;i++)
            {float z=v[side*count*2+i*2].z,left=X(0,z),right=X(1,z);if(!float.IsFinite(left)||!float.IsFinite(right)||left>right)return false;}
            var colors=new Color[texture.height];for(int i=0;i<colors.Length;i++)
            {float z=Mathf.Lerp(lo,hi,(float)i/(colors.Length-1));float left=X(0,z),right=X(1,z);if(!float.IsFinite(left)||!float.IsFinite(right)||left>right)return false;colors[i]=new Color(left,right,0,1);}
            texture.SetPixels(colors);texture.Apply(false);range=new Vector2(lo-fieldZ,hi-fieldZ);return true;
        }
        internal void RestoreAnalyticWound(ProcedureInteraction state,float opening)
        {var saved=pulledSurfacePoint;builtLeft=null;try{pulledSurfacePoint=null;UpdateWound(state,opening);}finally{pulledSurfacePoint=saved;}}
        internal bool WoundBindingGuardSelfTest(ProcedureInteraction state,float opening,Texture2D texture)
        {
            var saved=pulledSurfacePoint;int calls=0;
            builtLeft=null;try{pulledSurfacePoint=(x,z)=>++calls==1?(Vector3?)null:saved(x,z);UpdateWound(state,opening);return !TryWoundBoundary(texture,out _);}
            finally{pulledSurfacePoint=saved;UpdateWound(state,opening);}
        }
        internal float WoundBoundaryError(Texture2D texture,Vector2 range)
        {
            var v=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;int count=ActiveWoundStations+1;float error=0;int worstSide=-1,worstStation=-1;float actualX=0,expectedX=0,worldZ=0;
            for(int side=0;side<2;side++)for(int i=0;i<count;i++)
            {var p=v[side*count*2+i*2];float expected;if(texture.filterMode==FilterMode.Point){if(!WoundBoundaryResampler.TrySampleKnotTexture(texture,p.z,out var edges))return float.PositiveInfinity;expected=side==0?edges.x:edges.y;}else{float t=(p.z-fieldZ-range.x)/(range.y-range.x);var edge=texture.GetPixelBilinear(0.5f,Mathf.Clamp01(t)*(texture.height-1)/texture.height);expected=side==0?edge.r:edge.g;}float current=Mathf.Abs(p.x-expected);if(current>error){error=current;worstSide=side;worstStation=i;actualX=p.x;expectedX=expected;worldZ=p.z;}}
            if(sutureLeft!=null)Debug.Log("DCL_CT_WOUND_ERROR_WITNESS side="+worstSide+" station="+worstStation+" x="+actualX.ToString("R")+" mask="+expectedX.ToString("R")+" z="+worldZ.ToString("R"));
            return error;
        }
        internal bool TrySutureWallDeviation(out float maximum,out Vector2 uncovered)
        {
            maximum=0;uncovered=default;if(sutureLeft==null||sutureRight==null)return false;
            var v=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;int count=ActiveWoundStations+1;if(v.Length!=count*4)return false;
            var left=new Vector3[count];var right=new Vector3[count];for(int i=0;i<count;i++){left[i]=v[i*2];right[i]=v[count*2+i*2];}
            if(!WoundBoundaryResampler.TryDeviation(sutureLeft,left,out float le,out var lu)||!WoundBoundaryResampler.TryDeviation(sutureRight,right,out float re,out var ru))return false;
            maximum=Mathf.Max(le,re);uncovered=new Vector2(Mathf.Max(lu.x,ru.x),Mathf.Max(lu.y,ru.y));return true;
        }
        public int VisibleWallCount{get{int n=0;foreach(var w in walls)if(w.activeSelf&&w.GetComponent<MeshFilter>().sharedMesh.triangles.Length>0)n++;return n;}}
        internal Renderer[] DrapeRenderers{get{var result=new List<Renderer>();foreach(var drape in drapes)result.AddRange(drape.GetComponentsInChildren<Renderer>(true));return result.ToArray();}}
        // How far any half-unfolded drape reaches above the highest point of the same drapes once laid. steps: fractions tried between 0 and 1.
        internal float UnfoldRise(int steps)
        {
            var folds=drapes.SelectMany(d=>d.GetComponentsInChildren<ClothUnfold>(true)).ToArray();float laid=folds.Max(f=>f.Top(1)),rise=float.NegativeInfinity;
            foreach(var f in folds)foreach(float side in new[]{1f,-1f})for(int i=1;i<steps;i++)rise=Mathf.Max(rise,f.Top((float)i/steps,side)-laid);return rise;
        }
        // The full drape opens one side at a time: sides already pulled lie as laid, the pulled one is part way, the others are folded at the window.
        // A side not in turn stays in the packet; its stack may move by less than one fold (a twelfth) when the packet it lies in opens.
        internal string FullDrapeSideFault()
        {
            var full=edgeSheet.obj.GetComponent<ClothUnfold>();int sides=PreparationReadiness.FullDirections.Length;
            foreach(float first in new[]{1f,-1f})for(int step=0;step<2*sides;step++)for(int side=0;side<sides;side++)
            {
                float amount=step/(2f*sides),expected=PreparationReadiness.FullDrapeSide(amount,side),open=full.SideOpen(amount,first,side),folded=full.SideOpen(0,first,side);
                if(expected<=0?Mathf.Abs(open-folded)>.05f||folded>=1:expected>=1?open!=1:!(open>folded&&open<1))return $"amount={amount} first={first} side={side} open={open} folded={folded} expected={expected}";
            }
            return null;
        }
        public bool DrapesClearSupport{get{CatchUpDrapes();for(int i=0;i<drapes.Length;i++)foreach(var f in drapes[i].GetComponentsInChildren<MeshFilter>())foreach(var v in f.sharedMesh.vertices){float y=(body??patientHeight)(v.x,v.z);if(float.IsFinite(y)&&v.y<y){Debug.Log($"DCL_DRAPE_UNDER drape={i} {f.name} at={v.ToString("F4")} patient={y:F4}");return false;}}return DrapesClearTable;}}
        // The table has hard edges, so the drawn cloth is checked between its points too: the middle and the edge middles of every triangle.
        bool DrapesClearTable{get{for(int i=0;i<drapes.Length;i++)foreach(var f in drapes[i].GetComponentsInChildren<MeshFilter>()){var v=f.sharedMesh.vertices;var t=f.sharedMesh.triangles;for(int k=0;k<t.Length;k+=3){Vector3 a=v[t[k]],b=v[t[k+1]],c=v[t[k+2]];foreach(var p in new[]{(a+b+c)/3,(a+b)/2,(b+c)/2,(c+a)/2}){float y=tableHeight(p.x,p.z);if(float.IsFinite(y)&&p.y<y){Debug.Log($"DCL_DRAPE_UNDER_TABLE drape={i} {f.name} at={p.ToString("F4")} table={y:F4}");return false;}}}}return true;}}
        // Stage 9 (user approval 2026-11-14, includes the motion input): the exploration omentum becomes the lace omentum of stage 8,
        // a grid of woundStations+1 rows by columns across the wound at the omentum depth (depthStep*4), lifted by lift(x, world z)
        // for its fat bands and folds and drawn with the shared omentum material. cover(x, world z), when given, lowers that depth onto the organs
        // under the wound (user decision 2026-11-19, cavity depth review A); it never raises the sheet. It must be built before ConfigureExplorationMotion,
        // which takes this mesh as the solver rest shape; the retraction pose, retained fold and contacts work on any grid.
        // widthScale widens the grid past the wound edges so its sides lie under the walls (#274 A2).
        internal void LaceOmentum(int columns,float widthScale,Func<float,float,float> lift,Material material,Func<float,float,float> cover=null)
        {
            if(explorationMotion!=null)throw new InvalidOperationException("Lace the omentum before exploration motion is configured");
            if(columns<3)throw new ArgumentException("Lace omentum needs at least three columns");
            if(!float.IsFinite(widthScale)||widthScale<1)throw new ArgumentException("Lace omentum width scale must be at least 1");
            var v=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();var drop=new List<float>();
            for(int i=0;i<=woundStations;i++)
            {
                float z=Mathf.Lerp(-cutLength,cutLength,(float)i/woundStations),w=Width(z,1,1)*widthScale;
                for(int j=0;j<columns;j++){float x=Mathf.Lerp(-w,w,(float)j/(columns-1)),raise=lift(x,z+fieldZ),former=Patient(x,z)-depthStep*4,level=cover!=null?Mathf.Min(former,cover(x,z+fieldZ)):former;drop.Add(former-level);v.Add(new Vector3(x,level+raise,z+fieldZ));uv.Add(new Vector2(x,z+fieldZ));if(i>0&&j>0){int a=(i-1)*columns+j-1,b=a+1,c=a+columns,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}}
            }
            SetMesh(omentum,v,t);omentum.GetComponent<MeshFilter>().sharedMesh.SetUVs(0,uv);
            // It lies under the peritoneal veil. Drawn first with depth, its clear parts over the liver hid the veil where the two sheets come
            // within a hair of each other, as a dark splinter at the wound edge (N144). Drawn first and without depth, as the bowel omentum below.
            material.renderQueue=(int)UnityEngine.Rendering.RenderQueue.Transparent-1;material.SetInt("_ZWrite",0);
            var renderer=omentum.GetComponent<Renderer>();var old=renderer.sharedMaterial;renderer.sharedMaterial=material;if(old!=null&&old!=material){if(Application.isPlaying)UnityEngine.Object.Destroy(old);else UnityEngine.Object.DestroyImmediate(old);}
            omentumColumns=columns;omentumWidthScale=widthScale;coverDrop[1]=drop.ToArray();
        }
        // Stage 16 (user 2026-12-04 "둘다 구현해", option B): after exploration the greater omentum stays draped over the bowel loops
        // (the veil above is hidden from stage 7), so the bowel shows only through its lace. Same grid and lift as LaceOmentum; the
        // material's lace alpha already limits it to where it lies on the bowel. Display only; no contact or judgment uses it.
        // clearance (#274, 2026-12-22): the grid is coarser than the bowel loops, so between grid points a loop rose through the flat
        // triangles of this sheet (golden p8; a lace texture dump showed no hole in the maps). The sheet rides clearance above its cover.
        internal void DrapeBowelOmentum(int columns,Func<float,float,float> lift,Material material,Func<float,float,float> cover,float clearance)
        {
            if(columns<3)throw new ArgumentException("Bowel omentum needs at least three columns");
            var v=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            for(int i=0;i<=woundStations;i++)
            {
                float z=Mathf.Lerp(-cutLength,cutLength,(float)i/woundStations),w=Width(z,1,1);
                for(int j=0;j<columns;j++){float x=Mathf.Lerp(-w,w,(float)j/(columns-1)),level=Mathf.Min(Patient(x,z)-depthStep*4,cover(x,z+fieldZ));v.Add(new Vector3(x,level+lift(x,z+fieldZ)+clearance,z+fieldZ));uv.Add(new Vector2(x,z+fieldZ));if(i>0&&j>0){int a=(i-1)*columns+j-1,b=a+1,c=a+columns,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}}
            }
            // The fat bands are narrower than the mesh is fine, so single points stood up and the sheet kinked like foil from row to row.
            // Each point takes a quarter of its own height, the rest from its neighbours (weights 1 2 1 both ways); the rim keeps its place.
            var laid=v.ConvertAll(p=>p.y);float Row(int a)=>(laid[a-1]+2*laid[a]+laid[a+1])/4;
            for(int i=1;i<woundStations;i++)for(int j=1;j<columns-1;j++){int a=i*columns+j;var p=v[a];p.y=(Row(a-columns)+2*Row(a)+Row(a+columns))/4;v[a]=p;}
            SetMesh(bowelOmentum,v,t);bowelOmentum.GetComponent<MeshFilter>().sharedMesh.SetUVs(0,uv);
            var renderer=bowelOmentum.GetComponent<Renderer>();var old=renderer.sharedMaterial;renderer.sharedMaterial=material;if(old!=null&&old!=material){if(Application.isPlaying)UnityEngine.Object.Destroy(old);else UnityEngine.Object.DestroyImmediate(old);}
            // #274 p8 hole (2026-12-22): this sheet lies under the educational greater omentum, and both are alpha-blended with depth
            // writes. Sorted by object centre, the educational omentum could draw first; its clear lace regions still wrote depth and
            // hid this sheet behind them, which showed as a sharp-edged hole (hiding the educational omentum alone removed it). The
            // deeper sheet draws one queue step earlier, so it is always behind the omentum in draw order.
            material.renderQueue=(int)UnityEngine.Rendering.RenderQueue.Transparent-1;
            // Drawn first, its own clear lace regions must not write depth either, or they hide what lies under them (a dark band by
            // the wound edge in the queue-only trial).
            material.SetInt("_ZWrite",0);
            bowelOmentumBuilt=true;
        }
        // Test: both membranes as they are, and laid anew over the skin as it lies now. For stage 6, where they are drawn.
        internal Vector3[] MembranesForTest=>new[]{peritoneum,omentum}.SelectMany(m=>{var mesh=m.GetComponent<MeshFilter>().sharedMesh;return mesh.vertices.Concat(mesh.normals).Append(mesh.bounds.min).Append(mesh.bounds.max).Append(m.transform.localPosition).Append(m.transform.localScale);}).ToArray();
        internal Vector3[] MembranesLaidAnewForTest(int explored){for(int i=0;i<2;i++){explorationMotion[i].Reset();retainedFold[i]=-1;SetRetainedFold(i,explored>i?1:0);}return MembranesForTest;}
        internal Vector3[] PeritoneumRowsForTest(out int columns){columns=peritoneumColumns;return peritoneum.GetComponent<MeshFilter>().sharedMesh.vertices;}
        // Cavity depth review (user 2026-11-19 "복막도 장기 따라 덮게 해"): the peritoneal veil, a grid of woundStations+1 rows by columns,
        // lies on cover(x, world z) (the caller keeps it over the organs and the omentum) instead of flat at depthStep*3 under the skin;
        // it never rises above that depth.
        // Like LaceOmentum it must be built before ConfigureExplorationMotion, which takes this mesh as the solver rest shape.
        // Stage-6 veil (#225 Goal A, 2026-12-15): film, when given, replaces the shared opaque peritoneum material on this veil only (the
        // cavity backdrop keeps it), drawn over UV0 = (x, world z) like the lace omentum, so the omentum and organs show through it;
        // a clear film casts no shadow on them.
        internal void CoverPeritoneum(int columns,float widthScale,Func<float,float,float> cover,Material film=null)
        {
            if(explorationMotion!=null)throw new InvalidOperationException("Cover the peritoneum before exploration motion is configured");
            if(columns<3)throw new ArgumentException("Peritoneal veil needs at least three columns");
            if(!float.IsFinite(widthScale)||widthScale<1)throw new ArgumentException("Peritoneal veil width scale must be at least 1");
            // The veil runs widthScale times the cut width (#274 A2 follow-up); the cavity backdrop is built separately (Cavity).
            var v=new List<Vector3>();var t=new List<int>();var drop=new List<float>();
            for(int i=0;i<=woundStations;i++)
            {
                float z=Mathf.Lerp(-cutLength,cutLength,(float)i/woundStations),w=Width(z,1,1);
                for(int j=0;j<columns;j++){float x=Mathf.Lerp(-w*widthScale,w*widthScale,(float)j/(columns-1)),former=Patient(x,z)-depthStep*3,level=Mathf.Min(former,cover(x,z+fieldZ));drop.Add(former-level);v.Add(new Vector3(x,level,z+fieldZ));if(i>0&&j>0){int a=(i-1)*columns+j-1,b=a+1,c=a+columns,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}}
            }
            SetMesh(peritoneum,v,t);peritoneumColumns=columns;peritoneumWidthScale=widthScale;coverDrop[0]=drop.ToArray();
            if(film!=null){var uv=new List<Vector2>(v.Count);foreach(var p in v)uv.Add(new Vector2(p.x,p.z));peritoneum.GetComponent<MeshFilter>().sharedMesh.SetUVs(0,uv);var renderer=peritoneum.GetComponent<Renderer>();renderer.sharedMaterial=film;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;}
        }
        float RetractionX(float requested)=>Mathf.Sign(requested)*Mathf.Min(Mathf.Abs(requested),cutWidth*retraction*(1-retainedMembraneWidth));
        // shortcut: retained folds are display transforms, replace with validated tissue mechanics when available.
        Vector3 RetractionPosition(GameObject host,float requested,bool completed)=>!completed?Vector3.zero:new Vector3(RetractionX(requested)*(host==omentum?retainedOmentumInset:1),host==omentum?retainedOmentumLift:0,0);
        // shortcut: this retained fold is a visual approximation, replace it with measured membrane mechanics when available.
        void SetRetainedFold(int target,float amount)
        {
            if(explorationMotion==null||target<0||target>=explorationMotion.Length)return;var motion=explorationMotion[target];
            if(motion.Active||!motion.OwnsCurrentMesh)return;
            var mesh=motion.Filter.sharedMesh;var vertices=mesh.vertices;
            // Rows of woundStations+1, columns: peritoneumColumns for the peritoneum, omentumColumns for the lace omentum (stage 9). The fold lifts the
            // interior by sin across the columns, which for 3 columns is the former middle-column fold exactly.
            int columns=target==1?omentumColumns:peritoneumColumns;
            if(vertices.Length!=(woundStations+1)*columns)throw new InvalidOperationException("Retained membrane topology changed");
            bool changed=retainedFold[target]!=amount;
            // A retained (retracted) membrane is gathered at the wound wall off the organs, so it returns to its former depth by the cover drop
            // (cavity depth review): at the draped depth the retained omentum sank under the wall and could not be seen.
            var drop=coverDrop[target];if(drop!=null&&drop.Length!=vertices.Length)throw new InvalidOperationException("Retained membrane cover changed");
            for(int i=0;i<vertices.Length;i++){var expected=motion.RestVertex(i);if(drop!=null)expected.y+=drop[i]*amount;int col=i%columns;if(col>0&&col<columns-1)expected.y+=depthStep*amount*Mathf.Sin(Mathf.PI*col/(columns-1))*Mathf.Sin(Mathf.PI*(i/columns)/(float)woundStations);
                // The lace omentum keeps its fat bands and folds as it gathers (flattening them read as a bundle of strings,
                // HILUM-CAPTURE-48/49); without a cap 103 vertices rose above the skin (HILUM-CAPTURE-46), so each vertex is held
                // at least one depthStep under the skin at its retracted world position (width scale, side shift and
                // lift of the completed pose), since its columns land at different skin heights once moved to the side.
                if(target==1&&amount>0){float side=expected.x*RetainedWidth(omentum)+RetractionX(omentumX)*retainedOmentumInset;expected.y=Mathf.Min(expected.y,Patient(side,expected.z-fieldZ)-retainedOmentumLift-depthStep);}changed|=!vertices[i].Equals(expected);vertices[i]=expected;}
            if(!changed)return;
            if(amount==0)motion.Reset();else{mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateBounds();}retainedFold[target]=amount;
        }
        // A widened lace omentum or peritoneal veil (#274 A2) gathers to the same retained width as before: its scale is divided by its width scale.
        internal float RetainedWidth(int target)=>RetainedWidth(target==1?omentum:peritoneum);
        float RetainedWidth(GameObject host)=>retainedMembraneWidth/(host==omentum?omentumWidthScale:host==peritoneum?peritoneumWidthScale:1);
        void SetMembranePose(GameObject host,float requested,bool completed){host.transform.localPosition=RetractionPosition(host,requested,completed);host.transform.localScale=new Vector3(completed?RetainedWidth(host):1,1,1);}
        Vector3[] builtLeft,builtRight;int builtCoverage;float builtFloor;
        // Test: the walls in use, kept or built with stored noise, equal walls built anew without either.
        internal static bool CheckWallsForTest;internal static int WallsKeptForTest;
        void CheckWalls(ProcedureInteraction state,float opening)
        {
            Mesh Of(GameObject host)=>host.GetComponent<MeshFilter>().sharedMesh;
            var hosts=walls.Concat(beds).ToArray();var used=hosts.Select(h=>(Of(h).vertices,Of(h).normals,Of(h).triangles)).ToArray();waveNoise.Clear();UpdateWound(state,opening);
            for(int i=0;i<hosts.Length;i++)if(!used[i].Item1.SequenceEqual(Of(hosts[i]).vertices)||!used[i].Item2.SequenceEqual(Of(hosts[i]).normals)||!used[i].Item3.SequenceEqual(Of(hosts[i]).triangles))throw new InvalidOperationException("Wound walls in use differ from walls built anew: "+hosts[i].name);
        }
        // The folded full drape lies on the window as soon as everything before it is done.
        int clampedAndLaid=-1;internal Action PacketLanded;internal float PacketHeight=>drapes[4].GetComponentInChildren<ClothUnfold>(true).transform.localPosition.y;internal bool PacketAboveClamps=>drapes[4].GetComponentInChildren<ClothUnfold>(true).AboveClamps;
        static bool FullDrapeNext(ProcedureInteraction state){for(int i=0;i<state.Drapes.Length-1;i++)if(state.Drapes[i]<1)return false;return true;}
        public void Apply(int stage,bool visible,ProcedureInteraction state,Texture cutMask,int explored,float opening,float fullDrapeFirstSide=1)
        {
            for(int i=0;i<5;i++){float amount=stage>4?1:state.Drapes[i<4?i:state.Drapes.Length-1];drapes[i].SetActive(visible&&stage>=4&&(amount>0||i==4&&FullDrapeNext(state)));foreach(var f in drapes[i].GetComponentsInChildren<MeshFilter>())f.GetComponent<ClothUnfold>().Apply(amount,fullDrapeFirstSide);}
            // The folded sheet is brought down onto the site when the last clamp closes. A start, a resume or a step back shows it lying there.
            int before=clampedAndLaid,last=state.Drapes.Length-1;clampedAndLaid=-1;if(visible&&stage==4){clampedAndLaid=0;for(int i=0;i<last;i++)if(state.Drapes[i]>=1)clampedAndLaid++;}
            if(before==last-1&&clampedAndLaid==last&&state.Drapes[last]<=0)drapes[4].GetComponentInChildren<ClothUnfold>().Arrive(PacketLanded);
            // A fully laid fenestrated sheet covers the quarters completely (they lie outside its window), so they are not drawn under it;
            // two settled sheets hanging side by side at the table edge would otherwise flicker in the depth buffer.
            bool underFull=stage>4||state.Drapes[state.Drapes.Length-1]>=1;DrawQuarters(!underFull);
            int covered=0;unchecked{for(int layer=0;layer<4;layer++)for(int i=0;i<state.Incision[layer].Points.Length;i++)covered=covered*31+(state.Incision[layer].Covered[i]?1:0);}
            if(covered!=previousCoverage||opening!=previousOpening)
            {
                // With sutured edges the walls depend only on those edges and the cut, which the skin leaves alone while it lies still.
                bool sewn=sutureLeft!=null&&sutureRight!=null;if(!sewn||builtLeft==null||covered!=builtCoverage||FasciaFloor!=builtFloor||!builtLeft.AsSpan().SequenceEqual(sutureLeft)||!builtRight.AsSpan().SequenceEqual(sutureRight))
                {UpdateWound(state,opening);builtLeft=sewn?(Vector3[])sutureLeft.Clone():null;builtRight=sewn?(Vector3[])sutureRight.Clone():null;builtCoverage=covered;builtFloor=FasciaFloor;}
                else WallsKeptForTest++;
                previousCoverage=covered;previousOpening=opening;if(CheckWallsForTest)CheckWalls(state,opening);
            }
            foreach(var w in walls)w.SetActive(visible&&stage>=5&&opening>0);foreach(var b in beds)b.SetActive(visible&&stage==5);
            cavity.SetActive(visible&&stage>=5&&state.Incision[3].Complete&&opening>0);
            bool showExploration=visible&&stage==6;
            // Outside stage 6 the membranes are not drawn: their folds are laid when they come into view and once as they leave it.
            if(!showExploration||!explorationVisible||snapExploration||explored<explorationCompleted){SetMembranePose(peritoneum,peritoneumX,explored>0);SetMembranePose(omentum,omentumX,explored>1);if(showExploration||explorationVisible){SetRetainedFold(0,explored>0?1:0);SetRetainedFold(1,explored>1?1:0);}}
            explorationVisible=showExploration;explorationCompleted=explored;snapExploration=false;peritoneum.SetActive(showExploration);omentum.SetActive(showExploration);bowelOmentum.SetActive(bowelOmentumBuilt&&cavity.activeSelf&&stage>6&&stage!=10); // stage 10 (hemostasis and count): veil lifted so the ligated stumps show (user 2026-12-13 "열어서 보여주기")
        }
        public void ConfigureExplorationMotion((float compliance,float inverseMass,float damping) peritoneal,(float compliance,float inverseMass,float damping) omental,int iterations,float maximum,float fixedStep,float tolerance,float localRadius,float localStrength,float localSoftStart,int localIterations,bool compliantGrab=false)
        {
            if(explorationMotion!=null)throw new InvalidOperationException("Exploration motion is already configured");var created=new TissueOrganMotion[2];
            try{created[0]=new TissueOrganMotion(peritoneum.GetComponent<MeshFilter>(),peritoneal.compliance,peritoneal.inverseMass,peritoneal.damping,iterations,maximum,fixedStep,null,true,false,null,true,0,compliantGrab);created[1]=new TissueOrganMotion(omentum.GetComponent<MeshFilter>(),omental.compliance,omental.inverseMass,omental.damping,iterations,maximum,fixedStep,null,true,false,null,true,0,compliantGrab);}
            catch(Exception failure){try{created[0]?.Dispose();}catch(Exception cleanup){throw new OrganCleanupException("Membrane motion construction cleanup failed",new[]{failure,cleanup});}throw;}
            motionTolerance=tolerance;explorationDamping[0]=peritoneal.damping;explorationDamping[1]=omental.damping;explorationFixedStep=fixedStep;membraneLocalRadius=localRadius;membraneLocalStrength=localStrength;membraneLocalSoftStart=localSoftStart;membraneLocalIterations=localIterations;explorationMotion=created;
        }
        internal MeshFilter ExplorationFilter(int target)
        {return target<0||target>1||target<explorationCompleted?null:RenderedExplorationFilter(target);}
        internal MeshFilter RenderedExplorationFilter(int target)
        {if(target<0||target>1)return null;var host=target==0?peritoneum:omentum;var renderer=host.GetComponent<Renderer>();return host.activeInHierarchy&&renderer!=null&&renderer.enabled?host.GetComponent<MeshFilter>():null;}
        Vector3[] windowRim; // the edge of the drape window where it is held on the skin
        internal Vector3[] WindowRim=>windowRim??=ringEdge.Select(e=>drapes[4].transform.TransformPoint(new Vector3(e.x,patientHeight(e.x,e.y+fieldZ)+edgeGap,e.y+fieldZ))).Where(p=>float.IsFinite(p.y)).ToArray();
        internal bool FullDrapeVisible=>drapes[4].activeInHierarchy&&Array.Exists(drapes[4].GetComponentsInChildren<Renderer>(),r=>r.enabled);
        internal IEnumerable<MeshFilter> DrapeOccluders()
        {
            foreach(var drape in drapes)if(drape.activeInHierarchy)foreach(var filter in drape.GetComponentsInChildren<MeshFilter>())if(filter.GetComponent<Renderer>()?.enabled==true)yield return filter;
        }
        internal IEnumerable<MeshFilter> ExplorationOccluders()
        {
            foreach(var filter in DrapeOccluders())yield return filter;
            for(int i=0;i<2;i++){var filter=RenderedExplorationFilter(i);if(filter!=null)yield return filter;}
        }
        internal bool BindExplorationContact(int target,int triangle,Vector3 barycentric)
        {
            var filter=ExplorationFilter(target);if(filter==null||explorationMotion==null)return false;var indices=filter.sharedMesh.triangles;int t=triangle*3;
            if(t<0||t+2>=indices.Length||!float.IsFinite(barycentric.x)||!float.IsFinite(barycentric.y)||!float.IsFinite(barycentric.z)||barycentric.x<0||barycentric.y<0||barycentric.z<0)return false;
            int a=indices[t],b=indices[t+1],c=indices[t+2];var motion=explorationMotion[target];
            try{motion.BindLocalContact(a,b,c,barycentric,motionTolerance,membraneLocalRadius,membraneLocalStrength,membraneLocalSoftStart,membraneLocalIterations);}catch(Exception error){Debug.LogException(error);return false;}
            contactA=a;contactB=b;contactC=c;contactWeights=barycentric;contactRest=motion.RestVertex(a)*barycentric.x+motion.RestVertex(b)*barycentric.y+motion.RestVertex(c)*barycentric.z;explorationContact=target;return true;
        }
        internal bool ExplorationContactHeld=>explorationMotion!=null&&explorationContact>=0&&explorationContact<explorationMotion.Length&&explorationMotion[explorationContact].Suspended;
        internal bool TryExplorationContact(out Vector3 point)
        {
            point=default;var filter=ExplorationFilter(explorationContact);if(filter==null)return false;
            var vertices=filter.sharedMesh.vertices;point=filter.transform.TransformPoint(vertices[contactA]*contactWeights.x+vertices[contactB]*contactWeights.y+vertices[contactC]*contactWeights.z);
            return float.IsFinite(point.x)&&float.IsFinite(point.y)&&float.IsFinite(point.z);
        }
        public bool PreviewExploration(int target,Vector3 anchor,Vector3 offset)
        {
            if(explorationFault||target<0||target>=explorationMotion.Length)return true;
            try{var host=target==0?peritoneum:omentum;explorationMotion[target].Grab(explorationContact==target?contactRest:host.transform.InverseTransformPoint(anchor),host.transform.InverseTransformVector(offset));return true;}
            catch(Exception error){explorationMotion[target].Reset();explorationFault=true;Debug.LogException(error);return false;}
        }
        // Engineering prototype only: bind to the visible retracted membrane without moving it on bind.
        internal bool TryCompanionOmentumAnchor(Vector3 worldPoint,float reach,out Vector3 anchor)
        {
            anchor=default;var filter=RenderedExplorationFilter(1);if(filter==null||explorationMotion==null||explorationMotion[1]==null||explorationMotion[1].Filter!=filter||!explorationMotion[1].OwnsCurrentMesh||!float.IsFinite(reach)||reach<=0)return false;
            var points=filter.sharedMesh.vertices;float nearest=reach*reach;int chosen=-1;
            for(int i=0;i<points.Length;i++){float d=(filter.transform.TransformPoint(points[i])-worldPoint).sqrMagnitude;if(float.IsFinite(d)&&d<=nearest){nearest=d;chosen=i;}}
            if(chosen<0)return false;anchor=explorationMotion[1].RestVertex(chosen);return true;
        }
        internal bool PreviewCompanionOmentum(Vector3 localAnchor,Vector3 worldOffset)
        {
            if(explorationFault||explorationMotion==null||RenderedExplorationFilter(1)==null)return false;
            try{explorationMotion[1].Grab(localAnchor,omentum.transform.InverseTransformVector(worldOffset));return true;}
            catch(Exception error){explorationMotion[1].Reset();explorationFault=true;Debug.LogException(error);return false;}
        }
        public void ReleaseExploration(int finishTarget=-1,int preserveTarget=-1){if(explorationMotion!=null)for(int i=0;i<explorationMotion.Length;i++){var motion=explorationMotion[i];if(i==preserveTarget)continue;if(i==finishTarget)motion.ReleaseAfterStep();else if(!motion.ReleasePending)motion.Release();}explorationContact=-1;explorationFault=false;}
        internal int PendingExplorationRelease { get { if(explorationMotion!=null)for(int i=0;i<explorationMotion.Length;i++)if(explorationMotion[i].ReleasePending)return i;return -1; } }
        public void PrepareExploration(){explorationContact=-1;explorationFault=false;}
        public void SnapExplorationOnApply(){snapExploration=true;}
        public void AbortExploration(){if(explorationMotion!=null)foreach(var motion in explorationMotion)motion.Reset();Array.Clear(retainedFold,0,retainedFold.Length);explorationContact=-1;explorationFault=true;}
        public float ExplorationOffset(int target)=>explorationMotion[target].MaximumOffset;
        public bool TickExploration(float step,bool enabled)
        {if(explorationMotion==null)return true;bool ok=true;foreach(var motion in explorationMotion){if(!enabled){if(motion.Active)motion.Reset();continue;}if(motion.Active)try{motion.Step(step,Physics.gravity);if(!motion.Suspended&&motion.MaximumOffset<=motionTolerance)motion.Reset();}catch(Exception error){motion.Reset();int index=Array.IndexOf(explorationMotion,motion);if(index>=0)retainedFold[index]=0;explorationFault=true;ok=false;Debug.LogException(error);}}if(ok&&enabled&&explorationVisible&&float.IsFinite(step)&&step>0){float Keep(int index)=>Mathf.Pow(explorationDamping[index],step/explorationFixedStep);void Move(GameObject host,float requested,bool completed,int index){float keep=Keep(index);var target=RetractionPosition(host,requested,completed);float scale=completed?RetainedWidth(host):1;var position=Vector3.Lerp(target,host.transform.localPosition,keep);float width=Mathf.Lerp(scale,host.transform.localScale.x,keep);if(Vector3.Distance(target,position)<=motionTolerance){position=target;width=scale;}host.transform.localPosition=position;host.transform.localScale=new Vector3(width,1,1);}Move(peritoneum,peritoneumX,explorationCompleted>0,0);Move(omentum,omentumX,explorationCompleted>1,1);for(int i=0;i<explorationMotion.Length;i++)try{float keep=Keep(i);float target=explorationCompleted>i?1:0;float amount=Mathf.Lerp(target,retainedFold[i],keep);if(Mathf.Abs(amount-target)*Mathf.Abs(depthStep)<=motionTolerance)amount=target;SetRetainedFold(i,amount);}catch(Exception error){explorationMotion[i].Reset();retainedFold[i]=0;explorationFault=true;ok=false;Debug.LogException(error);}}return ok;}
        public void DisposeExploration()
        {
            if(explorationMotion==null)return;var errors=new System.Collections.Generic.List<Exception>();
            for(int i=0;i<explorationMotion.Length;i++)try{explorationMotion[i]?.Dispose();explorationMotion[i]=null;}catch(Exception error){errors.Add(error);}
            if(errors.Count>0)throw new OrganCleanupException("Membrane motion cleanup failed",errors);explorationMotion=null;
        }
        float Depth(ProcedureInteraction state,float z){float index=(cutLength-z)/(2*cutLength)*(state.Incision[0].Points.Length-1);int lo=Mathf.Clamp(Mathf.FloorToInt(index),0,state.Incision[0].Points.Length-1),hi=Mathf.Min(lo+1,state.Incision[0].Points.Length-1);return Mathf.Lerp(state.CutDepth(lo),state.CutDepth(hi),index-lo);}
        float Width(float z,float depth,float opening)=>WoundOutline.HalfWidth(z,cutWidth*depth*opening*(localClosure!=null?localClosure(z):1),cutLength);
        // Deep suture closure per wall level (0 skin top .. 4 cavity): 1 brings that level's two edges together, 0 leaves it at the shared opening.
        Func<float,int,float> levelClosure;public void SetLevelClosure(Func<float,int,float> field)=>levelClosure=field;
        // Half width of the closed fascia left visible as the floor under the subcutis (#225); 0 = the fat meets at the midline.
        internal float FasciaFloor;
        // How far that band is there at a place of the wound: whole in stage 12; in stage 11 the fat stays back from the fascia edges as they are sutured.
        internal bool FasciaFloorGrows;
        // Opening at which the subcutis suture begins: the fat is shaded for that slope through stages 12 and 13.
        internal float FatSlopeOpening=1;
        float FloorAmount(float z)=>FasciaFloor<=0?0:FasciaFloorGrows?levelClosure!=null?Mathf.Clamp01(levelClosure(z,3)):0:1;
        // The band is flat: the sutured midline lies one bevel below its edges instead of a full layer step.
        float LevelDrop(int layer,float z,float side,float half)
        {
            float band=layer==3?FloorAmount(z):0,flat=band>0?(LevelDrop(2,z,-1,1)+LevelDrop(2,z,1,1))/2+bevel:0;
            // Where the sutured fat has come together over it, the fascia stays below that seam too: the seam waves otherwise than the open edges, and in places the fascia and its thread stood out of the fat (N256).
            if(band>0&&!FasciaFloorGrows&&levelClosure!=null){float met=Mathf.Clamp01(levelClosure(z,1));if(met>0)flat=Mathf.Lerp(flat,Mathf.Max(flat,LevelDrop(2,z,1,0)+bevel),met);}
            if(band>=1)return flat; // the seam lies a bevel below the middle of the two band edges, so the thread between them stays in sight
            float drop=Mathf.Max(LevelBase(layer)+LayerWave(layer,z,side,half,0),layer==3?FasciaBottom(z):0)*depthStep*WoundOutline.TipDepth(z,cutLength);return band>0?Mathf.Lerp(drop,flat,band):drop;
        }
        // Tissue boundaries under the skin (user request 2026-12-22: the cut read as ruled, equal layers): wave amplitude and the depth of the
        // dermis and fat undersides, all in layer steps. Display and suture targets share them through LevelDrop and LevelX.
        float layerWave;readonly float[] layerLevels={0,1,2,3,4};
        internal void SetLayerRelief(float wave,float dermis,float fat,float fasciaMinimum){if(!(wave>=0&&wave<1)||!(dermis>0&&dermis<fat&&fat<3)||!(fasciaMinimum>0&&fat+fasciaMinimum<3))throw new ArgumentException("Invalid wound layer relief");layerWave=wave;layerLevels[1]=dermis;layerLevels[2]=fat;fasciaMin=fasciaMinimum;previousOpening=-1;builtLeft=null;}
        float fasciaMin;
        // Height of a tissue boundary in the open wound, in layer steps under the skin, at a place given in the wound's own z.
        internal float OpenLevel(int layer,float x,float z)=>LevelDrop(layer,z,x<0?-1:1,OpenHalfWidth(z,1))/depthStep;
        float LevelBase(int layer)=>layerLevels[layer];
        // The fat and fascia undersides wave independently; the fascia keeps a minimum thickness below the deepest the fat can reach at this station.
        // It depends on z only, so both sides still agree where they meet.
        float FasciaBottom(float z)=>LevelBase(2)+Mathf.Max(LayerWave(2,z,0,0,0),Mathf.Max(LayerWave(2,z,-1,1,0),LayerWave(2,z,1,1,0)))+fasciaMin;
        // Uneven tissue boundary in layer steps. The two sides agree where they meet (wound tips, sutured midline), so no crack opens.
        readonly Dictionary<long,float> waveNoise=new Dictionary<long,float>();
        float LayerWave(int layer,float z,float side,float half,int axis)
        {
            if(layerWave<=0||layer<1||layer>3)return 0;
            float N(float s)
            {
                // The noise depends only on the place along the wound, so the stations of every rebuild take it from the store.
                long key=(long)(layer*8+axis*4+(int)s+1)<<32|(uint)BitConverter.SingleToInt32Bits(z);if(waveNoise.TryGetValue(key,out float stored))return stored;
                if(waveNoise.Count>=65536)waveNoise.Clear();return waveNoise[key]=Noise(s);
            }
            float Noise(float s){float o=17.3f*layer+41.7f*axis+s*8.9f+100;float n=0.55f*Mathf.PerlinNoise(z/0.030f+o,o)+0.3f*Mathf.PerlinNoise(z/0.011f+o,o+5)+0.15f*Mathf.PerlinNoise(z/0.005f+o,o+9);return Mathf.Clamp((n-0.5f)*2.6f,-1,1);}
            return (layer==1?Mathf.Min(layerWave,0.6f*layerLevels[1]):layerWave*(layer==3?0.5f:1))*Mathf.Lerp(N(0),N(side),Mathf.Clamp01(half/0.003f));
        }
        float LevelX(int layer,float z,float side,float half)=>side*Mathf.Max(0,half+0.6f*depthStep*LayerWave(layer,z,side,half,1)*Mathf.Clamp01(half/0.003f));
        // Under the subcutis stitches the lower edges of the fat come together over the fascia; its upper edges stay at the skin opening, so the fat walls remain in view.
        float LevelWidth(float z,float width,int layer){if(layer==1)return width;if(layer==2&&FloorAmount(z)>0){float open=!FasciaFloorGrows&&levelClosure!=null?1-Mathf.Clamp01(levelClosure(z,1)):1;return Mathf.Lerp(width,Mathf.Min(width,layer*bevel+FasciaFloor*open),FloorAmount(z));}float closed=levelClosure!=null?Mathf.Clamp01(levelClosure(z,layer)):0;return closed>0?Mathf.Lerp(width,Mathf.Min(width,layer*bevel),closed):width;}
        Vector3 WallPoint(float z,float width,bool opposite,int layer)
        {
            float side=opposite?1:-1;
            if(sutureLeft!=null&&sutureRight!=null){var point=SutureEdge(z,opposite);float open=Mathf.Max(0,(SutureEdge(z,true).x-SutureEdge(z,false).x)/2),inner=Mathf.Max(0,LevelWidth(z,open,layer)-layer*bevel);return new Vector3(point.x-side*open+LevelX(layer,z,side,inner),point.y-LevelDrop(layer,z,side,inner),point.z);}
            var restX=side*width;var pulled=woundFullyBound?pulledSurfacePoint?.Invoke(restX,z+fieldZ):null;float half=Mathf.Max(0,LevelWidth(z,width,layer)-layer*bevel);var x=LevelX(layer,z,side,half);
            return pulled.HasValue?new Vector3(x+pulled.Value.x-restX,pulled.Value.y-LevelDrop(layer,z,side,half),pulled.Value.z):new Vector3(x,Patient(restX,z)-LevelDrop(layer,z,side,half),z+fieldZ);
        }
        // Half width of the open wound at the skin, before any stitch.
        internal float OpenHalfWidth(float z,float opening)=>WoundOutline.HalfWidth(z,cutWidth*opening,cutLength);
        // Needle hole of a deep stitch: this far from the cut edge of its layer, on the tissue where that lies open and inside it where it does not.
        // The fascia (its underside is level 3) lies at the height of its upper face, level 2; the subcutis follows the fat wall up to the dermis.
        // Where the fat wall is narrower than the stitch reaches, the hole lies in the fat just under the dermis, counted from the skin over it: the flank falls away beside the wound.
        public Vector3 StitchPoint(float z,bool opposite,bool fascia,float aside,float opening,ProcedureInteraction state)
        {
            Vector3 edge=ClosurePoint(z,opposite,fascia?3:2,opening,state),upper=ClosurePoint(z,opposite,fascia?2:1,opening,state);
            float share=aside/Mathf.Max(1e-5f,Mathf.Abs(upper.x-edge.x)),x=edge.x+(opposite?aside:-aside);
            if(!fascia&&share>1)return new Vector3(x,Mathf.Min(upper.y,Patient(x,z)-LevelBase(1)*depthStep),edge.z);
            if(share>1)share=1/share;
            return new Vector3(x,fascia?upper.y:Mathf.Lerp(edge.y,upper.y,share),edge.z);
        }
        // Height of the fat as it slopes from its lower edge up to the dermis, x away from the midline.
        internal float FatHeight(float x,float z,float opening,ProcedureInteraction state)
        {
            Vector3 edge=ClosurePoint(z,x>0,2,opening,state),upper=ClosurePoint(z,x>0,1,opening,state);
            float y=Mathf.Lerp(edge.y,upper.y,(Mathf.Abs(x)-Mathf.Abs(edge.x))/Mathf.Max(1e-5f,Mathf.Abs(upper.x)-Mathf.Abs(edge.x)));
            // Beside the opening it follows the body, as the place of the stitch does (StitchPoint): level there, the pointer near a wound end met the fat too high
            // and the needle went in up to 1.8 mm beside it (N918).
            // Level again from 15 mm on (display choice, beyond every stitch): on a narrow body the pointer's ray otherwise also met the far flank and the hole
            // landed 64 mm away.
            float reach=Mathf.Abs(upper.x)+0.015f;
            return Mathf.Abs(x)>Mathf.Abs(upper.x)?Mathf.Min(y,Patient(Mathf.Clamp(x,-reach,reach),z)-LevelBase(1)*depthStep):y;
        }
        public Vector3 ClosurePoint(float z,bool opposite,int layer,float opening,ProcedureInteraction state)
        {
            int stations=ActiveWoundStations;float station=(z+cutLength)/(2*cutLength)*stations;int lo=Mathf.Clamp(Mathf.FloorToInt(station),0,stations),hi=Mathf.Min(lo+1,stations);
            Vector3 At(int i){float zz=Mathf.Lerp(-cutLength,cutLength,(float)i/stations);return WallPoint(zz,Width(zz,Depth(state,zz),opening),opposite,layer);}
            return Vector3.Lerp(At(lo),At(hi),station-lo);
        }
        // Height of ClosurePoint for many places of one moment: each station of the wound is worked out once.
        internal Func<float,bool,float> EdgeHeight(int layer,float opening,ProcedureInteraction state)
        {
            int stations=ActiveWoundStations;var known=new float?[2*(stations+1)];
            float At(int i,bool opposite){float zz=Mathf.Lerp(-cutLength,cutLength,(float)i/stations);return known[2*i+(opposite?1:0)]??=WallPoint(zz,Width(zz,Depth(state,zz),opening),opposite,layer).y;}
            return (z,opposite)=>{float station=(z+cutLength)/(2*cutLength)*stations;int lo=Mathf.Clamp(Mathf.FloorToInt(station),0,stations),hi=Mathf.Min(lo+1,stations);return Mathf.Lerp(At(lo,opposite),At(hi,opposite),station-lo);};
        }
        // Working space of UpdateWound, kept between redraws: new arrays and lists would be 2.5 MB of garbage each time.
        float[] woundDepths,woundWidths;Vector3[] woundLeft,woundRight,woundPlaced;readonly List<Vector3> woundVertices=new List<Vector3>();readonly List<int> woundTriangles=new List<int>();readonly List<Vector2> woundAcross=new List<Vector2>();
        static T[] Kept<T>(ref T[] array,int count){if(array==null||array.Length!=count)array=new T[count];return array;}
        static void AddQuad(List<int> triangles,int a){triangles.Add(a);triangles.Add(a+2);triangles.Add(a+1);triangles.Add(a+1);triangles.Add(a+2);triangles.Add(a+3);}
        void UpdateWound(ProcedureInteraction state,float opening)
        {
            // Tissue joins the patient surface; cloth clearance belongs only to drapes.
            int stations=ActiveWoundStations,count=stations+1;var depths=Kept(ref woundDepths,count);var widths=Kept(ref woundWidths,count);var left=Kept(ref woundLeft,count);var right=Kept(ref woundRight,count);woundFullyBound=sutureLeft!=null&&sutureRight!=null||pulledSurfacePoint!=null;
            for(int i=0;i<count;i++)
            {
                float z=Mathf.Lerp(-cutLength,cutLength,(float)i/stations),d=Depth(state,z),w=sutureLeft!=null?Mathf.Max(0,(sutureRight[i].x-sutureLeft[i].x)*0.5f*d):Width(z,d,opening);Vector3? a=sutureLeft!=null?sutureLeft[i]:pulledSurfacePoint?.Invoke(-w,z+fieldZ);Vector3? b=sutureRight!=null?sutureRight[i]:pulledSurfacePoint?.Invoke(w,z+fieldZ);
                woundFullyBound&=a.HasValue&&b.HasValue;depths[i]=d;widths[i]=w;left[i]=a??new Vector3(-w,Patient(-w,z),z+fieldZ);right[i]=b??new Vector3(w,Patient(w,z),z+fieldZ);
            }
            Vector3 Place(int i,int side,int layer){var surface=side<0?left[i]:right[i];float z=Mathf.Lerp(-cutLength,cutLength,(float)i/stations),half=Mathf.Max(0,LevelWidth(z,widths[i],layer)-layer*bevel);return new Vector3(LevelX(layer,z,side,half)+surface.x-side*widths[i],surface.y-LevelDrop(layer,z,side,half),surface.z);}
            // Neighbouring walls and the bed between them share a level: each point is placed once.
            var placed=Kept(ref woundPlaced,10*count);for(int layer=0;layer<5;layer++)for(int side=-1;side<=1;side+=2)for(int i=0;i<count;i++)placed[(layer*2+(side+1)/2)*count+i]=Place(i,side,layer);
            Vector3 Point(int i,int side,int layer)=>placed[(layer*2+(side+1)/2)*count+i];
            for(int layer=0;layer<4;layer++)
            {
                var vertices=woundVertices;var triangles=woundTriangles;vertices.Clear();triangles.Clear();
                for(int side=-1;side<=1;side+=2)
                {
                    int offset=vertices.Count;
                    for(int i=0;i<=stations;i++)
                    {
                        // Bevel the cut edge into a connected tissue wall, rather than leaving shader-cut paper planes.
                        vertices.Add(Point(i,side,layer));
                        vertices.Add(Point(i,side,layer+1));
                        if(i>0&&depths[i]>=(float)(layer+1)/4&&depths[i-1]>=(float)(layer+1)/4)AddQuad(triangles,offset+(i-1)*2);
                    }
                }
                SetMesh(walls[layer],vertices,triangles);
                // v: 0 at the layer's top edge, 1 at its bottom edge; the tissue shader mixes neighbours there.
                var across=woundAcross;across.Clear();for(int i=0;i<vertices.Count;i++)across.Add(new Vector2(0,i&1));walls[layer].GetComponent<MeshFilter>().sharedMesh.SetUVs(0,across);
                LiftFarWallNormals(walls[layer].GetComponent<MeshFilter>().sharedMesh);
                if(layer==1&&FasciaFloor>0&&levelClosure!=null)ShadeFatAsSlope(walls[layer].GetComponent<MeshFilter>().sharedMesh,vertices,stations,OpenHalfWidth(0,FasciaFloorGrows?opening:FatSlopeOpening));
            }
            for(int layer=1;layer<4;layer++)
            {
                var v=woundVertices;var t=woundTriangles;v.Clear();t.Clear();
                for(int i=0;i<=stations;i++)
                {
                    for(int side=-1;side<=1;side+=2)v.Add(Point(i,side,layer));
                    if(i>0&&depths[i]>=(float)layer/4&&depths[i]<=(float)layer/4&&depths[i-1]==(float)layer/4)AddQuad(t,(i-1)*2);
                }
                SetMesh(beds[layer-1],v,t);
            }
            if(auditWound)AuditWound();
        }
        // The open wall as drawn: from the skin edge straight down to where the muscle ends in the last layer, a quarter from each end and in the middle, both sides.
        internal float[] DrawnWallForTest(float muscleEnd)
        {
            var top=walls[0].GetComponent<MeshFilter>().sharedMesh.vertices;var low=walls[3].GetComponent<MeshFilter>().sharedMesh.vertices;int half=top.Length/2,stations=half/2-1;var depths=new float[6];
            for(int k=0;k<6;k++){int i=(k/2+1)*stations/4*2+k%2*half;depths[k]=top[i].y-Mathf.Lerp(low[i].y,low[i+1].y,muscleEnd);}
            return depths;
        }
        // Test: the drawn wound at 15 places between the first and last stitch: for each tissue border the distance between its two edges and its mean height (m).
        internal List<Vector2> WoundLevelsForTest()
        {
            var levels=new List<Vector2>();
            for(int level=0;level<=3;level++)
            {
                var v=walls[level].GetComponent<MeshFilter>().sharedMesh.vertices;int half=v.Length/2,last=half/2-1;
                for(int k=0;k<15;k++)
                {
                    float at=(0.1f+0.8f*k/14)*last;int i=Mathf.Min((int)at,last-1);
                    Vector3 l=Vector3.Lerp(v[i*2],v[i*2+2],at-i),r=Vector3.Lerp(v[half+i*2],v[half+i*2+2],at-i);levels.Add(new Vector2(r.x-l.x,(l.y+r.y)/2));
                }
            }
            return levels;
        }
        void AuditWound()=>Debug.Log("DCL_WOUND_AUDIT "+WoundShape());
        internal string WoundShape()
        {
            using(var stream=new System.IO.MemoryStream())using(var writer=new System.IO.BinaryWriter(stream))
            {
                foreach(var host in new[]{walls[0],walls[1],walls[2],walls[3],beds[0],beds[1],beds[2]})
                {
                    var mesh=host.GetComponent<MeshFilter>().sharedMesh;var vertices=mesh.vertices;var indices=mesh.triangles;writer.Write(vertices.Length);writer.Write(indices.Length);
                    foreach(var p in vertices){writer.Write(p.x);writer.Write(p.y);writer.Write(p.z);}foreach(var i in indices)writer.Write(i);
                }
                using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-","").ToLowerInvariant();
            }
        }
        // Both walls share one winding, so RecalculateNormals points the +x wall (second half of the vertices) down and out of the wound: once the
        // sutured fascia pulls the fat layer into a floor, that half rendered nearly black (#225 closure round, 2026-12-22). Its normal is
        // turned up instead. The part along the wound is
        // dropped: the single key light leans along the wound, so with either sign one end of the wall went dark (caudal end at stages 6-10 in the
        // Windows check of #301). The true normal would turn the steep dermis away from that light and blacken it.
        static readonly List<Vector3> wallNormals=new List<Vector3>();
        static void LiftFarWallNormals(Mesh mesh){mesh.GetNormals(wallNormals);for(int i=wallNormals.Count/2;i<wallNormals.Count;i++){var n=wallNormals[i];wallNormals[i]=new Vector3(n.x,-n.y,0);}mesh.SetNormals(wallNormals);}
        // Stages 11 and 12: the fat that stays back from the sutured fascia stands almost upright near the wound ends and turned grey-brown there. It is shaded
        // like the slope it makes in the middle of the wound, where that is widest: with each station's own width the ends stayed darker, since the
        // wound narrows there. In stage 12 it stays back everywhere, so the slope is the same before and after a stitch. Its shape is unchanged. Never darker than its own normal gives.
        void ShadeFatAsSlope(Mesh mesh,List<Vector3> points,int stations,float wide)
        {
            mesh.GetNormals(wallNormals);int half=points.Count/2,mid=stations/2*2;float drop=Mathf.Max(points[mid].y-points[mid+1].y,1e-5f);
            for(int k=0;k<points.Count;k+=2)
            {
                float z=Mathf.Lerp(-cutLength,cutLength,(float)(k%half/2)/stations),run=FasciaFloorGrows?wide*Mathf.Clamp01(levelClosure(z,2)):Mathf.Max(0,wide-bevel-FasciaFloor),up=run/Mathf.Sqrt(run*run+drop*drop);
                for(int j=k;j<k+2;j++)if(wallNormals[j].y<up)wallNormals[j]=new Vector3(Mathf.Sign(wallNormals[j].x)*Mathf.Sqrt(1-up*up),up,0);
            }
            mesh.SetNormals(wallNormals);
        }
        static void SetMesh(GameObject host,List<Vector3> vertices,List<int> indices){var mesh=host.GetComponent<MeshFilter>().sharedMesh;mesh.Clear();mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();}
        // The backdrop is a dish dishDepth under the skin at the wound centre, rising to depthStep*4 at the walls; floor (x, world z),
        // when given, lowers it under the displayed organs and bowel loops so it no longer cuts the loops near the walls (HILUM-CAPTURE-96),
        // but never below the ceiling over the deep CT great vessels (HILUM-CAPTURE-106).
        // Towards the rim the lowered surface blends back into the dish over cavity.rim_blend of the half-width (and half-length), so
        // the backdrop meets the wound wall bottoms smoothly: a one-ring join left a stepped, castellated edge (HILUM-CAPTURE-112/114).
        internal MeshFilter CavityFilter=>cavity.GetComponent<MeshFilter>();
        internal Mesh CavityMeshForProbe=>cavity.GetComponent<MeshFilter>().sharedMesh;
        internal void ShowCavityDish(bool shown)=>cavity.GetComponent<Renderer>().enabled=shown;
        internal Material CavityMaterial=>cavity.GetComponent<Renderer>().sharedMaterial;
        internal void LowerCavity(Func<float,float,float> floor,Func<float,float,float> ceiling,float blend){if(floor==null||ceiling==null)throw new ArgumentNullException(nameof(floor));if(!(blend>0&&blend<=1))throw new ArgumentException("Invalid cavity rim blend");rimBlend=blend;Cavity(floor,ceiling);}
        void Cavity(Func<float,float,float> floor=null,Func<float,float,float> ceiling=null)
        {
            // As wide as the edge while the retractor pulls it (N308); at rest the rim lies hidden behind the wall.
            float depth=dishDepth;var v=new List<Vector3>();var t=new List<int>();int n=woundStations+1;
            for(int iz=0;iz<n;iz++)for(int ix=0;ix<n;ix++){float zz=Mathf.Lerp(-cutLength,cutLength,(float)iz/woundStations),u=Mathf.Lerp(-1,1,(float)ix/woundStations),x=u*WoundOutline.HalfWidth(zz,cutWidth*retraction,cutLength,WoundOutline.Blades);float y=Patient(x,zz)-depthStep*4-depth*(1-u*u)*Mathf.Pow(WoundOutline.HalfWidth(zz,1,cutLength),2);float lowered=y;if(floor!=null)lowered=Mathf.Min(lowered,floor(x,zz+fieldZ));if(ceiling!=null)lowered=Mathf.Max(lowered,ceiling(x,zz+fieldZ));float edge=Mathf.Min(1-Mathf.Abs(u),1-Mathf.Abs(zz)/cutLength);y=Mathf.Lerp(y,lowered,Mathf.SmoothStep(0,1,edge/rimBlend));v.Add(new Vector3(x,y,zz+fieldZ));if(ix>0&&iz>0){int a=(iz-1)*n+ix-1,b=a+1,c=a+n,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}}
            SetMesh(cavity,v,t);
        }
        void Membrane(GameObject host,Material material,float depth)
        {
            MeshHost(host,material);var v=new List<Vector3>();var t=new List<int>();
            for(int i=0;i<=woundStations;i++){float z=Mathf.Lerp(-cutLength,cutLength,(float)i/woundStations),w=Width(z,1,1);v.Add(new Vector3(-w,Patient(-w,z)-depth,z+fieldZ));v.Add(new Vector3(0,Patient(0,z)-depth,z+fieldZ));v.Add(new Vector3(w,Patient(w,z)-depth,z+fieldZ));if(i>0)for(int j=0;j<2;j++){int a=(i-1)*3+j;t.AddRange(new[]{a,a+3,a+1,a+1,a+3,a+4});}}SetMesh(host,v,t);
        }
        Vector2[] ringEdge,ringHem; // flat window edge and hem of each thread of the full drape, from the window centre
        void Fenestrated(GameObject host,Vector2 extent,float offset)
        {
            var obj=New("Continuous oval-window cloth");obj.transform.SetParent(host.transform,false);MeshHost(obj,cloth);
            int n=stations+1;ringEdge=new Vector2[n];ringHem=new Vector2[n];var v=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            for(int row=0;row<n;row++)for(int col=0;col<n;col++)
            {
                float angle=(float)col/stations*2*Mathf.PI;var ray=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
                float outer=1/Mathf.Max(Mathf.Abs(ray.x)/extent.x,Mathf.Abs(ray.y)/extent.y);
                var inner=new Vector2(ray.x*apertureX,ray.y*apertureZ);
                var p=Vector2.Lerp(inner,ray*outer,(float)row/stations);
                v.Add(new Vector3(p.x,ClothHeight(p.x,p.y,0)-clearance+offset,p.y+fieldZ));
                if(row==0){ringEdge[col]=inner;ringHem[col]=ray*outer;}
                uv.Add(new Vector2((p.x/extent.x+1)/2,(p.y/extent.y+1)/2));
                if(row>0&&col>0){int a=(row-1)*n+col-1,b=a+1,c=a+n,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}
            }
            var mesh=obj.GetComponent<MeshFilter>().sharedMesh;mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.SetTriangles(t,0);
            // The oval window ring is the clamped fabric: the cloth inside it (the window itself, under the hole) stays where it was laid.
            FinishCloth(obj,v.ToArray(),-extent.x,extent.x,n,(x,z)=>x*x/(apertureX*apertureX)+(z-fieldZ)*(z-fieldZ)/(apertureZ*apertureZ)<=1+1e-4f,(x,z)=>ClothHeight(x,z-fieldZ,0)-clearance+offset,false,true);
        }
        void FinishCloth(GameObject obj,Vector3[] vertices,float x0,float x1,int n,Func<float,float,bool> pinned,Func<float,float,float> layout,bool fold,bool ring=false)
        {
            if(edgeBlend>0&&!fold)
            {
                // Fabric inside the window is cut away. Its particles take the height of the edge beside them: at their own skin height, higher up the
                // belly, they pulled the free cloth up and inwards over the edge on a steep flank (Pharaoh).
                var laid=layout;layout=(x,z)=>{if(ring){float e=Mathf.Sqrt(x*x/(apertureX*apertureX)+(z-fieldZ)*(z-fieldZ)/(apertureZ*apertureZ));if(e>1e-3f&&e<1){x/=e;z=fieldZ+(z-fieldZ)/e;}}float skin=patientHeight(x,z);return float.IsFinite(skin)&&skin>=tableHeight(x,z)?skin+edgeGap:laid(x,z);};
                if(ring&&hemRound>0)
                {
                    // A turned hem of three plies bridges the small dips of the body. Laid on every one of them, the Pharaoh's hem ran in short waves like teeth (N876).
                    var skinLine=layout;var flat=new Vector2[n-1];var height=new float[n-1];for(int b=0;b<n-1;b++){flat[b]=new Vector2(vertices[b].x,vertices[b].z);height[b]=layout(flat[b].x,flat[b].y);}
                    hemRise=ClothDrape.HemRise(flat,height,hemRound);layout=(x,z)=>skinLine(x,z)+HemRise(x,z);
                }
                for(int i=0;i<vertices.Length;i++)if(pinned(vertices[i].x,vertices[i].z))vertices[i].y=layout(vertices[i].x,vertices[i].z);
            }
            var mesh=obj.GetComponent<MeshFilter>().sharedMesh;var normals=new Vector3[vertices.Length];
            float dx=2*clothX/(clothNX-1),dz=2*clothZ/(clothNZ-1);
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,vertices.Length),range=>{for(int i=range.Item1;i<range.Item2;i++)
            {
                var p=vertices[i];float z=p.z-fieldZ;
                normals[i]=new Vector3(-(ClothHeight(p.x+dx,z)-ClothHeight(p.x-dx,z))/(2*dx),1,-(ClothHeight(p.x,z+dz)-ClothHeight(p.x,z-dz))/(2*dz)).normalized;
            }});
            mesh.normals=normals;mesh.RecalculateBounds();obj.AddComponent<ClothUnfold>();sheets.Add((obj,vertices,x0,x1,n,pinned,layout,fold,ring,sheetDrape));
        }
        void Patch(GameObject host,float x0,float x1,float z0,float z1,float offset,Material material,bool fold=false)
        {
            var obj=New("Smooth conforming cloth surface");obj.transform.SetParent(host.transform,false);MeshHost(obj,material);
            int n=stations+1;var v=new Vector3[n*n];var uv=new Vector2[v.Length];var triangles=new int[stations*stations*6];int index=0;
            // Startup (2026-12-12): ClothHeight only reads the height field and the patient projection, so rows run in parallel with unchanged vertices.
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,n),rows=>{for(int iz=rows.Item1;iz<rows.Item2;iz++)for(int ix=0;ix<n;ix++){float x=Mathf.Lerp(x0,x1,(float)ix/stations),z=Mathf.Lerp(z0,z1,(float)iz/stations);float y=ClothHeight(x,z,0)-clearance+offset;v[iz*n+ix]=new Vector3(x,y,z+fieldZ);uv[iz*n+ix]=new Vector2((float)ix/stations,(float)iz/stations);}});
            for(int iz=0;iz<stations;iz++)for(int ix=0;ix<stations;ix++){int a=iz*n+ix,b=a+1,c=a+n,d=c+1;foreach(int vertex in new[]{a,c,b,b,c,d})triangles[index++]=vertex;}
            var mesh=obj.GetComponent<MeshFilter>().sharedMesh;mesh.vertices=v;mesh.triangles=triangles;mesh.uv=uv;
            // The quarter drape's fold on the window line is held by the towel clamps at the window corners: the part of that edge between
            // them stays where it was laid; the rest of the edge hangs free.
            const float edge=1e-5f;bool Window(float x,float z)=>Mathf.Abs(x)<=apertureX+edge&&Mathf.Abs(z-fieldZ)<=apertureZ+edge;
            Func<float,float,bool> pinned=Mathf.Abs(x1+apertureX)<edge?(x,z)=>x>=x1-edge&&Window(x,z):Mathf.Abs(x0-apertureX)<edge?(x,z)=>x<=x0+edge&&Window(x,z):Mathf.Abs(z0-apertureZ)<edge?(x,z)=>z-fieldZ<=z0+edge&&Window(x,z):Mathf.Abs(z1+apertureZ)<edge?(Func<float,float,bool>)((x,z)=>z-fieldZ>=z1-edge&&Window(x,z)):(x,z)=>false;
            FinishCloth(obj,v,x0,x1,n,pinned,(x,z)=>ClothHeight(x,z-fieldZ,0)-clearance+offset,fold);
        }
    }
    public sealed class ClothUnfold:MonoBehaviour
    {
        int lines,lineStep;float reach=1,firstSide=1;Vector2[] windowEdge,hem;Vector2 foldedHalf,openHalf;Vector3[] source,normals,supportVertices;float[] baseline,cachedHeight,underneath;bool previouslyRaised,laidOnFirst;float left,right,previous=-1,clearance,maximumDisplacement=float.PositiveInfinity;Func<float,float,float> patient,support,table;
        public void Initialize(Vector3[] v,float x0,float x1,Func<float,float,float> p,Func<float,float,float> s,float clearance=0)=>Initialize(v,x0,x1,p,s,null,clearance);
        public void Initialize(Vector3[] v,float x0,float x1,Func<float,float,float> p,Func<float,float,float> s,Func<float,float,float> t,float clearance=0){this.clearance=clearance;source=v;normals=GetComponent<MeshFilter>().sharedMesh.normals;left=x0;right=x1;patient=p;support=s;table=t;supportVertices=new Vector3[v.Length];blockChanged=new bool[(v.Length+block-1)/block];blockJumps=new bool[blockChanged.Length];baseline=new float[v.Length];for(int i=0;i<v.Length;i++)baseline[i]=patient(v[i].x,v[i].z);cachedHeight=(float[])baseline.Clone();if(table!=null){underneath=new float[v.Length];for(int i=0;i<v.Length;i++)underneath[i]=table(v[i].x,v[i].z);}}
        Func<SurfaceProjection> projectionProvider;SurfaceProjection boundProjection;SurfaceProjection.Hit[] bindings;bool[] bindingValid;
        internal void BindPatientProjection(Func<SurfaceProjection> provider)
        {
            projectionProvider=provider;boundProjection=provider?.Invoke();bindings=new SurfaceProjection.Hit[source.Length];bindingValid=new bool[source.Length];laidOnFirst=boundProjection!=null&&boundProjection.AsFirstAdded;
            if(boundProjection==null)return;for(int i=0;i<source.Length;i++)bindingValid[i]=boundProjection.TryHit(source[i].x,source[i].z,out bindings[i]);
        }
        bool TryBoundDisplacement(int i,out float displacement)
        {
            displacement=0;if(bindingValid==null||!bindingValid[i]||!ReferenceEquals(boundProjection,projectionProvider?.Invoke())||!boundProjection.TryTrackedPoint(bindings[i],out var tracked))return false;
            var move=tracked-bindings[i].Point;if(move.sqrMagnitude>maximumDisplacement*maximumDisplacement)return false;displacement=tracked.y-baseline[i];return float.IsFinite(displacement);
        }
        internal void SetDisplacementLimit(float limit){if(!float.IsFinite(limit)||limit<=0)throw new ArgumentException("Invalid cloth support limit");maximumDisplacement=limit;}
        // The cloth near the window follows the clamped window edge, less the further out it lies (share), and otherwise rests on the skin.
        // Each vertex used to follow the skin under itself. On a steep flank a vertical line can miss the skin beside the edge, so after
        // the skin was stitched the edge sank with it and the cloth next to it did not, which left a jagged trench (#225 review D1).
        float[] edgeColumn,edgeShare;Func<float,float> edgeMove;
        internal void FollowEdge(Vector3[] v,Func<float,float,float> column,Func<float,float,float> share,Func<float,float> move)
        {edgeColumn=new float[v.Length];edgeShare=new float[v.Length];for(int i=0;i<v.Length;i++){edgeColumn[i]=column(v[i].x,v[i].z);edgeShare[i]=share(v[i].x,v[i].z);}edgeMove=move;}
        // The heights taken when the cloth was laid (baseline) hold for as long as the same patient surface lies exactly as it did then, however it
        // came back there (restart, resume, a released pull). Any moved skin point or another surface means looking the heights up. The cloth's own
        // x and z and the table never change, so the heights under the cloth are taken once (underneath).
        bool HeightsAsLaid(){var surface=projectionProvider?.Invoke();return laidOnFirst&&ReferenceEquals(surface,boundProjection)&&surface.AsFirstAdded;}
        const int block=512;bool[] blockChanged,blockJumps;
        internal static bool CheckHeights;internal static int HeightsKept,HeightsLookedUp,PointsJumped;
        void CheckKeptHeights()
        {
            for(int i=0;i<source.Length;i++)
            {
                float now=patient(source[i].x,source[i].z),below=table!=null?table(source[i].x,source[i].z):0,kept=table!=null?underneath[i]:0;
                if(!now.Equals(cachedHeight[i])||!below.Equals(kept))throw new InvalidOperationException($"Kept cloth height differs on {name} point {i}: patient {cachedHeight[i]:R} now {now:R}, table {kept:R} now {below:R}");
            }
        }
        internal void RefreshSupport()=>RefreshSupportIn(true,null,null);
        Renderer drawn;bool behind;
        internal void CatchUp(){if(behind)RefreshSupportIn(true,null,null,false);}
        internal void RefreshSupportIn(bool full,Rect? area,Func<float,float,bool> changedBins=null,bool skipHidden=true)
        {
            // Point samples track a conservative union of changed skin triangles; not cloth mechanics.
            if(previous!=1)return;
            // The quarter drapes lie unseen under the full sheet from stage 5 on. They follow the skin again when they are next drawn.
            if(!skipHidden){behind=false;}else if(!(drawn??=GetComponent<Renderer>()).enabled){behind=true;return;}else if(behind){behind=false;full=true;}
            bool asLaid=HeightsAsLaid();if(asLaid){Array.Copy(baseline,cachedHeight,baseline.Length);full=false;area=null;HeightsKept++;}else HeightsLookedUp++;
            // Choosing, looking up and raising a point only read the skin projection, and each point writes only its own height. Points that jump
            // ask the tracked skin, which only the main thread may do: they are raised afterwards, in order.
            var v=supportVertices;int blocks=blockChanged.Length;Array.Clear(blockChanged,0,blocks);Array.Clear(blockJumps,0,blocks);
            System.Threading.Tasks.Parallel.For(0,blocks,b=>
            {
                for(int i=b*block,last=Mathf.Min(i+block,source.Length);i<last;i++)
                {
                    var p=source[i];bool within=area.HasValue&&p.x>=area.Value.xMin&&p.x<=area.Value.xMax&&p.z>=area.Value.yMin&&p.z<=area.Value.yMax;
                    if(full||(within&&(changedBins==null||changedBins(p.x,p.z))))cachedHeight[i]=patient(p.x,p.z);
                    if(Jumps(i)){blockJumps[b]=true;continue;}
                    float y=Raised(i);v[i]=new Vector3(p.x,y,p.z);if(y!=p.y)blockChanged[b]=true;
                }
            });
            bool changed=false;
            for(int b=0;b<blocks;b++)
            {
                if(blockJumps[b])for(int i=b*block,last=Mathf.Min(i+block,source.Length);i<last;i++)if(Jumps(i)){float y=Raised(i);v[i]=new Vector3(source[i].x,y,source[i].z);changed|=y!=source[i].y;PointsJumped++;}
                changed|=blockChanged[b];
            }
            if(CheckHeights){CheckKeptHeights();for(int i=0;i<v.Length;i++)if(!v[i].Equals(new Vector3(source[i].x,Raised(i),source[i].z)))throw new InvalidOperationException($"Raised cloth differs on {name} point {i}");}
            if(!changed&&!previouslyRaised)return;
            var mesh=GetComponent<MeshFilter>().sharedMesh;mesh.vertices=v;previouslyRaised=changed;
            if(changed)mesh.RecalculateNormals();else mesh.normals=normals;
            mesh.RecalculateBounds();RefreshFine(v);
        }
        bool Jumps(int i)=>float.IsFinite(cachedHeight[i])&&float.IsFinite(baseline[i])&&cachedHeight[i]-baseline[i]>maximumDisplacement;
        // Height of a cloth point over the skin and the table as last looked up.
        float Raised(int i)
        {
            float laid=source[i].y,initial=baseline[i],current=cachedHeight[i],y=laid+(edgeMove!=null?edgeShare[i]*edgeMove(edgeColumn[i]):0);bool skin=float.IsFinite(initial);
            if(float.IsFinite(current))
            {
                // A rise lifts the cloth over it; cloth laid closer than the clearance (the window edge) keeps its own height over the skin.
                // A projection can jump to a different surface when a triangle moves away: the tracked skin point decides then.
                float rise=skin?current-initial:0,keep=skin?Mathf.Min(clearance,Mathf.Max(0,laid-initial)):clearance;bool jump=Jumps(i);
                if(jump&&!TryBoundDisplacement(i,out rise))rise=0;
                y=Mathf.Max(y,laid+(rise>0?rise:float.NegativeInfinity));if(!jump)y=Mathf.Max(y,current+keep);
            }
            float under=table!=null?underneath[i]:float.NegativeInfinity;if(float.IsFinite(under))y=Mathf.Max(y,Mathf.Min(laid,under+clearance));
            return y;
        }
        // Unfold along the sheet's own grid of n lines, from its first line to its last. step: index distance from a point to the next line.
        // reach: share of the whole unfolding after which this sheet lies flat.
        internal void UnfoldAlongGrid(int n,int step,float reach){if(n<2||step==0||!(reach>0&&reach<=1))throw new ArgumentException("Invalid cloth unfold grid");lines=n;lineStep=step;this.reach=reach;}
        // The sheet with a window: each thread runs from the window edge (first line) to the hem. Flat places from the window centre, per thread.
        // Cloth not pulled yet lies folded beside the window's bounding rectangle, in a band half as wide again as a quarter drape's fold (band):
        // narrower, bare skin showed under its edge from the side, at the caudal corner of the window (Pharaoh). The open cloth always has straight edges.
        internal void UnfoldBySide(Vector2[] edge,Vector2[] end,float band)
        {
            Vector2 Half(Vector2[] points)=>new Vector2(points.Max(p=>Mathf.Abs(p.x)),points.Max(p=>Mathf.Abs(p.y)));
            if(edge.Length!=lines||end.Length!=lines)throw new ArgumentException("Window sheet threads differ from its grid");
            windowEdge=edge;hem=end;foldedHalf=Half(edge)+new Vector2(band,band);openHalf=Half(end);
            var held=openHalf-foldedHalf;foldCount=new Vector2(2*Mathf.Ceil(held.x/band/2),2*Mathf.Ceil(held.y/band/2));foldWidth=new Vector2(held.x/foldCount.x,held.y/foldCount.y);
            // Worked out beside the rest of the start-up: at the start of practice, where it was first needed, it stopped the picture for 45 ms (Windows).
            packetReady=System.Threading.Tasks.Task.Run(PlanPacket);
        }
        // The window sheet arrives fan-folded beside its window, first along the patient and then across. A side that is pulled gives cloth off the top of its
        // stack: the hem goes with the hand and the stack gets lower. Display only: an even number of folds of about the band's width, so that the hem
        // lies on top at the outer edge, and layers drawn thick enough to be seen as a packet.
        internal const float PacketLayer=0.003f;const float Bend=.04f;const int plan=513;Vector2 foldCount,foldWidth;Vector3[] laidPlan;
        // Where the cloth at this distance from the window centre lies, and on how many layers, with the side open by this share.
        void FanFold(float at,float fold,float hem,float width,float open,float inside,out float place,out float layers)
        {
            float held=Mathf.Lerp(hem,fold,open);place=at;layers=0;if(at<=fold||held<=fold)return;
            float along=(Mathf.Min(at,held)-fold)/width,turn=Mathf.Floor(along+.5f),bend=2*Bend;
            // Each layer reaches a little further than the one under it, so the lower ones stay covered.
            place=fold-width*2*Mathf.Abs(along/2-Mathf.Floor(along/2+.5f))*(1+.004f*along);
            // Folds that lie inside another fold are too thin to be told apart and their edges flicker, so all but the top one stay back from its edge.
            if(inside>0)place=fold-(fold-place)*(1-.12f*inside*(1-Mathf.SmoothStep(0,1,along-((hem-fold)/width-2))));
            layers=turn+Mathf.SmoothStep(0,1,(along-turn)/bend+(turn==0?0:.5f));
            // The top fold takes most of the height there: spread evenly, the layers were 0.2 mm apart and showed through each other in squares.
            if(inside>0){float count=(hem-fold)/width;layers=Mathf.Lerp(layers,.3f*layers+.7f*count*Mathf.SmoothStep(0,1,(along-(count-1))/bend+.5f),inside);}
            if(at>held){place+=at-held;layers*=1-Mathf.SmoothStep(0,1,(place-fold+width/4)/width);}
        }
        // The laid sheet on an even grid of its flat places, to find where cloth lies that has not been pulled that far yet.
        void BuildPlan()
        {
            laidPlan=new Vector3[plan*plan];var filled=new bool[laidPlan.Length];Vector2 Flat(int i){var f=Vector2.Lerp(windowEdge[i%lines],hem[i%lines],(float)(i/lines)/(lines-1));return new Vector2((f.x/openHalf.x+1)/2,(f.y/openHalf.y+1)/2)*(plan-1);}
            void Fill(int ia,int ib,int ic)
            {
                Vector2 a=Flat(ia),b=Flat(ib),c=Flat(ic);float area=(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);if(area==0)return;const float edge=1e-3f;
                for(int y=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))-edge)),y1=Mathf.Min(plan-1,Mathf.FloorToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))+edge));y<=y1;y++)
                for(int x=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))-edge)),x1=Mathf.Min(plan-1,Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))+edge));x<=x1;x++)
                {float u=((x-a.x)*(c.y-a.y)-(y-a.y)*(c.x-a.x))/area,w=((b.x-a.x)*(y-a.y)-(b.y-a.y)*(x-a.x))/area;if(u<-edge||w<-edge||u+w>1+edge)continue;laidPlan[y*plan+x]=source[ia]*(1-u-w)+source[ib]*u+source[ic]*w;filled[y*plan+x]=true;}
            }
            for(int i=0;i+lines<source.Length;i++)if(i%lines<lines-1){Fill(i,i+lines,i+1);Fill(i+1,i+lines,i+lines+1);}
            // Inside the window there is no cloth: a place there takes the nearest cloth on its own side of the row, moved over to the place itself.
            for(int y=0;y<plan;y++)foreach(int way in new[]{1,-1}){int last=-1;for(int k=0,x=way>0?0:plan-1;k<=plan/2;k++,x+=way)if(filled[y*plan+x])last=x;else if(last>=0){var p=laidPlan[y*plan+last];p.x+=(x-last)*2*openHalf.x/(plan-1);laidPlan[y*plan+x]=p;}}
        }
        Vector3 Laid(Vector2 flat)
        {
            float x=Mathf.Clamp((flat.x/openHalf.x+1)/2,0,1)*(plan-1),y=Mathf.Clamp((flat.y/openHalf.y+1)/2,0,1)*(plan-1);int i=Mathf.Min((int)x,plan-2),k=Mathf.Min((int)y,plan-2),a=k*plan+i;
            return Vector3.Lerp(Vector3.Lerp(laidPlan[a],laidPlan[a+1],x-i),Vector3.Lerp(laidPlan[a+plan],laidPlan[a+plan+1],x-i),y-k);
        }
        // The laid sheet's own points fan out from the window and are centimetres apart at the hem, too few for square folds, so the packet has a mesh of its
        // own: the sheet's threads from the window to the first fold, and a square grid beyond it with the folds on its lines.
        Mesh packet,laidMesh;Vector2[] packetFlat;Vector3[] packetLaid;int[] packetTriangles;System.Threading.Tasks.Task packetReady;
        // Arrays only, no Unity objects: it runs on a worker thread.
        void PlanPacket()
        {
            BuildPlan();// Lines close to each turn on both sides give the fold a rounded front: with even lines the cloth met itself there and its shading broke up.
            const int rings=8;var within=new[]{0,Bend,.3f,.5f,.7f,1-Bend};var flats=new List<Vector2>();var points=new List<Vector3>();var t=new List<int>();
            Vector2 Rim(int col){Vector2 a=windowEdge[col],b=hem[col];float s=1;if(Mathf.Abs(b.x)>foldedHalf.x)s=Mathf.Min(s,(foldedHalf.x-Mathf.Abs(a.x))/(Mathf.Abs(b.x)-Mathf.Abs(a.x)));if(Mathf.Abs(b.y)>foldedHalf.y)s=Mathf.Min(s,(foldedHalf.y-Mathf.Abs(a.y))/(Mathf.Abs(b.y)-Mathf.Abs(a.y)));return Vector2.Lerp(a,b,s);}
            var rim=new Vector2[lines];for(int col=0;col<lines;col++)rim[col]=Rim(col);
            foreach(float x in new[]{-foldedHalf.x,foldedHalf.x})foreach(float y in new[]{-foldedHalf.y,foldedHalf.y}){var corner=new Vector2(x,y);int near=0;for(int col=1;col<lines;col++)if((rim[col]-corner).sqrMagnitude<(rim[near]-corner).sqrMagnitude)near=col;rim[near]=corner;}
            for(int row=0;row<=rings;row++)for(int col=0;col<lines;col++)
            {
                var flat=Vector2.Lerp(windowEdge[col],rim[col],(float)row/rings);flats.Add(flat);
                float along=Vector2.Distance(flat,windowEdge[col])/Vector2.Distance(hem[col],windowEdge[col])*(lines-1);int at=Mathf.Min((int)along,lines-2)*lines+col;
                points.Add(row==rings?Laid(flat):Vector3.Lerp(source[at],source[at+lines],along-(int)along));
                if(row>0&&col>0){int a=(row-1)*lines+col-1,b=a+1,c=a+lines,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}
            }
            float[] Lines(float fold,float width,float count)
            {
                var beyond=new List<float>();for(int k=0;k<Mathf.RoundToInt(count);k++)foreach(float part in within)beyond.Add(fold+(k+part)*width);beyond.Add(fold+Mathf.RoundToInt(count)*width);
                var l=new List<float>();for(int k=beyond.Count-1;k>=0;k--)l.Add(-beyond[k]);int inner=Mathf.Max(2,Mathf.CeilToInt(2*fold/.008f));for(int k=1;k<inner;k++)l.Add(-fold+2*fold*k/inner);l.AddRange(beyond);return l.ToArray();
            }
            var xs=Lines(foldedHalf.x,foldWidth.x,foldCount.x);var ys=Lines(foldedHalf.y,foldWidth.y,foldCount.y);int start=flats.Count,w=xs.Length;
            for(int y=0;y<ys.Length;y++)for(int x=0;x<w;x++)
            {
                var flat=new Vector2(xs[x],ys[y]);flats.Add(flat);points.Add(Laid(flat));if(x==0||y==0||Mathf.Abs(xs[x]+xs[x-1])/2<foldedHalf.x&&Mathf.Abs(ys[y]+ys[y-1])/2<foldedHalf.y)continue;
                int a=start+(y-1)*w+x-1,b=a+1,c=a+w,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});
            }
            packetFlat=flats.ToArray();packetLaid=points.ToArray();packetTriangles=t.ToArray();
        }
        void BuildPacket()
        {
            packetReady.GetAwaiter().GetResult();packet=new Mesh{name="Folded full drape",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};packet.MarkDynamic();
            packet.vertices=packetLaid;packet.uv=System.Array.ConvertAll(packetFlat,p=>new Vector2((p.x/openHalf.x+1)/2,(p.y/openHalf.y+1)/2));packet.triangles=packetTriangles;
        }
        void OnDestroy(){if(packet)Destroy(packet);if(fine!=null){Destroy(fine.Mesh);if(fineView)Destroy(fineView);}}
        // The laid window sheet is drawn from a finer mesh of its own, beside this object: everything that reads the drape reads this object's mesh.
        DrawnSheet fine;GameObject fineView;
        internal void DrawFine(Transform host,Hem hem,float rounding,Func<float,float,float> skin)
        {
            var own=GetComponent<MeshRenderer>();fine=new DrawnSheet(lines,source,hem,rounding,skin);
            fineView=new GameObject("Full drape as drawn"){layer=gameObject.layer};fineView.transform.SetParent(host,false);fineView.AddComponent<MeshFilter>().sharedMesh=fine.Mesh;
            var view=fineView.AddComponent<MeshRenderer>();view.sharedMaterials=own.sharedMaterials;view.shadowCastingMode=own.shadowCastingMode;view.receiveShadows=own.receiveShadows;ShowFine();
        }
        void ShowFine(){if(fine==null)return;bool laid=previous==1&&isActiveAndEnabled;if(fineView.activeSelf!=laid)fineView.SetActive(laid);GetComponent<MeshRenderer>().forceRenderingOff=laid;}
        internal void CheckFine(){fine.Check(source);RefreshFine(GetComponent<MeshFilter>().sharedMesh.vertices);}
        void RefreshFine(Vector3[] laid){if(fine!=null&&laid.Length==source.Length)fine.Follow(laid);}
        void OnEnable()=>ShowFine();
        // Display only: down from above the view in this time. A pull or a hidden sheet ends it at once.
        const float ArriveSeconds=.6f,ArriveHeight=.6f;float arrival=1;Action landed;bool Arriving=>arrival<1;
        // The clamps go out of sight while the sheet is still about 10 cm up and moving: later their handles stick through it.
        const float ClampsHidden=.6f;internal bool AboveClamps=>arrival<ClampsHidden;
        internal void Arrive(Action done){arrival=0;landed=done;Settle(0);}
        void Settle(float share){bool above=AboveClamps;arrival=share;transform.localPosition=Vector3.up*(ArriveHeight*(1-share)*(1-share));if(above&&!AboveClamps)landed?.Invoke();}
        void Update(){if(Arriving)Settle(Mathf.Min(1,arrival+Time.deltaTime/ArriveSeconds));}
        void OnDisable(){if(Arriving){landed=null;Settle(1);}ShowFine();}
        Vector3[] FoldedPacket(float progress,float first,Vector2[] flats,Vector3[] laid)
        {
            var v=new Vector3[flats.Length];var open=new float[4];for(int side=0;side<4;side++)open[side]=PreparationReadiness.FullDrapeSide(progress,side);
            // Folds along the patient lie inside each fold across it, so they are thin until both sides are open.
            float free=Mathf.SmoothStep(0,1,(Mathf.Min(open[0],open[1])-.8f)/.2f),along=PacketLayer*Mathf.Lerp(1/(foldCount.y+2),1,free);const float reach=.02f;
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,flats.Length),range=>{for(int i=range.Item1;i<range.Item2;i++)
            {
                var flat=flats[i];
                FanFold(Mathf.Abs(flat.x),foldedHalf.x,openHalf.x,foldWidth.x,open[flat.x*first>=0?0:1],0,out float px,out float lx);FanFold(Mathf.Abs(flat.y),foldedHalf.y,openHalf.y,foldWidth.y,open[flat.y>=0?2:3],1-free,out float py,out float ly);
                var place=new Vector2(flat.x<0?-px:px,flat.y<0?-py:py);float lift=lx*PacketLayer+ly*along;if(lift==0&&place==flat){v[i]=laid[i];continue;}
                // Off the laid cloth, square to it over a few centimetres, so a stack on a slope or at the table edge stands on it.
                var across=Laid(place+new Vector2(reach,0))-Laid(place-new Vector2(reach,0));var down=Laid(place+new Vector2(0,reach))-Laid(place-new Vector2(0,reach));var up=Vector3.Cross(down,across).normalized;if(up.y<0)up=-up;
                v[i]=Laid(place)+up*(lift+PacketLayer/3);
            }});
            return v;
        }
        // The laid sheet's own points on the folded cloth, for the checks.
        Vector3[] FoldedPoints(float progress,float first)
        {
            packetReady.GetAwaiter().GetResult();var flats=new Vector2[source.Length];for(int i=0;i<flats.Length;i++)flats[i]=Vector2.Lerp(windowEdge[i%lines],hem[i%lines],(float)(i/lines)/(lines-1));return FoldedPacket(progress,first,flats,source);
        }
        // Measured on the folded cloth: how far along its laid path the hem of the thread facing one side has come (0 at the window edge, 1 as laid).
        internal float SideOpen(float progress,float first,int side)
        {
            var way=side==0?new Vector2(first,0):side==1?new Vector2(-first,0):side==2?Vector2.up:Vector2.down;int thread=0;
            for(int i=1;i<lines;i++)if(Vector2.Dot(hem[i].normalized,way)>Vector2.Dot(hem[thread].normalized,way))thread=i;
            int last=thread+(lines-1)*lineStep;var at=Folded(progress,first)[last];if(at==source[last])return 1;
            return Vector3.Distance(at,source[thread])/Mathf.Max(Vector3.Distance(at,source[thread])+Vector3.Distance(at,source[last]),float.Epsilon);
        }
        internal float Top(float progress,float first=1){float top=float.NegativeInfinity;foreach(var v in progress==1?source:Folded(progress,first))top=Mathf.Max(top,v.y);return top;}
        // first: which way (sign of x) the window sheet's first side is pulled; other sheets ignore it.
        public void Apply(float progress,float first=1)
        {
            if(progress>0&&Arriving)Settle(1);first=first<0?-1:1;if(progress==previous&&(first==firstSide||hem==null||progress==1))return;previous=progress;firstSide=first;ShowFine();
            var filter=GetComponent<MeshFilter>();if(hem!=null){laidMesh??=filter.sharedMesh;if(progress<1){if(!packet)BuildPacket();filter.sharedMesh=packet;packet.vertices=FoldedPacket(progress,firstSide,packetFlat,packetLaid);packet.RecalculateNormals();packet.RecalculateBounds();return;}filter.sharedMesh=laidMesh;}
            var mesh=filter.sharedMesh;
            if(progress==1){mesh.vertices=source;mesh.normals=normals;if(previouslyRaised)RefreshFine(source);previouslyRaised=false;mesh.RecalculateBounds();RefreshSupport();return;}
            mesh.vertices=Folded(progress,firstSide);mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        // With a grid: cloth still folded lies on the line reached so far, each point at its own thread's place on the laid sheet.
        // Without one: it lies on the support at that line.
        Vector3[] Folded(float progress,float first)
        {
            if(hem!=null)return FoldedPoints(progress,first);
            var v=(Vector3[])source.Clone();
            if(lineStep!=0)
            {
                float reached=progress/reach*(lines-1);
                for(int i=0;i<v.Length;i++)
                {
                    int across=Mathf.Abs(lineStep)==1?i%lines:i/lines,line=lineStep>0?across:lines-1-across;if(line<=reached)continue;
                    int at=(int)reached,a=i-(line-at)*lineStep;v[i]=Vector3.Lerp(source[a],source[a+lineStep],reached-at);
                }
                return v;
            }
            float edge=Mathf.Lerp(left,right,progress);
            for(int i=0;i<v.Length;i++)if(v[i].x>edge){float original=support(v[i].x,v[i].z),next=support(edge,v[i].z);v[i].x=edge;if(float.IsFinite(original)&&float.IsFinite(next))v[i].y+=next-original;}
            return v;
        }
    }
}
