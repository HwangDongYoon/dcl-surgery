using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using DCL.Proposals.SutureSkin;

namespace DCL.Surgery
{
    // Original meshes stay immutable. World-metre rest triangles bind needle/thread to uploaded clones.
    public sealed class SutureSkinBridge : IDisposable
    {
        static bool ChooseValidatedScale(bool hasPull,Func<float,bool> validate,out float chosen)
        {
            float scale=hasPull?1:0,validScale=0,invalidScale=1;bool found=false;chosen=0;
            for(int attempt=0;attempt<18;attempt++)
            {
                bool valid=validate(scale);
                if(valid){if(!hasPull||scale==1||attempt==17){chosen=scale;return true;}validScale=scale;found=true;}
                else{if(!hasPull||scale==0)return false;invalidScale=scale;}
                scale=attempt==16?(found?validScale:0):found?(validScale+invalidScale)*0.5f:scale*0.5f;
            }
            return false;
        }
        sealed class Part
        {
            public MeshFilter filter;public Mesh original,clone;public Vector3[] local,readback,restWorld,restFaceNormals;public Point3[] rest;
            public Point3[] spareRest;public int[] triangles;public bool[] weldedNormalFlags,protect;public float[] pullFade;public string binding;public Vector3[] normals,readbackNormals;public Bounds readbackBounds;public Vector3[] seamTransformed,seamFaceNormals,scratchLocal,scratchWorld,scratchPull;public bool[] scratchAffected,scratchChanged;public Vector3[] spareReadback,spareNormals;public float[] faceLimits;public float faceLimitArea=float.NaN;public Matrix4x4 restFrame;public bool atRest=true,sharedNormals;
             public readonly Dictionary<(SurfaceAnchor,Vector3,float),(int index,Point3 delta)[]> fields=new Dictionary<(SurfaceAnchor,Vector3,float),(int index,Point3 delta)[]>();
        }
        public readonly struct Attachment
        {
            public readonly MeshFilter Filter;public readonly SurfaceAnchor Anchor;public readonly Vector3 Rest;
            public Attachment(MeshFilter filter,SurfaceAnchor anchor,Vector3 rest){Filter=filter;Anchor=anchor;Rest=rest;}
        }
        public readonly struct Driver
        {
            public readonly string Id;public readonly Attachment Entry,Exit;public readonly Vector3 EntryOffset,ExitOffset;
            public readonly float Amount,Radius;public readonly bool Locked;
            public Driver(string id,Attachment a,Attachment b,Vector3 da,Vector3 db,float radius,float amount,bool locked)
            {Id=id;Entry=a;Exit=b;EntryOffset=da;ExitOffset=db;Radius=radius;Amount=amount;Locked=locked;}
        }
        // shortcut: bound retained topology to one ordinary-size surface; larger meshes use the original calculation.
        const int CacheVertexLimit=131072,CacheTriangleLimit=262144;
        SutureSkinResponse.ReusableTopology topologyCache;
        internal static bool CacheEligible(int vertices,int triangles)=>vertices>0&&triangles>0&&vertices<=CacheVertexLimit&&triangles<=CacheTriangleLimit;
        readonly List<Part> parts=new List<Part>();readonly Dictionary<Part,List<Part>> matchingParts=new Dictionary<Part,List<Part>>();readonly Dictionary<Part,int[]> sharedVertices=new Dictionary<Part,int[]>();readonly Dictionary<Part,int[]> seamFaces=new Dictionary<Part,int[]>();readonly HashSet<MeshFilter> projectionDirty=new HashSet<MeshFilter>();readonly SurfaceProjection restSurface,currentProjection;
        readonly float maximum,tolerance,areaRatio,binSize,approximation,lateralRadius;readonly int maxPulls;int acceptedRevision,lastUploadCount,frozenRevision;
        int[][] seamAdjacency;Dictionary<Part,int> pullStarts;WeldedSkinTopology welded;readonly Dictionary<(SurfaceAnchor,Vector3,float),WeldedMove> weldedFields=new Dictionary<(SurfaceAnchor,Vector3,float),WeldedMove>();readonly float pullRadiusZ,pullCompliance,pullDamping,pullInverseMass;readonly int pullIterations,pullParallelChunks,pullGridSide;readonly float pullSupportHeightFraction,pullBoundaryFadeWidth,pullStrainStiffening;
        static readonly bool profileEnabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySkinProfile")>=0;
        static readonly bool auditEnabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySkinMeshAudit")>=0;
        static readonly bool capturePullAudit=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTissueMotionCapture")>=0||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySelfTest")>=0||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySkinProfileOnly")>=0;
        internal Action<int> UploadFailureForTest;
        TissueSkinPull pull;Part pullPart;Attachment pullContact;Vector3 pullAnchor;Vector3[] pullOffsets,auditBaseline;Dictionary<Part,Vector3[]> pullCarry,pullLinked,auditSessionBaselines;readonly Dictionary<Part,float> pullAcceptedScales=new Dictionary<Part,float>();Part auditPart;bool pullReleased,pullReleasePending,pullFrozen;float pullFixedStep;
        public bool HasPull=>pull!=null;
        internal bool PullAtLimit=>pull!=null&&!pullReleased&&pull.AtLimit;
        // shortcut: a retained hold has no creep until released; replace when calibrated tissue behavior is available.
        internal bool PullFrozen=>pull!=null&&pullFrozen&&frozenRevision==acceptedRevision;
        internal bool CanFreezePull=>pull!=null&&!pullReleased&&!pullReleasePending&&pull.LastStepCount>0;
        internal void FreezePull(){if(!CanFreezePull)throw new InvalidOperationException("Skin hold has no accepted solver step");pullFrozen=true;frozenRevision=acceptedRevision;}
        public Vector3 PullContact=>pull!=null?Position(pullContact):throw new InvalidOperationException("No active skin contact");
        internal bool TryPullContactNormal(out Vector3 normal)
        {
            normal=default;if(pull==null)return false;var part=Find(pullContact.Filter);int index=pullContact.Anchor.Triangle*3;
            if(index<0||index+2>=part.triangles.Length)return false;var frame=part.filter.transform.localToWorldMatrix;
            var a=frame.MultiplyPoint3x4(part.readback[part.triangles[index]]);var b=frame.MultiplyPoint3x4(part.readback[part.triangles[index+1]]);var c=frame.MultiplyPoint3x4(part.readback[part.triangles[index+2]]);
            var n=Vector3.Cross(b-a,c-a);float length=n.magnitude;if(!float.IsFinite(length)||length==0)return false;normal=n/length;if(Vector3.Dot(normal,Vector3.up)<0)normal=-normal;return true;
        }
        public bool PullAuditValid=>auditPart!=null&&auditBaseline!=null&&auditSessionBaselines!=null;
        public void EndPullAudit(){auditPart=null;auditBaseline=null;auditSessionBaselines=null;}
        public SutureSkinBridge(IEnumerable<MeshFilter> filters,SurgeryProfile profile,float fieldZ,int pullLimit,SurfaceProjection currentProjection=null,int[][] sourceIds=null)
        {
            this.currentProjection=currentProjection;approximation=profile.Get("needle.approximation","ratio");maximum=profile.Get("needle.max_displacement","m");tolerance=profile.Get("needle.float_tolerance","m");areaRatio=profile.Get("needle.min_area_ratio","ratio");binSize=profile.Get("projection.bin_size","m");maxPulls=pullLimit;
            lateralRadius=profile.Get("needle.influence_x","m");pullRadiusZ=profile.Get("needle.influence_z","m");pullCompliance=profile.Get("skin.pull.compliance","ratio");pullDamping=profile.Get("skin.pull.damping","ratio");pullInverseMass=profile.Get("skin.pull.inverse_mass","ratio");pullIterations=(int)profile.Get("skin.pull.iterations","count");pullParallelChunks=(int)profile.Get("skin.pull.parallel_chunks","count");pullGridSide=(int)profile.Get("skin.pull.grid_side","count");pullSupportHeightFraction=profile.Get("skin.pull.support_height_fraction","ratio");pullBoundaryFadeWidth=profile.Get("skin.pull.boundary_fade_width","m");pullStrainStiffening=profile.Get("skin.pull.strain_stiffening","ratio");restSurface=new SurfaceProjection(binSize);float radiusX=lateralRadius,radiusZ=profile.Get("cut.half_length","m")+pullRadiusZ,floor=profile.Get("cut.anatomy_y","m");
            try
            {
            foreach(var filter in filters)
            {
                if(filter.sharedMesh==null)continue;
                var original=filter.sharedMesh;var vertices=original.vertices;var world=new Point3[vertices.Length];var restWorld=new Vector3[vertices.Length];var triangles=original.triangles;var restFaceNormals=new Vector3[triangles.Length/3];var protect=new bool[vertices.Length];
                for(int i=0;i<vertices.Length;i++){var p=filter.transform.TransformPoint(vertices[i]);world[i]=Point(p);restWorld[i]=p;protect[i]=Mathf.Abs(p.x)>=radiusX||Mathf.Abs(p.z-fieldZ)>=radiusZ||p.y<=floor;}
                for(int i=0;i<triangles.Length;i+=3)restFaceNormals[i/3]=Vector3.Cross(restWorld[triangles[i+1]]-restWorld[triangles[i]],restWorld[triangles[i+2]]-restWorld[triangles[i]]);
                var part=new Part{filter=filter,original=original,normals=original.normals,clone=UnityEngine.Object.Instantiate(original),local=vertices,readback=(Vector3[])vertices.Clone(),rest=world,restWorld=restWorld,restFaceNormals=restFaceNormals,triangles=triangles,protect=protect,restFrame=filter.transform.localToWorldMatrix,binding="suture-rest-v1:"+parts.Count+":"+filter.name};
                part.clone.name=original.name+" temporary suture response";part.clone.MarkDynamic();part.readbackNormals=part.normals;part.readbackBounds=part.clone.bounds;filter.sharedMesh=part.clone;parts.Add(part);restSurface.Add(filter);
            }
            if(parts.Count==0)throw new InvalidOperationException("No original patient triangles for suture attachment.");
            if(sourceIds!=null){if(sourceIds.Length!=parts.Count)throw new ArgumentException("Invalid source identity parts");for(int i=0;i<parts.Count;i++)if(sourceIds[i]==null||sourceIds[i].Length!=parts[i].local.Length)throw new ArgumentException("Invalid source identity count");}
            foreach(var part in parts)
            {
                int partIndex=parts.IndexOf(part);var matches=new List<Part>();foreach(var other in parts){if(other.local.Length!=part.local.Length)continue;int otherIndex=parts.IndexOf(other);bool same=true;for(int i=0;i<part.local.Length;i++)if(!part.local[i].Equals(other.local[i])||(sourceIds!=null&&sourceIds[partIndex][i]!=sourceIds[otherIndex][i])){same=false;break;}if(same)matches.Add(other);}matchingParts.Add(part,matches);
            }
            try{welded=WeldedSkinTopology.Cached(parts.ConvertAll(x=>x.restWorld).ToArray(),parts.ConvertAll(x=>x.triangles).ToArray(),parts.ConvertAll(x=>matchingParts[x].FindAll(y=>y.restFrame.Equals(x.restFrame)).ConvertAll(y=>parts.IndexOf(y)).ToArray()).ToArray(),sourceIds,true);seamAdjacency=welded.adjacency;}
            catch(Exception error) when(error is ArgumentException||error is InvalidOperationException){welded=null;seamAdjacency=new int[parts.Count][];for(int i=0;i<seamAdjacency.Length;i++)seamAdjacency[i]=Array.Empty<int>();Debug.LogWarning("DCL_SKIN_SEAM_UNAVAILABLE "+error.Message);}
            foreach(var part in parts)
            {
                var count=new int[part.local.Length];var seen=new bool[part.local.Length];
                foreach(var member in matchingParts[part])
                {
                    if(!member.restFrame.Equals(part.restFrame))continue;Array.Clear(seen,0,seen.Length);
                    foreach(int index in member.triangles)if(!seen[index]){seen[index]=true;count[index]++;}
                }
                var shared=new List<int>();for(int i=0;i<count.Length;i++)if(count[i]>1)shared.Add(i);sharedVertices.Add(part,shared.ToArray());var faces=new List<int>();for(int i=0;i<part.triangles.Length;i+=3)if(count[part.triangles[i]]>1||count[part.triangles[i+1]]>1||count[part.triangles[i+2]]>1)faces.Add(i);seamFaces.Add(part,faces.ToArray());
            }
            FileNormalAdds(0); // the whole skin once, here and not at the first stitch
            }
            catch{Dispose();throw;}
        }
        static double Cubic(double value){double t=Math.Max(0,Math.Min(1,value));return t*t*(3-2*t);}
        static Point3 Point(Vector3 p)=>new Point3(p.x,p.y,p.z);
        static Vector3 Vector(Point3 p)
        {var v=new Vector3((float)p.X,(float)p.Y,(float)p.Z);if(!float.IsFinite(v.x)||!float.IsFinite(v.y)||!float.IsFinite(v.z))throw new InvalidOperationException("Nonfinite skin upload");return v;}
        Part Find(MeshFilter filter)=>parts.Find(x=>x.filter==filter)??throw new InvalidOperationException("Skin attachment lost its original mesh binding.");
        public Attachment Bind(float x,float z)
        {if(!TryBind(x,z,out var attachment))throw new InvalidOperationException("Suture point has no actual rest triangle.");return attachment;}
        public bool TryBind(float x,float z,out Attachment attachment)
        {attachment=default;if(!float.IsFinite(x)||!float.IsFinite(z)||!restSurface.TryHit(x,z,out var hit))return false;var part=Find(hit.Filter);attachment=new Attachment(hit.Filter,new SurfaceAnchor(part.binding,hit.TriangleIndex,Point(hit.Barycentric)),hit.Point);return true;}
        public Vector3 Position(Attachment a)
        {
            var p=Find(a.Filter);int t=a.Anchor.Triangle*3;var b=a.Anchor.Barycentric;float sum=(float)(b.X+b.Y+b.Z);
            return p.filter.transform.TransformPoint((p.readback[p.triangles[t]]*(float)b.X+p.readback[p.triangles[t+1]]*(float)b.Y+p.readback[p.triangles[t+2]]*(float)b.Z)/sum);
        }
        internal Vector3 Corner(Attachment a,int i){var p=Find(a.Filter);return p.filter.transform.TransformPoint(p.readback[p.triangles[a.Anchor.Triangle*3+i]]);}
        internal Vector3 CandidatePosition(Attachment a,IReadOnlyDictionary<MeshFilter,Vector3[]> candidate)
        {
            var p=Find(a.Filter);if(candidate==null||!candidate.TryGetValue(a.Filter,out var points)||points==null||points.Length!=p.local.Length)throw new InvalidOperationException("Missing candidate skin vertices");
            int t=a.Anchor.Triangle*3;var b=a.Anchor.Barycentric;float sum=(float)(b.X+b.Y+b.Z);
            return p.filter.transform.TransformPoint((points[p.triangles[t]]*(float)b.X+points[p.triangles[t+1]]*(float)b.Y+points[p.triangles[t+2]]*(float)b.Z)/sum);
        }
        bool FramesValid(){foreach(var part in parts)if(part.filter==null||part.filter.sharedMesh!=part.clone||!part.filter.transform.localToWorldMatrix.Equals(part.restFrame))return false;return true;}
        internal bool OwnsCurrentFrames=>FramesValid();
        public bool BeginPull(Vector3 point,float fixedStep)
        {
            if(!FramesValid()||pullReleasePending||!float.IsFinite(fixedStep)||fixedStep<=0)return false;
            long projectionStart=profileEnabled?System.Diagnostics.Stopwatch.GetTimestamp():0;
            var currentSurface=currentProjection;if(currentSurface==null){currentSurface=new SurfaceProjection(binSize);foreach(var item in parts)currentSurface.Add(item.filter);}
            if(profileEnabled)Debug.Log("DCL_SKIN_GRAB_PROFILE projectionMs="+((System.Diagnostics.Stopwatch.GetTimestamp()-projectionStart)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
            if(!currentSurface.TryHit(point.x,point.z,out var hit))return false;
            var part=Find(hit.Filter);var connected=new HashSet<int>{parts.IndexOf(part)};var queue=new Queue<int>(connected);while(queue.Count>0){int current=queue.Dequeue();foreach(int n in seamAdjacency[current])if(connected.Add(n))queue.Enqueue(n);foreach(var match in matchingParts[parts[current]]){int n=parts.IndexOf(match);if(match.restFrame.Equals(parts[current].restFrame)&&connected.Add(n))queue.Enqueue(n);}}
            var ordered=new List<int>(connected);ordered.Sort();var starts=new Dictionary<Part,int>();int total=0;foreach(int n in ordered){starts.Add(parts[n],total);total+=parts[n].readback.Length;}var world=new Vector3[total];foreach(int n in ordered){var item=parts[n];var frame=item.filter.transform.localToWorldMatrix;for(int i=0;i<item.readback.Length;i++)world[starts[item]+i]=frame.MultiplyPoint3x4(item.readback[i]);}
            if(capturePullAudit)
            {
                if(pull==null){auditSessionBaselines=new Dictionary<Part,Vector3[]>();foreach(var item in parts)auditSessionBaselines.Add(item,item.clone.vertices);}
                auditPart=part;auditBaseline=part.clone.vertices;
            }
            var nextPull=new TissueSkinPull(world,hit.Point,lateralRadius,pullRadiusZ,maximum,pullInverseMass,pullCompliance*fixedStep*fixedStep,pullDamping,pullIterations,fixedStep,pullParallelChunks,pullGridSide,pullSupportHeightFraction,pullStrainStiffening,Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCompliantGrab")>=0);
            Dictionary<Part,Vector3[]> retained=null;
            if(pull!=null)
            {
                retained=new Dictionary<Part,Vector3[]>();
                foreach(var previous in parts)
                {
                    Vector3[] offsets=null;if(pullLinked==null||!pullLinked.TryGetValue(previous,out offsets))pullCarry?.TryGetValue(previous,out offsets);
                    if(offsets==null||!pullAcceptedScales.TryGetValue(previous,out float scale))continue;
                    var copy=new Vector3[offsets.Length];for(int i=0;i<copy.Length;i++)copy[i]=offsets[i]*scale;retained.Add(previous,copy);
                }
            }
            pullAnchor=hit.Point;pull=nextPull;pullPart=part;pullContact=new Attachment(hit.Filter,new SurfaceAnchor(part.binding,hit.TriangleIndex,Point(hit.Barycentric)),hit.Point);pullCarry=retained;
            pullStarts=starts;pullLinked=new Dictionary<Part,Vector3[]>();foreach(var linked in starts.Keys)pullLinked.Add(linked,new Vector3[linked.readback.Length]);
            pullOffsets=pullLinked[part];
            pullAcceptedScales.Clear();if(retained!=null)foreach(var previous in retained.Keys)pullAcceptedScales[previous]=1;foreach(var linked in pullLinked.Keys)pullAcceptedScales[linked]=1;
            pullFixedStep=fixedStep;pullReleased=false;pullFrozen=false;pull.Grab(Vector3.zero);return true;
        }
        internal bool PullReleased=>pull!=null&&pullReleased;
        public void MovePull(Vector3 point){if(pull!=null&&!pullReleased)pull.Grab(point-pullAnchor);}
        internal bool PullReleasePending=>pullReleasePending;
        internal Vector3[] PullVerticesForTest()=>pullPart==null?null:pullPart.clone.vertices;
        public void ReleasePull(bool finish=false){if(pull!=null&&!pullReleased){pullFrozen=false;if(finish){pullReleasePending=true;return;}pullReleasePending=false;pull.Release();pullReleased=true;}}
        public void ResetPull(){pull=null;pullPart=null;pullContact=default;pullOffsets=null;pullCarry=null;pullLinked=null;pullStarts=null;pullReleased=pullReleasePending=pullFrozen=false;pullAcceptedScales.Clear();}
        public (float maximum,bool finite) PullMeshAudit()
        {
            if(auditPart==null||auditBaseline==null)return (0,true);var vertices=auditPart.clone.vertices;float max=0;bool finite=vertices.Length==auditBaseline.Length;
            var matrix=auditPart.filter.transform.localToWorldMatrix;
            for(int i=0;i<vertices.Length&&i<auditBaseline.Length;i++){var offset=matrix.MultiplyVector(vertices[i]-auditBaseline[i]);finite&=float.IsFinite(offset.x)&&float.IsFinite(offset.y)&&float.IsFinite(offset.z);max=Mathf.Max(max,offset.magnitude);}
            return (max,finite);
        }
        IEnumerable<int> SelectedWelded(Part part)
        {
            var vertices=welded.seamVertices[parts.IndexOf(part)];
            for(int k=0;k<part.weldedNormalFlags.Length;k++)if(part.weldedNormalFlags[k])yield return vertices[k];
        }
        // Every path works the normals out from the moved faces alone. The skin's file holds smoother ones where its triangles are thin and long (the ends of the
        // wound, PR 480), so a stitch brought their stripes back. What the file adds at rest is kept: file normal + (moved - rest), for all paths the same (#212 N50).
        Vector3[][] fileNormalAdds;
        static Vector3 WithFileNormal(Vector3 moved,Vector3 add){var sum=moved+add;float square=sum.sqrMagnitude;return square>1e-6f&&float.IsFinite(square)?sum/Mathf.Sqrt(square):moved;}
        Vector3[] FileNormalAdds(int p)
        {
            if(fileNormalAdds!=null)return fileNormalAdds[p];
            var watch=System.Diagnostics.Stopwatch.StartNew();var adds=new Vector3[parts.Count][];
            foreach(var part in parts){var mesh=UnityEngine.Object.Instantiate(part.original);try{mesh.RecalculateNormals();adds[parts.IndexOf(part)]=mesh.normals;}finally{if(Application.isPlaying)UnityEngine.Object.Destroy(mesh);else UnityEngine.Object.DestroyImmediate(mesh);}}
            if(welded!=null)
            {
                var sums=new Vector3[welded.vertices.Length];
                for(int q=0;q<parts.Count;q++){var part=parts[q];foreach(int i in welded.seamFaces[q]){int a=part.triangles[i],b=part.triangles[i+1],c=part.triangles[i+2];var face=Vector3.Cross(part.restWorld[b]-part.restWorld[a],part.restWorld[c]-part.restWorld[a]);sums[welded.map[q][a]]+=face;sums[welded.map[q][b]]+=face;sums[welded.map[q][c]]+=face;}}
                for(int q=0;q<parts.Count;q++)foreach(int v in welded.seamVertices[q]){int id=welded.map[q][v];if(welded.seamOffsets[id+1]-welded.seamOffsets[id]<2)continue;var local=parts[q].restFrame.transpose.MultiplyVector(sums[id].normalized).normalized;if(local!=Vector3.zero)adds[q][v]=local;}
            }
            float most=0;int changed=0;
            for(int q=0;q<parts.Count;q++){var file=parts[q].normals;var add=adds[q];for(int v=0;v<add.Length;v++){add[v]=v<file.Length?file[v]-add[v]:Vector3.zero;float size=add[v].magnitude;most=Mathf.Max(most,size);if(size>.05f)changed++;}}
            Debug.Log("DCL_SKIN_FILE_NORMALS points differing from the faces by more than 3 deg: "+changed+" most="+most.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" ms="+watch.Elapsed.TotalMilliseconds.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));fileNormalAdds=adds;return adds[p];
        }
        internal float PullNormalsMaxError()
        {
            if(auditPart==null)return float.PositiveInfinity;
            var expected=UnityEngine.Object.Instantiate(auditPart.clone);
            try
            {
                expected.RecalculateNormals();var actual=auditPart.clone.normals;var reference=expected.normals;if(actual.Length!=reference.Length)return float.PositiveInfinity;
                var group=new List<Part>();bool comparable=auditPart.sharedNormals;
                foreach(var member in matchingParts[auditPart])
                {
                    if(!member.restFrame.Equals(auditPart.restFrame))continue;group.Add(member);
                    if(!member.sharedNormals||member.readback.Length!=auditPart.readback.Length){comparable=false;continue;}
                    for(int i=0;i<member.readback.Length;i++)if(!member.readback[i].Equals(auditPart.readback[i])){comparable=false;break;}
                }
                if(comparable&&group.Count>1)
                {
                    var sums=new Vector3[actual.Length];var count=new int[actual.Length];var seen=new bool[actual.Length];
                    foreach(var member in group)
                    {
                        Array.Clear(seen,0,seen.Length);
                        for(int i=0;i<member.triangles.Length;i+=3)
                        {
                            int a=member.triangles[i],b=member.triangles[i+1],c=member.triangles[i+2];var vertices=member.readback;var normal=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);sums[a]+=normal;sums[b]+=normal;sums[c]+=normal;seen[a]=seen[b]=seen[c]=true;
                        }
                        for(int i=0;i<seen.Length;i++)if(seen[i])count[i]++;
                    }
                    for(int i=0;i<reference.Length;i++)if(count[i]>1){if(!float.IsFinite(sums[i].sqrMagnitude)||sums[i].sqrMagnitude==0)return float.PositiveInfinity;reference[i]=sums[i].normalized;}
                }
                if(welded!=null&&auditPart.weldedNormalFlags!=null)
                {
                    var wanted=new HashSet<int>();int targetPart=parts.IndexOf(auditPart);foreach(int v in SelectedWelded(auditPart))wanted.Add(welded.map[targetPart][v]);var sums=new Dictionary<int,Vector3>();
                    for(int p=0;p<parts.Count;p++){var member=parts[p];if(member.weldedNormalFlags==null)continue;var allowed=new HashSet<int>();foreach(int v in SelectedWelded(member)){int id=welded.map[p][v];if(wanted.Contains(id))allowed.Add(id);}if(allowed.Count==0)continue;var frame=member.restFrame;var vertices=member.readback;foreach(int i in welded.seamFaces[p]){int a=member.triangles[i],b=member.triangles[i+1],c=member.triangles[i+2];var face=Vector3.Cross(frame.MultiplyPoint3x4(vertices[b])-frame.MultiplyPoint3x4(vertices[a]),frame.MultiplyPoint3x4(vertices[c])-frame.MultiplyPoint3x4(vertices[a]));void Add(int v){int id=welded.map[p][v];if(!allowed.Contains(id))return;sums.TryGetValue(id,out var sum);sums[id]=sum+face;}Add(a);Add(b);Add(c);}}
                    foreach(int v in SelectedWelded(auditPart)){if(!sums.TryGetValue(welded.map[targetPart][v],out var sum)||!float.IsFinite(sum.sqrMagnitude)||sum.sqrMagnitude==0)return float.PositiveInfinity;var local=auditPart.restFrame.transpose.MultiplyVector(sum/Mathf.Sqrt(sum.sqrMagnitude));if(!float.IsFinite(local.sqrMagnitude)||local.sqrMagnitude==0)return float.PositiveInfinity;reference[v]=local/Mathf.Sqrt(local.sqrMagnitude);}
                }
                var adds=FileNormalAdds(parts.IndexOf(auditPart));for(int i=0;i<reference.Length;i++)reference[i]=WithFileNormal(reference[i],adds[i]);
                float error=0;for(int i=0;i<actual.Length;i++)error=Mathf.Max(error,Vector3.Distance(actual[i],reference[i]));return error;
            }
            finally{if(Application.isPlaying)UnityEngine.Object.Destroy(expected);else UnityEngine.Object.DestroyImmediate(expected);}
        }
        public (float maximum,bool finite) PullAllMeshAudit()
        {
            if(auditSessionBaselines==null)return (0,true);float max=0;bool finite=true;
            foreach(var item in auditSessionBaselines)
            {
                var vertices=item.Key.clone.vertices;var baseline=item.Value;var matrix=item.Key.filter.transform.localToWorldMatrix;finite&=vertices.Length==baseline.Length;
                for(int i=0;i<vertices.Length&&i<baseline.Length;i++){var offset=matrix.MultiplyVector(vertices[i]-baseline[i]);finite&=float.IsFinite(offset.x)&&float.IsFinite(offset.y)&&float.IsFinite(offset.z);max=Mathf.Max(max,offset.magnitude);}
            }
            return (max,finite);
        }
        public bool StepPull(float dt)
        {
            if(pull==null)return false;if(!FramesValid())throw new InvalidOperationException("Skin transform changed during pull");var world=pull.StepReusable(dt);float maxSquared=0;bool released=pullReleased;
            // While held, decay is 1 and maxSquared is only read after release, so the carry pass and the magnitude scan are skipped.
            if(pullCarry!=null&&released)
            {
                float decay=pullReleased?Mathf.Pow(pullDamping,pull.RecoveryAdvanced/pullFixedStep):1;
                foreach(var entry in pullCarry)
                {
                    var transform=entry.Key.filter.transform.localToWorldMatrix;var carry=entry.Value;bool linked=pullLinked.ContainsKey(entry.Key);
                    if(!pullReleased&&linked)continue;
                    maxSquared=Mathf.Max(maxSquared,ChunkMax(carry.Length,(first,last)=>{float m=0;for(int i=first;i<last;i++){carry[i]*=decay;if(!linked)m=Mathf.Max(m,transform.MultiplyVector(carry[i]).sqrMagnitude);}return m;}));
                }
            }
            foreach(var entry in pullLinked)
            {
                Vector3[] carry=null;pullCarry?.TryGetValue(entry.Key,out carry);var offsets=entry.Value;var localToWorld=entry.Key.filter.transform.localToWorldMatrix;var worldToLocal=entry.Key.filter.transform.worldToLocalMatrix;int start=pullStarts[entry.Key];
                if(entry.Key.pullFade==null){entry.Key.pullFade=new float[entry.Key.restWorld.Length];for(int i=0;i<entry.Key.pullFade.Length;i++)entry.Key.pullFade[i]=(float)Cubic((lateralRadius-Mathf.Abs(entry.Key.restWorld[i].x))/pullBoundaryFadeWidth);}
                var fades=entry.Key.pullFade;bool identity=localToWorld.Equals(Matrix4x4.identity);
                maxSquared=Mathf.Max(maxSquared,ChunkMax(offsets.Length,(first,last)=>{float m=0;for(int i=first;i<last;i++){var moved=world[start+i]*fades[i];offsets[i]=(identity?moved:worldToLocal.MultiplyVector(moved))+(carry!=null?carry[i]:Vector3.zero);if(released)m=Mathf.Max(m,(identity?offsets[i]:localToWorld.MultiplyVector(offsets[i])).sqrMagnitude);}return m;}));
            }
            if(pullReleasePending&&pull.LastStepCount>0)ReleasePull();if(released&&Mathf.Sqrt(maxSquared)<=tolerance)ResetPull();return true;
        }
        // Max is order-independent, so chunked evaluation returns the same value as the serial scan.
        float ChunkMax(int count,Func<int,int,float> body)
        {
            if(pullParallelChunks<=1)return body(0,count);var partial=new float[pullParallelChunks];
            System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>partial[chunk]=body((int)((long)count*chunk/pullParallelChunks),(int)((long)count*(chunk+1)/pullParallelChunks)));
            float max=0;foreach(float value in partial)max=Mathf.Max(max,value);return max;
        }
        // Readbacks become rollback state, so each part alternates two arrays: the next readback is written into the spare and swapped in only after a successful upload.
        readonly List<Vector3> readbackList=new List<Vector3>();
        Vector3[] ReadInto(Vector3[] target){if(target==null||target.Length!=readbackList.Count)target=new Vector3[readbackList.Count];readbackList.CopyTo(target);return target;}
        Vector3[] ReadVertices(Part part){part.clone.GetVertices(readbackList);return part.spareReadback=ReadInto(part.spareReadback);}
        Vector3[] ReadNormals(Part part,Vector3[] target){part.clone.GetNormals(readbackList);return ReadInto(target);}
        static T[] Scratch<T>(ref T[] buffer,int count){if(buffer==null||buffer.Length!=count)buffer=new T[count];return buffer;}
        // Welded-seam working arrays never leave Apply; reusing them avoids tens of MB of garbage per frame. Callers rely on cleared contents.
        bool[] seamActive,seamBlocked,seamSumValid;Vector3[] seamSums;
        T[] SeamScratch<T>(ref T[] buffer){int n=welded.vertices.Length;if(buffer==null||buffer.Length!=n)buffer=new T[n];else Array.Clear(buffer,0,n);return buffer;}
        // The only part the last upload wrote, with the skin moved. While that stays so, a normal changes only where a face at its point moved.
        Part nearPart;internal static int NearComparedForTest;Mesh nearMesh;bool[] nearMoved,nearIds,nearFaces,nearFlags;bool nearFlagged;int[] nearIndices;Vector3[] nearNormals;
        // Per surface point (welded.map), the faces of the near part at it, in ascending order. Made in the background after the first upload.
        Part pointFacesOf;System.Threading.Tasks.Task<(int[] offsets,int[] faces)> pointFaces;
        static (int[] offsets,int[] faces) PointFaces(int[] map,int[] triangles,int points)
        {
            var offsets=new int[points+1];foreach(int v in triangles)offsets[map[v]+1]++;for(int i=0;i<points;i++)offsets[i+1]+=offsets[i];
            var next=(int[])offsets.Clone();var faces=new int[triangles.Length];for(int i=0;i<triangles.Length;i++)faces[next[map[triangles[i]]]++]=i/3;return (offsets,faces);
        }
        // The numbers below count that are marked, in ascending order; the marks are cleared.
        List<int> TakeMarked(bool[] marks,int count)
        {
            var lists=new List<int>[Math.Max(1,pullParallelChunks)];
            Chunks(count,(first,last)=>{var list=new List<int>();for(int i=first;i<last;i++)if(marks[i]){marks[i]=false;list.Add(i);}lists[(int)(((long)first*lists.Length+count-1)/count)]=list;});
            var all=new List<int>();foreach(var list in lists)if(list!=null)all.AddRange(list);return all;
        }
        // What the last upload moved since the wound projection was last refreshed, while that is known.
        SurfaceProjection.Moved nearFound;internal SurfaceProjection.Moved ProjectionMoved{get;private set;}
        void Chunks(int count,Action<int,int> body){if(pullParallelChunks<=1)body(0,count);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>body((int)((long)count*chunk/pullParallelChunks),(int)((long)count*(chunk+1)/pullParallelChunks)));}
        // Normals of the part for these points, equal to the last bit to those of the whole mesh: Unity computes them on a small mesh of the
        // faces around the moved points, in their old order, and seams are summed as in Apply. Null when much of the part moved.
        Vector3[] NearNormals(int p,Vector3[] points)
        {
            nearFound=null;var part=parts[p];var old=part.readback;var map=welded.map[p];var triangles=part.triangles;int faces=triangles.Length/3;
            if(pointFacesOf!=part)return null;var (offsets,faceAt)=pointFaces.Result;
            var marks=Scratch(ref nearMoved,points.Length);var ids=SeamScratch(ref nearIds);var near=Scratch(ref nearFaces,faces);
            Chunks(points.Length,(first,last)=>{for(int v=first;v<last;v++)marks[v]=!points[v].Equals(old[v]);});
            var movedPoints=TakeMarked(marks,points.Length);
            foreach(int v in movedPoints)for(int k=offsets[map[v]];k<offsets[map[v]+1];k++){int i=faceAt[k]*3;if(triangles[i]==v||triangles[i+1]==v||triangles[i+2]==v)near[faceAt[k]]=true;}
            var movedFaces=TakeMarked(near,faces);
            foreach(int face in movedFaces)for(int k=0;k<3;k++){int id=map[triangles[face*3+k]];if(ids[id])continue;ids[id]=true;for(int q=offsets[id];q<offsets[id+1];q++)near[faceAt[q]]=true;}
            var list=TakeMarked(near,faces);nearFound=new SurfaceProjection.Moved{filter=part.filter,vertices=points,points=movedPoints,faces=movedFaces};
            int count=list.Count;if(count>faces/3)return null;
            var normals=Scratch(ref nearNormals,points.Length);Array.Copy(part.readbackNormals,normals,normals.Length);var from=new List<int>();
            if(count>0)
            {
                if(nearIndices==null||nearIndices.Length!=points.Length)nearIndices=new int[points.Length];
                var vertices=new List<Vector3>();var corners=new List<int>(count*3);
                foreach(int face in list)for(int k=0;k<3;k++){int v=triangles[face*3+k];if(nearIndices[v]==0){vertices.Add(points[v]);from.Add(v);nearIndices[v]=vertices.Count;}corners.Add(nearIndices[v]-1);}
                foreach(int v in from)nearIndices[v]=0;
                if(nearMesh==null)nearMesh=new Mesh{name="Skin near the stitch",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
                nearMesh.Clear();nearMesh.SetVertices(vertices);nearMesh.SetTriangles(corners,0,false);nearMesh.RecalculateNormals();nearMesh.GetNormals(vertices);
                for(int k=0;k<from.Count;k++)if(ids[map[from[k]]])normals[from[k]]=vertices[k];
            }
            var seam=welded.seamVertices[p];var selected=welded.seamFaces[p];var frame=part.restFrame;var normalFrame=frame.transpose;var flags=part.weldedNormalFlags!=null?(bool[])part.weldedNormalFlags.Clone():new bool[seam.Length];int invalid=0;
            Chunks(seam.Length,(first,last)=>
            {
                for(int k=first;k<last;k++)
                {
                    int v=seam[k],id=map[v];if(!ids[id])continue;flags[k]=false;int start=welded.seamOffsets[id],end=welded.seamOffsets[id+1];if(end-start<2)continue;
                    bool blocked=false,seen=false;var previous=Vector3.zero;for(int q=start;q<end;q++){var position=frame.MultiplyPoint3x4(points[welded.seamVertex[q]]);if(seen&&Vector3.Distance(position,previous)>tolerance)blocked=true;else{previous=position;seen=true;}}
                    if(blocked||welded.normalOffsets[id]==welded.normalOffsets[id+1])continue;var sum=Vector3.zero;
                    for(int q=welded.normalOffsets[id];q<welded.normalOffsets[id+1];q++){int i=selected[welded.normalFaces[q]];Vector3 a=frame.MultiplyPoint3x4(points[triangles[i]]),b=frame.MultiplyPoint3x4(points[triangles[i+1]]),c=frame.MultiplyPoint3x4(points[triangles[i+2]]);sum+=Vector3.Cross(b-a,c-a);}
                    if(!float.IsFinite(sum.sqrMagnitude)||sum.sqrMagnitude==0){System.Threading.Interlocked.Exchange(ref invalid,1);continue;}
                    sum=sum/Mathf.Sqrt(sum.sqrMagnitude);var local=normalFrame.MultiplyVector(sum);if(!float.IsFinite(local.sqrMagnitude)||local.sqrMagnitude==0){System.Threading.Interlocked.Exchange(ref invalid,1);continue;}
                    normals[v]=local/Mathf.Sqrt(local.sqrMagnitude);flags[k]=true;
                }
            });
            if(invalid!=0)return null; // the full computation reports it
            var adds=FileNormalAdds(p);foreach(int v in from)if(ids[map[v]])normals[v]=WithFileNormal(normals[v],adds[v]);
            nearFlags=flags;nearFlagged=Array.IndexOf(flags,true)>=0;return normals;
        }
        bool WeldedConnected(Part part,MeshFilter anchor)
        {
            int start=parts.IndexOf(part),target=parts.FindIndex(x=>x.filter==anchor);if(start<0||target<0)return false;var seen=new HashSet<int>{start};var queue=new Queue<int>(seen);bool distinct=false;while(queue.Count>0){int n=queue.Dequeue();if(welded!=null&&welded.internalSeam[n])distinct=true;foreach(int other in seamAdjacency[n]){if(!matchingParts[parts[n]].Contains(parts[other])||!parts[n].restFrame.Equals(parts[other].restFrame))distinct=true;if(seen.Add(other))queue.Enqueue(other);}foreach(var match in matchingParts[parts[n]]){int other=parts.IndexOf(match);if(match.restFrame.Equals(parts[n].restFrame)&&seen.Add(other))queue.Enqueue(other);}}return distinct&&seen.Contains(target);
        }
        // The vertices of a part that a field moves. All others get no displacement, so a frame need not visit them.
        // A solved field without the vertices that do not move: per part, the moved vertices and their displacement. used: when it was last asked for.
        sealed class WeldedMove
        {
            internal int[][] vertices;internal Point3[][] deltas;internal long used;
            internal bool SameAs(WeldedMove other){for(int p=0;p<vertices.Length;p++){if(!vertices[p].AsSpan().SequenceEqual(other.vertices[p]))return false;for(int i=0;i<deltas[p].Length;i++){var a=deltas[p][i];var b=other.deltas[p][i];if(a.X!=b.X||a.Y!=b.Y||a.Z!=b.Z)return false;}}return true;}
        }
        WeldedMove MovedOnly(Point3[] field)
        {
            var move=new WeldedMove{vertices=new int[welded.map.Length][],deltas=new Point3[welded.map.Length][]};
            for(int p=0;p<welded.map.Length;p++)
            {
                var map=welded.map[p];var list=new List<int>();for(int i=0;i<map.Length;i++){var d=field[map[i]];if(!(d.X==0&&d.Y==0&&d.Z==0))list.Add(i);}
                move.vertices[p]=list.ToArray();move.deltas[p]=list.ConvertAll(i=>field[map[i]]).ToArray();
            }
            return move;
        }
        // Bites chosen by the learner bring new fields without end, so the one asked for longest ago makes room. Six stitches need 18, and
        // a free suture has no more bites than the stage has stitches, so one picture never needs more. A field that is asked for again is solved again.
        const int storedFields=48;long fieldClock;
        void Store((SurfaceAnchor,Vector3,float) key,WeldedMove move)
        {
            while(weldedFields.Count>=storedFields){var oldest=weldedFields.First();foreach(var item in weldedFields)if(item.Value.used<oldest.Value.used)oldest=item;weldedFields.Remove(oldest.Key);}
            weldedFields.Add(key,move);
        }
        internal (int fields,int points) StoredFieldsForTest{get{int points=0;foreach(var move in weldedFields.Values)foreach(var list in move.vertices)points+=list.Length;return (weldedFields.Count,points);}}
        // Test: many different bites leave the store at its limit, without the field asked for longest ago.
        internal void CheckStoreLimitForTest()
        {
            var kept=weldedFields.ToArray();weldedFields.Clear();var move=new WeldedMove{vertices=Array.Empty<int[]>(),deltas=Array.Empty<Point3[]>()};
            (SurfaceAnchor,Vector3,float) Key(int i)=>(default,Vector3.zero,i);
            for(int i=0;i<=storedFields;i++)Store(Key(i),new WeldedMove{vertices=move.vertices,deltas=move.deltas,used=i==0?storedFields+1:i});
            bool right=weldedFields.Count==storedFields&&weldedFields.ContainsKey(Key(0))&&!weldedFields.ContainsKey(Key(1))&&weldedFields.ContainsKey(Key(storedFields));
            weldedFields.Clear();foreach(var item in kept)weldedFields.Add(item.Key,item.Value);if(!right)throw new Exception("Stored skin fields grow past their limit or lose the wrong one");
        }
        WeldedMove WeldedField(Attachment attachment,Vector3 offset,float radius)
        {
            var key=(attachment.Anchor,offset,radius);if(weldedFields.TryGetValue(key,out var cached)){cached.used=++fieldClock;return cached;}
            var clock=System.Diagnostics.Stopwatch.StartNew();bool prewarmed=pendingWelded.TryGetValue(key,out var task);
            // A field prewarmed in the background for this key gives the same values; wait for it instead of solving twice. One that has not begun is solved here.
            if(prewarmed){pendingWelded.Remove(key);prewarmed=!solves.Withdraw(task);}
            if(prewarmed){try{cached=task.Result;}catch(AggregateException e){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}}
            else cached=MovedOnly(SolveWelded(WeldedPart(attachment),attachment,offset,radius));
            Debug.Log("DCL_SKIN_FIELD driver=welded source="+(prewarmed?"prewarm":"sync")+" mainMs="+clock.Elapsed.TotalMilliseconds.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
            if(prewarmed&&(compareFields||CompareFieldsForTest)){if(!MovedOnly(SolveWelded(WeldedPart(attachment),attachment,offset,radius)).SameAs(cached))throw new InvalidOperationException("Welded skin field solved ahead differs");if(leftRunning.Remove(task))FieldsTakenOverForTest++;}
            cached.used=++fieldClock;Store(key,cached);return cached;
        }
        // Test: also compare in the resume self-test, and count the fields whose solve ran while the stage was left.
        internal static bool CompareFieldsForTest;internal static int FieldsTakenOverForTest;readonly HashSet<System.Threading.Tasks.Task> leftRunning=new HashSet<System.Threading.Tasks.Task>(); // the solves themselves: a key may have been solved anew
        internal (int waiting,bool held) SolvesForTest=>(solves.Waiting,solves.Held);
        internal static Action<Vector3> SolvingForTest; // called by the worker as it begins a welded field, with the offset of its pull
        static readonly bool compareFields=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySelfTest")>=0;
        bool[] weldedProtect;volatile bool disposed; // the worker reads weldedProtect, not parts, which Dispose empties
        int WeldedPart(Attachment attachment){int part=parts.FindIndex(x=>x.filter==attachment.Filter);if(part<0)throw new InvalidOperationException("Missing welded anchor");if(weldedProtect==null){var all=new bool[welded.vertices.Length];for(int p=0;p<parts.Count;p++)for(int i=0;i<parts[p].protect.Length;i++)all[welded.map[p][i]]|=parts[p].protect[i];weldedProtect=all;}return part;}
        // Pure C# over read-only rest data, so it may run on a worker thread.
        Point3[] SolveWelded(int anchorPart,Attachment attachment,Vector3 offset,float radius)
        {
            var rest=Array.ConvertAll(welded.vertices,Point);var protect=(bool[])weldedProtect.Clone();if(offset.x!=0)for(int i=0;i<protect.Length;i++)protect[i]|=offset.x>0?rest[i].X>=0:rest[i].X<=0;
            var taper=new double[rest.Length];double[] weights=offset.x==0?null:new double[rest.Length];for(int i=0;i<taper.Length;i++)taper[i]=offset.x==0?1:Math.Abs(rest[i].X)/Math.Max(Math.Abs(rest[i].X),Math.Abs(offset.x)/approximation);if(weights!=null){double width=Math.Abs(offset.x)/approximation;for(int i=0;i<weights.Length;i++)weights[i]=Cubic(1-Math.Abs(rest[i].Z-attachment.Rest.z)/radius)*Cubic(1-Math.Max(0,Math.Abs(rest[i].X)-width)/(lateralRadius-width));}
            const string binding="welded-skin-prototype";var anchor=new SurfaceAnchor(binding,welded.triangleStarts[anchorPart]+attachment.Anchor.Triangle,attachment.Anchor.Barycentric);var limits=new Limits(rest.Length,welded.triangles.Length/3,maxPulls,rest.Length,maximum,binSize*binSize*areaRatio,tolerance/binSize,true);Response response=null;float safeScale=1;for(int attempt=0;attempt<18;attempt++){var pull=new Pull("welded",anchor,anchor,Point(offset*safeScale),new Point3(0,0,0),weights==null?radius:lateralRadius+radius,1);try{response=SutureSkinResponse.Evaluate(binding,rest,welded.triangles,protect,Array.Empty<Pull>(),new[]{pull},limits,taper,weights);break;}catch(SkinResponseLimitException){if(attempt==17)throw;safeScale=attempt==16?0:safeScale*.5f;}}if(safeScale==0)throw new InvalidOperationException("No nonzero safe welded skin response");if(safeScale<1)Debug.LogWarning("DCL_WELDED_SKIN_FIELD_ATTENUATED scale="+safeScale.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" clinicalValidation=false");return response.DisplacementsMetres;
        }
        // Per part, the positions of the last accepted update without a pull, whose result the part's working arrays still hold.
        Dictionary<Part,(Point3[] positions,Matrix4x4 frame)> keptResults=new Dictionary<Part,(Point3[] positions,Matrix4x4 frame)>();
        internal void ForgetValid()=>keptResults.Clear();
        // The points before the last upload are free again once the next one is accepted, so two arrays per part take turns: 11 MB for the patient
        // skin, which would otherwise be new garbage at every redraw of a stitch being pulled.
        static Point3[] RestCopy(Part part){var copy=part.spareRest;part.spareRest=null;if(copy==null||copy.Length!=part.rest.Length)return (Point3[])part.rest.Clone();Array.Copy(part.rest,copy,copy.Length);return copy;}
        public void Apply(IReadOnlyList<Driver> drivers,IReadOnlyDictionary<MeshFilter,Vector3[]> motion=null,Action<IReadOnlyDictionary<MeshFilter,Vector3[]>> preflight=null,bool commit=true)
        {
            if(!FramesValid())throw new InvalidOperationException("Skin transform changed since attachment");
            foreach(var d in drivers)if(!float.IsFinite(d.Amount)||d.Amount<0||d.Amount>1)throw new ArgumentException("Skin response amount outside [0,1]");
            if(motion!=null)foreach(var item in motion)
            {
                var part=Find(item.Key);
                if(item.Value==null||item.Value.Length!=part.local.Length)throw new ArgumentException("Skin motion vertex count mismatch");
                foreach(var offset in item.Value)if(!float.IsFinite(offset.x)||!float.IsFinite(offset.y)||!float.IsFinite(offset.z))throw new ArgumentException("Nonfinite skin motion");
            }
            bool profile=pull!=null&&profileEnabled;
            long started=profile?System.Diagnostics.Stopwatch.GetTimestamp():0,guardTicks=0;int guardAttempts=0;
            // Taken away until this update is accepted: a rejected one leaves nothing to reuse.
            var lastValid=keptResults;keptResults=new Dictionary<Part,(Point3[] positions,Matrix4x4 frame)>();var nextValid=new Dictionary<Part,(Point3[] positions,Matrix4x4 frame)>();
            var accepted=new List<Vector3[]>();var modified=new List<bool>();var nextPullScales=pull!=null?new Dictionary<Part,float>():null;var linkedBases=pullLinked!=null&&pullLinked.Count>1?new Dictionary<Part,Point3[]>():null;
            foreach(var part in parts)
            {
                // The rest array is read-only unless a driver or external motion writes this part.
                var positions=drivers.Count==0&&(motion==null||!motion.ContainsKey(part.filter))?part.rest:RestCopy(part);bool changed=false;
                foreach(var d in drivers)
                {
                    void Add(Attachment a,Vector3 offset,string suffix)
                    {
                        if(offset==Vector3.zero||d.Amount==0)return;
                        if(WeldedConnected(part,a.Filter)){var move=WeldedField(a,offset,d.Radius);int n=parts.IndexOf(part);var movedList=move.vertices[n];var deltas=move.deltas[n];for(int k=0;k<movedList.Length;k++){int i=movedList[k];var delta=deltas[k]*d.Amount;var current=positions[i];double fraction=offset.x==0||part.rest[i].X==0?0:Math.Abs(delta.X/part.rest[i].X);if(!double.IsFinite(fraction)||fraction<0||fraction>approximation)throw new InvalidOperationException("Invalid welded skin edge fraction");positions[i]=new Point3(current.X*(1-fraction),current.Y+delta.Y,current.Z+delta.Z);}changed=true;return;}
                        if(!FieldGroup(part,a.Filter,out var fieldOwner,out int triangleOffset,out int totalIndices,out int memberCount))return;
                        var key=(a.Anchor,offset,d.Radius);
                        if(!fieldOwner.fields.TryGetValue(key,out var field))
                        {
                            float safeScale;var fieldClock=System.Diagnostics.Stopwatch.StartNew();bool prewarmed=pendingFields.TryGetValue((fieldOwner,key),out var task);
                            // A field prewarmed in the background for this key gives the same values; wait for it instead of solving twice. One that has not begun is solved here.
                            if(prewarmed){pendingFields.Remove((fieldOwner,key));prewarmed=!solves.Withdraw(task);}
                            if(prewarmed){try{(field,safeScale)=task.Result;}catch(AggregateException e){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}}
                            else (field,safeScale)=SolveField(new FieldJob(part,FieldTopology(part,totalIndices),triangleOffset,memberCount,a,offset,d.Radius,d.Id+suffix,acceptedRevision),ref topologyCache);
                            Debug.Log("DCL_SKIN_FIELD driver="+d.Id+suffix+" source="+(prewarmed?"prewarm":"sync")+" mainMs="+fieldClock.Elapsed.TotalMilliseconds.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
                            if(safeScale<1)Debug.LogWarning("DCL_SKIN_FIELD_ATTENUATED driver="+d.Id+suffix+" scale="+safeScale.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" clinicalValidation=false");
                            fieldOwner.fields.Add(key,field);
                        }
                        foreach(var item in field)
                        {
                            int i=item.index;var delta=item.delta*d.Amount;var current=positions[i];
                            // shortcut: engineering aperture response, not cut topology or a tissue-force solve; replace for calibrated mechanics.
                            double fraction=offset.x==0||part.rest[i].X==0?0:Math.Abs(delta.X/part.rest[i].X);
                            if(!double.IsFinite(fraction)||fraction<0||fraction>approximation)throw new InvalidOperationException("Invalid skin edge approximation fraction");
                            positions[i]=new Point3(current.X*(1-fraction),current.Y+delta.Y,current.Z+delta.Z);
                        }
                        changed=true;
                    }
                    Add(d.Entry,d.EntryOffset,"/entry");Add(d.Exit,d.ExitOffset,"/exit");
                }
                if(motion!=null&&motion.TryGetValue(part.filter,out var offsets))
                {
                    for(int i=0;i<positions.Length;i++)if(!part.protect[i]&&offsets[i]!=Vector3.zero)
                    {positions[i]=positions[i]+Point(part.filter.transform.TransformVector(offsets[i]));changed=true;}
                }
                Vector3[] partPull=null;if(pullLinked==null||!pullLinked.TryGetValue(part,out partPull))pullCarry?.TryGetValue(part,out partPull);
                bool hasPull=partPull!=null;
                if(linkedBases!=null&&pullLinked.ContainsKey(part))linkedBases.Add(part,positions);
                if(hasPull)changed=true;
                modified.Add(changed);
                if(!changed){accepted.Add(preflight==null?part.local:(Vector3[])part.local.Clone());continue;}
                // Per-part working arrays are fully rewritten each call and no caller keeps them after Apply returns (preflight copies, mesh upload copies, rollback uses readbacks).
                int count=part.local.Length;var local=Scratch(ref part.scratchLocal,count);var world=Scratch(ref part.scratchWorld,count);var partTransform=part.filter.transform;var localToWorld=partTransform.localToWorldMatrix;var worldToLocal=partTransform.worldToLocalMatrix;
                var pullWorld=hasPull?Scratch(ref part.scratchPull,count):null;var affected=hasPull?Scratch(ref part.scratchAffected,count):null;if(hasPull)Array.Clear(affected,0,count);
                var fixedFaces=hasPull?new List<int>():null;var movingFaces=hasPull?new List<int>():null;
                if(hasPull)
                {
                    // Chunks are concatenated in order, so both face lists match the serial ascending order.
                    int chunks=Math.Max(1,pullParallelChunks),faceCount=part.triangles.Length/3;var chunkMoving=new List<int>[chunks];var chunkFixed=new List<int>[chunks];
                    System.Threading.Tasks.Parallel.For(0,chunks,chunk=>{for(int i=(int)((long)local.Length*chunk/chunks),last=(int)((long)local.Length*(chunk+1)/chunks);i<last;i++)if(!part.protect[i]&&!partPull[i].Equals(Vector3.zero)){affected[i]=true;pullWorld[i]=localToWorld.MultiplyVector(partPull[i]);}});
                    System.Threading.Tasks.Parallel.For(0,chunks,chunk=>{var moving=new List<int>();var still=new List<int>();for(int face=(int)((long)faceCount*chunk/chunks),last=(int)((long)faceCount*(chunk+1)/chunks);face<last;face++){int i=face*3;if(affected[part.triangles[i]]||affected[part.triangles[i+1]]||affected[part.triangles[i+2]])moving.Add(face);else still.Add(face);}chunkMoving[chunk]=moving;chunkFixed[chunk]=still;});
                    for(int chunk=0;chunk<chunks;chunk++){movingFaces.AddRange(chunkMoving[chunk]);fixedFaces.AddRange(chunkFixed[chunk]);}
                }
                // The working arrays still hold the last valid result. A vertex at exactly the same place keeps it, and a face without a moved vertex stays valid.
                Point3[] before=null;if(!hasPull&&lastValid.TryGetValue(part,out var kept)&&kept.frame.Equals(localToWorld))before=kept.positions;var moved=before!=null?Scratch(ref part.scratchChanged,count):null;
                bool firstCandidate=true,fixedVerticesValid=true,fixedFacesValid=true;
                // shortcut: limit composed displacement to preserve valid faces, replace with a topology-aware contact solve.
                long guardStart=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
                bool ValidateScale(float pullScale)
                {
                    if(profile)guardAttempts++;bool valid=true;
                    int chunks=pullParallelChunks;var validChunks=new bool[chunks];var fixedChunks=new bool[chunks];
                    void ValidateVertices(int chunk)
                    {
                        bool chunkValid=true,fixedValid=true;int first=(int)((long)local.Length*chunk/chunks),last=(int)((long)local.Length*(chunk+1)/chunks);
                        for(int i=first;i<last;i++)
                        {
                            if(hasPull&&!firstCandidate&&!affected[i])continue;
                            var candidate=positions[i];
                            if(moved!=null){var old=before[i];if(!(moved[i]=candidate.X!=old.X||candidate.Y!=old.Y||candidate.Z!=old.Z))continue;}
                            if(hasPull&&affected[i])candidate=candidate+Point(pullWorld[i]*pullScale);
                            local[i]=part.protect[i]?part.local[i]:worldToLocal.MultiplyPoint3x4(Vector(candidate));
                            world[i]=localToWorld.MultiplyPoint3x4(local[i]);
                            bool pointValid=float.IsFinite(world[i].x)&&float.IsFinite(world[i].y)&&float.IsFinite(world[i].z)&&Vector3.Distance(world[i],part.restWorld[i])<=maximum+tolerance;
                            if(!pointValid){chunkValid=false;if(hasPull&&!affected[i])fixedValid=false;}
                        }
                        validChunks[chunk]=chunkValid;fixedChunks[chunk]=fixedValid;
                    }
                    if(chunks==1)ValidateVertices(0);else System.Threading.Tasks.Parallel.For(0,chunks,ValidateVertices);
                    for(int chunk=0;chunk<chunks;chunk++){valid&=validChunks[chunk];fixedVerticesValid&=fixedChunks[chunk];}
                    if(hasPull&&!fixedVerticesValid)valid=false;
                    if(hasPull){if(firstCandidate)fixedFacesValid=FacesValidSubsetLimited(part.triangles,world,FaceLimits(part,binSize*binSize*areaRatio),pullParallelChunks,fixedFaces);firstCandidate=false;if(valid)valid=fixedFacesValid&&FacesValidSubsetLimited(part.triangles,world,FaceLimits(part,binSize*binSize*areaRatio),pullParallelChunks,movingFaces);}
                    else if(valid)valid=FacesValidLimited(part.triangles,world,FaceLimits(part,binSize*binSize*areaRatio),pullParallelChunks,moved);
                    return valid;
                }
                bool valid=ChooseValidatedScale(hasPull,ValidateScale,out float pullScale);
                if(profile)guardTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-guardStart;
                if(!valid)throw new InvalidOperationException("Skin composed upload violated displacement or face guard.");
                if(!hasPull){nextValid.Add(part,(positions,localToWorld));if(moved!=null&&CompareReuseForTest)CompareWithFull(part,positions,local,world);}
                if(hasPull)nextPullScales[part]=pullScale;accepted.Add(local);
            }
            if(pullLinked!=null&&pullLinked.Count>1)
            {
                float sharedScale=1;foreach(var linked in pullLinked.Keys)sharedScale=Mathf.Min(sharedScale,nextPullScales[linked]);
                // Every linked part is recomposed at one shared scale. The guards are not monotone in scale (ChooseValidatedScale bisects),
                // so the minimum of the per-part scales can still fold a face on another part (golden V59 skin, sutured pull, 2026-12-12).
                // Halve the shared scale until all parts pass; scale 0 is the pull-free basis. Only a failing basis rejects the frame.
                bool ComposeLinked(float scale)
                {
                    foreach(var entry in pullLinked)
                    {
                        var part=entry.Key;var local=accepted[parts.IndexOf(part)];var world=Scratch(ref part.scratchWorld,local.Length);var basis=linkedBases[part];
                        for(int i=0;i<local.Length;i++){var candidate=basis[i];if(!part.protect[i]&&!entry.Value[i].Equals(Vector3.zero))candidate=candidate+Point(part.filter.transform.TransformVector(entry.Value[i])*scale);local[i]=part.protect[i]?part.local[i]:part.filter.transform.InverseTransformPoint(Vector(candidate));world[i]=part.filter.transform.TransformPoint(local[i]);if(!float.IsFinite(world[i].x)||!float.IsFinite(world[i].y)||!float.IsFinite(world[i].z)||Vector3.Distance(world[i],part.restWorld[i])>maximum+tolerance)return false;}
                        if(!FacesValidLimited(part.triangles,world,FaceLimits(part,binSize*binSize*areaRatio),pullParallelChunks))return false;
                    }
                    return true;
                }
                bool linkedValid=false;
                for(int attempt=0;attempt<12&&!linkedValid;attempt++){linkedValid=ComposeLinked(sharedScale);if(!linkedValid)sharedScale=attempt==10?0:sharedScale*0.5f;}
                if(!linkedValid)throw new InvalidOperationException("Linked skin face guard failed");
                foreach(var linked in pullLinked.Keys)nextPullScales[linked]=sharedScale;
            }
            if(preflight!=null){var candidate=new Dictionary<MeshFilter,Vector3[]>();for(int i=0;i<parts.Count;i++)candidate.Add(parts[i].filter,accepted[i]);preflight(candidate);}
            if(!commit)return;
            // All parts validate first; a rejected frame cannot partially mutate the visible patient.
            long uploadStart=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
            int nearIndex=-1;if(nearPart!=null)for(int p=0;p<parts.Count;p++)if(parts[p]==nearPart?!modified[p]:modified[p]||!parts[p].atRest){nearIndex=-1;break;}else if(parts[p]==nearPart)nearIndex=p;
            var near=nearIndex<0?null:NearNormals(nearIndex,accepted[nearIndex]);bool useNear=near!=null&&!CompareReuseForTest;
            var activeSeam=welded==null||useNear?null:SeamScratch(ref seamActive);bool hasActiveSeam=false;var normalNeighbors=new HashSet<int>();if(activeSeam!=null){for(int p=0;p<parts.Count;p++)if(modified[p])foreach(int v in welded.seamVertices[p]){activeSeam[welded.map[p][v]]=true;hasActiveSeam=true;}for(int p=0;p<parts.Count;p++)if(!modified[p])foreach(int v in welded.seamVertices[p])if(activeSeam[welded.map[p][v]]){normalNeighbors.Add(p);break;}}
            var touched=new List<int>();var normalSmoothed=new HashSet<Part>();var weldedNormalFlags=new Dictionary<Part,bool[]>();var nextVertices=new Dictionary<int,Vector3[]>();var nextNormals=new Dictionary<int,Vector3[]>();var nextBounds=new Dictionary<int,Bounds>();
            try
            {
                for(int i=0;i<parts.Count;i++)
                {
                    var part=parts[i];if(!modified[i]&&part.atRest&&!normalNeighbors.Contains(i))continue;touched.Add(i);part.clone.vertices=accepted[i];UploadFailureForTest?.Invoke(i);
                    if(!modified[i])part.clone.normals=part.normals;else if(!useNear)part.clone.RecalculateNormals();var readback=ReadVertices(part);
                    var uploaded=accepted[i];int invalidReadback=0;
                    void VerifyUpload(int first,int last){for(int v=first;v<last;v++)if(!readback[v].Equals(uploaded[v])){System.Threading.Interlocked.Exchange(ref invalidReadback,1);return;}}
                    if(pullParallelChunks==1)VerifyUpload(0,uploaded.Length);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>VerifyUpload((int)((long)uploaded.Length*chunk/pullParallelChunks),(int)((long)uploaded.Length*(chunk+1)/pullParallelChunks)));
                    if(invalidReadback!=0)throw new InvalidOperationException("Skin uploaded vertex readback differs.");
                    if(useNear){part.clone.normals=near;UploadFailureForTest?.Invoke(parts.Count*2+i);if(nearFlagged){weldedNormalFlags.Add(part,nearFlags);normalSmoothed.Add(part);}}
                    nextVertices.Add(i,readback);
                    if(useNear){nextNormals.Add(i,near);nearNormals=part.spareNormals;part.spareNormals=null;} // the uploaded array is kept; a self-test reads it back
                    else nextNormals.Add(i,part.spareNormals=ReadNormals(part,part.spareNormals));
                    nextBounds.Add(i,part.clone.bounds);
                }
                var processed=new HashSet<Part>();
                foreach(int index in touched)
                {
                    var part=parts[index];if(processed.Contains(part)||!modified[index])continue;
                    var group=new List<int>();foreach(var member in matchingParts[part]){int memberIndex=parts.IndexOf(member);if(touched.Contains(memberIndex)&&modified[memberIndex]&&member.filter.transform.localToWorldMatrix.Equals(part.filter.transform.localToWorldMatrix))group.Add(memberIndex);}
                    if(group.Count<2)continue;
                    var vertices=nextVertices[index];bool same=true;foreach(int memberIndex in group){var other=nextVertices[memberIndex];for(int i=0;i<vertices.Length;i++)if(!vertices[i].Equals(other[i])){same=false;break;}if(!same)break;}if(!same)continue;
                    int matchingCount=0;foreach(var member in matchingParts[part])if(member.restFrame.Equals(part.restFrame))matchingCount++;if(group.Count!=matchingCount)continue;
                    var seam=sharedVertices[part];var sums=new Vector3[vertices.Length];
                    foreach(int memberIndex in group)
                    {
                        var member=parts[memberIndex];processed.Add(member);
                        foreach(int i in seamFaces[member]){int a=member.triangles[i],b=member.triangles[i+1],c=member.triangles[i+2];var face=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);sums[a]+=face;sums[b]+=face;sums[c]+=face;}
                    }
                    foreach(int i in seam)if(!float.IsFinite(sums[i].sqrMagnitude)||sums[i].sqrMagnitude==0)throw new InvalidOperationException("Shared skin normals cancel or are nonfinite");else sums[i]=sums[i].normalized;
                    foreach(int memberIndex in group)
                    {
                        var normals=nextNormals[memberIndex];foreach(int i in seam)normals[i]=sums[i];normalSmoothed.Add(parts[memberIndex]);
                        parts[memberIndex].clone.normals=normals;UploadFailureForTest?.Invoke(parts.Count+memberIndex);nextNormals[memberIndex]=parts[memberIndex].spareNormals=ReadNormals(parts[memberIndex],normals);
                    }
                }
                if(welded!=null&&hasActiveSeam)
                {
                    int seamCount=welded.vertices.Length;var blocked=SeamScratch(ref seamBlocked);var sums=SeamScratch(ref seamSums);var sumValid=SeamScratch(ref seamSumValid);
                    var touchedMask=new bool[parts.Count];foreach(int p in touched)touchedMask[p]=true;
                    void CheckSeam(int first,int last){for(int id=first;id<last;id++){int start=welded.seamOffsets[id],end=welded.seamOffsets[id+1];if(!activeSeam[id]){blocked[id]=end>start;continue;}bool seen=false;var previous=Vector3.zero;for(int k=start;k<end;k++){int p=welded.seamParts[k],v=welded.seamVertex[k];if(!touchedMask[p]){blocked[id]=true;continue;}var position=parts[p].restFrame.MultiplyPoint3x4(nextVertices[p][v]);if(seen&&Vector3.Distance(position,previous)>tolerance)blocked[id]=true;else{previous=position;seen=true;}}}}
                    if(pullParallelChunks==1)CheckSeam(0,seamCount);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>CheckSeam((int)((long)seamCount*chunk/pullParallelChunks),(int)((long)seamCount*(chunk+1)/pullParallelChunks)));
                    var faceNormals=new Vector3[parts.Count][];
                    foreach(int p in touched)
                    {
                        var part=parts[p];var points=nextVertices[p];var frame=part.restFrame;var selected=welded.seamFaces[p];if(part.seamFaceNormals==null||part.seamFaceNormals.Length!=selected.Length)part.seamFaceNormals=new Vector3[selected.Length];var normals=part.seamFaceNormals;faceNormals[p]=normals;
                        var used=welded.seamFaceVertices[p];if(part.seamTransformed==null||part.seamTransformed.Length!=points.Length)part.seamTransformed=new Vector3[points.Length];var transformed=part.seamTransformed;
                        void TransformPositions(int first,int last){for(int k=first;k<last;k++){int i=used[k];transformed[i]=frame.MultiplyPoint3x4(points[i]);}}
                        if(pullParallelChunks==1)TransformPositions(0,used.Length);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>TransformPositions((int)((long)used.Length*chunk/pullParallelChunks),(int)((long)used.Length*(chunk+1)/pullParallelChunks)));
                        void Compute(int first,int last){for(int k=first;k<last;k++){int i=selected[k],a=part.triangles[i],b=part.triangles[i+1],c=part.triangles[i+2];normals[k]=Vector3.Cross(transformed[b]-transformed[a],transformed[c]-transformed[a]);}}
                        if(pullParallelChunks==1)Compute(0,selected.Length);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>Compute((int)((long)selected.Length*chunk/pullParallelChunks),(int)((long)selected.Length*(chunk+1)/pullParallelChunks)));
                    }
                    void Accumulate(int first,int last){for(int id=first;id<last;id++){if(welded.seamOffsets[id]==welded.seamOffsets[id+1]||blocked[id])continue;var sum=Vector3.zero;bool any=false;for(int k=welded.normalOffsets[id];k<welded.normalOffsets[id+1];k++){var normals=faceNormals[welded.normalParts[k]];if(normals==null)continue;sum+=normals[welded.normalFaces[k]];any=true;}sums[id]=sum;sumValid[id]=any;}}
                    if(pullParallelChunks==1)Accumulate(0,seamCount);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>Accumulate((int)((long)seamCount*chunk/pullParallelChunks),(int)((long)seamCount*(chunk+1)/pullParallelChunks)));
                    int invalidWorld=0;
                    void Normalize(int first,int last){for(int id=first;id<last;id++){if(welded.seamOffsets[id+1]-welded.seamOffsets[id]<2||blocked[id]||!sumValid[id])continue;var sum=sums[id];if(!float.IsFinite(sum.sqrMagnitude)||sum.sqrMagnitude==0){System.Threading.Interlocked.Exchange(ref invalidWorld,1);continue;}sums[id]=sum/Mathf.Sqrt(sum.sqrMagnitude);}}
                    if(pullParallelChunks==1)Normalize(0,seamCount);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>Normalize((int)((long)seamCount*chunk/pullParallelChunks),(int)((long)seamCount*(chunk+1)/pullParallelChunks)));
                    if(invalidWorld!=0)throw new InvalidOperationException("Welded skin normals cancel or are nonfinite");
                    foreach(int p in touched)
                    {
                        var part=parts[p];var normals=nextNormals[p];var vertices=welded.seamVertices[p];var flags=new bool[vertices.Length];var normalFrame=part.restFrame.transpose;int invalidLocal=0;
                        void Transform(int first,int last){for(int k=first;k<last;k++){int v=vertices[k],id=welded.map[p][v];if(welded.seamOffsets[id+1]-welded.seamOffsets[id]<2||blocked[id]||!sumValid[id])continue;var local=normalFrame.MultiplyVector(sums[id]);if(!float.IsFinite(local.sqrMagnitude)||local.sqrMagnitude==0){System.Threading.Interlocked.Exchange(ref invalidLocal,1);continue;}normals[v]=local/Mathf.Sqrt(local.sqrMagnitude);flags[k]=true;}}
                        if(pullParallelChunks==1)Transform(0,vertices.Length);else System.Threading.Tasks.Parallel.For(0,pullParallelChunks,chunk=>Transform((int)((long)vertices.Length*chunk/pullParallelChunks),(int)((long)vertices.Length*(chunk+1)/pullParallelChunks)));
                        if(invalidLocal!=0)throw new InvalidOperationException("Invalid welded skin normal");bool anySelected=false;for(int k=0;k<flags.Length;k++)if(flags[k]){anySelected=true;break;}if(anySelected){weldedNormalFlags.Add(part,flags);part.clone.normals=normals;UploadFailureForTest?.Invoke(parts.Count*2+p);nextNormals[p]=part.spareNormals=ReadNormals(part,normals);normalSmoothed.Add(part);}
                    }
                }
                if(!useNear)foreach(int p in touched)
                {
                    var part=parts[p];var normals=nextNormals[p];var adds=FileNormalAdds(p);if(ReferenceEquals(normals,part.normals))throw new InvalidOperationException("The skin's file normals would be overwritten");
                    if(modified[p])Chunks(normals.Length,(first,last)=>{for(int v=first;v<last;v++)normals[v]=WithFileNormal(normals[v],adds[v]);});
                    else if(weldedNormalFlags.TryGetValue(part,out var smoothed)){var seam=welded.seamVertices[p];for(int k=0;k<seam.Length;k++)if(smoothed[k])normals[seam[k]]=WithFileNormal(normals[seam[k]],adds[seam[k]]);}
                    else continue;
                    part.clone.normals=normals;nextNormals[p]=part.spareNormals=ReadNormals(part,normals);
                }
            }
            catch(Exception uploadError)
            {
                nearPart=null;var failures=new List<Exception>();foreach(int i in touched)try{var part=parts[i];part.clone.vertices=part.readback;part.clone.normals=part.readbackNormals;part.clone.bounds=part.readbackBounds;}catch(Exception restoreError){failures.Add(restoreError);}
                if(failures.Count>0){failures.Insert(0,uploadError);throw new AggregateException("Skin upload failed and mesh restoration could not be completed",failures);}
                throw;
            }
            if(near!=null&&!useNear){var part=parts[nearIndex];if(!near.AsSpan().SequenceEqual(nextNormals[nearIndex])||nearFlagged!=weldedNormalFlags.TryGetValue(part,out var full)||nearFlagged&&!nearFlags.AsSpan().SequenceEqual(full))throw new InvalidOperationException("Skin normals near the moved points differ from normals of the whole skin");part.clone.normals=near;if(!near.AsSpan().SequenceEqual(ReadNormals(part,null)))throw new InvalidOperationException("Skin normals change in the upload");NearComparedForTest++;}
            ProjectionMoved=near!=null&&projectionDirty.Count==0?nearFound:null;if(ProjectionMoved!=null)ProjectionMoved.vertices=nextVertices[nearIndex];
            nearPart=touched.Count==1&&modified[touched[0]]&&welded!=null?parts[touched[0]]:null;
            if(nearPart!=null&&pointFacesOf!=nearPart){pointFacesOf=nearPart;var map=welded.map[touched[0]];var triangles=nearPart.triangles;int points=welded.vertices.Length;pointFaces=System.Threading.Tasks.Task.Run(()=>PointFaces(map,triangles,points));}
            lastUploadCount=touched.Count;foreach(int i in touched){var part=parts[i];var oldVertices=part.readback;var oldNormals=part.readbackNormals;part.readback=nextVertices[i];part.readbackNormals=nextNormals[i];part.spareReadback=oldVertices;part.spareNormals=ReferenceEquals(oldNormals,part.normals)?null:oldNormals;part.readbackBounds=nextBounds[i];part.atRest=!modified[i]&&!normalSmoothed.Contains(part);part.sharedNormals=normalSmoothed.Contains(part);part.weldedNormalFlags=weldedNormalFlags.TryGetValue(part,out var selected)?selected:null;projectionDirty.Add(part.filter);}
            foreach(var item in lastValid)if(item.Value.positions!=item.Key.rest&&(!nextValid.TryGetValue(item.Key,out var nextKept)||nextKept.positions!=item.Value.positions))item.Key.spareRest=item.Value.positions;
            keptResults=nextValid;acceptedRevision++;committedDrivers=motion==null&&pull==null&&pullCarry==null&&pullLinked==null?new List<Driver>(drivers).ToArray():null;committedRevision=acceptedRevision;if(pull!=null){pullAcceptedScales.Clear();foreach(var item in nextPullScales)pullAcceptedScales.Add(item.Key,item.Value);}
            if(auditEnabled&&pull!=null)
            {
                using(var stream=new System.IO.MemoryStream())using(var writer=new System.IO.BinaryWriter(stream))
                {
                    foreach(var vertices in accepted){writer.Write(vertices.Length);foreach(var point in vertices){writer.Write(point.x);writer.Write(point.y);writer.Write(point.z);}}
                    using(var sha=System.Security.Cryptography.SHA256.Create())Debug.Log("DCL_SKIN_MESH_AUDIT "+BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-","").ToLowerInvariant());
                }
            }
            if(profile){long end=System.Diagnostics.Stopwatch.GetTimestamp();Debug.Log("DCL_SKIN_BRIDGE_PROFILE totalMs="+((end-started)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" guardMs="+(guardTicks*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" uploadMs="+((end-uploadStart)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" attempts="+guardAttempts+" vertices="+pullPart.local.Length+" triangles="+pullPart.triangles.Length/3);}
        }
        // Very small source faces must keep orientation and at least half their original doubled area.
        // Parts sharing this part's frame form one field topology; the field belongs to the first of them.
        bool FieldGroup(Part part,MeshFilter filter,out Part owner,out int triangleOffset,out int totalIndices,out int memberCount)
        {
            owner=null;bool found=false;triangleOffset=totalIndices=memberCount=0;
            foreach(var member in matchingParts[part]){if(!member.filter.transform.localToWorldMatrix.Equals(part.filter.transform.localToWorldMatrix))continue;if(owner==null)owner=member;if(member.filter==filter){found=true;triangleOffset=totalIndices/3;}totalIndices+=member.triangles.Length;memberCount++;}
            return found;
        }
        int[] FieldTopology(Part part,int totalIndices)
        {
            var topology=new int[totalIndices];int next=0;
            foreach(var member in matchingParts[part]){if(!member.filter.transform.localToWorldMatrix.Equals(part.filter.transform.localToWorldMatrix))continue;Array.Copy(member.triangles,0,topology,next,member.triangles.Length);next+=member.triangles.Length;}
            return topology;
        }
        sealed class FieldJob
        {
            public readonly Part part;public readonly int[] topology;public readonly int triangleOffset,memberCount,revision;public readonly Attachment attachment;public readonly Vector3 offset;public readonly float radius;public readonly string id;
            public FieldJob(Part part,int[] topology,int triangleOffset,int memberCount,Attachment attachment,Vector3 offset,float radius,string id,int revision){this.part=part;this.topology=topology;this.triangleOffset=triangleOffset;this.memberCount=memberCount;this.attachment=attachment;this.offset=offset;this.radius=radius;this.id=id;this.revision=revision;}
        }
        // Pure C# over read-only rest data, so it may run on a worker thread; each thread passes its own topology cache.
        ((int index,Point3 delta)[] field,float scale) SolveField(FieldJob job,ref SutureSkinResponse.ReusableTopology cache)
        {
            var part=job.part;var topology=job.topology;var offset=job.offset;var a=job.attachment;float radius=job.radius;
            var anchor=new SurfaceAnchor(part.binding,job.triangleOffset+a.Anchor.Triangle,a.Anchor.Barycentric);
            var protect=(bool[])part.protect.Clone();
            // A shader cut retains hidden midline triangles. Keep each pull on its own edge.
            if(offset.x!=0)for(int i=0;i<protect.Length;i++)protect[i]|=offset.x>0?part.rest[i].X>=0:part.rest[i].X<=0;
            var taper=new double[part.rest.Length];double[] weights=offset.x==0?null:new double[part.rest.Length];
            for(int i=0;i<taper.Length;i++)taper[i]=offset.x==0?1:Math.Abs(part.rest[i].X)/Math.Max(Math.Abs(part.rest[i].X),Math.Abs(offset.x)/approximation);
            if(weights!=null)
            {
                double width=Math.Abs(offset.x)/approximation;
                for(int i=0;i<weights.Length;i++)weights[i]=Cubic(1-Math.Abs(part.rest[i].Z-a.Rest.z)/radius)*Cubic(1-Math.Max(0,Math.Abs(part.rest[i].X)-width)/(lateralRadius-width));
            }
            // Expand graph reach only to cover the registered analytic support; disconnected/protected sheets stay excluded.
            var limits=new Limits(part.rest.Length,topology.Length/3,maxPulls,part.rest.Length,maximum,binSize*binSize*areaRatio,tolerance/binSize,true);
            Response response=null;float safeScale=1;
            for(int attempt=0;attempt<18;attempt++)
            {
                var pull=new Pull(job.id,anchor,anchor,Point(offset*safeScale),new Point3(0,0,0),weights==null?radius:lateralRadius+radius,1);
                try{if(CacheEligible(part.rest.Length,topology.Length/3))response=SutureSkinResponse.EvaluateCached(part.binding,part.rest,topology,protect,Array.Empty<Pull>(),new[]{pull},limits,taper,weights,ref cache);else{cache=null;response=SutureSkinResponse.Evaluate(part.binding,part.rest,topology,protect,Array.Empty<Pull>(),new[]{pull},limits,taper,weights);}break;}
                catch(SkinResponseLimitException e)
                {
                    if(job.memberCount<2||attempt==17)throw new InvalidOperationException("Skin part="+part.binding+" driver="+job.id+" anchor="+a.Anchor.Triangle+" bary="+a.Anchor.Barycentric+" desired="+offset+" upload=false acceptedRevision="+job.revision,e);
                    safeScale=attempt==16?0:safeScale*0.5f;
                }
                catch(ArgumentException e){throw new InvalidOperationException("Skin part="+part.binding+" driver="+job.id+" anchor="+a.Anchor.Triangle+" bary="+a.Anchor.Barycentric+" desired="+offset+" upload=false acceptedRevision="+job.revision,e);}
            }
            if(safeScale==0)throw new InvalidOperationException("No nonzero safe shared skin response for "+job.id);
            var moved=new List<(int,Point3)>();
            for(int i=0;i<part.rest.Length;i++){var delta=response.DisplacementsMetres[i];if(delta.X!=0||delta.Y!=0||delta.Z!=0)moved.Add((i,delta));}
            return (moved.ToArray(),safeScale);
        }
        // Background prewarm: once a stitch's entry and exit are bound, its skin fields are solved off the main thread so the
        // release that first applies them reuses the result instead of stalling the frame. One solve at a time, one topology cache.
        // The stitches after the next one are solved last: "next stage" ties them all at once. They wait behind whatever is needed first,
        // also when that is queued after them, and what has not begun can be dropped.
        internal sealed class SolveQueue
        {
            readonly List<(System.Threading.Tasks.Task task,bool later)> waiting=new List<(System.Threading.Tasks.Task task,bool later)>();System.Threading.Tasks.Task chain=System.Threading.Tasks.Task.CompletedTask;
            internal void Add(System.Threading.Tasks.Task task,bool later){lock(waiting)Insert(task,later);Go();}
            void Go(){lock(waiting)chain=chain.ContinueWith(_=>RunFirst(),System.Threading.Tasks.TaskScheduler.Default);}
            void Insert(System.Threading.Tasks.Task task,bool later){int at=later?-1:waiting.FindIndex(w=>w.later);waiting.Insert(at<0?waiting.Count:at,(task,later));}
            internal void NeedSoon(System.Threading.Tasks.Task task){lock(waiting){int at=waiting.FindIndex(w=>w.task==task);if(at<0||!waiting[at].later)return;waiting.RemoveAt(at);Insert(task,false);}Go();}
            // True when the solve had not begun; it will not run then.
            internal bool Withdraw(System.Threading.Tasks.Task task){lock(waiting){int at=waiting.FindIndex(w=>w.task==task);if(at<0)return false;waiting.RemoveAt(at);return true;}}
            internal int Waiting{get{lock(waiting)return waiting.Count;}}
            // While held no later solve begins: one running beside the moving skin made its frames up to 5 ms longer. Each movement holds them anew
            // and nobody has to release them: a drag may end in many ways, and a queue that stays held would leave every solve to the next stage.
            readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();long heldUntil;
            internal void HoldLater(int ms){lock(waiting)heldUntil=clock.ElapsedMilliseconds+ms;}
            internal bool Held{get{lock(waiting)return clock.ElapsedMilliseconds<heldUntil;}}
            void RunFirst(){System.Threading.Tasks.Task task;lock(waiting){if(waiting.Count==0)return;long rest=heldUntil-clock.ElapsedMilliseconds;if(rest>0&&waiting[0].later){System.Threading.Tasks.Task.Delay((int)rest).ContinueWith(_=>Go(),System.Threading.Tasks.TaskScheduler.Default);return;}task=waiting[0].task;waiting.RemoveAt(0);}task.RunSynchronously(System.Threading.Tasks.TaskScheduler.Default);}
            // Test: a later solve lets every sooner one pass, one needed soon moves up, a withdrawn one never runs, a held one begins by itself when the hold ends.
            internal static void CheckForTest()
            {
                var queue=new SolveQueue();var ran=new List<string>();using var begun=new System.Threading.ManualResetEventSlim();using var go=new System.Threading.ManualResetEventSlim();
                System.Threading.Tasks.Task Named(string name)=>new System.Threading.Tasks.Task(()=>{lock(ran)ran.Add(name);if(name=="running"){begun.Set();go.Wait();}});
                var first=Named("running");queue.Add(first,false);if(!begun.Wait(10000))throw new Exception("The solve queue does not start");
                var third=Named("third");var fourth=Named("fourth");var gone=Named("withdrawn");queue.Add(third,true);queue.Add(fourth,true);queue.Add(gone,true);queue.Add(Named("contact"),false);queue.NeedSoon(fourth);
                bool withdrawn=queue.Withdraw(gone),late=queue.Withdraw(first);go.Set();if(!queue.chain.Wait(10000)||!withdrawn||late||string.Join(",",ran)!="running,contact,fourth,third")throw new Exception("Skin fields are solved in the wrong order: "+string.Join(",",ran));
                ran.Clear();queue.HoldLater(400);queue.Add(Named("later"),true);queue.Add(Named("sooner"),false);if(!queue.chain.Wait(10000)||string.Join(",",ran)!="sooner")throw new Exception("A held skin field is solved: "+string.Join(",",ran));
                for(int i=0;i<500&&queue.Waiting>0;i++)System.Threading.Thread.Sleep(10);System.Threading.Thread.Sleep(20);lock(ran)if(string.Join(",",ran)!="sooner,later")throw new Exception("A held skin field is never solved: "+string.Join(",",ran));
                // The next stage asks for a held one: it can be withdrawn, and solved at once, or moved up.
                ran.Clear();queue.HoldLater(60000);var held=Named("held");var needed=Named("needed");queue.Add(held,true);queue.Add(needed,true);if(!queue.chain.Wait(10000)||!queue.Withdraw(held))throw new Exception("A held skin field cannot be withdrawn");
                queue.NeedSoon(needed);if(!needed.Wait(10000)||string.Join(",",ran)!="needed")throw new Exception("A needed skin field stays held: "+string.Join(",",ran));
            }
        }
        readonly SolveQueue solves=new SolveQueue();
        internal void HoldLaterSolves()=>solves.HoldLater(250);
        // Leaving the stage or starting over: solves that have not begun are given up. One that runs ends, and its field is kept: it depends only on
        // its key, so it is the one a new attempt would solve.
        internal void DropWaitingSolves()
        {
            foreach(var item in pendingFields.Where(p=>solves.Withdraw(p.Value)).ToArray())pendingFields.Remove(item.Key);
            foreach(var item in pendingWelded.Where(p=>solves.Withdraw(p.Value)).ToArray())pendingWelded.Remove(item.Key);
            foreach(var item in pendingWelded)if(!item.Value.IsCompleted)leftRunning.Add(item.Value);
        }
        readonly Dictionary<(Part,(SurfaceAnchor,Vector3,float)),System.Threading.Tasks.Task<((int index,Point3 delta)[] field,float scale)>> pendingFields=new Dictionary<(Part,(SurfaceAnchor,Vector3,float)),System.Threading.Tasks.Task<((int index,Point3 delta)[] field,float scale)>>();
        readonly Dictionary<(SurfaceAnchor,Vector3,float),System.Threading.Tasks.Task<WeldedMove>> pendingWelded=new Dictionary<(SurfaceAnchor,Vector3,float),System.Threading.Tasks.Task<WeldedMove>>(); // one field over all welded parts
        SutureSkinResponse.ReusableTopology backgroundTopology;
        internal int PendingFieldCount=>pendingFields.Count+pendingWelded.Count;
        // -surgeryNoSkinPrewarm: solve every field on release, as before, for side-by-side timing.
        static readonly bool prewarmDisabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSkinPrewarm")>=0;
        public void Prewarm(IReadOnlyList<Driver> drivers,bool later=false)
        {
            if(prewarmDisabled||!FramesValid())return;
            foreach(var part in parts)foreach(var d in drivers){Queue(part,d,d.Entry,d.EntryOffset,"/entry");Queue(part,d,d.Exit,d.ExitOffset,"/exit");}
            void Queue(Part part,Driver d,Attachment a,Vector3 offset,string suffix)
            {
                if(offset==Vector3.zero)return;
                if(WeldedConnected(part,a.Filter))
                {
                    var shared=(a.Anchor,offset,d.Radius);if(weldedFields.ContainsKey(shared))return;if(pendingWelded.TryGetValue(shared,out var known)){if(!later)solves.NeedSoon(known);return;}float radius=d.Radius;int anchorPart=WeldedPart(a);
                    var solving=new System.Threading.Tasks.Task<WeldedMove>(()=>{SolvingForTest?.Invoke(offset);return disposed?null:MovedOnly(SolveWelded(anchorPart,a,offset,radius));});pendingWelded.Add(shared,solving);solves.Add(solving,later);return;
                }
                if(!FieldGroup(part,a.Filter,out var owner,out int triangleOffset,out int totalIndices,out int memberCount))return;
                var key=(a.Anchor,offset,d.Radius);if(owner.fields.ContainsKey(key))return;if(pendingFields.TryGetValue((owner,key),out var queued)){if(!later)solves.NeedSoon(queued);return;}
                var job=new FieldJob(part,FieldTopology(part,totalIndices),triangleOffset,memberCount,a,offset,d.Radius,d.Id+suffix,acceptedRevision);
                var task=new System.Threading.Tasks.Task<((int index,Point3 delta)[] field,float scale)>(()=>disposed?default:SolveField(job,ref backgroundTopology));
                pendingFields.Add((owner,key),task);solves.Add(task,later);
            }
        }
        // Rest normals never change, so each face's minimum-area limit is computed once per part (same expression as the former per-call value).
        // Test: the result that reuses unmoved vertices equals one computed at every vertex, and every face of it is valid.
        internal static bool CompareReuseForTest;internal static int ReusesComparedForTest;
        // Test: a face that a single moved vertex folds is refused, one that nothing moved is not tested again.
        internal static void CheckMovedFacesForTest()
        {
            var faces=new[]{0,1,2};var rest=new[]{Vector3.down};var limits=(rest,Limits(rest,0.1f));var folded=new[]{new Vector3(2,0,2),Vector3.right,Vector3.forward};
            foreach(var turn in new[]{new[]{0,1,2},new[]{2,0,1},new[]{1,2,0}})if(FacesValidLimited(turn,folded,limits,1,new[]{true,false,false}))throw new Exception("A fold made by one moved skin vertex is accepted");
            if(!FacesValidLimited(faces,new[]{Vector3.zero,Vector3.right,Vector3.forward},limits,1,new[]{true,false,false})||!FacesValidLimited(faces,folded,limits,1,new bool[3]))throw new Exception("The test of moved skin faces refuses what it should take");
        }
        void CompareWithFull(Part part,Point3[] positions,Vector3[] local,Vector3[] world)
        {
            var toWorld=part.filter.transform.localToWorldMatrix;var toLocal=part.filter.transform.worldToLocalMatrix;ReusesComparedForTest++;
            for(int i=0;i<local.Length;i++){var l=part.protect[i]?part.local[i]:toLocal.MultiplyPoint3x4(Vector(positions[i]));if(!l.Equals(local[i])||!toWorld.MultiplyPoint3x4(l).Equals(world[i])||!(Vector3.Distance(world[i],part.restWorld[i])<=maximum+tolerance))throw new InvalidOperationException("Reused skin vertex differs from a full update: "+i);}
            if(!FacesValidLimited(part.triangles,world,FaceLimits(part,binSize*binSize*areaRatio),pullParallelChunks))throw new InvalidOperationException("Reused skin faces are not valid");
        }
        static (Vector3[] normals,float[] limits) FaceLimits(Part part,float minArea)
        {
            if(part.faceLimits==null||!part.faceLimitArea.Equals(minArea)){part.faceLimits=Limits(part.restFaceNormals,minArea);part.faceLimitArea=minArea;}
            return (part.restFaceNormals,part.faceLimits);
        }
        static float[] Limits(Vector3[] normals,float minArea){var limits=new float[normals.Length];for(int face=0;face<normals.Length;face++)limits[face]=normals[face].magnitude<=minArea?normals[face].magnitude*.5f:minArea;return limits;}
        static bool FacesValidSubset(int[] triangles,Vector3[] world,Vector3[] originalNormals,float minArea,int chunks,List<int> faces)=>FacesValidSubsetLimited(triangles,world,(originalNormals,Limits(originalNormals,minArea)),chunks,faces);
        static bool FacesValid(int[] triangles,Vector3[] world,Vector3[] originalNormals,float minArea,int chunks)=>FacesValidLimited(triangles,world,(originalNormals,Limits(originalNormals,minArea)),chunks);
        static bool FacesValidSubsetLimited(int[] triangles,Vector3[] world,(Vector3[] normals,float[] limits) rest,int chunks,List<int> faces)
        {
            var originalNormals=rest.normals;var limits=rest.limits;
            bool Check(int first,int last){for(int index=first;index<last;index++){int face=faces[index],i=face*3,a=triangles[i],b=triangles[i+1],c=triangles[i+2];var next=Vector3.Cross(world[b]-world[a],world[c]-world[a]);if(Vector3.Dot(originalNormals[face],next)<=0||next.magnitude<=limits[face])return false;}return true;}
            if(chunks==1)return Check(0,faces.Count);var valid=new bool[chunks];System.Threading.Tasks.Parallel.For(0,chunks,chunk=>valid[chunk]=Check((int)((long)faces.Count*chunk/chunks),(int)((long)faces.Count*(chunk+1)/chunks)));foreach(bool value in valid)if(!value)return false;return true;
        }
        static bool FacesValidLimited(int[] triangles,Vector3[] world,(Vector3[] normals,float[] limits) rest,int chunks,bool[] moved=null)
        {
            var originalNormals=rest.normals;var limits=rest.limits;
            bool Check(int first,int last){for(int face=first;face<last;face++){int i=face*3,a=triangles[i],b=triangles[i+1],c=triangles[i+2];if(moved!=null&&!moved[a]&&!moved[b]&&!moved[c])continue;var next=Vector3.Cross(world[b]-world[a],world[c]-world[a]);if(Vector3.Dot(originalNormals[face],next)<=0||next.magnitude<=limits[face])return false;}return true;}
            int count=triangles.Length/3;if(chunks==1)return Check(0,count);var valid=new bool[chunks];System.Threading.Tasks.Parallel.For(0,chunks,chunk=>valid[chunk]=Check((int)((long)count*chunk/chunks),(int)((long)count*(chunk+1)/chunks)));foreach(var value in valid)if(!value)return false;return true;
        }
        public int AcceptedRevision=>acceptedRevision;
        // Drivers of the last committed upload made without motion or pull. Apply composes from rest, so the same drivers in the
        // same order give the same mesh; callers may skip a recompose when this matches (stage-13 phase changes, H112).
        Driver[] committedDrivers;int committedRevision=-1;
        internal bool MatchesCommitted(IReadOnlyList<Driver> drivers)
        {
            if(committedDrivers==null||committedRevision!=acceptedRevision||pull!=null||pullCarry!=null||pullLinked!=null||drivers.Count!=committedDrivers.Length||!FramesValid())return false;
            for(int i=0;i<drivers.Count;i++){var a=drivers[i];var b=committedDrivers[i];if(a.Amount!=b.Amount||a.Radius!=b.Radius||!a.EntryOffset.Equals(b.EntryOffset)||!a.ExitOffset.Equals(b.ExitOffset)||!Same(a.Entry,b.Entry)||!Same(a.Exit,b.Exit))return false;}
            return true;
        }
        static bool Same(Attachment a,Attachment b)=>a.Filter==b.Filter&&a.Anchor.Equals(b.Anchor)&&a.Rest.Equals(b.Rest);
        internal (int uploaded,int total) UploadAudit=>(lastUploadCount,parts.Count);
        internal int LinkedPullCount=>pullLinked?.Count??0;
        // Parts with the grabbed part's exact mesh, itself included: more than one means a split CT skin whose copies must all be linked.
        internal int PullMatchingCount=>pullPart==null?0:matchingParts[pullPart].Count;
        internal bool LinkedPullVerticesMatch()
        {
            if(pullLinked==null||pullLinked.Count<2)return false;var source=pullPart.readback;
            // Only identical duplicate meshes (split CT skin) must stay bit-equal; distinct partitions meet through the welded seam instead.
            foreach(var part in pullLinked.Keys){if(part==pullPart||!matchingParts[pullPart].Contains(part))continue;if(part.readback.Length!=source.Length)return false;for(int i=0;i<source.Length;i++)if(!part.readback[i].Equals(source[i]))return false;}return true;
        }
        internal IEnumerable<MeshFilter> ProjectionDirty=>projectionDirty;
        internal void ProjectionRefreshed(){projectionDirty.Clear();ProjectionMoved=null;}
        public void Dispose()
        {disposed=true;nearPart=null;if(nearMesh!=null){if(Application.isPlaying)UnityEngine.Object.Destroy(nearMesh);else UnityEngine.Object.DestroyImmediate(nearMesh);}topologyCache=null;pendingFields.Clear();pendingWelded.Clear();foreach(var part in parts){if(part.filter!=null&&part.filter.sharedMesh==part.clone)part.filter.sharedMesh=part.original;if(Application.isPlaying)UnityEngine.Object.Destroy(part.clone);else UnityEngine.Object.DestroyImmediate(part.clone);}parts.Clear();}
    }
}
