using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace DCL.Surgery
{
    // Independent teaching form, not a segmentation of the uncertain CT candidate (CT label 50 stays unconfirmed).
    // Stage 4 (educational approximation, R1 C/R3 photo comparison 2026-11-10, nothing measured): a broad flat tongue
    // instead of the narrow-waisted dumbbell (HILUM-CAPTURE-10). Thickness falls off towards the borders with
    // |sin|^edgeExponent, so the borders are thin and sharp; the hilar (medial) border is pulled in by
    // hilum*sin(t*pi)^hilumPower, a concave hilum where the vessels and ligament fat enter. Colour and smoothness (vertex
    // alpha, read by DCL/CapsuleSurface) are mottled by Perlin noise of mottleSize cells: darker purple-red patches are duller,
    // the rest carries the broad wet capsule sheen. Bounding size (dimensions) unchanged.
    // Stage 5 (educational approximation, R1 C/R2/R3 photo comparison 2026-11-11, nothing measured): borders blend towards a
    // brighter red (edgeColor by edgeFraction*(1-|sin|)^2), and UV0 holds the rest x,z in metres (a planar projection across
    // the flat faces; top and bottom mirror at the thin borders, so there is no seam and the vertex topology is unchanged) for
    // the SpleenWetMaps film/speckle/relief maps. Tangents are computed once at rest; deformation keeps them (small error).
    // Stage 23 (educational approximation, R1 C/R3/R8 photo comparison 2026-11-22, nothing measured): the mesh thickness comes from
    // spleen.thickness (a thin flat tongue) instead of spleen.scale.y, which stays the motion displacement reference (x max_fraction)
    // for the spleen, kidneys and exploration membranes.
    // Stage 23b (educational approximation, R1 C/R3/R8 photo comparison 2026-11-23, nothing measured): a broad tongue. Only the
    // lateral (convex) half widens (lateralScale), so the medial hilar border, the pedicle anchors and the hilar judgement geometry
    // stay where they were; the outline's width tapers to the ends by taper^widthEndExponent (0.5 was the elliptical sqrt), while the
    // thickness keeps the sqrt taper, so the ends are broad but thin. spleen.edge_exponent raised separately for sharper borders.
    public static class SpleenCapsule
    {
        // Mesh rings along the organ (0..1) lie closer together towards both ends (cosine spacing), where the outline turns fastest: evenly spaced
        // rings drew the rounded ends as a few straight segments (#225 T2). StationPosition is the inverse, for reading a section at any length.
        public static float StationAt(float k,int stations)=>(1-Mathf.Cos(Mathf.PI*k/stations))/2;
        public static float StationPosition(float t,int stations)=>stations*Mathf.Acos(1-2*Mathf.Clamp01(t))/Mathf.PI;
        public static Mesh Create(SurgeryProfile p)=>Create(Vector3.Scale(p.Vector("spleen.scale","m"),new Vector3(1,0,1))+Vector3.up*p.Get("spleen.thickness","m"),(int)p.Get("spleen.mesh_stations","count"),(int)p.Get("spleen.mesh_sides","count"),new[]{p.Get("spleen.width_0","ratio"),p.Get("spleen.width_1","ratio"),p.Get("spleen.width_2","ratio"),p.Get("spleen.width_3","ratio"),p.Get("spleen.width_4","ratio"),p.Get("spleen.width_5","ratio"),p.Get("spleen.width_6","ratio")},p.Get("spleen.contour_bow","m"),p.Get("spleen.hilum_indent","m"),p.Get("spleen.hilum_power","ratio"),p.Get("spleen.edge_exponent","ratio"),p.Get("spleen.lateral_width_scale","ratio"),p.Get("spleen.width_end_exponent","ratio"),p.Get("spleen.lesion_z","m"),p.Get("spleen.lesion_length","m"),p.Get("spleen.lesion_arc","ratio"),p.Get("spleen.lesion_bulge","m"),p.Get("spleen.lesion_margin_from","ratio"),p.Get("spleen.lesion_margin_to","ratio"),p.Get("spleen.lesion_nodule_size","m"),p.Get("spleen.lesion_nodule_height","ratio"),p.Get("spleen.lesion_nodule_darkening","ratio"),p.Color("spleen.color"),p.Color("spleen.mottle_color"),p.Get("spleen.mottle_fraction","ratio"),p.Get("spleen.mottle_size","m"),p.Get("spleen.smoothness_min","ratio"),p.Get("spleen.smoothness","ratio"),p.Color("spleen.edge_color"),p.Get("spleen.edge_fraction","ratio"),p.Color("tumor.color"),p.Get("spleen.lesion_smoothness","ratio"));
        public static Mesh Create(Vector3 dimensions,int stations,int sides,float[] widths,float bow,float hilum,float hilumPower,float edgeExponent,float lateralScale,float widthEndExponent,float lesionZ,float lesionLength,float lesionArc,float lesionBulge,float marginFrom,float marginTo,float noduleSize,float noduleHeight,float noduleDarkening,Color color,Color mottleColor,float mottleFraction,float mottleSize,float smoothMin,float smoothMax,Color edgeColor,float edgeFraction,Color lesionColor,float lesionSmooth)
        {
            var vertices=new List<Vector3>();var colors=new List<Color>();var triangles=new List<int>();
            // Lesion (stage 2 realism, 2026-12-04): its own surface with a margin instead of a soft glow, coloured by the smoothstep of the
            // swelling between marginFrom and marginTo, with nodules (Perlin cells of noduleSize) sinking the valleys of the bulge and darkening them. The
            // bulge never exceeds lesionBulge: raising the crests pushed the CT organs past finish.maximum_displacement (-surgerySelfTest).
            float Nodule(Vector3 v)=>Mathf.PerlinNoise(v.x/noduleSize+31,v.z/noduleSize+17);
            // The colour runs out in tongues of about two nodules, it is not a painted disc (N451). Only the colour: the swelling keeps its shape.
            float Ragged(Vector3 v)=>.5f+Mathf.PerlinNoise(v.x/(2*noduleSize)+7,v.z/(2*noduleSize)+53);
            Color Surface(Vector3 v,float lesion,float edge){float n=Mathf.PerlinNoise((v.x+v.y)/mottleSize,v.z/mottleSize),mix=Mathf.SmoothStep(0,1,Mathf.InverseLerp(marginFrom,marginTo,lesion*Ragged(v)));var mass=lesionColor*(1-noduleDarkening*(1-Nodule(v)));mass.a=1;var c=Color.Lerp(Color.Lerp(Color.Lerp(color,mottleColor,mottleFraction*n),edgeColor,edgeFraction*edge),mass,mix);c.a=Mathf.Lerp(Mathf.Lerp(smoothMax,smoothMin,n),lesionSmooth,mix);return c;}
            vertices.Add(new Vector3(0,0,-dimensions.z/2));colors.Add(Surface(vertices[0],0,1));
            for(int i=1;i<stations;i++)
            {
                float t=StationAt(i,stations),z=(t-.5f)*dimensions.z,p=t*(widths.Length-1),along=Mathf.Sin(t*Mathf.PI);int lo=Mathf.FloorToInt(p);float taper=Mathf.Max(0,1-Mathf.Pow(2*t-1,2)),end=Mathf.Sqrt(taper),width=Mathf.Lerp(widths[lo],widths[Mathf.Min(lo+1,widths.Length-1)],Mathf.SmoothStep(0,1,p-lo))*dimensions.x/2*Mathf.Pow(taper,widthEndExponent);
                for(int j=0;j<sides;j++)
                {
                    float angle=2*Mathf.PI*j/sides,cos=Mathf.Cos(angle),sin=Mathf.Sin(angle),medial=Mathf.Max(0,-cos),arc=Mathf.DeltaAngle(angle*Mathf.Rad2Deg,90)*Mathf.Deg2Rad;
                    float swelling=Mathf.Exp(-Mathf.Pow((z-lesionZ)/lesionLength,2)-Mathf.Pow(arc/lesionArc,2));
                    var vertex=new Vector3(bow*along+cos*width*(cos>0?lateralScale:1)+hilum*medial*Mathf.Pow(along,hilumPower),Mathf.Sign(sin)*Mathf.Pow(Mathf.Abs(sin),edgeExponent)*dimensions.y/2*end+swelling*lesionBulge*end*end*(1-noduleHeight*(1-Nodule(new Vector3(bow*along+cos*width,0,z)))),z);
                    vertices.Add(vertex);colors.Add(Surface(vertex,swelling,(1-Mathf.Abs(sin))*(1-Mathf.Abs(sin))));
                }
            }
            int cap=vertices.Count;vertices.Add(new Vector3(0,0,dimensions.z/2));colors.Add(Surface(vertices[cap],0,1));
            for(int j=0;j<sides;j++)
            {
                int next=(j+1)%sides;triangles.AddRange(new[]{0,1+next,1+j});
                for(int i=0;i<stations-2;i++){int a=1+i*sides+j,b=1+i*sides+next,c=a+sides,d=b+sides;triangles.AddRange(new[]{a,b,c,b,d,c});}
                int last=1+(stations-2)*sides;triangles.AddRange(new[]{last+j,last+next,cap});
            }
            var mesh=new Mesh{name="Independent elongated splenic capsule with integrated lesion"};mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetUVs(0,vertices.ConvertAll(v=>new Vector2(v.x,v.z)));mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();return mesh;
        }
        // levelHandle>0: two quadratic halves meet at middle with a horizontal tangent: the first rises from a through the corner
        // above a, the second leaves level (handle = levelHandle * chord), so the centreline never rises above max(middle, b);
        // the single quadratic overshoots above middle when a lies below it. The lateral bow is then one half sine on the second
        // half only; on the vertical rise it drew a curl inside the wound (HILUM-CAPTURE-04).
        public static Vector3[] Tube(Mesh mesh,Vector3 a,Vector3 middle,Vector3 b,float radius,int segments,int sides,float lateralBow,float distalRatio,Func<Vector3,float> support=null,bool capEnd=false,bool supportAfterMiddle=false,float levelHandle=0)
        {
            var v=new List<Vector3>();var t=new List<int>();var control=2*middle-(a+b)/2;var centres=new Vector3[segments+1];
            var level=Vector3.ProjectOnPlane(b-a,Vector3.up).normalized;var c1=new Vector3(a.x,middle.y,a.z);var c2=middle+level*Vector3.Distance(middle,b)*levelHandle;
            Vector3 Quadratic(Vector3 p0,Vector3 p1,Vector3 p2,float s)=>(1-s)*(1-s)*p0+2*(1-s)*s*p1+s*s*p2;
            for(int i=0;i<=segments;i++){float u=(float)i/segments;var p=levelHandle<=0?Quadratic(a,control,b,u):i*2<=segments?Quadratic(a,c1,middle,u*2):Quadratic(middle,c2,b,u*2-1);p.z+=lateralBow*(levelHandle<=0?Mathf.Sin(2*Mathf.PI*u):i*2<=segments?0:Mathf.Sin(Mathf.PI*(u*2-1)));if(support!=null&&(!supportAfterMiddle||i*2>=segments))p.y=Mathf.Max(p.y,support(p));centres[i]=p;}
            for(int i=0;i<=segments;i++){float u=(float)i/segments;var p=centres[i];var tangent=centres[Mathf.Min(i+1,segments)]-centres[Mathf.Max(i-1,0)];var rotation=tangent==Vector3.zero?Quaternion.identity:Quaternion.LookRotation(tangent,Vector3.up);float r=radius*Mathf.Lerp(1,distalRatio,u);
                int first=v.Count;float lift=0;
                for(int j=0;j<sides;j++){float angle=(float)j/sides*2*Mathf.PI;var point=p+rotation*new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*r;v.Add(point);if(support!=null&&(!supportAfterMiddle||i*2>=segments))lift=Mathf.Max(lift,support(point)-point.y);if(i>0){int n=(j+1)%sides,aa=(i-1)*sides+j,bb=(i-1)*sides+n,cc=i*sides+j,dd=i*sides+n;t.AddRange(new[]{aa,bb,cc,bb,dd,cc});}}
                if(lift>0){centres[i]+=Vector3.up*lift;for(int j=first;j<v.Count;j++)v[j]+=Vector3.up*lift;}}
            if(capEnd){int centre=v.Count;v.Add(centres[segments]);for(int j=0;j<sides;j++)t.AddRange(new[]{centre,segments*sides+j,segments*sides+(j+1)%sides});}
            mesh.Clear();mesh.SetVertices(v);mesh.SetTriangles(t,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return centres;
        }
        // One translucent lobulated fat mass around each run of joined display vessel centrelines (educational approximation of
        // the gastrosplenic ligament, R1/R2 photo comparison 2026-11-10). Stage 2 lofted a sheath per vessel plus a web, which read
        // as four smooth tubes and a plastic film (HILUM-CAPTURE-08); here every station gets a single flattened ring around all
        // vessels of the run. The ring follows a centre line averaged over +-smoothing of arc length (ends kept), so the wound
        // exit bends round instead of kinking; side extents enclose every vessel plus radius and the ring is radius*flatten thick around a spine through the vessels (stage 5), so
        // a vessel corner swells the fat outward rather than folding the inner side. Lobule relief is outward displacement by
        // lobuleHeight times the G channel of the tileable relief map (u = arc/tile, v = a whole number of tiles around the ring,
        // seam on the underside), the same map that tints the creases and varies gloss and opacity. floor lifts vertices onto
        // the drape/pad outside the wound. Stage 5: on a run that ends at the hilum (hilar[last]) the margin shrinks to zero with a
        // smoothstep over the last hilumTaper of arc, and the lobule relief with it, so the fat closes onto the vessels at the thin
        // hilar border (the lower border in the supported pose) instead of wrapping round it; it showed as a glossy yellow rim under
        // the spleen (HILUM-CAPTURE-13; with the margin alone tapered the 3 mm relief kept it, HILUM-CAPTURE-14). Not measured anatomy.
        // Working arrays of Ligament, kept between rebuilds: allocated anew for every rebuild while the spleen moves, they set off garbage
        // collections that showed as slow frames (#236). Main thread only.
        static float[,] lateralRoom,aroundRoom,liftRoom,smoothRoomA,smoothRoomB,midAlongRoom,midRoundRoom,reliefRoom;static Vector3[,] ringRoom,bulgeRoom,outwardRoom,pointRoom;static Vector2[,] coordRoom;static Vector4[,] courseRoom;
        static readonly List<Vector3> vertexRoom=new List<Vector3>();static readonly List<Vector2> uvRoom=new List<Vector2>();static readonly List<int> triangleRoom=new List<int>();
        static T[,] Room<T>(ref T[,] kept,int rows,int columns){if(kept==null||kept.GetLength(0)<rows||kept.GetLength(1)!=columns)kept=new T[rows,columns];else Array.Clear(kept,0,kept.Length);return kept;}
        // How far the free edge of the fat stands out, about -0.3 to 1.5, at a place along it (in outline wavelengths) on one side. Lobes of one length and
        // height read as a cut wave, like the edge of a lasagne sheet (N278, N291): here their length runs from about half to twice the wavelength,
        // some are nearly absent, and the edge as a whole wanders in and out over several of them.
        static float Outline(float s,float side)
        {
            float N(float at,float row)=>Mathf.Clamp01(2*Mathf.PerlinNoise(at+31.7f,row+side)-0.5f);
            float place=s+2.2f*N(s*0.31f,11.3f),lobe=Mathf.Abs(2*Mathf.PerlinNoise(place,side)-1);
            // Between two lobes the edge ran on as a ruled line for up to 4 cm (N917): a low bow of about one wavelength and a small, uneven ripple keep it alive there.
            float bow=0.5f*(2*Mathf.PerlinNoise(s*0.7f+3.9f,41.3f+side)-1),ripple=0.45f*(2*Mathf.PerlinNoise(s*2.3f+7.1f,53.9f+side)-1)*(0.3f+N(s*0.6f,61.7f));
            return Mathf.Max(-0.4f,lobe*Mathf.Lerp(0.1f,1.3f,N(s*0.43f,23.9f))+0.9f*N(s*0.3f,37.1f)-0.3f+bow+ripple); // never in as far as the outer vessel
        }
        internal static void Ligament(Mesh mesh,IList<Vector3[]> lines,IList<bool> joined,IList<bool> hilar,float hilumTaper,float radius,float flatten,float lobuleHeight,float smoothing,int subdivisions,int ringVertices,float tile,Texture2D relief,Func<Vector3,float,float> floor,float outlineAmplitude,float fanWidth,float headLength,float crown,float thicknessGain,float outlineWavelength,float thicknessLobes,float bendClearance,int floorSmoothing,float cordWidth,float cordRelief,Func<Vector3,bool> covered,float headReliefLength,float cordLobeWavelength,float cordLobeDepth,float branchSpacing,float taperStart,float hilumCalibre,float calibreVariation,float membraneThreshold,float membraneVesselBoost,List<Vector4> courseWeights=null,float vesselRadius=0,IList<float> vesselRadii=null,KeptFatRuns runs=null)
        {
            var v=vertexRoom;var uv=uvRoom;var t=triangleRoom;v.Clear();uv.Clear();t.Clear();
            void Triangle(int a,int b,int c){t.Add(a);t.Add(b);t.Add(c);}
            int Add(Vector3 p,Vector2 q){if(floor!=null)p.y=Mathf.Max(p.y,floor(p,p.y));v.Add(p);uv.Add(q);return v.Count-1;}
            for(int first=0,last;first<lines.Count;first=last+1)
            {
                last=first;while(last+1<lines.Count&&joined[last])last++;
                if(runs!=null&&runs.Take(first,last,v,uv,t,courseWeights))continue;int runStart=v.Count,runTriangles=t.Count;
                int count=int.MaxValue;for(int l=first;l<=last;l++)count=Mathf.Min(count,lines[l].Length);if(count<2)continue;
                int n=(count-1)*subdivisions+1;var at=new Vector3[last-first+1][];
                for(int l=first;l<=last;l++){var c=lines[l];var r=new Vector3[n];for(int k=0;k<n;k++){int i=Mathf.Min(k/subdivisions,count-2);r[k]=Vector3.Lerp(c[i],c[i+1],(float)(k-i*subdivisions)/subdivisions);}at[l-first]=r;}
                var raw=new Vector3[n];var arc=new float[n];
                for(int k=0;k<n;k++){foreach(var r in at)raw[k]+=r[k];raw[k]/=at.Length;if(k>0)arc[k]=arc[k-1]+Vector3.Distance(raw[k-1],raw[k]);}
                // Stage 10: stations evenly spaced in arc length. The display vessel paths slow down towards the turn out of the wound,
                // so up to 15 rings of 16-20 mm thick fat stood within 5 mm of arc while their tangent turned through the bend; they
                // stacked through each other as a fan of sheets: flat spikes and short dark lines on the ligament underside and the
                // layered rim at the head end (HILUM-CAPTURE-53..55: about 560 folded edges whatever the relief, lobes, crown, floor
                // smoothing, bend smoothing or thickness). Every vessel line is resampled at the same fractional station of the mean
                // line, so the vessels still correspond station by station.
                {
                    var even=new float[n];
                    for(int k=0,i=0;k<n;k++){float target=arc[n-1]*k/(n-1);while(i<n-2&&arc[i+1]<target)i++;float span=arc[i+1]-arc[i];even[k]=i+(span>0?Mathf.Clamp01((target-arc[i])/span):0);}
                    for(int l=0;l<at.Length;l++){var r=at[l];var e=new Vector3[n];for(int k=0;k<n;k++){int i=Mathf.Min((int)even[k],n-2);e[k]=Vector3.Lerp(r[i],r[i+1],even[k]-i);}at[l]=e;}
                    for(int k=0;k<n;k++){raw[k]=Vector3.zero;foreach(var r in at)raw[k]+=r[k];raw[k]/=at.Length;arc[k]=k>0?arc[k-1]+Vector3.Distance(raw[k-1],raw[k]):0;}
                }
                // Window around station k, narrowed at the ends so both ends stay in place.
                float Reach(int k)=>Mathf.Min(smoothing,arc[k],arc[n-1]-arc[k]);
                var centre=new Vector3[n];
                for(int k=0;k<n;k++){var sum=Vector3.zero;int m=0;for(int i=0;i<n;i++)if(Mathf.Abs(arc[i]-arc[k])<=Reach(k)){sum+=raw[i];m++;}centre[k]=sum/m;}
                var tangents=new Vector3[n];var sides=new Vector3[n];var extent=new Vector4[n];var keep=new float[n];var thick=new float[n];var side=Vector3.zero;
                for(int k=0;k<n;k++)
                {
                    var d=centre[Mathf.Min(k+1,n-1)]-centre[Mathf.Max(k-1,0)];var tangent=d.sqrMagnitude>0?d.normalized:k>0?tangents[k-1]:Vector3.forward;
                    // Across the run where the vessels spread wider than the margin; otherwise the previous side rotated with the
                    // tangent (projection collapsed at the 90-degree exit, HILUM-CAPTURE-06).
                    var span=Vector3.ProjectOnPlane(at[at.Length-1][k]-at[0][k],tangent);
                    if(span.magnitude>radius)side=span.normalized;
                    else if(k>0)side=Quaternion.FromToRotation(tangents[k-1],tangent)*side;
                    else{side=Vector3.ProjectOnPlane(Vector3.forward,tangent);side=side.sqrMagnitude>0?side.normalized:Vector3.Cross(Vector3.up,tangent).normalized;}
                    float wp=0,wn=0;
                    foreach(var r in at){float x=Vector3.Dot(r[k]-centre[k],side);wp=Mathf.Max(wp,x);wn=Mathf.Max(wn,-x);}
                    // The fat also closes onto the vessels at the wound end over headLength, as it does at the hilum: there the run rises
                    // almost straight up out of the wound towards the camera, and an open end of partial thickness was seen end-on as a
                    // hollow tube with the stacked rings outlined through it (HILUM-CAPTURE-26..31, spleen-hidden close-b).
                    keep[k]=(hilar[last]?Mathf.SmoothStep(0,1,(arc[n-1]-arc[k])/hilumTaper):1)*Mathf.SmoothStep(0,1,arc[k]/headLength);float margin=radius*keep[k];
                    // Stage 6: the fat fans out towards the hilum (fanWidth beyond the margin, rising with run fraction s and still
                    // closed by keep at both ends) and is thicker towards the hilum (thicknessGain). Extent holds the outer side widths
                    // (x, y) and the vessel span (z, w).
                    float s=arc[n-1]>0?arc[k]/arc[n-1]:0,fan=fanWidth*Mathf.SmoothStep(0,1,s)*keep[k];
                    thick[k]=radius*flatten*keep[k]*(1+thicknessGain*s);
                    tangents[k]=tangent;sides[k]=side;extent[k]=new Vector4(wp+margin+fan,wn+margin+fan,wp,wn);
                }
                // Widest extent within the window, then its window mean: a swelling over a vessel corner tapers smoothly.
                var widest=new Vector4[n];for(int k=0;k<n;k++){widest[k]=extent[k];for(int i=0;i<n;i++)if(Mathf.Abs(arc[i]-arc[k])<=Reach(k))widest[k]=Vector4.Max(widest[k],extent[i]);}
                for(int k=0;k<n;k++){var sum=Vector4.zero;int m=0;for(int i=0;i<n;i++)if(Mathf.Abs(arc[i]-arc[k])<=Reach(k)){sum+=widest[i];m++;}extent[k]=sum/m;}
                // Spine through the vessels at side offset x: each vessel's offset across the side axis (tangent and normal parts),
                // relative to the station mean, piecewise linear between vessels and clamped beyond the outer ones; the ring is the
                // fat margin around this spine. Where the branches end on the concave hilum the middle ones lie deeper and higher, and a
                // flat ring enclosing them bridged that notch as a chord and a rolled lip standing proud of the thin border, the cream
                // rim under the spleen (HILUM-CAPTURE-13..15 and 17/19: it doubled when the hilum indent grew from 3 to 8 mm and vanished
                // with the ligament hidden). As the margin tapers to zero the fat now closes onto the vessels along the hilum curve.
                var spineAt=new (float x,Vector3 o)[n][];var spineMean=new Vector3[n];
                Parallel.For(0,n,k=>
                {
                    var d=new List<(float x,Vector3 o)>(at.Length);var mean=Vector3.zero;
                    foreach(var r in at){var o=r[k]-centre[k];float along=Vector3.Dot(o,sides[k]);o-=sides[k]*along;d.Add((along,o));mean+=o/at.Length;}
                    // Stage 10: only the mean's part along the run is removed; across it the ring stays on the vessels. The smoothed centre
                    // cuts inside the sharp turn out of the wound by up to 4.1 mm, and once the stations were evenly spaced (no longer crowded
                    // at the turn) the outer vessels came within 1.0 mm of the fat surface there, less than their 1.25 mm radius, and showed
                    // as red tips (HILUM-CAPTURE-56).
                    spineMean[k]=tangents[k]*Vector3.Dot(mean,tangents[k]);d.Sort((a,b)=>a.x.CompareTo(b.x));spineAt[k]=d.ToArray();
                });
                Vector3 Spine(int k,float x)
                {
                    var d=spineAt[k];var mean=spineMean[k];if(x<=d[0].x)return d[0].o-mean;
                    // Catmull-Rom between vessels (end tangents clamped): linear interpolation kinked the fat at each vessel, and at the
                    // hilum that broken lower edge, seen through in front of the spleen, read as bites out of its border (HILUM-CAPTURE-29).
                    for(int i=1;i<d.Length;i++)if(x<=d[i].x)
                    {
                        Vector3 p0=d[Mathf.Max(i-2,0)].o,p1=d[i-1].o,p2=d[i].o,p3=d[Mathf.Min(i+1,d.Length-1)].o;float u=Mathf.InverseLerp(d[i-1].x,d[i].x,x);
                        return .5f*(2*p1+(p2-p0)*u+(2*p0-5*p1+4*p2-p3)*u*u+(3*p1-p0-3*p2+p3)*u*u*u)-mean;
                    }
                    return d[d.Length-1].o-mean;
                }
                // Cords fade out where the fat runs through the organ: a station whose vessel line or cord top lies inside it (covered)
                // gets no cord relief, and the relief returns over hilumTaper of arc from the nearest such station. The organ's upper
                // face cut the square cord-and-trough section into rectangular notches 22-32 mm from the hilum (HILUM-CAPTURE-86 close-a/b).
                // The thickness lobes and the lobule relief fade with it: keep only reaches hilumTaper from the hilum, and past it they still
                // left two rounded grooves in the organ's upper edge (HILUM-CAPTURE-88 close-a/b).
                var cordKeep=new float[n];for(int k=0;k<n;k++)cordKeep[k]=1;
                if(covered!=null&&cordWidth>0&&cordRelief>0)
                {
                    var inside=new bool[n];
                    if(hilar[last])Parallel.For(0,n,k=>{var normal=Vector3.Cross(tangents[k],sides[k]);float top=thick[k]*(1+crown)*(1+thicknessLobes);foreach(var r in at){float x=Vector3.Dot(r[k]-centre[k],sides[k]);var p=centre[k]+sides[k]*x+Spine(k,x);if(covered(p)||covered(p+normal*top)){inside[k]=true;break;}}});
                    if(Array.IndexOf(inside,true)>=0)for(int k=0;k<n;k++){float gap=float.MaxValue;for(int i=0;i<n;i++)if(inside[i])gap=Mathf.Min(gap,Mathf.Abs(arc[i]-arc[k]));cordKeep[k]=Mathf.SmoothStep(0,1,gap/hilumTaper);}
                }
                // Stage 16 (HILUM-CAPTURE-86..101 close-c): with the converged origins the fat leaves the wound narrow, and the dome, the
                // thickness lobes and the lobule relief, at full strength right after headLength, folded into dark creases 8-27 mm from the
                // wound end. They now grow in over headReliefLength from the wound end; the margin over the vessels (keep, headLength),
                // the cords and the vessel-course overlay are unchanged.
                var headFade=new float[n];for(int k=0;k<n;k++)headFade[k]=headReliefLength>0?Mathf.SmoothStep(0,1,arc[k]/headReliefLength):1;
                var lateral=Room(ref lateralRoom,n,ringVertices+1);var ring=Room(ref ringRoom,n,ringVertices+1);var bulge=Room(ref bulgeRoom,n,ringVertices+1);var outward=Room(ref outwardRoom,n,ringVertices+1);var around=Room(ref aroundRoom,n,ringVertices+1);float perimeter=0;
                Parallel.For(0,n,k=>
                {
                    var e=extent[k];var normal=Vector3.Cross(tangents[k],sides[k]);var cordAt=new float[at.Length];for(int vi=0;vi<at.Length;vi++)cordAt[vi]=Vector3.Dot(at[vi][k]-centre[k],sides[k]);
                    for(int j=0;j<=ringVertices;j++)
                    {
                        // Stadium section: full thickness h across the vessels (|x| <= w - margin), rounded only in the margin beyond the
                        // outer ones; the plain ellipse thinned to about 1.3 mm over the outer vessels, which then showed through as red
                        // slits (HILUM-CAPTURE-20). The outward normal avoids dividing by w or h, which reach 0 at the hilum (a NaN end
                        // ring in HILUM-CAPTURE-20), and is scaled before normalising (unscaled it fell below Unity's normalise threshold
                        // and removed the lobule relief, HILUM-CAPTURE-21).
                        // Stage 6: thicker over the middle of the vessel span (crown, falling to 1 at the outer vessels). A ragged recession
                        // of the wound end (stage 6, retired at +ligament-outline.6) was not visible from the capture views and creased the
                        // head cap into a bright loop (HILUM-CAPTURE-26..28); the visible straight edge was the crest over the wound edge.
                        // Thickness also swells by up to thicknessLobes in smooth Perlin lobes of outlineWavelength along the run and across
                        // the width, so lobes are staggered and the crest over the wound edge is not a straight line (HILUM-CAPTURE-24/25).
                        float angle=2*Mathf.PI*j/ringVertices-Mathf.PI/2,cos=Mathf.Cos(angle),sin=Mathf.Sin(angle),core=cos>=0?e.z:e.w,w=cos>=0?e.x:e.y,h=thick[k];
                        // Dome and thickness lobes fade in from the wound end over headLength (thicker rings than the bend where the fat rises
                        // out of the wound folded through each other and showed as bright rings, HILUM-CAPTURE-26..30) and the lobes fall with
                        // keep squared towards the hilum (their intersection with the spleen's upper face read as bites, HILUM-CAPTURE-27..30).
                        float grow=Mathf.SmoothStep(0,1,arc[k]/headLength),x=cos*w,rim=w-core,beyond=Mathf.Max(0,Mathf.Abs(x)-core),dome=core>0?1+crown*grow*headFade[k]*(1-Mathf.Min(1,x*x/(core*core))):1;
                        float y=Mathf.Sign(sin)*h*dome*(1+thicknessLobes*grow*keep[k]*keep[k]*cordKeep[k]*headFade[k]*Mathf.PerlinNoise(arc[k]/outlineWavelength,x/outlineWavelength))*(beyond>0?Mathf.Sqrt(Mathf.Max(0,1-beyond*beyond/(rim*rim))):1);
                        // Stage 17 (draft, R1 C / R8 comparison): each cord is a chain of irregular lobules, its height falling by up to cordLobeDepth
                        // in Perlin lobes of cordLobeWavelength along the run, each vessel on its own noise row, so the cords no longer read as
                        // straight parallel ribs. Unity's Perlin output rarely leaves 0.25-0.75, so it is re-centred and doubled to span 0-1.
                        // Fat cords (user decision 2026-11-17 "thicker along the vessels"): the upper face keeps its full height within half a
                        // cordWidth of a vessel and sinks by cordRelief over the next half between vessels, so the branches read as raised fat
                        // cords with thinner fat between them where they fan out. The underside, width, vessels and judgments are unchanged.
                        if(sin>0&&cordWidth>0){float cord=0;for(int vi=0;vi<cordAt.Length;vi++){float lobe=cordLobeWavelength>0?1-cordLobeDepth*Mathf.Clamp01(2*Mathf.PerlinNoise(arc[k]/cordLobeWavelength,vi)-0.5f):1;cord=Mathf.Max(cord,lobe*(1-Mathf.SmoothStep(0,1,(Mathf.Abs(x-cordAt[vi])-cordWidth/2)/(cordWidth/2))));}y*=1-cordRelief*grow*cordKeep[k]*(1-cord);}
                        lateral[k,j]=x;ring[k,j]=centre[k]+sides[k]*x+normal*y+Spine(k,x);float across=Mathf.Sign(cos)*beyond*h*h,up=y*rim*rim,scale=Mathf.Max(Mathf.Abs(across),Mathf.Abs(up));outward[k,j]=scale>0?(sides[k]*(across/scale)+normal*(up/scale)).normalized:Vector3.zero;
                        if(j>0)around[k,j]=around[k,j-1]+Vector3.Distance(ring[k,j-1],ring[k,j]);
                        // The side outline swells in rounded lobes with notches between them: the rounded margin is pushed sideways by up to
                        // outlineAmplitude (smoothstep across the margin) times Outline along the run, its own row per
                        // side so the edges differ. Kept out of the texture coordinates (around, above): widening the whole section per
                        // station shifted the lobule map between stations and crumpled the fat (HILUM-CAPTURE-25); per-vertex sideways pushes
                        // made thin fins (HILUM-CAPTURE-24).
                        // Faded in over headLength: at the thin ragged wound end the push curled the margin into a loop (HILUM-CAPTURE-26).
                        bulge[k,j]=sides[k]*(Mathf.Sign(cos)*outlineAmplitude*keep[k]*keep[k]*Mathf.SmoothStep(0,1,arc[k]/headLength)*(rim>0?Mathf.SmoothStep(0,1,beyond/rim):0)*Outline(arc[k]/outlineWavelength,cos>=0?0:.5f));
                    }
                });
                for(int k=0;k<n;k++)perimeter+=around[k,ringVertices]/n;
                // Where the centre line bends (the rise out of the wound, the turn into the hilum) no vertex may reach more than
                // bendClearance of the bend radius towards the bend centre: thicker than that radius, the inner side of the fat folded
                // through itself and the folds showed through the translucent fat as bright rings and as bites in the spleen's upper
                // edge (HILUM-CAPTURE-26..32; rings gone with the ligament hidden, kept with the spleen hidden).
                // Stage 10: the limit is approached smoothly, into -> reach*tanh(into/reach): a hard clamp presses the convex inner arc of a
                // ring onto one plane and folds its two sides onto the same strip; tanh is monotonic, so the ring keeps its order, and stays
                // below reach. On its own it removed few folds (602 -> 558, HILUM-CAPTURE-54); their main cause was station crowding (stations evenly spaced in arc length, above).
                var inward=new Vector3[n];var reach=new float[n];
                for(int k=0;k<n;k++){int a0=Mathf.Max(k-1,0),a1=Mathf.Min(k+1,n-1);float ds=arc[a1]-arc[a0];var bend=ds>0?(tangents[a1]-tangents[a0])/ds:Vector3.zero;float curvature=bend.magnitude;inward[k]=curvature>0?bend/curvature:Vector3.zero;reach[k]=curvature>0?bendClearance/curvature:float.MaxValue;}
                float tiles=Mathf.Max(1,Mathf.Round(perimeter/tile));int start=v.Count;
                // Lift onto the drape/pad (floor) is smoothed over neighbouring ring vertices (floorSmoothing passes of a 3x3 mean,
                // wrapping round the ring) before it is applied: lifting single vertices made flat triangular flaps on the ligament
                // underside over the wound rim (HILUM-CAPTURE-41). A small remaining dip lies under the opaque drape.
                var points=Room(ref pointRoom,n,ringVertices+1);var coords=Room(ref coordRoom,n,ringVertices+1);var lift=Room(ref liftRoom,n,ringVertices);var course=courseWeights!=null?Room(ref courseRoom,n,ringVertices+1):null;
                // Texture reads stay on the main thread; the rest of each station is independent of the others.
                var reliefAt=Room(ref reliefRoom,n,ringVertices+1);
                for(int k=0;k<n;k++)for(int j=0;j<=ringVertices;j++)
                {
                    // A ring closed to a point (a lone divided vessel at the wound end: zero margin, no span) has no perimeter; 0/0 here made the
                    // whole ring NaN through the relief lookup (stages 9-13 after division).
                    var q=new Vector2(arc[k]/tile,around[k,ringVertices]>0?around[k,j]/around[k,ringVertices]*tiles:0);
                    coords[k,j]=q;reliefAt[k,j]=relief.GetPixelBilinear(q.x,q.y).g;
                }
                Parallel.For(0,n,k=>
                {
                var alongs=new float[at.Length];for(int vi=0;vi<at.Length;vi++)alongs[vi]=Vector3.Dot(at[vi][k]-centre[k],sides[k]);
                // Place across the vessels, the same number for the same place all along the fat: 2m on the vessel m, 2m+1 half way to the next.
                // half: the length of one such unit there.
                float[] order=null;int[] owner=null;if(course!=null){order=(float[])alongs.Clone();owner=new int[order.Length];for(int m=0;m<owner.Length;m++)owner[m]=m;Array.Sort(order,owner);}
                // Near a vessel the unit is that of its closer side on both of them: with a unit for each side the drawn vessel jumped in width where a row of vertices went over from one side to the other (N528).
                float Across(float x,out float half)
                {
                    int m=0;while(m+1<order.Length&&x-order[m]>order[m+1]-x)m++;float left=m>0?(order[m]-order[m-1])/2:cordWidth,right=m+1<order.Length?(order[m+1]-order[m])/2:cordWidth;
                    half=Mathf.Max(Mathf.Min(left,right),1e-6f);float own=x-order[m],side=Mathf.Max(own<0?left:right,1e-6f),d=Mathf.Abs(own),near=0.6f*half;
                    return 2*m+Mathf.Sign(own)*Mathf.Min(1,d<=near?d/half:0.6f+0.4f*(d-near)/Mathf.Max(side-near,1e-6f));
                }
                for(int j=0;j<=ringVertices;j++)
                {
                    // Lobule relief fades in over headLength too: at full height it folded over the thinned wound end into stacked bright shell
                    // edges (HILUM-CAPTURE-27). Relief and outline lobes fall with keep squared towards the hilum, so the translucent lobed
                    // fat edge in front of the spleen's upper border no longer reads as bites out of the spleen (HILUM-CAPTURE-27/28).
                    float reliefL=reliefAt[k,j];var point=ring[k,j]+bulge[k,j]+outward[k,j]*lobuleHeight*keep[k]*keep[k]*cordKeep[k]*headFade[k]*Mathf.SmoothStep(0,1,arc[k]/headLength)*reliefL;
                    // Towards the hilum the limit is measured from the vessels' own curve instead of the centre: the fat's end turns back
                    // sharply there, and measured from the centre the limit pressed the concave hilum end straight, so between two branches
                    // it hung below the organ's edge as an orange wedge (#225, stages 8 and 9).
                    float nearHilum=hilar[last]?1-Mathf.SmoothStep(0,1,(arc[n-1]-arc[k])/hilumTaper):0;var origin=centre[k]+(nearHilum>0?(sides[k]*lateral[k,j]+Spine(k,lateral[k,j]))*nearHilum:Vector3.zero);
                    float into=Vector3.Dot(point-origin,inward[k]);if(into>0&&reach[k]<float.MaxValue)point-=inward[k]*(into-reach[k]*(float)Math.Tanh(into/reach[k]));
                    points[k,j]=point;
                    // Course weight: 1 over a vessel (within one vessel radius across the fat), fading to 0 one radius further out.
                    // Fine side twigs leave each vessel (R1 C, R8). They are 1 mm wide and the vertices lie 1.8 mm apart, so DCL/WetTissue draws
                    // them at every pixel from two numbers kept here: the place across the vessels and the length along them in twig spacings
                    // (#212 N36; before, each twig was a soft patch about 4 mm wide). Pass 3: over a lobule
                    // the main vessel dims by at most half the lobe depth. It keeps its own width: it once widened up to twice its radius
                    // where its cord sinks, to read through while its edge was blurred; with a clear edge that made it a string of beads.
                    // Stage 22: in the lobule creases of the relief map (below membraneThreshold) the course weight rises by up to
                    // membraneVesselBoost, so vessels read through the thin membrane between lobules (R1 C, R8).
                    // Stage 18: each vessel band has its own calibre (plus or minus calibreVariation, fixed noise per vessel) and narrows to
                    // hilumCalibre of its width from taperStart of the run to the hilum. Branches at the hilum (passes 1-3) were dropped: the
                    // per-vertex overlay (about 1.8 mm vertex spacing at 64 ring vertices) cannot show 1 mm branches apart, so they merged into wide
                    // bands, and 128 ring vertices added dark smudges in the troughs (HILUM-CAPTURE-123..128, README 4af).
                    // The vertex keeps the place across the vessels and, in the same unit, the radius of the nearest one; DCL/WetTissue draws the edge from
                    // the two at every pixel. The faded weight itself, spread between vertices 1.8 mm apart, showed each vessel as a blurred and
                    // stepped stripe, and the distance from the vessel lost a thin one that ran between two vertices (#212 N36).
                    if(course!=null)
                    {
                        float place=Across(lateral[k,j],out float half);int vi=owner[Mathf.Clamp(Mathf.RoundToInt(place/2),0,owner.Length-1)];float sunk=cordLobeWavelength>0?Mathf.Clamp01(2*Mathf.PerlinNoise(arc[k]/cordLobeWavelength,vi)-0.5f):1;
                        float shown=(vesselRadii!=null&&first+vi<vesselRadii.Count?vesselRadii[first+vi]:vesselRadius)*(1+calibreVariation*(2*Mathf.Clamp01(2*Mathf.PerlinNoise(vi+0.5f,0.5f)-0.5f)-1))*Mathf.Lerp(1,hilumCalibre,hilar[last]&&taperStart<1&&arc[n-1]>0?Mathf.SmoothStep(0,1,(arc[k]/arc[n-1]-taperStart)/(1-taperStart)):0);
                        course[k,j]=new Vector4(shown/half,(1-cordLobeDepth/2*(1-sunk))*(1+membraneVesselBoost*Mathf.InverseLerp(membraneThreshold,0,reliefL)),place,arc[k]/branchSpacing);
                    }
                    if(j<ringVertices&&floor!=null)lift[k,j]=Mathf.Max(0,floor(point,point.y)-point.y);
                }
                });
                // The floor is also read a quarter and half way to each neighbouring vertex along the run and round the ring: a narrow ridge
                // between samples (the support pad's rolled edge at the wound) otherwise stood up through the fat (Pharaoh stage 9, #232 review).
                // The half-way heights serve both neighbours, so each is read once.
                var midAlong=Room(ref midAlongRoom,n,ringVertices);var midRound=Room(ref midRoundRoom,n,ringVertices);
                if(floor!=null)Parallel.For(0,n,k=>{for(int j=0;j<ringVertices;j++){int after=(j+1)%ringVertices;float own=points[k,j].y+lift[k,j];midRound[k,j]=floor(Vector3.Lerp(points[k,j],points[k,after],0.5f),Mathf.Min(own,points[k,after].y+lift[k,after]));if(k+1<n)midAlong[k,j]=floor(Vector3.Lerp(points[k,j],points[k+1,j],0.5f),Mathf.Min(own,points[k+1,j].y+lift[k+1,j]));}});
                if(floor!=null)Parallel.For(0,n,k=>{for(int j=0;j<ringVertices;j++)
                {
                    var from=points[k,j];float high=lift[k,j];
                    void Toward(int kk,int jj,float middle){high=Mathf.Max(high,floor(Vector3.Lerp(from,points[kk,jj],0.25f),from.y+high)-from.y);high=Mathf.Max(high,middle-from.y);}
                    int before=(j+ringVertices-1)%ringVertices;if(k>0)Toward(k-1,j,midAlong[k-1,j]);if(k+1<n)Toward(k+1,j,midAlong[k,j]);Toward(k,before,midRound[k,before]);Toward(k,(j+1)%ringVertices,midRound[k,j]);lift[k,j]=high;
                }});
                var rawLift=lift;  // the passes write to their own two arrays
                for(int pass=0;pass<floorSmoothing;pass++)
                {
                    var next=pass%2==0?Room(ref smoothRoomA,n,ringVertices):Room(ref smoothRoomB,n,ringVertices);var now=lift;
                    Parallel.For(0,n,k=>{for(int j=0;j<ringVertices;j++){float sum=0;int m=0;for(int dk=-1;dk<=1;dk++){int kk=k+dk;if(kk<0||kk>=n)continue;for(int dj=-1;dj<=1;dj++){sum+=now[kk,(j+dj+ringVertices)%ringVertices];m++;}}next[k,j]=sum/m;}});
                    lift=next;
                }
                // The mean may not sink a vertex below its own floor clearance: over a narrow pad crest it did, and the pad showed through
                // the fat by up to 4.75 mm (Pharaoh stage 9, #232 review). Only such vertices are raised, back to their unsmoothed lift.
                for(int k=0;k<n;k++)for(int j=0;j<ringVertices;j++)lift[k,j]=Mathf.Max(lift[k,j],rawLift[k,j]);
                for(int k=0;k<n;k++)for(int j=0;j<=ringVertices;j++)
                {
                    v.Add(points[k,j]+Vector3.up*lift[k,j%ringVertices]);uv.Add(coords[k,j]);courseWeights?.Add(course[k,j]);
                    if(k>0&&j<ringVertices){int aa=start+(k-1)*(ringVertices+1)+j,bb=aa+1,cc=aa+ringVertices+1,dd=cc+1;Triangle(aa,bb,cc);Triangle(bb,dd,cc);}
                }
                // The head cap fans from the centroid of the wound-end ring; the tail cap from the spine at x = 0. A run
                // that ends at the hilum closes onto the vessels with zero margin and gets no end cap: fanned from the vessels' mean
                // point, which lies proud of the concave hilum, it drew the rim (HILUM-CAPTURE-21).
                var apex=Vector3.zero;for(int j=0;j<ringVertices;j++)apex+=ring[0,j]/ringVertices;
                int end=start+(n-1)*(ringVertices+1);
                // Both windings: one-sided, the head cap was culled from outside and the wound end showed as a hollow bright ring (HILUM-CAPTURE-26..29).
                // No head cap once the fat closes onto the vessels at the wound end (keep 0): its ring lies on the line of vessel origins
                // and the fan's zero-area triangles drew thin dark dashed lines across the omentum (HILUM-CAPTURE-38..40).
                if(keep[0]>0){int head=Add(apex,Vector2.zero);courseWeights?.Add(Vector4.zero);for(int j=0;j<ringVertices;j++){Triangle(head,start+j+1,start+j);Triangle(head,start+j,start+j+1);}}
                if(!hilar[last]){int tail=Add(centre[n-1]+Spine(n-1,0),new Vector2(arc[n-1]/tile,0));courseWeights?.Add(Vector4.zero);for(int j=0;j<ringVertices;j++)Triangle(tail,end+j,end+j+1);}
                runs?.Store(first,last,runStart,runTriangles,v,uv,t,courseWeights);
            }
            mesh.Clear();mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.SetTriangles(t,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        // Tileable relief/colour maps for Ligament (educational approximation). Lobules are billow noise |2n-1| of periodic
        // Perlin noise with tile/wavelength cells per tile, mixed (octaveWeight) with a transposed octave octaveRatio times denser
        // so lobule size and height vary instead of a regular grid (HILUM-CAPTURE-09), normalised to 0..1 (0 in the creases
        // between lobules). Creases are
        // tinted towards tint (pink-red between fat lobules, R1/R2) by tintFraction*(1-lobule)^2 and are less glossy
        // (smoothMin..smoothMax). A second, coarser periodic field opens windows above windowThreshold where opacity falls from
        // alpha to windowAlpha, so only some vessels show through. gloss holds metallic 0 (R), relief (G) and smoothness (A).
        // Perlin noise blended with its copies one period away, so the field repeats at u,v = 0 and 1.
        // Unity's Mathf.PerlinNoise is mirrored about 0 (p(-x,y)=p(x,y), measured 2026-12-15), so the corner terms at x-cells mirrored the
        // tile about its centre and every Periodic map was symmetric in u and w. All four terms are now read one tile further on (x+cells
        // and x), so no argument is negative; the four corners still meet, so the map still tiles.
        static float Periodic(float u,float w,float cells){float x=u*cells,y=w*cells;return Mathf.PerlinNoise(x+cells,y+cells)*(1-u)*(1-w)+Mathf.PerlinNoise(x,y+cells)*u*(1-w)+Mathf.PerlinNoise(x+cells,y)*(1-u)*w+Mathf.PerlinNoise(x,y)*u*w;}
        // Periodic's bilinear blend of four independent samples narrows their spread towards the tile centre (to half there), so a
        // fixed threshold on it opened most of the ligament window (Pharaoh omentum see-through at p8, POSTF13 F2, from #247).
        // Dividing the offset from 0.5 by the weights' root sum of squares keeps one sample's spread everywhere; only the window
        // field uses it, so the lobule, glint and sheen maps keep their #247 contrast.
        static float PeriodicEven(float u,float w,float cells){float a=(1-u)*(1-w),b=u*(1-w),c=(1-u)*w,d=u*w;return 0.5f+(Periodic(u,w,cells)-0.5f)/Mathf.Sqrt(a*a+b*b+c*c+d*d);}
        // Tileable wet-capsule maps for DCL/CapsuleSurface (educational approximation, stage 5, R1 C/R2/R3 photo comparison
        // 2026-11-11, nothing measured). wet (linear) RGB multiplies the vertex colour: a fine speckle of speckleWavelength cells
        // darkens by up to speckleDarkening (red and dark red mixed finely), and an uneven blood/fluid film, a filmOctaves-octave
        // sum (each octave filmOctaveRatio times finer and filmOctaveWeight times weaker, alternately transposed) normalised to 0..1
        // and smoothstepped above filmThreshold, tints towards filmTint. One thresholded octave drew worm-like film shapes that the
        // gloss contrast showed as red arcs and cells (HILUM-CAPTURE-18/20); the octave sum gives irregular clouds. A holds that film mask; the shader
        // raises smoothness towards its film smoothness there, so the gloss breaks into small sharp highlights instead of one sheen.
        // normal is tangent space (R=x, G=y, A=1): the fluid film surface undulates (bumpHeight*bump, central differences over wrapped
        // texels) and the normal is blended towards flat by the film mask, so the bare capsule stays smooth and taut and no outline
        // forms where the film starts. Differentiating a film height step drew ring outlines at every film edge (HILUM-CAPTURE-18).
        // Lamp glints for the wet film (educational approximation, stage 7): a surgical lamp is many small sources, so a wet
        // capsule mirrors many small sharp points across its whole face (R1 C, R3), while one scene key light gives only one
        // highlight, which a broad flat face never meets (semi-matte centre, HILUM-CAPTURE-33). count soft discs of angular radius
        // size, laid on a golden-angle spiral within cone of the vertical, are drawn into a cubemap; DCL/CapsuleSurface reads it
        // along the reflection vector and adds it on the film only, so the film's undulation breaks it into scattered glints
        // without any extra relief (orange peel, HILUM-CAPTURE-16). On the lesion the vertex smoothness is lower and the glints fade out:
        // its small bumps mirror every lamp and read as glitter (#225). Not a lighting change; brightness is _GlintIntensity.
        // Display-only greater omentum (stage 8b, educational approximation, R1 Fig. 1E, R2 Fig. 3C, R3; nothing measured): one
        // translucent sheet just under the hilar vessel origins inside the wound, from xFrom (under the hilar-side wall) to an
        // irregular free edge at edgeX +- edgeAmplitude (Perlin along z), so the organs show beyond it. Its vessels form a branching
        // tree (OmentumVessels): trunks run from the greater-curvature side towards the free edge and split into angled branches,
        // never closing loops (the first ridged-noise lace drew worm lines and rings, HILUM-CAPTURE-38). Fat rises along every vessel
        // as a lobed band (Gaussian of the distance to the path, width varied by lobule noise) by bandHeight, with a fat mass of
        // massHeight around the vessel origins where the ligament fat starts; the same field drives the lace maps (OmentumMaps).
        // The sheet undulates by foldHeight (Perlin, foldWavelength). surface(x,z) is the omentum level; not interactive, no motion.
        // Stage 8c: each path carries its band width at start and tip (widths: trunks 1 -> tipRatio, branches branchScale -> branchScale*tipRatio),
        // and branch angles vary by +-angleJitter (Perlin), so the bands curve, thin towards their tips and do not repeat a regular V
        // fan (HILUM-CAPTURE-39 read as straight ribs of folded paper).
        public static List<Vector2[]> OmentumVessels(float centreZ,float halfLength,float xFrom,float xTo,int trunks,float span,float meander,float meanderWavelength,float branchAngle,float branchFirst,float branchSecond,int stations,float tipRatio,float branchScale,float angleJitter,List<Vector2> widths,int twigs=0,float twigLength=0,float trunkJitter=0,int links=0)
        {
            // twigs (stage 9d): short side branches of twigLength (along the run) spaced evenly along each trunk, alternating sides,
            // drawn at tipRatio width; short enough not to reach a neighbouring trunk. The stage-8 sheet passes none.
            var lines=new List<Vector2[]>();
            Vector2[] Run(float x0,float z0,float slope,float row,float xEnd)
            {
                var p=new Vector2[stations+1];for(int i=0;i<=stations;i++){float x=Mathf.Lerp(x0,xEnd,(float)i/stations);p[i]=new Vector2(x,z0+slope*(x-x0)+meander*(2*Mathf.PerlinNoise(x/meanderWavelength,row)-1));}return p;
            }
            for(int k=0;k<trunks;k++)
            {
                // trunkJitter (#225 Goal A, 2026-12-21): each trunk moves off its even slot by up to trunkJitter of the slot spacing
                // (Perlin per trunk), so the trunks do not repeat at an even spacing. The stage-8 sheet passes none.
                float z=centreZ+halfLength*span*(2*(k+.5f+trunkJitter*(2*Mathf.PerlinNoise(k*1.37f+.31f,7.1f)-1))/trunks-1),side=k%2==0?1:-1;var trunk=Run(xFrom,z,0,k,xTo);lines.Add(trunk);widths.Add(new Vector2(1,tipRatio));
                foreach(var (at,sign) in new[]{(branchFirst,side),(branchSecond,-side)})
                {
                    int i=Mathf.RoundToInt(at*stations);var start=trunk[i];float angle=branchAngle*(1+angleJitter*(2*Mathf.PerlinNoise(k+at,at)-1));lines.Add(Run(start.x,start.y-meander*(2*Mathf.PerlinNoise(start.x/meanderWavelength,k+at)-1),sign*Mathf.Tan(angle),k+at,xTo));widths.Add(new Vector2(branchScale,branchScale*tipRatio));
                }
                for(int t=0;t<twigs;t++)
                {
                    float at=(t+1f)/(twigs+1);int i=Mathf.RoundToInt(at*stations);var start=trunk[i];float angle=branchAngle*(1+angleJitter*(2*Mathf.PerlinNoise(k+at,at+1)-1));
                    float end=start.x+Mathf.Sign(xTo-start.x)*Mathf.Min(twigLength,Mathf.Abs(xTo-start.x));lines.Add(Run(start.x,start.y-meander*(2*Mathf.PerlinNoise(start.x/meanderWavelength,k+at+1)-1),(t%2==0?-side:side)*Mathf.Tan(angle),k+at+1,end));widths.Add(new Vector2(tipRatio,tipRatio*tipRatio));
                }
            }
            // links (#225 Goal A net, 2026-12-21): live omentum vessels join into a net, not separate trees. Each pair of neighbouring
            // trunks gets `links` thin connecting vessels (tipRatio width) from a station on one trunk to a slightly offset station on
            // the next, at Perlin-jittered positions, bowed sideways by meander. The stage-8 sheet passes none.
            for(int k=0;k+1<trunks&&links>0;k++)
            {
                Vector2[] a=lines[TrunkIndex(k)],b=lines[TrunkIndex(k+1)];
                for(int l=0;l<links;l++)
                {
                    float at=Mathf.Clamp((l+.5f+.35f*(2*Mathf.PerlinNoise(k*2.3f+l,3.7f)-1))/links,.05f,.95f),shift=.12f*(2*Mathf.PerlinNoise(k*1.9f+l,5.3f)-1);
                    var p0=a[Mathf.RoundToInt(at*stations)];var p1=b[Mathf.RoundToInt(Mathf.Clamp01(at+shift)*stations)];var n=new Vector2(-(p1-p0).y,(p1-p0).x).normalized;
                    var p=new Vector2[stations/2+1];for(int i=0;i<p.Length;i++){float t=(float)i/(p.Length-1);p[i]=Vector2.Lerp(p0,p1,t)+n*meander*Mathf.Sin(Mathf.PI*t)*(2*Mathf.PerlinNoise(k+l*.7f,t*3)-1);}
                    lines.Add(p);widths.Add(new Vector2(tipRatio,tipRatio));
                }
            }
            int TrunkIndex(int k)=>k*(3+twigs);
            return lines;
        }
        // Distance to the nearest vessel path, and that path's band width scale at the nearest point (start -> tip).
        internal static float VesselDistance(float x,float z,List<Vector2[]> lines,List<Vector2> widths,out float scale)
        {
            var p=new Vector2(x,z);float best=float.MaxValue;scale=1;
            for(int l=0;l<lines.Count;l++){var line=lines[l];for(int i=0;i+1<line.Length;i++){var a=line[i];var b=line[i+1];float t=Mathf.Clamp01(Vector2.Dot(p-a,b-a)/Mathf.Max((b-a).sqrMagnitude,float.Epsilon)),d=Vector2.Distance(p,a+(b-a)*t);if(d<best){best=d;scale=Mathf.Lerp(widths[l].x,widths[l].y,(i+t)/(line.Length-1));}}}
            return best;
        }
        // The paths have few stations (about 14 mm apart on the long ones), and from close up every station was a corner. The drawn line is a smooth
        // curve through the same stations; the relief and the contact keep the straight pieces, at most about a millimetre beside it (2026-12-28).
        static Vector2[] Rounded(Vector2[] line)
        {
            const int cuts=5;int n=line.Length-1;if(n<2)return line;var p=new Vector2[n*cuts+1];
            Vector2 At(int i)=>i<0?2*line[0]-line[1]:i>n?2*line[n]-line[n-1]:line[i];
            for(int i=0;i<n;i++)for(int k=0;k<cuts;k++){float t=(float)k/cuts;Vector2 a=At(i-1),b=At(i),c=At(i+1),d=At(i+2);p[i*cuts+k]=.5f*(2*b+(c-a)*t+(2*a-5*b+4*c-d)*t*t+(3*b-a-3*c+d)*t*t*t);}
            p[n*cuts]=line[n];return p;
        }
        // Thin side vessels for the pictures of the sheet only: from every path, at uneven steps and to both sides, one leaves at a slant, bends along the
        // path and ends in the membrane. Bare parallel trunks read as painted stripes from close up (2026-12-28).
        internal static void FineVessels(List<Vector2[]> lines,List<Vector2> widths,float step,float length,float width)
        {
            int count=lines.Count;
            for(int l=0;l<count;l++)
            {
                var line=lines[l];float next=step*(.3f+Mathf.PerlinNoise(l*3.7f,.4f)),run=0;int side=l%2==0?1:-1,made=0;
                for(int i=0;i+1<line.Length;i++)
                {
                    float piece=Vector2.Distance(line[i],line[i+1]);
                    while(run+piece>next&&piece>0)
                    {
                        float vary=Mathf.PerlinNoise(l*5.3f+made*1.7f,9.1f),reach=length*(.4f+1.2f*vary);var along=(line[i+1]-line[i])/piece;var across=new Vector2(-along.y,along.x)*side;var from=line[i]+along*(next-run);
                        var twig=new Vector2[7];for(int k=0;k<twig.Length;k++){float t=(float)k/(twig.Length-1);twig[k]=from+(along*(.45f*t+.45f*t*t)+across*(.8f*t-.25f*t*t))*reach+across*(.12f*reach*t*(2*Mathf.PerlinNoise(l+made*2.1f,t*4)-1));}
                        lines.Add(twig);widths.Add(new Vector2(width,width*.3f));side=-side;made++;next+=step*(.5f+vary);
                    }
                    run+=piece;
                }
            }
        }
        static float OmentumMass(float x,float z,IList<Vector3> origins,float radius)
        {
            float best=float.MaxValue;for(int i=0;i+1<origins.Count;i++){var a=new Vector2(origins[i].x,origins[i].z);var b=new Vector2(origins[i+1].x,origins[i+1].z);var p=new Vector2(x,z);float t=Mathf.Clamp01(Vector2.Dot(p-a,b-a)/Mathf.Max((b-a).sqrMagnitude,float.Epsilon));best=Mathf.Min(best,Vector2.Distance(p,a+(b-a)*t));}
            return Mathf.Exp(-best*best/(radius*radius));
        }
        // Fat band along the vessels: Gaussian of the distance, width varied by +-lobule with Perlin noise of lobuleWavelength, so the
        // band is a chain of small lobes rather than an even tube.
        internal static float OmentumFat(float x,float z,float distance,float bandWidth,float lobule,float lobuleWavelength)
        {
            float w=Mathf.Max(bandWidth*(1+lobule*(2*Mathf.PerlinNoise(x/lobuleWavelength,z/lobuleWavelength)-1)),float.Epsilon);return Mathf.Exp(-distance*distance/(w*w));
        }
        public static void Omentum(Mesh mesh,Func<float,float,float> surface,float centreZ,float halfLength,float xFrom,float edgeX,float edgeAmplitude,float edgeWavelength,int stationsX,int stationsZ,float membraneThickness,float bandHeight,float bandWidth,float lobule,float lobuleWavelength,List<Vector2[]> vessels,List<Vector2> widths,float foldHeight,float foldWavelength,IList<Vector3> origins,float massHeight,float massRadius,float edgeTaper=0,Func<float,float,float,float> settle=null)
        {
            // Stage 11: the fat bands and origin mass thin out over edgeTaper before the free edge (full height to the cut edge stood up as
            // yellow tents at a grazing view, HILUM-CAPTURE-60/61), and settle(x, z, y) may move a vertex (organ contact).
            // Stage 20 (2026-11-20): the band height also follows the vessel width scale (trunk to tip, branch scale), as the band width
            // already does, so the fat lies as low streaks that thin out along the branches instead of even root-like ridges (R5/R6, README 4aj).
            // Startup (2026-12-12): vertices are pure functions of their station (read-only surface/settle lookups), so rows run in parallel
            // into arrays; triangles are added in the original order.
            int columns=stationsX+1;var v=new Vector3[(stationsZ+1)*columns];var uv=new Vector2[v.Length];var t=new List<int>();
            Parallel.ForEach(Partitioner.Create(0,stationsZ+1),rows=>{for(int iz=rows.Item1;iz<rows.Item2;iz++)for(int ix=0;ix<=stationsX;ix++)
            {
                float z=centreZ+halfLength*(2f*iz/stationsZ-1),edge=OmentumEdge(z,edgeX,edgeAmplitude,edgeWavelength),x=Mathf.Lerp(xFrom,edge,(float)ix/stationsX);
                float dist=VesselDistance(x,z,vessels,widths,out float scale),fat=OmentumFat(x,z,dist,bandWidth*scale,lobule,lobuleWavelength),mass=OmentumMass(x,z,origins,massRadius);
                float fade=edgeTaper>0?Mathf.SmoothStep(0,1,(edge-x)/edgeTaper):1,height=membraneThickness+fade*(bandHeight*scale*fat+massHeight*mass)+foldHeight*(2*Mathf.PerlinNoise(x/foldWavelength,z/foldWavelength)-1),y=surface(x,z)+height;
                v[iz*columns+ix]=new Vector3(x,settle!=null?settle(x,z,y):y,z);uv[iz*columns+ix]=new Vector2(x,z);
            }});
            for(int iz=1;iz<=stationsZ;iz++)for(int ix=1;ix<=stationsX;ix++){int d=iz*columns+ix,c=d-1,b=d-columns,a=b-1;t.AddRange(new[]{a,c,b,b,c,d});}
            mesh.Clear();mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.SetTriangles(t,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        static float OmentumEdge(float z,float edgeX,float amplitude,float wavelength)=>edgeX+amplitude*(2*Mathf.PerlinNoise(z/wavelength,0)-1);
        // Free edge of the omentum (#225): the mesh ends in one clean line, which read as a sheet cut with a knife across the bowel; the live
        // edge is irregular and thin, with small fat lobules along it. The lace is cut back from the mesh border by up to notch (two octaves
        // of Perlin noise along the border), thins to nothing over rim, and carries scattered round fat patches inside that line. Applied after
        // the map cache, so the cached maps are unchanged.
        public static void FrayOmentumEdge(Texture2D lace,float xMin,float xMax,float zMin,float zMax,float edgeX,float amplitude,float wavelength,float notch,float notchWavelength,float rim,Color fat,float fatAlpha)
        {
            if(!(notch>=0)||!(notchWavelength>0)||!(rim>0))throw new ArgumentException("Invalid omentum edge");
            var px=lace.GetPixels();int w=lace.width,h=lace.height;
            Parallel.ForEach(Partitioner.Create(0,h),rows=>{for(int y=rows.Item1;y<rows.Item2;y++)for(int x=0;x<w;x++)
            {
                float wx=Mathf.Lerp(xMin,xMax,(x+.5f)/w),wz=Mathf.Lerp(zMin,zMax,(y+.5f)/h);
                float d=Mathf.Min(OmentumEdge(wz,edgeX,amplitude,wavelength)-wx,Mathf.Min(wz-zMin,zMax-wz));if(d>notch+5*rim)continue;
                float n=(2*Mathf.PerlinNoise(wz/notchWavelength+wx/(3*notchWavelength),7.3f)+Mathf.PerlinNoise(2.3f*wz/notchWavelength,wx/notchWavelength+3.1f))/3;
                d-=notch*Mathf.Clamp01(2*n-.5f);
                    // Soft patches as long as they are wide: long across the edge and sharply bounded, they stood on the bowel as a row of see-through teeth (N287).
                float lobes=.55f*Mathf.SmoothStep(0,1,2.6f*Mathf.PerlinNoise(wx/(2.4f*rim)+11.7f,wz/(2.4f*rim))-1.1f),f=lobes*Mathf.SmoothStep(0,1,d/rim)*Mathf.SmoothStep(1,0,(d-2*rim)/(3*rim));
                var c=px[y*w+x];float a=Mathf.Lerp(c.a,fatAlpha,f);c=Color.Lerp(c,fat,f*(1-c.a));c.a=a*Mathf.SmoothStep(0,1,d/rim);px[y*w+x]=c;
            }});
            lace.SetPixels(px);lace.Apply();
        }
        // Lace maps for Omentum over [xMin,xMax] x [zMin,zMax] (UV0 = world x,z, scaled by the material). albedo: fat colour and
        // fatAlpha on the bands and the origin mass, membraneColor and membraneAlpha between them (the organs show through), and a
        // faint red vessel core within coreWidth of the path, buried in the fat (vesselFraction). gloss (linear): metallic 0 and
        // smoothness from membraneSmoothness up to fatSmoothness on the fat, broken by Perlin noise of breakupWavelength, so wet
        // highlights break up on the raised bands and the thin membrane stays dull (HILUM-CAPTURE-38 read as even plastic wrap).
        // Stage 19 (2026-11-20): the vessel core narrows with the same width scale as its fat band (trunk to tip, branch scale), so the
        // vessels taper into fine branches instead of one even 1 mm dark line everywhere (close-c against R6/R8; README 4ah).
        // Start-up stage 2 (2026-12-13): the lace and gloss maps (about 0.8 s each for the stage-6 veil and the stage-8 omentum) are pure functions
        // of these arguments, so their mipmapped texels are looked up in Resources/OmentumMapCache.bytes under a key of all of them (see StartupCache);
        // a miss draws them live. -surgeryWriteOmentumMapCache <file> records.
        const string MapCacheAlgorithm="omentum-maps.4";
        static StartupCache mapCache;
        internal enum OmentumPart{Veil,OnBowel,Greater}
        internal static void OmentumMaps(int size,float xMin,float xMax,float zMin,float zMax,List<Vector2[]> vessels,List<Vector2> widths,float bandWidth,float lobule,float lobuleWavelength,IList<Vector3> origins,float massRadius,float coreWidth,Color fat,Color membrane,Color vessel,float fatAlpha,float membraneAlpha,float vesselFraction,float membraneSmoothness,float fatSmoothness,float breakupWavelength,out Texture2D albedo,out Texture2D gloss,OmentumPart part=OmentumPart.Veil)
        {
            vessels=vessels?.ConvertAll(Rounded);
            mapCache??=new StartupCache("OmentumMapCache","omentum_maps","-surgeryWriteOmentumMapCache");
            string key;
            using(var k=new StartupCache.Key(MapCacheAlgorithm))
            {
                k.Add(size).Add(xMin).Add(xMax).Add(zMin).Add(zMax).Add(vessels?.ToArray()).Add(widths?.ToArray()).Add(bandWidth).Add(lobule).Add(lobuleWavelength);
                var o=new Vector3[origins.Count];origins.CopyTo(o,0);k.Add(o).Add(massRadius).Add(coreWidth).Add(new[]{fat,membrane,vessel}).Add(fatAlpha).Add(membraneAlpha).Add(vesselFraction);
                k.Add(membraneSmoothness).Add(fatSmoothness).Add(breakupWavelength);if(part!=OmentumPart.Veil)k.Add((int)part);key=k.Done();
            }
            var stored=mapCache.Find(key);
            if(stored!=null)
            {
                using var r=new System.IO.BinaryReader(new System.IO.MemoryStream(stored));
                albedo=new Texture2D(size,size,TextureFormat.RGBA32,true){name="Educational omentum lace",wrapMode=TextureWrapMode.Clamp};albedo.LoadRawTextureData(StartupCache.Read<byte>(r));albedo.Apply(false);
                gloss=new Texture2D(size,size,TextureFormat.RGBA32,true,true){name="Educational omentum gloss",wrapMode=TextureWrapMode.Clamp};gloss.LoadRawTextureData(StartupCache.Read<byte>(r));gloss.Apply(false);
                Debug.Log("DCL_STARTUP_CACHE omentum_maps HIT");return;
            }
            OmentumMapsLive(size,xMin,xMax,zMin,zMax,vessels,widths,bandWidth,lobule,lobuleWavelength,origins,massRadius,coreWidth,fat,membrane,vessel,fatAlpha,membraneAlpha,vesselFraction,membraneSmoothness,fatSmoothness,breakupWavelength,part,out albedo,out gloss);
            if(mapCache.Recording)
            {
                var buffer=new System.IO.MemoryStream();
                using(var w=new System.IO.BinaryWriter(buffer)){StartupCache.Write(w,albedo.GetRawTextureData<byte>().ToArray());StartupCache.Write(w,gloss.GetRawTextureData<byte>().ToArray());}
                mapCache.Store(key,buffer.ToArray());
            }
        }
        // N904: only the fat along the vessels could be seen, so every fork ended on the bowel like spread fingers. In life a thin web with a little fat
        // hangs between the branches and runs on past their ends. Where fat lies on both sides within web metres the sheet becomes a clear film of that
        // fat; away from fat it stays as it was. Display choices: reach and webAlpha.
        static void OmentumWeb(Texture2D lace,float width,float height,Color fat,float fatAlpha,float membraneAlpha)
        {
            const float web=0.007f,webAlpha=0.42f;int w=lace.width,h=lace.height;var px=lace.GetPixels();var share=new float[w*h];var part=new float[w*h];
            for(int i=0;i<px.Length;i++)share[i]=Mathf.Clamp01((px[i].a-membraneAlpha)/Mathf.Max(fatAlpha-membraneAlpha,1e-4f));
            // Two box means over each direction: a soft mean of the fat around a place.
            void Mean(float[] from,float[] to,int lines,int length,int line,int step,int reach)=>Parallel.For(0,lines,l=>
            {
                float sum=0;int at=l*line;for(int i=0;i<=reach&&i<length;i++)sum+=from[at+i*step];
                for(int i=0;i<length;i++){to[at+i*step]=sum/(2*reach+1);if(i+reach+1<length)sum+=from[at+(i+reach+1)*step];if(i-reach>=0)sum-=from[at+(i-reach)*step];}
            });
            int rx=Mathf.Max(1,Mathf.RoundToInt(web/width*w/2)),ry=Mathf.Max(1,Mathf.RoundToInt(web/height*h/2));var near=(float[])share.Clone();
            for(int pass=0;pass<2;pass++){Mean(near,part,h,w,w,1,rx);Mean(part,near,w,h,1,w,ry);}
            for(int i=0;i<px.Length;i++)
            {
                float film=Mathf.SmoothStep(0,1,(near[i]-.06f)/.3f)*(1-share[i]);if(film<=0)continue;
                var c=px[i];float a=Mathf.Max(c.a,Mathf.Lerp(c.a,webAlpha*fatAlpha,film));c=Color.Lerp(c,fat,.6f*film);c.a=a;px[i]=c;
            }
            lace.SetPixels(px);lace.Apply();
        }
        // N800: the fat of the drawn sheet. Every vessel carries its own band and the fullest one counts: with the band of the nearest vessel alone the
        // width jumped where a trunk met a thin branch, and the fat was torn there in steps. The band is made of lobules of about 3 mm with a clear
        // border, thick and thin by turns; the even fade on both sides of the vessel looked like a glow. round: 0 in the furrow between lobules, 1 on top.
        static float LobedFat(float x,float z,List<Vector2[]> lines,List<Vector2> widths,float bandWidth,float coreWidth,float texel,float lobule,float lobuleWavelength,out float ink,out float round)
        {
            var p=new Vector2(x,z);float near=float.MaxValue;ink=0;
            for(int l=0;l<lines.Count;l++){var line=lines[l];for(int i=0;i+1<line.Length;i++){var a=line[i];var b=line[i+1];float t=Mathf.Clamp01(Vector2.Dot(p-a,b-a)/Mathf.Max((b-a).sqrMagnitude,float.Epsilon)),d=Vector2.Distance(p,a+(b-a)*t),scale=Mathf.Lerp(widths[l].x,widths[l].y,(i+t)/(line.Length-1)),core=coreWidth*scale,drawn=Mathf.Max(core,1.3f*texel);
                near=Mathf.Min(near,d/Mathf.Max(scale,1e-4f));if(d<drawn)ink=Mathf.Max(ink,Mathf.Sqrt(core/drawn)*Mathf.SmoothStep(1,0,d/drawn));}}
            const float cell=.003f;int cx=Mathf.FloorToInt(x/cell),cz=Mathf.FloorToInt(z/cell);float first=9,second=9;
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++){float sx=Mathf.Sin((cx+i)*127.1f+(cz+j)*311.7f)*437.585f,sz=Mathf.Sin((cx+i)*269.5f+(cz+j)*183.3f)*437.585f,far=new Vector2(cx+i+sx-Mathf.Floor(sx)-x/cell,cz+j+sz-Mathf.Floor(sz)-z/cell).magnitude;if(far<first){second=first;first=far;}else if(far<second)second=far;}
            round=Mathf.SmoothStep(0,1,(second-first)/.45f);
            return Mathf.SmoothStep(0,1,(OmentumFat(x,z,near,bandWidth,lobule,lobuleWavelength)*(.8f+.4f*Mathf.Clamp01(1.1f-first))-.25f)/.55f);
        }
        // The fat lay along each vessel in one even width, like a marker line. In life it comes in patches: broad here, a thin streak or none there, and it thins out
        // to its edge (N963). Noise over one centimetre and four millimetres takes it away from the edge inwards. Display choice.
        static float Uneven(float f,float x,float z)
        {
            float n=.65f*Mathf.PerlinNoise(x/.011f+7.3f,z/.011f+2.1f)+.35f*Mathf.PerlinNoise(x/.004f+3.7f,z/.004f+9.4f),cut=.75f*Mathf.SmoothStep(1,0,(n-.3f)/.35f);
            return Mathf.SmoothStep(0,1,(f-cut)/(1-cut))*Mathf.Lerp(.35f,1,Mathf.SmoothStep(0,1,(n-.25f)/.2f));
        }
        static void OmentumMapsLive(int size,float xMin,float xMax,float zMin,float zMax,List<Vector2[]> vessels,List<Vector2> widths,float bandWidth,float lobule,float lobuleWavelength,IList<Vector3> origins,float massRadius,float coreWidth,Color fat,Color membrane,Color vessel,float fatAlpha,float membraneAlpha,float vesselFraction,float membraneSmoothness,float fatSmoothness,float breakupWavelength,OmentumPart part,out Texture2D albedo,out Texture2D gloss)
        {
            var c=new Color[size*size];var g=new Color[size*size];
            // Under the lamps the yellow of the hilar fat burnt out to a neon yellow on these thin strands; seen thin, fat is cream (N963). Display choice.
            var cream=part==OmentumPart.Veil?fat:Color.Lerp(fat,new Color(.86f,.74f,.64f),.6f);
            // A vessel narrower than the map's texels was hit by some of them and missed by others, so it broke into dashes and steps. The core
            // reaches at least 1.3 texels to each side, and is paler in return, so a thin vessel stays a faint, whole line.
            float texel=Mathf.Max(xMax-xMin,zMax-zMin)/size;
            // Startup (2026-12-12): pixels are independent pure functions of (x, y), so rows run in parallel with unchanged results.
            Parallel.ForEach(Partitioner.Create(0,size),rows=>{for(int y=rows.Item1;y<rows.Item2;y++)for(int x=0;x<size;x++)
            {
                float wx=Mathf.Lerp(xMin,xMax,(x+.5f)/size),wz=Mathf.Lerp(zMin,zMax,(y+.5f)/size);
                float f=Mathf.Max(LobedFat(wx,wz,vessels,widths,bandWidth,coreWidth,texel,lobule,lobuleWavelength,out float ink,out float round),OmentumMass(wx,wz,origins,massRadius));
                if(part!=OmentumPart.Veil)f=Uneven(f,wx,wz);
                var col=Color.Lerp(Color.Lerp(membrane,cream*(.9f+.1f*round),f),vessel,vesselFraction*ink);col.a=Mathf.Lerp(membraneAlpha,fatAlpha,f);c[y*size+x]=col;
                g[y*size+x]=new Color(0,0,0,Mathf.Lerp(membraneSmoothness,fatSmoothness,f*Mathf.PerlinNoise(wx/breakupWavelength,wz/breakupWavelength)));
            }});
            albedo=new Texture2D(size,size,TextureFormat.RGBA32,true){name="Educational omentum lace",wrapMode=TextureWrapMode.Clamp};albedo.SetPixels(c);albedo.Apply();if(part==OmentumPart.Greater)OmentumWeb(albedo,xMax-xMin,zMax-zMin,cream,fatAlpha,membraneAlpha);
            gloss=new Texture2D(size,size,TextureFormat.RGBA32,true,true){name="Educational omentum gloss",wrapMode=TextureWrapMode.Clamp};gloss.SetPixels(g);gloss.Apply();
        }
        // Shared omentum material (stages 8 and 9): Standard fade with depth write like the ligament fat, lace albedo/alpha and gloss
        // map over [xMin,xMax] x [zMin,zMax] of UV0 (world x,z), so the stage-6 exploration veil and the stage-7 omentum are one tissue.
        public static Material OmentumMaterial(Texture2D lace,Texture2D gloss,float smoothness,float metallic,float xMin,float xMax,float zMin,float zMax)
        {
            var m=new Material(Shader.Find("DCL/StandardLit")){color=Color.white,mainTexture=lace,mainTextureScale=new Vector2(1/(xMax-xMin),1/(zMax-zMin)),mainTextureOffset=new Vector2(-xMin/(xMax-xMin),-zMin/(zMax-zMin))};
            m.SetFloat("_Glossiness",smoothness);m.SetFloat("_Metallic",metallic);m.SetTexture("_MetallicGlossMap",gloss);m.SetFloat("_Breathe",1);m.SetFloat("_TakesBlood",1);m.EnableKeyword("_METALLICGLOSSMAP");
            m.SetFloat("_GlossSpread",1);m.SetFloat("_Mode",2);m.SetInt("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);m.SetInt("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);m.SetInt("_ZWrite",1);m.EnableKeyword("_ALPHABLEND_ON");m.renderQueue=(int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }
        public static Cubemap GlintCube(int faceSize,int count,float cone,float size)
        {
            var lamps=new Vector3[count];float golden=Mathf.PI*(3-Mathf.Sqrt(5));
            for(int i=0;i<count;i++){float polar=cone*Mathf.Sqrt((i+.5f)/count),azimuth=i*golden;lamps[i]=new Vector3(Mathf.Sin(polar)*Mathf.Cos(azimuth),Mathf.Cos(polar),Mathf.Sin(polar)*Mathf.Sin(azimuth));}
            // With mip levels: where the surface turns away within a pixel or two, one pixel sees many directions, and a single sample of a lamp image was a white speck (N163).
            var cube=new Cubemap(faceSize,TextureFormat.RGBA32,true){name="Educational lamp glints",wrapMode=TextureWrapMode.Clamp};var px=new Color[faceSize*faceSize];
            foreach(CubemapFace face in new[]{CubemapFace.PositiveX,CubemapFace.NegativeX,CubemapFace.PositiveY,CubemapFace.NegativeY,CubemapFace.PositiveZ,CubemapFace.NegativeZ})
            {
                for(int y=0;y<faceSize;y++)for(int x=0;x<faceSize;x++)
                {
                    float u=2*(x+.5f)/faceSize-1,w=2*(y+.5f)/faceSize-1;
                    var d=(face==CubemapFace.PositiveX?new Vector3(1,-w,-u):face==CubemapFace.NegativeX?new Vector3(-1,-w,u):face==CubemapFace.PositiveY?new Vector3(u,1,w):face==CubemapFace.NegativeY?new Vector3(u,-1,-w):face==CubemapFace.PositiveZ?new Vector3(u,-w,1):new Vector3(-u,-w,-1)).normalized;
                    float lit=0;foreach(var l in lamps)lit=Mathf.Max(lit,Mathf.SmoothStep(1,0,Vector3.Angle(d,l)*Mathf.Deg2Rad/size));lit*=lit; // bright centre, long faint rim (#225)
                    px[y*faceSize+x]=new Color(lit,lit,lit,1);
                }
                cube.SetPixels(px,face);
            }
            cube.Apply();return cube;
        }
        public static void SpleenWetMaps(int size,float tile,float speckleWavelength,float speckleDarkening,float filmWavelength,float filmThreshold,int filmOctaves,float filmOctaveRatio,float filmOctaveWeight,Color filmTint,float bumpWavelength,float bumpHeight,out Texture2D wet,out Texture2D normal)
        {
            var film=new float[size*size];var height=new float[size*size];var c=new Color[size*size];var n=new Color[size*size];float filmMax=0;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){float u=(float)x/size,w=(float)y/size;float sum=0,total=0,weight=1,cells=tile/filmWavelength;for(int o=0;o<filmOctaves;o++,weight*=filmOctaveWeight,cells*=filmOctaveRatio){sum+=weight*(o%2==0?Periodic(w,u,cells):Periodic(u,w,cells));total+=weight;}film[y*size+x]=sum/total;filmMax=Mathf.Max(filmMax,film[y*size+x]);}
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float u=(float)x/size,w=(float)y/size;int i=y*size+x;float f=Mathf.SmoothStep(0,1,Mathf.InverseLerp(filmThreshold,1,film[i]/filmMax));
                var m=Color.Lerp(Color.white,filmTint,f)*(1-speckleDarkening*Periodic(u,w,tile/speckleWavelength));m.a=f;c[i]=m;height[i]=bumpHeight*Periodic(w,u,tile/bumpWavelength);
            }
            float texel=tile/size;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float dx=(height[y*size+(x+1)%size]-height[y*size+(x+size-1)%size])/(2*texel),dy=(height[(y+1)%size*size+x]-height[(y+size-1)%size*size+x])/(2*texel);
                var v=Vector3.Lerp(Vector3.forward,new Vector3(-dx,-dy,1).normalized,c[y*size+x].a).normalized;n[y*size+x]=new Color(v.x*.5f+.5f,v.y*.5f+.5f,v.z*.5f+.5f,1);
            }
            wet=new Texture2D(size,size,TextureFormat.RGBA32,true,true){name="Educational spleen wet film",wrapMode=TextureWrapMode.Repeat};wet.SetPixels(c);wet.Apply();
            // Half floats: in 8 bits one step of this shallow relief turns the reflection by about 0.9 degrees, close to the size of a lamp image,
            // so on the turned spleen the highlight broke into small squares (#225).
            normal=new Texture2D(size,size,TextureFormat.RGBAHalf,true,true){name="Educational spleen wet relief",wrapMode=TextureWrapMode.Repeat};normal.SetPixels(n);normal.Apply();
        }
        // Stage 18: smoothness (gloss alpha) no longer follows the lobule relief, whose broad smooth crests read as plastic bands (close-a/b);
        // it stays at smoothMin except in small wet glints where a fine glintSize noise exceeds glintThreshold of its maximum.
        // Stage 22 (2026-11-21): below membraneThreshold of the lobule value the albedo blends towards a thin pale membrane colour (up to
        // membraneFraction in the deepest creases), so the creases between fat lobules read as translucent membrane, not more fat (R1 C, R8).
        // Pass 2: the glint noise is weighted by the lobule height, so the glints sit as points on the lobule tops (operator, HILUM-CAPTURE-123).
        public static void LigamentMaps(int size,float tile,float wavelength,float octaveRatio,float octaveWeight,float windowSize,float windowThreshold,Color fat,Color tint,float tintFraction,float alpha,float windowAlpha,float smoothMin,float smoothMax,float glintSize,float glintThreshold,Color membrane,float membraneFraction,float membraneThreshold,out Texture2D albedo,out Texture2D gloss)
        {
            var lobe=new float[size*size];var open=new float[size*size];var glint=new float[size*size];float lobeMax=0,openMax=0,glintMax=0;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){float u=(float)x/size,w=(float)y/size;int i=y*size+x;lobe[i]=Mathf.Abs(2*Mathf.Lerp(Periodic(u,w,tile/wavelength),Periodic(w,u,tile/wavelength*octaveRatio),octaveWeight)-1);open[i]=PeriodicEven(w,u,tile/windowSize);glint[i]=Periodic(u,w,tile/glintSize);lobeMax=Mathf.Max(lobeMax,lobe[i]);openMax=Mathf.Max(openMax,open[i]);glintMax=Mathf.Max(glintMax,glint[i]);}
            var a=new Color[size*size];var g=new Color[size*size];int opaque=0;double alphaSum=0;
            for(int i=0;i<a.Length;i++){if(open[i]/openMax<=windowThreshold)opaque++;float l=lobe[i]/lobeMax;var c=Color.Lerp(Color.Lerp(fat,tint,tintFraction*(1-l)*(1-l)),membrane,membraneFraction*Mathf.InverseLerp(membraneThreshold,0,l));c.a=Mathf.Lerp(alpha,windowAlpha,Mathf.InverseLerp(windowThreshold,1,open[i]/openMax));a[i]=c;g[i]=new Color(0,l,0,Mathf.Lerp(smoothMin,smoothMax,Mathf.InverseLerp(glintThreshold,1,l*glint[i]/glintMax)));}
            foreach(var item in a)alphaSum+=item.a;Debug.Log("DCL_LIGAMENT_WINDOW opaqueShare="+((float)opaque/a.Length).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" meanAlpha="+(alphaSum/a.Length).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" openMax="+openMax.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
            albedo=new Texture2D(size,size,TextureFormat.RGBA32,true){name="Educational ligament fat albedo",wrapMode=TextureWrapMode.Repeat};albedo.SetPixels(a);albedo.Apply();
            gloss=new Texture2D(size,size,TextureFormat.RGBA32,true,true){name="Educational ligament relief and gloss",wrapMode=TextureWrapMode.Repeat};gloss.SetPixels(g);gloss.Apply();
        }
    }
}
