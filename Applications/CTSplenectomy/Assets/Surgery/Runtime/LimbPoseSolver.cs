using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    // Pose preset for the V59 limbs, read from SurgeryProfile.json (pose.<name>.*). Coordinates are the V59 rest frame (metres, +z cranial, +y ventral).
    public sealed class LimbPosePreset
    {
        public sealed class Limb
        {
            public float joint,band,jointDepth,pawLift,spread,wrist,mid,midBand,midFlexion,midUpperShare;
            // Optional chord from the trunk joint to the paw (x away from the midline, y ventral, z cranial); zero keeps spread and pawLift.
            public Vector3 toward;
            public Limb Toward(Vector3 chord,float flexion,float upperShare){var l=(Limb)MemberwiseClone();l.toward=chord;l.midFlexion=flexion;l.midUpperShare=upperShare;return l;}
        }
        // Untied positions (ultrasound guide): one entry per limb in LimbPoseSolver.LimbNames order instead of fore/hind, and the mid
        // joint bends in the sagittal plane (elbow caudally, stifle cranially) instead of toward the table.
        public Limb[] limbs;public bool sagittalFlexion;
        public string name;public Limb fore,hind;public float wristBand,wristExtension,freeReach;public int sweeps;
        public Vector3 midlineHalf;public float midlineCaudal,midlineCranial,headCaudal,headHalfX,headExtension,headPivotZ,headPivotDepth,headFixedLimbWeight,neckRamp,neckContourCaudal,neckContourCranial,neckContourBin,neckContourMidlineHalfX,neckContourHalfX,neckContourFadeX,bellyCaudal,bellyCranial,bellyRamp,bellyInnerX,bellyOuterX,bellyDrop,circuitInner,circuitOuter;public Vector3 circuitAnchor;public bool ties;
        public static LimbPosePreset FromProfile(SurgeryProfile profile,string name)
        {
            float F(string id,string unit)=>profile.Get(id,unit);
            Limb L(string side)=>new Limb{joint=F($"pose.{name}.{side}.joint_geodesic","m"),band=F($"pose.{name}.{side}.joint_band","m"),jointDepth=F($"pose.{name}.{side}.joint_depth","m"),
                pawLift=F($"pose.{name}.{side}.paw_lift","m"),spread=F($"pose.{name}.{side}.spread","deg"),wrist=F($"pose.{name}.{side}.wrist_geodesic","m"),
                mid=F($"pose.{name}.{side}.mid_geodesic","m"),midBand=F($"pose.{name}.{side}.mid_band","m"),midFlexion=F($"pose.{name}.{side}.mid_flexion","deg"),midUpperShare=F($"pose.{name}.{side}.mid_upper_share","ratio")};
            return new LimbPosePreset{name=name,fore=L("fore"),hind=L("hind"),wristBand=F($"pose.{name}.wrist_band","m"),wristExtension=F($"pose.{name}.wrist_extension","ratio"),
                freeReach=F($"pose.{name}.free_reach","m"),sweeps=(int)F($"pose.{name}.relax_sweeps","count"),
                midlineHalf=new Vector3(F($"pose.{name}.fixed_midline_half_x","m"),0,0),midlineCaudal=F($"pose.{name}.fixed_midline_caudal_z","m"),midlineCranial=F($"pose.{name}.fixed_midline_cranial_z","m"),
                headCaudal=F($"pose.{name}.fixed_head_caudal_z","m"),headHalfX=F($"pose.{name}.fixed_head_half_x","m"),
                headExtension=F($"pose.{name}.head_extension","deg"),headPivotZ=F($"pose.{name}.head_pivot_z","m"),headPivotDepth=F($"pose.{name}.head_pivot_depth","m"),
                headFixedLimbWeight=F($"pose.{name}.head_fixed_limb_weight","ratio"),neckRamp=F($"pose.{name}.neck_ramp","m"),
                neckContourCaudal=F($"pose.{name}.neck_contour_caudal_z","m"),neckContourCranial=F($"pose.{name}.neck_contour_cranial_z","m"),neckContourBin=F($"pose.{name}.neck_contour_bin","m"),
                neckContourMidlineHalfX=F($"pose.{name}.neck_contour_midline_half_x","m"),neckContourHalfX=F($"pose.{name}.neck_contour_half_x","m"),neckContourFadeX=F($"pose.{name}.neck_contour_fade_x","m"),
                bellyCaudal=F($"pose.{name}.belly_round_caudal_z","m"),bellyCranial=F($"pose.{name}.belly_round_cranial_z","m"),bellyRamp=F($"pose.{name}.belly_round_ramp","m"),
                bellyInnerX=F($"pose.{name}.belly_round_inner_x","m"),bellyOuterX=F($"pose.{name}.belly_round_outer_x","m"),bellyDrop=F($"pose.{name}.belly_round_drop","ratio"),
                circuitAnchor=new Vector3(F($"pose.{name}.circuit_anchor.x","m"),F($"pose.{name}.circuit_anchor.y","m"),F($"pose.{name}.circuit_anchor.z","m")),circuitInner=F($"pose.{name}.circuit_follow_inner","m"),circuitOuter=F($"pose.{name}.circuit_follow_outer","m"),ties=F($"pose.{name}.ties","count")>0};
        }
    }
    // Two-joint rigid chain per limb (carpus/tarsus extension, then the swing about a joint inside the trunk), with a harmonic displacement
    // field between the rigid limbs and the fixed trunk so the pull spreads over the axilla, groin and flank. Synthetic, no clinical meaning.
    public static class LimbPoseSolver
    {
        public sealed class Surface { public Vector3[] points;public int[][] edges;public int[][] partIds;public int[] triangles; }
        public struct Tie { public string name;public Vector3 centre,axis;public float radius;public bool fore;public Vector3[] ring; }
        public sealed class Result { public Vector3[] moved;public Quaternion[] frame;public Tie[] ties;public LimbPosePreset preset;public Vector3 headPivot;public float headCaudal=float.PositiveInfinity,dorsum;public float[] trunk;public readonly List<string> report=new List<string>(); }
        public static readonly string[] LimbNames={"fore+x","fore-x","hind+x","hind-x"};
        static float Smooth(float x){x=Mathf.Clamp01(x);return x*x*(3-2*x);}
        // Welded surface over the source IDs: one point per source vertex, first occurrence in part order.
        public static Surface Weld(IReadOnlyList<Vector3[]> vertices,IReadOnlyList<int[]> triangles,int[][] ids)
        {
            var index=new Dictionary<int,int>();var points=new List<Vector3>();
            for(int p=0;p<vertices.Count;p++)for(int i=0;i<vertices[p].Length;i++)if(!index.ContainsKey(ids[p][i])){index.Add(ids[p][i],points.Count);points.Add(vertices[p][i]);}
            // Neighbour lists in first-insertion order, as HashSet<int> (no removals) enumerates them; plain arrays instead of a set per point (start-up stage 3).
            var near=new int[points.Count][];var count=new int[points.Count];for(int i=0;i<near.Length;i++)near[i]=new int[8];
            void Link(int a,int b){var row=near[a];int n=count[a];for(int j=0;j<n;j++)if(row[j]==b)return;if(n==row.Length){Array.Resize(ref row,2*n);near[a]=row;}row[n]=b;count[a]=n+1;}
            var partIds=new int[vertices.Count][];var welded=new List<int>();
            for(int p=0;p<vertices.Count;p++){partIds[p]=new int[ids[p].Length];for(int i=0;i<ids[p].Length;i++)partIds[p][i]=index[ids[p][i]];var t=triangles[p];for(int i=0;i<t.Length;i+=3){for(int k=0;k<3;k++){int a=partIds[p][t[i+k]],b=partIds[p][t[i+(k+1)%3]];Link(a,b);Link(b,a);welded.Add(partIds[p][t[i+k]]);}}}
            var edges=new int[points.Count][];for(int i=0;i<edges.Length;i++){edges[i]=new int[count[i]];Array.Copy(near[i],edges[i],count[i]);}
            return new Surface{points=points.ToArray(),edges=edges,partIds=partIds,triangles=welded.ToArray()};
        }
        public static float[] Geodesic(Surface s,int seed)
        {
            var d=new float[s.points.Length];for(int i=0;i<d.Length;i++)d[i]=float.PositiveInfinity;d[seed]=0;
            var heap=new SortedSet<(float,int)>{(0,seed)};
            while(heap.Count>0){var top=heap.Min;heap.Remove(top);int u=top.Item2;if(top.Item1>d[u])continue;foreach(int v in s.edges[u]){float n=d[u]+(s.points[u]-s.points[v]).magnitude;if(n<d[v]){if(!float.IsPositiveInfinity(d[v]))heap.Remove((d[v],v));d[v]=n;heap.Add((n,v));}}}
            return d;
        }
        // Start-up stage 2 (2026-12-13): the solve (about 0.8 s, 600 sweeps) is a pure function of the welded surface, the paw distance fields
        // and the preset (every field, so every pose.<name>.* profile value it was read from), so it is looked up in Resources/PoseSolveCache.bytes
        // under a key of all of them (see StartupCache); a miss solves live. The posed points feed the drape and spleen-bed keys, so a hit must
        // equal the live solve bit for bit: the payload is the raw result. -surgeryWritePoseCache <file> records.
        const string CacheAlgorithm="limb-pose-solve.1";
        static StartupCache cache;
        public static Result SolveCached(Surface s,float[][] distance,LimbPosePreset preset)
        {
            if(preset==null)return Solve(s,distance,null);
            cache??=new StartupCache("PoseSolveCache","pose","-surgeryWritePoseCache");
            string key;using(var k=new StartupCache.Key(CacheAlgorithm)){k.Add(s.points).Add(s.edges).Add(s.partIds).Add(s.triangles).Add(distance);AddFields(k,preset);key=k.Done();}
            var stored=cache.Find(key);
            if(stored!=null)
            {
                using var r=new BinaryReader(new MemoryStream(stored));
                var hit=new Result{preset=preset,moved=StartupCache.Read<Vector3>(r),frame=StartupCache.Read<Quaternion>(r),trunk=StartupCache.Read<float>(r),headPivot=StartupCache.Read<Vector3>(r)[0]};
                hit.headCaudal=r.ReadSingle();hit.dorsum=r.ReadSingle();
                hit.ties=new Tie[r.ReadInt32()];for(int i=0;i<hit.ties.Length;i++)hit.ties[i]=new Tie{name=r.ReadString(),centre=StartupCache.Read<Vector3>(r)[0],axis=StartupCache.Read<Vector3>(r)[0],radius=r.ReadSingle(),fore=r.ReadBoolean()};
                int lines=r.ReadInt32();for(int i=0;i<lines;i++)hit.report.Add(r.ReadString());
                Debug.Log("DCL_STARTUP_CACHE pose HIT");return hit;
            }
            var live=Solve(s,distance,preset);
            if(cache.Recording)
            {
                var buffer=new MemoryStream();
                using(var w=new BinaryWriter(buffer))
                {
                    StartupCache.Write(w,live.moved);StartupCache.Write(w,live.frame);StartupCache.Write(w,live.trunk);StartupCache.Write(w,new[]{live.headPivot});w.Write(live.headCaudal);w.Write(live.dorsum);
                    w.Write(live.ties.Length);foreach(var t in live.ties){w.Write(t.name);StartupCache.Write(w,new[]{t.centre});StartupCache.Write(w,new[]{t.axis});w.Write(t.radius);w.Write(t.fore);}
                    w.Write(live.report.Count);foreach(var line in live.report)w.Write(line);
                }
                cache.Store(key,buffer.ToArray());
            }
            return live;
        }
        // Every preset field by name, recursively; an unknown field type throws so a new kind of input cannot be left out of the key.
        static void AddFields(StartupCache.Key k,object o)
        {
            if(o==null){k.Add(-1);return;}
            foreach(var f in System.Linq.Enumerable.OrderBy(o.GetType().GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic),x=>x.Name,StringComparer.Ordinal))
            {
                k.Add(f.Name);var v=f.GetValue(o);
                switch(v)
                {
                    case float x:k.Add(x);break;case int x:k.Add(x);break;case bool x:k.Add(x);break;case string x:k.Add(x);break;
                    case Vector3 x:k.Add(x.x).Add(x.y).Add(x.z);break;
                    case LimbPosePreset.Limb x:AddFields(k,x);break;
                    case LimbPosePreset.Limb[] x:k.Add(x.Length);foreach(var l in x)AddFields(k,l);break;
                    case null:k.Add(-1);break;
                    default:throw new InvalidOperationException("Pose cache key: unhandled preset field "+f.Name+" ("+f.FieldType.Name+")");
                }
            }
        }
        public static Result Solve(Surface s,float[][] distance,LimbPosePreset preset)
        {
            var p=s.points;int count=p.Length;if(distance.Length!=4)throw new InvalidDataException("Four limb distance fields required");
            foreach(var d in distance)if(d.Length!=count)throw new InvalidDataException("Limb distance field does not match the surface");
            var result=new Result{moved=(Vector3[])p.Clone(),frame=new Quaternion[count]};for(int i=0;i<count;i++)result.frame[i]=Quaternion.identity;
            if(preset==null){result.ties=Array.Empty<Tie>();return result;}
            float dorsum=float.PositiveInfinity;foreach(var q in p)if(Mathf.Abs(q.z)<0.15f)dorsum=Mathf.Min(dorsum,q.y);
            var limb=new LimbPosePreset.Limb[4];var pivot=new Vector3[4];var wristPivot=new Vector3[4];var turn=new Quaternion[4];var wristTurn=new Quaternion[4];
            Vector3 Ring(Vector3[] at,float[] d,float lo,float hi){var c=Vector3.zero;int n=0;for(int i=0;i<count;i++)if(d[i]>=lo&&d[i]<hi){c+=at[i];n++;}if(n==0)throw new InvalidDataException("Empty limb ring");return c/n;}
            var limbOf=new int[count];var weight=new float[count];var wristWeight=new float[count];for(int i=0;i<count;i++)limbOf[i]=-1;
            for(int k=0;k<4;k++)
            {
                limb[k]=preset.limbs!=null?preset.limbs[k]:k<2?preset.fore:preset.hind;var l=limb[k];var d=distance[k];
                wristPivot[k]=Ring(p,d,l.wrist-0.005f,l.wrist+0.005f);
                var pawDir=Ring(p,d,0,0.03f)-wristPivot[k];var forearm=wristPivot[k]-Ring(p,d,l.wrist+0.06f,l.wrist+0.07f);
                wristTurn[k]=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(pawDir,forearm),preset.wristExtension);
            }
            for(int i=0;i<count;i++)for(int k=0;k<4;k++){var l=limb[k];float w=Smooth((l.joint+l.band-distance[k][i])/(2*l.band));if(w>weight[i]){weight[i]=w;limbOf[i]=k;}}
            for(int i=0;i<count;i++)if(limbOf[i]>=0){var l=limb[limbOf[i]];wristWeight[i]=Smooth((l.wrist+preset.wristBand-distance[limbOf[i]][i])/(2*preset.wristBand));}
            result.dorsum=dorsum;result.trunk=new float[count];for(int i=0;i<count;i++)result.trunk[i]=limbOf[i]<0?1:1-weight[i];
            var extended=new Vector3[count];
            for(int i=0;i<count;i++)extended[i]=limbOf[i]<0||wristWeight[i]<=0?p[i]:wristPivot[limbOf[i]]+Quaternion.Slerp(Quaternion.identity,wristTurn[limbOf[i]],wristWeight[i])*(p[i]-wristPivot[limbOf[i]]);
            for(int k=0;k<4;k++)
            {
                var l=limb[k];bool fore=k<2;var paw=Ring(extended,distance[k],0,0.06f);pivot[k]=Ring(p,distance[k],l.joint-0.01f,l.joint+0.01f);pivot[k].y=dorsum+l.jointDepth;
                // Drawn out toward the table corners: splayed by a fixed angle from the body axis, paw just above the dorsal plane.
                var arm=paw-pivot[k];float y=dorsum+l.pawLift-pivot[k].y;float flat=Mathf.Sqrt(Mathf.Max(0,arm.sqrMagnitude-y*y));float spread=l.spread*Mathf.Deg2Rad;float side=Mathf.Sign(pivot[k].x);
                var target=l.toward!=Vector3.zero?pivot[k]+arm.magnitude*Vector3.Scale(l.toward,new Vector3(side,1,1)).normalized:pivot[k]+new Vector3(side*flat*Mathf.Sin(spread),y,(fore?1:-1)*flat*Mathf.Cos(spread));turn[k]=Quaternion.FromToRotation(arm,target-pivot[k]);
                turn[k].ToAngleAxis(out float angle,out _);wristTurn[k].ToAngleAxis(out float wristAngle,out _);
                result.report.Add($"DCL_POSE_LIMB {preset.name} {LimbNames[k]} pivot={pivot[k].ToString("F4")} target={target.ToString("F4")} angle={angle:F2} wristAngle={wristAngle:F2}");
            }
            var moved=result.moved;
            for(int i=0;i<count;i++)if(limbOf[i]>=0)moved[i]=pivot[limbOf[i]]+Quaternion.Slerp(Quaternion.identity,turn[limbOf[i]],weight[i])*(extended[i]-pivot[limbOf[i]]);
            // Relaxed elbow/stifle: the straight tied limb is bent at its mid joint. The upper segment turns by a share of the flexion about
            // the trunk pivot, the lower one back by the full flexion about the mid joint (share 0.5 keeps the tied paw on its height line).
            // Anatomical direction in dorsal recumbency: the elbow sinks toward the table; the stifle flexes knee-up, so with share 0 the knee
            // keeps its height (no taller drape peak) and the lower leg sags toward the table instead.
            var bend=new Quaternion[count];for(int i=0;i<count;i++)bend[i]=Quaternion.identity;
            for(int k=0;k<4;k++)
            {
                var l=limb[k];if(l.midFlexion==0)continue;bool fore=k<2;var d=distance[k];
                var paw=Ring(moved,d,0,0.03f);var dir=(paw-pivot[k]).normalized;var axis=preset.sagittalFlexion?(fore?Vector3.left:Vector3.right):Vector3.Cross(dir,Vector3.up).normalized;
                // Sign the axis so a positive turn moves the limb toward the table on the forelimb and away from it on the hindlimb.
                if(!preset.sagittalFlexion&&((Quaternion.AngleAxis(1,axis)*dir).y<dir.y)!=fore)axis=-axis;
                var upper=Quaternion.AngleAxis(l.midFlexion*l.midUpperShare,axis);var lower=Quaternion.AngleAxis(-l.midFlexion,axis);
                var joint=pivot[k]+upper*(Ring(moved,d,l.mid-0.005f,l.mid+0.005f)-pivot[k]);
                float lowest=float.PositiveInfinity;
                for(int i=0;i<count;i++)
                {
                    if(limbOf[i]!=k)continue;var q=Quaternion.Slerp(Quaternion.identity,upper,weight[i]);var at=pivot[k]+q*(moved[i]-pivot[k]);
                    float w=Smooth((l.mid+l.midBand-d[i])/(2*l.midBand))*weight[i];var r=Quaternion.Slerp(Quaternion.identity,lower,w);
                    moved[i]=joint+r*(at-joint);bend[i]=r*q;if(weight[i]>=1)lowest=Mathf.Min(lowest,moved[i].y-dorsum);
                }
                result.report.Add($"DCL_POSE_BEND {preset.name} {LimbNames[k]} flexion={l.midFlexion:F1} joint={joint.ToString("F4")} lowestAboveDorsum={lowest:F4}");
            }
            // Head extension (user request 2026-11-18: the source head is flexed, nose about 32 degrees up from the table, so the throat
            // creases): every non-limb point cranial of the fixed-head boundary, airway accessories included, turns rigidly about a
            // transverse axis through the cranium's table contact; the neck between it and the fixed trunk relaxes below.
            // Fold fix (follow-up "접힘도 고쳐"): forelimb-weighted head points take the turn scaled by one minus their limb weight instead of
            // a hard cut at weight 0.5, and the non-limb neck just caudal of the boundary starts from a smooth ramp of the turn.
            var headTurn=Quaternion.AngleAxis(preset.headExtension,Vector3.right);var headPivot=new Vector3(0,dorsum+preset.headPivotDepth,preset.headPivotZ);var onHead=new bool[count];
            if(preset.headExtension!=0)
            {
                float lowestHead=float.PositiveInfinity;
                for(int i=0;i<count;i++)
                {
                    float share=p[i].z>preset.headCaudal?(limbOf[i]>=0?1-weight[i]:1):limbOf[i]<0&&preset.neckRamp>0?Smooth((p[i].z-(preset.headCaudal-preset.neckRamp))/preset.neckRamp):0;
                    if(share<=0)continue;onHead[i]=share>=1;moved[i]=headPivot+(onHead[i]?headTurn:Quaternion.AngleAxis(preset.headExtension*share,Vector3.right))*(moved[i]-headPivot);
                    if(onHead[i]&&Mathf.Abs(p[i].x)<preset.headHalfX)lowestHead=Mathf.Min(lowestHead,moved[i].y-dorsum);
                }
                result.preset=preset;result.headPivot=headPivot;result.headCaudal=preset.headCaudal;result.dorsum=dorsum;
                result.report.Add($"DCL_POSE_HEAD {preset.name} extension={preset.headExtension:F1} pivot={headPivot.ToString("F4")} lowestAboveDorsum={lowestHead:F4}");
            }
            // Ventral neck contour (user 2026-12-12 "골든도 턱 ... 해결해야해"): the V59 source neck keeps the chest's ventral height up to the
            // larynx and then drops about 8 cm within 4 cm to the mandible, so the throat stands as a flat block in front of the muzzle (the head
            // extension that once hid it is off, user decision 2026-11-23). Between the caudal and cranial contour z the midline ventral height
            // is drawn down along a smoothstep from its measured value at the caudal end to the one at the cranial end. Each non-limb point there
            // scales towards the dorsum by that bin's ratio (box-smoothed, never above one, fading out laterally and with the limb weight), so the
            // neck section keeps its shape, only shallower. Points the relaxation below
            // frees (near the limbs) take their displacement from their neighbours, as before.
            if(preset.neckContourCranial>preset.neckContourCaudal&&preset.neckContourBin>0)
            {
                float caudal=preset.neckContourCaudal,bin=preset.neckContourBin;int bins=Mathf.RoundToInt((preset.neckContourCranial-caudal)/bin)+1;
                var top=new float[bins];for(int b=0;b<bins;b++)top[b]=float.NegativeInfinity;
                for(int i=0;i<count;i++)if(limbOf[i]<0&&Mathf.Abs(p[i].x)<preset.neckContourMidlineHalfX){int b=Mathf.RoundToInt((p[i].z-caudal)/bin);if(b>=0&&b<bins)top[b]=Mathf.Max(top[b],moved[i].y);}
                foreach(var t in top)if(float.IsInfinity(t)||t<=dorsum)throw new InvalidDataException("Neck contour bin without a ventral midline point");
                var ratio=new float[bins];
                for(int b=0;b<bins;b++){float target=top[0]+(top[bins-1]-top[0])*Smooth(b/(float)(bins-1));ratio[b]=Mathf.Min(1,(target-dorsum)/(top[b]-dorsum));}
                var smooth=(float[])ratio.Clone();for(int b=1;b<bins-1;b++)smooth[b]=(ratio[b-1]+ratio[b]+ratio[b+1])/3;
                float deepest=0;int moves=0;
                for(int i=0;i<count;i++)
                {
                    float at=(p[i].z-caudal)/bin;if(at<=0||at>=bins-1||limbOf[i]>=0&&weight[i]>=1)continue;
                    int b0=Mathf.FloorToInt(at);float r=Mathf.Lerp(smooth[b0],smooth[b0+1],at-b0);
                    float w=(1-Smooth((Mathf.Abs(p[i].x)-preset.neckContourHalfX)/preset.neckContourFadeX))*(limbOf[i]>=0?1-weight[i]:1);
                    if(w<=0||r>=1)continue;float y=dorsum+(moved[i].y-dorsum)*(1-w*(1-r));deepest=Mathf.Max(deepest,moved[i].y-y);moved[i].y=y;moves++;
                }
                result.report.Add($"DCL_POSE_NECK {preset.name} bins={bins} moved={moves} deepest={deepest:F4} throat={top[0]:F4}->{top[bins-1]:F4}");
            }
            // Harmonic relaxation of the displacement between the rigid limbs and the fixed trunk.
            bool Fixed(int i)
            {
                var q=p[i];if(limbOf[i]>=0&&weight[i]>=1)return true;
                if(Mathf.Abs(q.x)<preset.midlineHalf.x&&q.z>preset.midlineCaudal&&q.z<preset.midlineCranial&&q.y>0)return true;
                if(preset.headExtension!=0?q.z>preset.headCaudal&&(limbOf[i]<0||weight[i]<preset.headFixedLimbWeight):q.z>preset.headCaudal&&Mathf.Abs(q.x)<preset.headHalfX&&(limbOf[i]<0||weight[i]<0.5f))return true;
                // The neck between the fixed trunk midline and the extended head relaxes, however far it is from the limbs.
                if(preset.headExtension!=0&&q.z>preset.midlineCranial&&q.z<=preset.headCaudal)return false;
                float reach=float.PositiveInfinity;for(int k=0;k<4;k++)reach=Mathf.Min(reach,distance[k][i]-(limb[k].joint+limb[k].band));return reach>preset.freeReach;
            }
            var free=new List<int>();for(int i=0;i<count;i++)if(!Fixed(i))free.Add(i);
            var disp=new Vector3[count];for(int i=0;i<count;i++)disp[i]=moved[i]-p[i];var next=new Vector3[free.Count];
            for(int sweep=0;sweep<preset.sweeps;sweep++)
            {
                // Startup (2026-12-12): Jacobi sweep, every point reads only the previous sweep, so the points run in parallel with unchanged sums.
                System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,free.Count),range=>{for(int f=range.Item1;f<range.Item2;f++){int i=free[f];var e=s.edges[i];var sum=Vector3.zero;foreach(int j in e)sum+=disp[j];next[f]=e.Length>0?sum/e.Length:disp[i];}});
                for(int f=0;f<free.Count;f++)disp[free[f]]=next[f];
            }
            for(int f=0;f<free.Count;f++){int i=free[f];moved[i]=p[i]+disp[i];}
            float field=0;for(int i=0;i<count;i++)if(Mathf.Abs(p[i].x)<preset.midlineHalf.x&&p[i].z>preset.midlineCaudal&&p[i].z<preset.midlineCranial&&p[i].y>0)field=Mathf.Max(field,(moved[i]-p[i]).magnitude);
            result.report.Add($"DCL_POSE_RELAX {preset.name} free={free.Count} sweeps={preset.sweeps} midlineDisplacement={field:R}");
            // Frame per point: the rigid chain on the limbs, the change of the welded area normal elsewhere. Exact comparisons: Unity's == tolerates 1e-5 m.
            var before=Normals(s,p);var after=Normals(s,moved);
            for(int i=0;i<count;i++){if(moved[i].Equals(p[i]))continue;var k=limbOf[i];result.frame[i]=onHead[i]&&!(k>=0&&weight[i]>=1)?headTurn:k>=0&&weight[i]>=1?bend[i]*Quaternion.Slerp(Quaternion.identity,turn[k],weight[i])*Quaternion.Slerp(Quaternion.identity,wristTurn[k],wristWeight[i]):Quaternion.FromToRotation(before[i],after[i]);}
            // Folded triangles: the posed face normal points against the rest normal carried by its first vertex's frame.
            {int folds=0,neckFolds=0;var t=s.triangles;for(int i=0;i<t.Length;i+=3){int a=t[i],b=t[i+1],c=t[i+2];var rest=Vector3.Cross(p[b]-p[a],p[c]-p[a]);if(rest.sqrMagnitude==0)continue;if(Vector3.Dot(Vector3.Cross(moved[b]-moved[a],moved[c]-moved[a]),result.frame[a]*rest)<0){folds++;if(p[a].z>preset.midlineCranial&&limbOf[a]<0)neckFolds++;}}
            result.report.Add($"DCL_POSE_FOLDS {preset.name} triangles={t.Length/3} folded={folds} neckAndHead={neckFolds}");}
            // Tie anchors just proximal to the carpus/tarsus.
            var ties=new List<Tie>();
            if(preset.ties)for(int k=0;k<4;k++)
            {
                var l=limb[k];var centre=Ring(moved,distance[k],l.wrist+0.015f,l.wrist+0.025f);var proximal=Ring(moved,distance[k],l.wrist+0.05f,l.wrist+0.06f);
                float radius=0;int n=0;for(int i=0;i<count;i++)if(distance[k][i]>=l.wrist+0.015f&&distance[k][i]<l.wrist+0.025f){radius+=(moved[i]-centre).magnitude;n++;}
                ties.Add(new Tie{name=LimbNames[k],centre=centre,axis=(centre-proximal).normalized,radius=radius/n,fore=k<2});
            }
            result.ties=ties.ToArray();return result;
        }
        // Ventral trunk rounding (user 2026-12-12: "CT는 배를 대고 찍으니깐 당연히 평평할 수 밖에 없지 배를 임의로 개선시키긴 해야할 듯"):
        // the CT dog lay on its belly, so the fitted ventral trunk is a flat plate with near-vertical flanks; in dorsal recumbency its section
        // is rounded. Outside the inner half width each point scales towards the dorsum by a ratio that falls by the drop share along a
        // smoothstep to the outer half width, faded in and out along z over the ramp and with the limb weight (Result.trunk). It runs after the
        // V59 patch recess (PatientPose.RoundTrunk), which measures its per-column step on the unrounded pose. Returns the per-point height
        // ratio and the change of the welded area normal, measured on the posed points.
        public static (float[] ratio,Quaternion[] turn) RoundTrunk(Surface s,Result posed,LimbPosePreset preset)
        {
            var p=s.points;int count=p.Length;var ratio=new float[count];var turn=new Quaternion[count];var after=(Vector3[])posed.moved.Clone();
            float deepest=0;int moves=0;
            for(int i=0;i<count;i++)
            {
                ratio[i]=1;turn[i]=Quaternion.identity;var q=p[i];
                if(!(preset.bellyCranial>preset.bellyCaudal&&preset.bellyOuterX>preset.bellyInnerX&&preset.bellyDrop>0))continue;
                float w=preset.bellyDrop*Smooth((Mathf.Abs(q.x)-preset.bellyInnerX)/(preset.bellyOuterX-preset.bellyInnerX))
                    *Smooth((q.z-preset.bellyCaudal)/preset.bellyRamp)*Smooth((preset.bellyCranial-q.z)/preset.bellyRamp)*posed.trunk[i];
                if(w<=0)continue;ratio[i]=1-w;after[i].y=posed.dorsum+(after[i].y-posed.dorsum)*ratio[i];deepest=Mathf.Max(deepest,posed.moved[i].y-after[i].y);moves++;
            }
            var before=Normals(s,posed.moved);var now=Normals(s,after);
            for(int i=0;i<count;i++)if(ratio[i]<1&&before[i]!=Vector3.zero&&now[i]!=Vector3.zero)turn[i]=Quaternion.FromToRotation(before[i],now[i]);
            Debug.Log($"DCL_POSE_BELLY {preset.name} moved={moves} deepest={deepest:F4}");
            return (ratio,turn);
        }
        static Vector3[] Normals(Surface s,Vector3[] at)
        {
            var n=new Vector3[at.Length];var t=s.triangles;
            for(int i=0;i<t.Length;i+=3){int a=t[i],b=t[i+1],c=t[i+2];var f=Vector3.Cross(at[b]-at[a],at[c]-at[a]);n[a]+=f;n[b]+=f;n[c]+=f;}
            for(int i=0;i<n.Length;i++)n[i]=n[i].sqrMagnitude>0?n[i].normalized:Vector3.up;
            return n;
        }
    }
}
