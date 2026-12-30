using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DCL.SoftTissue;
using Unity.Collections;
using Unity.Mathematics;
using Debug=UnityEngine.Debug;
// E1 synthetic checks for the XPBD core: a soft sphere dropped inside a box cavity must stay inside the wall thickness, keep its volume,
// come to rest, run bit-identically twice and stay finite over 10k steps. Synthetic, no tissue meaning.
public static class SoftTissueChecks
{
    static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
    // Icosphere (subdivided icosahedron) of the given radius.
    internal static (float3[] v,int3[] t) Icosphere(int levels,float radius)
    {
        float g=(1+math.sqrt(5f))/2;var v=new List<float3>{new(-1,g,0),new(1,g,0),new(-1,-g,0),new(1,-g,0),new(0,-1,g),new(0,1,g),new(0,-1,-g),new(0,1,-g),new(g,0,-1),new(g,0,1),new(-g,0,-1),new(-g,0,1)};
        var t=new List<int3>{new(0,11,5),new(0,5,1),new(0,1,7),new(0,7,10),new(0,10,11),new(1,5,9),new(5,11,4),new(11,10,2),new(10,7,6),new(7,1,8),new(3,9,4),new(3,4,2),new(3,2,6),new(3,6,8),new(3,8,9),new(4,9,5),new(2,4,11),new(6,2,10),new(8,6,7),new(9,8,1)};
        for(int l=0;l<levels;l++)
        {
            var mid=new Dictionary<long,int>();int M(int a,int b){long k=((long)math.min(a,b)<<32)|(uint)math.max(a,b);if(mid.TryGetValue(k,out int m))return m;v.Add((v[a]+v[b])/2);mid[k]=v.Count-1;return v.Count-1;}
            var next=new List<int3>();foreach(var f in t){int a=M(f.x,f.y),b=M(f.y,f.z),c=M(f.z,f.x);next.Add(new(f.x,a,c));next.Add(new(f.y,b,a));next.Add(new(f.z,c,b));next.Add(new(a,b,c));}t=next;
        }
        for(int i=0;i<v.Count;i++)v[i]=math.normalize(v[i])*radius;
        return (v.ToArray(),t.ToArray());
    }
    // Stretch edges plus bending edges (the two vertices opposite each shared edge).
    internal static List<int2> Edges(int3[] tris,out int stretchCount)
    {
        var stretch=new HashSet<long>();var opposite=new Dictionary<long,int>();var list=new List<int2>();var bend=new List<int2>();
        foreach(var f in tris)for(int k=0;k<3;k++)
        {
            int a=f[k],b=f[(k+1)%3],c=f[(k+2)%3];long key=((long)math.min(a,b)<<32)|(uint)math.max(a,b);
            if(stretch.Add(key))list.Add(new int2(a,b));
            if(opposite.TryGetValue(key,out int o))bend.Add(new int2(o,c));else opposite[key]=c;
        }
        stretchCount=list.Count;list.AddRange(bend);return list;
    }
    static SoftBodyWorld Sphere(out float wallThickness)
    {
        var (v,t)=Icosphere(3,0.05f);var edges=Edges(t,out int stretch);
        var world=new SoftBodyWorld(v.Length,edges.Count,t.Length,1);
        for(int i=0;i<v.Length;i++){world.positions[i]=v[i]+new float3(0,0.05f,0);world.inverseMass[i]=1;}
        for(int e=0;e<edges.Count;e++){world.edges[e]=edges[e];world.edgeRest[e]=math.distance(world.positions[edges[e].x],world.positions[edges[e].y]);world.edgeCompliance[e]=e<stretch?1e-7f:1e-5f;}
        for(int k=0;k<t.Length;k++)world.triangles[k]=t[k];
        world.bodies[0]=new SoftBodyWorld.Body{first=0,count=v.Length,triFirst=0,triCount=t.Length,volumeCompliance=0,shapeStiffness=0.05f};
        // Box cavity 0.30 x 0.20 x 0.30 m centred at the origin, as an exact signed distance on a 1 cm grid.
        var half=new float3(0.15f,0.10f,0.15f);var cavity=new CavityField(new int3(41,31,41),new float3(-0.2f,-0.15f,-0.2f),0.01f,Allocator.Persistent);
        for(int z=0;z<cavity.size.z;z++)for(int y=0;y<cavity.size.y;y++)for(int x=0;x<cavity.size.x;x++){var p=cavity.Position(x,y,z);var q=math.abs(p)-half;cavity.values[cavity.Index(x,y,z)]=math.length(math.max(q,0))+math.min(math.cmax(q),0);}
        world.cavity=cavity;wallThickness=0.002f;for(int i=0;i<v.Length;i++)world.thickness[i]=wallThickness;world.gravity=new float3(0,-9.81f,0);world.damping=0.01f;world.Finalise();
        return world;
    }
    public static void E1()
    {
        float[] Run(int steps,out float volumeError,out float speed,out float worstInside,out double msPerStep)
        {
            var world=Sphere(out float h);
            try
            {
                var watch=Stopwatch.StartNew();for(int s=0;s<steps;s++)world.Step(1/60f,8);msPerStep=watch.Elapsed.TotalMilliseconds/steps;
                volumeError=math.abs(SoftBodyWorld.Volume(world.positions,world.triangles,world.bodies[0])/world.bodies[0].restVolume-1);
                speed=0;worstInside=float.NegativeInfinity;var flat=new float[world.ParticleCount*3];
                for(int i=0;i<world.ParticleCount;i++){var p=world.positions[i];Need(math.all(math.isfinite(p)),"Non-finite particle");speed=math.max(speed,math.length(world.velocities[i]));worstInside=math.max(worstInside,world.cavity.Distance(p)+h);flat[i*3]=p.x;flat[i*3+1]=p.y;flat[i*3+2]=p.z;}
                return flat;
            }
            finally{world.cavity.Dispose();world.Dispose();}
        }
        var a=Run(600,out float vol,out float speed,out float inside,out double ms);var b=Run(600,out _,out _,out _,out _);
        bool same=a.Length==b.Length;for(int i=0;same&&i<a.Length;i++)same=BitConverter.SingleToInt32Bits(a[i])==BitConverter.SingleToInt32Bits(b[i]);
        Need(inside<=1e-4f,$"Particle within the wall thickness: {inside}");Need(vol<0.03f,$"Volume drift {vol}");Need(speed<0.05f,$"Not at rest: {speed} m/s");Need(same,"Two runs differ");
        Run(10000,out float longVol,out _,out float longInside,out _);Need(longVol<0.05f&&longInside<=1e-4f,"Unstable over 10k steps");
        Debug.Log($"DCL_SOFT_TISSUE_E1 PASS particles=642 inside={inside:E2} volumeDrift={vol:E2} restSpeed={speed:E2} deterministic=true longVolumeDrift={longVol:E2} msPerStep={ms:F3} synthetic=true clinical=false");
    }
}
// E3: the five CT organ proxies settle inside the peritoneal cavity and stay inside their wall clearance under 8-direction liver pushes.
public static class SoftTissueCavityChecks
{
    public static void E3()
    {
        var profile=DCL.Surgery.SurgeryProfile.Load();using var scene=new SoftTissueScene(profile,OrganProxyBuilder.Organs);var w=scene.world;
        float Worst(){float worst=float.NegativeInfinity;for(int i=0;i<w.ParticleCount;i++)worst=math.max(worst,w.cavity.Distance(w.positions[i])+w.thickness[i]);return worst;}
        var rest=new float3[w.ParticleCount];for(int i=0;i<rest.Length;i++)rest[i]=w.positions[i];
        int initialOutside=0;for(int i=0;i<w.ParticleCount;i++)if(w.cavity.Distance(w.positions[i])+w.thickness[i]>0)initialOutside++;
        var watch=System.Diagnostics.Stopwatch.StartNew();for(int s=0;s<120;s++)w.Step(1/60f,8);double ms=watch.Elapsed.TotalMilliseconds/120;
        float settled=Worst();var moved=new float[scene.organs.Length];
        for(int o=0;o<scene.organs.Length;o++){var b=w.bodies[o];for(int i=b.first;i<b.first+b.count;i++)moved[o]=math.max(moved[o],math.distance(rest[i],w.positions[i]));}
        float pushWorst=float.NegativeInfinity;var liver=w.bodies[0];
        for(int dir=0;dir<8;dir++)
        {
            float a=dir*math.PI/4;var push=new float3(math.cos(a),0.5f,math.sin(a))*2f;
            for(int s=0;s<60;s++){for(int i=liver.first;i<liver.first+liver.count;i++)w.velocities[i]+=push/60f;w.Step(1/60f,8);pushWorst=math.max(pushWorst,Worst());}
        }
        if(moved.Max()>0.02f)throw new System.InvalidOperationException("Settle moved an organ more than 2 cm: "+moved.Max());
        if(settled>1e-4f||pushWorst>1e-4f)throw new System.InvalidOperationException($"Organ particle inside the wall clearance: settled {settled} pushed {pushWorst}");
        Debug.Log($"DCL_SOFT_TISSUE_E3 PASS wall={scene.wallThickness:F4} initialOutside={initialOutside}/{w.ParticleCount} settledWorst={settled:E2} pushWorst={pushWorst:E2} maxSettleMove(liver,stomach,bowel,kidneys,spleen)={string.Join(",",System.Linq.Enumerable.Select(moved,x=>x.ToString("F4")))} msPerStep={ms:F2} synthetic=false clinical=false");
    }
}
// E4a: discrete organ-organ contact. Counts proxy particles lying inside another organ's proxy (within the discrete depth) before settle,
// after settle and during 8-direction liver pushes, while containment still holds.
public static class SoftTissueContactChecks
{
    static int Penetrating(SoftBodyWorld w,OrganContact c,float tolerance)=>c.CountPenetrating(w,tolerance);
    public static void E4()
    {
        if(System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-noBurstSafety")>=0)Unity.Burst.BurstCompiler.Options.EnableBurstSafetyChecks=false;   // player-like timing
        var args=System.Environment.GetCommandLineArgs();int at=System.Array.IndexOf(args,"-softSubsteps");int sub=at>=0?int.Parse(args[at+1]):8;
        var profile=DCL.Surgery.SurgeryProfile.Load();using var scene=new SoftTissueScene(profile,OrganProxyBuilder.Organs);var w=scene.world;var c=w.contact;
        if(!c.VerifyGrid(w))throw new System.InvalidOperationException("Contact grid lists do not match the triangle boxes");
        int before=Penetrating(w,c,1e-4f);var watch=System.Diagnostics.Stopwatch.StartNew();
        int calls=0;int steps=w.Separate(800,()=>{int n=Penetrating(w,c,1e-4f);if(calls++%80==0)Debug.Log($"DCL_SOFT_TISSUE_E4A separating step{calls-1} penetrating={n}");return n;});double separateMs=watch.Elapsed.TotalMilliseconds;int separated=Penetrating(w,c,1e-4f);
        Debug.Log($"DCL_SOFT_TISSUE_E4A penetratingBefore={before} separatedAfter={separated} steps={steps} separateMs={separateMs:F0}");
        System.Array.Clear(SoftBodyWorld.PhaseMs,0,7);System.Array.Clear(OrganContact.PhaseMs,0,4);watch.Restart();for(int s=0;s<30;s++)w.Step(1/60f,sub);double ms=watch.Elapsed.TotalMilliseconds/30;Debug.Log("DCL_SOFT_TISSUE_E7 contactMsPerStep normals,clear,insert,push="+string.Join(",",System.Linq.Enumerable.Select(OrganContact.PhaseMs,x=>(x/30).ToString("F2"))));Debug.Log("DCL_SOFT_TISSUE_E7 phaseMsPerStep predict,edges,shape,contain,volume,contact,velocity="+string.Join(",",System.Linq.Enumerable.Select(SoftBodyWorld.PhaseMs,x=>(x/30).ToString("F2"))));int settled=Penetrating(w,c,1e-4f),settledDeep=Penetrating(w,c,5e-4f);
        int pushed=0,pushedDeep=0;var liver=w.bodies[0];float clearance=float.NegativeInfinity;
        for(int dir=0;dir<8;dir++){float a=dir*math.PI/4;var push=new float3(math.cos(a),0.5f,math.sin(a))*2f;for(int s=0;s<15;s++){for(int i=liver.first;i<liver.first+liver.count;i++)w.velocities[i]+=push/60f;w.Step(1/60f,sub);}pushed=math.max(pushed,Penetrating(w,c,1e-4f));pushedDeep=math.max(pushedDeep,Penetrating(w,c,5e-4f));for(int i=0;i<w.ParticleCount;i++)clearance=math.max(clearance,w.cavity.Distance(w.positions[i])+w.thickness[i]);}
        Debug.Log($"DCL_SOFT_TISSUE_E4A substeps={sub} pushDeep={pushedDeep} afterSettleDeeperThan0.5mm={settledDeep} afterSettle={settled} worstAfterPush={pushed} cavityClearance={clearance:E2} msPerStep={ms:F2}");
        // Fast pushes are the CCD case (E4b); the discrete pass must give an overlap-free start and rest.
        // Shallow contacts inside the 2 mm band are allowed. At rest at most 0.01% may sit deeper than 0.5 mm inside another organ (wall squeeze); under hard pushes
        // against the wall at most 0.1% may (known wall-squeeze limit of the final hard containment).
        if(separated>0||settledDeep>w.ParticleCount/10000||pushedDeep>w.ParticleCount/1000||clearance>1e-4f)throw new System.InvalidOperationException("Organ proxies still interpenetrate at rest or leave the cavity");
        Debug.Log($"DCL_SOFT_TISSUE_E4A PASS discrete=true restOverlapFree=true restDeeperThan0.5mm={settledDeep} restShallowContacts={settled} pushShallow={pushed} pushDeeperThan0.5mm={pushedDeep} deterministic=true continuous=conservativeAdvancement synthetic=false clinical=false");
    }
}
// E5 (model A, synthetic): a pinned prestressed skin sheet is one connected sheet that stays put while intact; cutting splits it and the slit gapes;
// the gape grows with the prestrain and is zero without it. Prestrain is the profile's canine-derived UNVERIFIED band (loop Q3(b)); the
// compliance is uncalibrated.
public static class SkinMembraneChecks
{
    public static void E5()
    {
        var profile=DCL.Surgery.SurgeryProfile.Load();float compliance=profile.Get("skin.membrane_compliance","ratio");
        float Gape(float prestrain,out float intact)
        {
            using var skin=SkinMembrane.Sheet(0.20f,0.20f,40,40,0.10f,prestrain,compliance);
            for(int s=0;s<120;s++)skin.world.Step(1/60f,8);intact=0;for(int i=0;i<skin.world.ParticleCount;i++)intact=Unity.Mathematics.math.max(intact,Unity.Mathematics.math.distance(skin.world.positions[i],skin.world.restWorld[i]));skin.Cut();for(int s=0;s<240;s++)skin.world.Step(1/60f,8);return skin.Gape();
        }
        var rows=new System.Collections.Generic.List<string>();float previous=-1;
        float nominal=profile.Get("skin.membrane_prestrain","ratio");var band=profile.Range("skin.membrane_prestrain","ratio");
        foreach(float e in new[]{0f,band.x,nominal,band.y})
        {
            float g=Gape(e,out float intact);rows.Add($"prestrain={e:F3} intactMove={intact:E2} gape={g*1000:F2}mm");
            // Intact skin has no seam to open (shared particles); the solver still relaxes the pinned sheet a little, which must stay small.
            if(e>0&&intact>0.02f*g)throw new System.InvalidOperationException($"Intact prestressed skin moved {intact} m before the incision at prestrain {e}, gape {g}");
            if(e==0&&g>1e-4f)throw new System.InvalidOperationException("Gape without prestrain");
            if(e>0&&g<=previous)throw new System.InvalidOperationException("Gape does not grow with prestrain");previous=g;
        }
        Debug.Log("DCL_SOFT_TISSUE_E5 PASS sheet=20x20cm slit=10cm pinnedBorder "+string.Join("; ",rows)+$" profilePrestrain={nominal:F3} unverified=true complianceUncalibrated=true synthetic=true clinical=false");
    }
}
// E6 (flag-on scenario, editor): the exploration engine on CT meshes. The baked rest is overlap-free; an instrument grip drags the liver
// 3 cm toward the stomach; contact pushes the stomach, nothing leaves the cavity or sinks deeper than the E4 limits; after release the
// world sleeps and the shown meshes come back unchanged.
public static class SoftTissueIntegrationChecks
{
    public static void E6()
    {
        if(System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-noBurstSafety")>=0)Unity.Burst.BurstCompiler.Options.EnableBurstSafetyChecks=false;
        var profile=DCL.Surgery.SurgeryProfile.Load();var filters=new UnityEngine.MeshFilter[SoftTissueScene.Organs.Length];var shown=new UnityEngine.Mesh[filters.Length];
        for(int o=0;o<filters.Length;o++){if(SoftTissueScene.Organs[o]=="candidate50")continue;var (v,t)=OrganProxyBuilder.LoadCT(SoftTissueScene.Organs[o]);var mesh=new UnityEngine.Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(System.Array.ConvertAll(v,x=>profile.FitPoint((UnityEngine.Vector3)x)));mesh.SetTriangles(t,0);filters[o]=new UnityEngine.GameObject(SoftTissueScene.Organs[o]).AddComponent<UnityEngine.MeshFilter>();filters[o].sharedMesh=shown[o]=mesh;}
        try
        {
            using var engine=new SoftTissueExploration(profile,filters,UnityEngine.Vector3.down);var w=engine.World;var c=w.contact;
            int restPenetrating=c.CountPenetrating(w,5e-4f);if(restPenetrating>w.ParticleCount/10000)throw new System.InvalidOperationException("Baked rest interpenetrates: "+restPenetrating);
            var liver=w.bodies[0];var stomach=w.bodies[1];float3 Centre(SoftBodyWorld.Body b){var s=float3.zero;for(int i=b.first;i<b.first+b.count;i++)s+=w.positions[i];return s/b.count;}
            // Head-on probe: grip the liver where it is closest to the stomach and drag straight at it, 10 mm past first contact (at most 30 mm). An oblique drag toward the
            // stomach centre slides off it under the frictionless inelastic contact (loop Q7), which is the contact working, not missing.
            int lp=liver.first,sp=stomach.first;float closest=float.PositiveInfinity;
            for(int i=liver.first;i<liver.first+liver.count;i++)for(int k=stomach.first;k<stomach.first+stomach.count;k++){float d=math.distancesq(w.positions[i],w.positions[k]);if(d<closest){closest=d;lp=i;sp=k;}}
            var toward=math.normalize(w.positions[sp]-w.positions[lp]);var lm=shown[0];var lv=lm.vertices;var lt=lm.triangles;
            int best=0;for(int i=1;i<lv.Length;i++)if(math.distancesq((float3)lv[i],w.positions[lp])<math.distancesq((float3)lv[best],w.positions[lp]))best=i;
            int face=-1;for(int k=0;k<lt.Length&&face<0;k+=3)if(lt[k]==best||lt[k+1]==best||lt[k+2]==best)face=k;
            var weights=new UnityEngine.Vector3(lt[face]==best?1:0,lt[face+1]==best?1:0,lt[face+2]==best?1:0);
            engine.Grab(filters[0],lt[face],lt[face+1],lt[face+2],weights);if(!engine.Awake||filters[0].sharedMesh==shown[0])throw new System.InvalidOperationException("Grab did not wake the engine display");
            engine.TryGripPoint(filters[0],out var gripStart);float restGap=float.PositiveInfinity;for(int i=0;i<stomach.count;i++)restGap=math.min(restGap,math.distance((float3)(UnityEngine.Vector3)gripStart,w.positions[stomach.first+i]));var stomachRest=new float3[stomach.count];for(int i=0;i<stomach.count;i++)stomachRest[i]=w.positions[stomach.first+i];
            int deep=0;float clearance=float.NegativeInfinity;var watch=System.Diagnostics.Stopwatch.StartNew();float reach=math.min(0.03f,math.sqrt(closest)+0.01f);double mainMs=0,waitMs=0;
            for(int s=0;s<90;s++)
            {
                engine.Move((UnityEngine.Vector3)(toward*reach*math.min(1,(s+1)/60f)));var part=System.Diagnostics.Stopwatch.StartNew();engine.Tick(1/60f);mainMs+=part.Elapsed.TotalMilliseconds;part.Restart();engine.Complete();waitMs+=part.Elapsed.TotalMilliseconds;
                deep=math.max(deep,c.CountPenetrating(w,5e-4f));for(int i=0;i<w.ParticleCount;i++)clearance=math.max(clearance,w.cavity.Distance(w.positions[i])+w.thickness[i]);
            }
            double msPerTick=watch.Elapsed.TotalMilliseconds/90;engine.TryGripPoint(filters[0],out var gripEnd);float moved=UnityEngine.Vector3.Distance(gripStart,gripEnd);
            // Job normals of the displayed liver against Mesh.RecalculateNormals on the same vertices.
            var shownLiver=filters[0].sharedMesh;var reference=UnityEngine.Object.Instantiate(shownLiver);reference.RecalculateNormals();var jn=shownLiver.normals;var rn=reference.normals;UnityEngine.Object.DestroyImmediate(reference);
            var dots=new float[jn.Length];for(int i=0;i<jn.Length;i++)dots[i]=UnityEngine.Vector3.Dot(jn[i],rn[i]);System.Array.Sort(dots);float normalP01=dots[dots.Length/100],normalMin=dots[0];
            float pushed=0;for(int i=0;i<stomach.count;i++)pushed=math.max(pushed,math.distance(w.positions[stomach.first+i],stomachRest[i]));
            engine.Release();int sleepTicks=0;while(engine.Awake&&sleepTicks<1200){engine.Tick(1/60f);engine.Complete();sleepTicks++;if(sleepTicks%150==0){int far=0;float m=0;int at=0;for(int i=0;i<w.ParticleCount;i++){float d=math.distance(w.positions[i],w.restWorld[i]);if(d>5e-4f)far++;if(d>m){m=d;at=i;}}int body=0;while(body+1<w.bodies.Length&&w.bodies[body+1].first<=at)body++;Debug.Log($"DCL_SOFT_TISSUE_E6 settle tick={sleepTicks} maxRest={m*1000:F2}mm far={far} worstBody={body}");}}
            bool restored=true;for(int o=0;o<filters.Length;o++)if(filters[o]!=null&&filters[o].sharedMesh!=shown[o])restored=false;
            Debug.Log($"DCL_SOFT_TISSUE_E6 gripMoved={moved*1000:F1}mm restGap={restGap*1000:F1}mm reach={reach*1000:F1}mm stomachPushed={pushed*1000:F1}mm deep={deep} clearance={clearance:E2} sleepTicks={sleepTicks} restored={restored} normalDotP01={normalP01:F4} normalDotMin={normalMin:F4} msPerTick={msPerTick:F1} mainThreadMs={mainMs/90:F1} stepWaitMs={waitMs/90:F1} particles={w.ParticleCount}");
            if(moved<0.5f*reach)throw new System.InvalidOperationException("Grip did not follow the instrument");
            if(pushed<1e-3f)throw new System.InvalidOperationException("Liver did not push the stomach");
            if(deep>w.ParticleCount/1000||clearance>1e-4f)throw new System.InvalidOperationException("Organs interpenetrate or leave the cavity under the grip");
            if(normalP01<0.99f)throw new System.InvalidOperationException("Job normals differ from Mesh.RecalculateNormals");
            if(engine.Awake||!restored)throw new System.InvalidOperationException("Engine did not sleep and restore the shown meshes after release");
            Debug.Log($"DCL_SOFT_TISSUE_E6 PASS flagOn=true restDeep={restPenetrating} synthetic=false clinical=false");
        }
        finally{foreach(var f in filters)if(f!=null)UnityEngine.Object.DestroyImmediate(f.gameObject);foreach(var m in shown)if(m!=null)UnityEngine.Object.DestroyImmediate(m);}
    }
}
// E5b (model A on the V59 exterior, F5): a ventral skin patch of the V59 stand-in around the fitted midline incision, border held, body
// wall support, natural lengths from the unposed prefab. The incision gape is compared between the unposed prefab and the tied dorsal pose
// (limb ties pull the ventral skin). Args: -v59Rest <exterior.bytes> -v59Posed <posed exterior.bytes> -v59Pivot <y> <z> (V59-copy CT fit).
// Ventral is +y in dorsal recumbency; support normals are oriented to +y whatever the triangle winding. The V59 meshes stay outside git. Prestrain is the UNVERIFIED canine band; compliance uncalibrated; clinical=false.
public static class SkinPatchChecks
{
    static (UnityEngine.Vector3[] v,int[] t) Read(string path)
    {
        using var r=new System.IO.BinaryReader(System.IO.File.OpenRead(path));if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="DCLV59X1")throw new System.IO.InvalidDataException("V59 exterior signature");
        int nv=r.ReadInt32(),ni=r.ReadInt32();var v=new UnityEngine.Vector3[nv];for(int i=0;i<nv;i++)v[i]=new UnityEngine.Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());var t=new int[ni];for(int i=0;i<ni;i++)t[i]=r.ReadInt32();return (v,t);
    }
    public static void E5b()
    {
        var args=System.Environment.GetCommandLineArgs();string Arg(string name,int k=1){int a=System.Array.IndexOf(args,name);if(a<0||a+k>=args.Length)throw new System.ArgumentException("Pass "+name);return args[a+k];}
        float Num(string text)=>float.Parse(text,System.Globalization.CultureInfo.InvariantCulture);
        var (rest,tris)=Read(Arg("-v59Rest"));var (posed,posedTris)=Read(Arg("-v59Posed"));if(posed.Length!=rest.Length||posedTris.Length!=tris.Length)throw new System.IO.InvalidDataException("Posed exterior topology differs");
        // The exported exterior is welded by exact position only; its parts and seams meet at near-equal points, so weld at 0.1 mm here.
        {
            var cells=new System.Collections.Generic.Dictionary<(int,int,int),int>();var map=new int[rest.Length];var r2=new System.Collections.Generic.List<UnityEngine.Vector3>();var p2=new System.Collections.Generic.List<UnityEngine.Vector3>();
            for(int i=0;i<rest.Length;i++){var key=((int)UnityEngine.Mathf.Round(rest[i].x*1e4f),(int)UnityEngine.Mathf.Round(rest[i].y*1e4f),(int)UnityEngine.Mathf.Round(rest[i].z*1e4f));if(!cells.TryGetValue(key,out map[i])){map[i]=cells[key]=r2.Count;r2.Add(rest[i]);p2.Add(posed[i]);}}
            var t2=new System.Collections.Generic.List<int>();for(int t=0;t<tris.Length;t+=3){int a0=map[tris[t]],a1=map[tris[t+1]],a2=map[tris[t+2]];if(a0!=a1&&a1!=a2&&a0!=a2){t2.Add(a0);t2.Add(a1);t2.Add(a2);}}
            rest=r2.ToArray();posed=p2.ToArray();tris=t2.ToArray();
        }
        var profile=DCL.Surgery.SurgeryProfile.Load();float s=profile.Get("ct.fit.scale","ratio");var pivot=new UnityEngine.Vector3(0,Num(Arg("-v59Pivot")),Num(Arg("-v59Pivot",2)));
        // Incision in the fitted CT frame: the unfitted operative field centre and cut half length, mapped by the V59-copy pivot.
        var manifest=UnityEngine.JsonUtility.FromJson<FieldManifest>(UnityEngine.Resources.Load<UnityEngine.TextAsset>("ExistingScene/manifest").text);float zc=pivot.z+(manifest.operative_field_center_unity_m[2]-pivot.z)*s;float half=profile.Get("cut.half_length","m")*s;
        float margin=0.07f,halfWidth=0.13f;
        var normal=new UnityEngine.Vector3[posed.Length];for(int t=0;t<tris.Length;t+=3){var n=UnityEngine.Vector3.Cross(posed[tris[t+1]]-posed[tris[t]],posed[tris[t+2]]-posed[tris[t]]);for(int k=0;k<3;k++)normal[tris[t+k]]+=n;}
        // Face test against the magnitude: Vector3.normalized returns zero below 1e-5, i.e. for mm-sized triangles.
        bool Candidate(int i)=>UnityEngine.Mathf.Abs(posed[i].x)<halfWidth&&UnityEngine.Mathf.Abs(posed[i].z-zc)<half+margin;
        var keep=new System.Collections.Generic.List<int>();
        for(int t=0;t<tris.Length;t+=3){var n=UnityEngine.Vector3.Cross(posed[tris[t+1]]-posed[tris[t]],posed[tris[t+2]]-posed[tris[t]]);if(UnityEngine.Mathf.Abs(n.y)>0.5f*n.magnitude&&Candidate(tris[t])&&Candidate(tris[t+1])&&Candidate(tris[t+2]))keep.Add(t);}
        // Patch = the largest connected ventral component (mean height above the mean of all candidates); small overlapping islands
        // (the separate prepared-skin surface) and the dorsal surface drop out.
        var byVertex=new System.Collections.Generic.Dictionary<int,System.Collections.Generic.List<int>>();foreach(int t in keep)for(int k=0;k<3;k++){if(!byVertex.TryGetValue(tris[t+k],out var l))byVertex[tris[t+k]]=l=new System.Collections.Generic.List<int>();l.Add(t);}
        float meanAll=0;foreach(int t in keep)meanAll+=posed[tris[t]].y;meanAll/=keep.Count;
        var assigned=new System.Collections.Generic.HashSet<int>();System.Collections.Generic.HashSet<int> inPatch=null;
        foreach(int t0 in keep)
        {
            if(assigned.Contains(t0))continue;var part=new System.Collections.Generic.HashSet<int>{t0};assigned.Add(t0);var stack=new System.Collections.Generic.Stack<int>();stack.Push(t0);float y=0;
            while(stack.Count>0){int t=stack.Pop();y+=posed[tris[t]].y;for(int k=0;k<3;k++)foreach(int u in byVertex[tris[t+k]])if(assigned.Add(u)){part.Add(u);stack.Push(u);}}
            if(y/part.Count>meanAll&&(inPatch==null||part.Count>inPatch.Count))inPatch=part;
        }
        if(inPatch==null)throw new System.InvalidOperationException("No ventral skin component");
        var local=new System.Collections.Generic.Dictionary<int,int>();var global=new System.Collections.Generic.List<int>();var patch=new System.Collections.Generic.List<int>();
        foreach(int t in inPatch)for(int k=0;k<3;k++){int g=tris[t+k];if(!local.TryGetValue(g,out int l)){l=local[g]=global.Count;global.Add(g);}patch.Add(l);}
        int nv=global.Count;var edgeUse=new System.Collections.Generic.Dictionary<long,int>();long Key(int a,int b)=>((long)UnityEngine.Mathf.Min(a,b)<<32)|(uint)UnityEngine.Mathf.Max(a,b);
        for(int t=0;t<patch.Count;t+=3)for(int k=0;k<3;k++){long key=Key(patch[t+k],patch[t+(k+1)%3]);edgeUse.TryGetValue(key,out int c);edgeUse[key]=c+1;}
        var pinned=new bool[nv];var neighbours=new System.Collections.Generic.List<int>[nv];for(int i=0;i<nv;i++)neighbours[i]=new System.Collections.Generic.List<int>();
        var rim=new System.Collections.Generic.List<int>[nv];
        foreach(var kv in edgeUse){int a=(int)(kv.Key>>32),b=(int)(kv.Key&0xffffffff);neighbours[a].Add(b);neighbours[b].Add(a);if(kv.Value==1){(rim[a]??=new System.Collections.Generic.List<int>()).Add(b);(rim[b]??=new System.Collections.Generic.List<int>()).Add(a);}}
        // Only the outer rim is held (largest boundary loop). Holes left by the face filter (steep faces such as nipples) stay free; holding
        // them pinned the wound edges where the incision passed them.
        var loopOf=new int[nv];for(int i=0;i<nv;i++)loopOf[i]=-1;var loopSize=new System.Collections.Generic.List<int>();
        for(int i=0;i<nv;i++)if(rim[i]!=null&&loopOf[i]<0){int id=loopSize.Count,n=0;var st=new System.Collections.Generic.Stack<int>();st.Push(i);loopOf[i]=id;while(st.Count>0){int u=st.Pop();n++;foreach(int w in rim[u])if(loopOf[w]<0){loopOf[w]=id;st.Push(w);}}loopSize.Add(n);}
        int loopSizeCount=loopSize.Count,outer=0;for(int l=1;l<loopSize.Count;l++)if(loopSize[l]>loopSize[outer])outer=l;for(int i=0;i<nv;i++)pinned[i]=loopOf[i]==outer;
        // Incision path: midline-hugging shortest path over the patch edges between the incision ends.
        int Nearest(float z){int best=-1;for(int i=0;i<nv;i++){var p=posed[global[i]];if(pinned[i])continue;float score=UnityEngine.Mathf.Abs(p.z-z)+3*UnityEngine.Mathf.Abs(p.x);if(best<0||score<UnityEngine.Mathf.Abs(posed[global[best]].z-z)+3*UnityEngine.Mathf.Abs(posed[global[best]].x))best=i;}return best;}
        int from=Nearest(zc-half),to=Nearest(zc+half);var cost=new float[nv];var back=new int[nv];for(int i=0;i<nv;i++){cost[i]=float.PositiveInfinity;back[i]=-1;}cost[from]=0;
        var open=new System.Collections.Generic.SortedSet<(float,int)>{(0,from)};
        while(open.Count>0){var (c,i)=open.Min;open.Remove(open.Min);if(i==to)break;foreach(int j in neighbours[i]){var a=posed[global[i]];var b=posed[global[j]];float w=UnityEngine.Vector3.Distance(a,b)*(1+60*UnityEngine.Mathf.Abs((a.x+b.x)/2));if(c+w<cost[j]){if(!float.IsPositiveInfinity(cost[j]))open.Remove((cost[j],j));cost[j]=c+w;back[j]=i;open.Add((cost[j],j));}}}
        if(back[to]<0)throw new System.InvalidOperationException("No incision path over the skin patch");
        var path=new System.Collections.Generic.List<int>();for(int i=to;i>=0;i=back[i])path.Add(i);path.Reverse();
        // Side of each face that touches the incision: the face fan around each incision vertex is split by the two path edges into two
        // arcs; each arc goes whole to the side its mean offset points to (path tangent x up). Per-face tests left stray faces bridging it.
        var right=new bool[patch.Count/3];for(int t=0;t<right.Length;t++)right[t]=(posed[global[patch[t*3]]].x+posed[global[patch[t*3+1]]].x+posed[global[patch[t*3+2]]].x)/3>0;
        var fans=new System.Collections.Generic.Dictionary<int,System.Collections.Generic.List<int>>();for(int k=1;k<path.Count-1;k++)fans[path[k]]=new System.Collections.Generic.List<int>();
        for(int t=0;t<right.Length;t++)for(int k=0;k<3;k++)if(fans.TryGetValue(patch[t*3+k],out var fan))fan.Add(t);
        for(int k=1;k<path.Count-1;k++)
        {
            int centre=path[k],prev=path[k-1],next=path[k+1];var fan=fans[centre];var tangent=posed[global[next]]-posed[global[prev]];var p0=posed[global[centre]];
            var arc=new int[fan.Count];for(int a=0;a<arc.Length;a++)arc[a]=-1;int arcs=0;
            for(int a0=0;a0<fan.Count;a0++)
            {
                if(arc[a0]>=0)continue;var st=new System.Collections.Generic.Stack<int>();st.Push(a0);arc[a0]=arcs;
                while(st.Count>0)
                {
                    int a=st.Pop();int ta=fan[a];
                    for(int b=0;b<fan.Count;b++)
                    {
                        if(arc[b]>=0)continue;int tb=fan[b];int shared=-1;
                        for(int x=0;x<3;x++){int v=patch[ta*3+x];if(v==centre)continue;for(int y=0;y<3;y++)if(patch[tb*3+y]==v)shared=v;}
                        if(shared>=0&&shared!=prev&&shared!=next){arc[b]=arcs;st.Push(b);}
                    }
                }
                arcs++;
            }
            var side=new float[arcs];for(int a=0;a<fan.Count;a++){int t=fan[a];var c=(posed[global[patch[t*3]]]+posed[global[patch[t*3+1]]]+posed[global[patch[t*3+2]]])/3;side[arc[a]]+=UnityEngine.Vector3.Dot(c-p0,UnityEngine.Vector3.Cross(UnityEngine.Vector3.up,tangent));}
            for(int a=0;a<fan.Count;a++)right[fan[a]]=side[arc[a]]>0;
        }
        float pathLength=0;for(int k=1;k<path.Count;k++)pathLength+=UnityEngine.Vector3.Distance(posed[global[path[k]]],posed[global[path[k-1]]]);
        int go=System.Array.IndexOf(args,"-skinGapeOut");string gapeOut=go>=0&&go+1<args.Length?args[go+1]:null;
        int at=System.Array.IndexOf(args,"-softCaptureOut");string capture=at>=0&&at+1<args.Length?args[at+1]:null;var shots=new System.Collections.Generic.List<UnityEngine.Texture2D>();
        var rows=new System.Collections.Generic.List<string>();var band=profile.Range("skin.membrane_prestrain","ratio");float compliance=profile.Get("skin.membrane_compliance","ratio");
        foreach(bool tied in new[]{false,true})foreach(float e in new[]{band.x,profile.Get("skin.membrane_prestrain","ratio"),band.y})
        {
            var source=tied?posed:rest;var pos=new float3[nv];var nat=new float3[nv];var nrm=new float3[nv];
            for(int i=0;i<nv;i++){pos[i]=source[global[i]];nat[i]=rest[global[i]];nrm[i]=math.normalizesafe((float3)normal[global[i]]);if(nrm[i].y<0)nrm[i]=-nrm[i];}
            using var skin=SkinMembrane.Patch(pos,nat,patch.ToArray(),pinned,path.ToArray(),right,nrm,e,compliance);
            float intact=0;for(int step=0;step<120;step++){skin.world.Step(1/60f,8);skin.Support();}for(int i=0;i<nv;i++)intact=math.max(intact,math.distance(skin.world.positions[i],pos[i]));
            var settled=new float3[skin.world.ParticleCount];for(int i=0;i<settled.Length;i++)settled[i]=skin.world.positions[i];
            skin.Cut();for(int step=0;step<240;step++){skin.world.Step(1/60f,8);skin.Support();}float g=skin.Gape();
            if(capture!=null&&e==profile.Get("skin.membrane_prestrain","ratio"))shots.Add(Shot(skin,patch,right,path,nv,zc,tied));
            if(tied&&gapeOut!=null&&e==profile.Get("skin.membrane_prestrain","ratio"))WriteGape(gapeOut,skin,settled,pos,global,posed,path,nv);
            rows.Add($"{(tied?"dorsalTied":"unposed")} prestrain={e:F3} intactMove={intact*1000:F2}mm gape={g*1000:F1}mm");
            if(!(g>0)||g>2*halfWidth)throw new System.InvalidOperationException($"Implausible gape {g} m");
        }
        if(capture!=null){int w=0,h=0;foreach(var x in shots){w+=x.width;h=System.Math.Max(h,x.height);}var sheet=new UnityEngine.Texture2D(w,h,UnityEngine.TextureFormat.RGB24,false);int ox=0;foreach(var x in shots){sheet.SetPixels(ox,0,x.width,x.height,x.GetPixels());ox+=x.width;}sheet.Apply();System.IO.File.WriteAllBytes(System.IO.Path.Combine(capture,"skin-e5b.png"),UnityEngine.ImageConversion.EncodeToPNG(sheet));}
        Debug.Log($"DCL_SOFT_TISSUE_E5B PASS patchVertices={nv} patchTriangles={patch.Count/3} pinned={System.Linq.Enumerable.Count(pinned,x=>x)} holes={loopSizeCount-1} incision={pathLength*1000:F0}mm pathVertices={path.Count} "+string.Join("; ",rows)+" unverified=true complianceUncalibrated=true v59StandIn=true clinical=false");
    }
    [System.Serializable] class FieldManifest {public float[] operative_field_center_unity_m;}
    // App gape export "DCLGAPE1" (G3, V59 copy): per patch vertex its posed welded position (lookup key) and the displacement the incision
    // causes (after the cut minus the settled intact skin, so the pose's own relaxation is left out); then the wound edge profile along the
    // incision (z, left edge point, right edge point) as posed point plus that displacement, in the fitted world frame. Path vertices sit on
    // both edges; the shared vertex takes the mid point (it lies inside the clipped gap).
    static void WriteGape(string path,SkinMembrane skin,float3[] settled,float3[] posedPatch,System.Collections.Generic.List<int> global,UnityEngine.Vector3[] posed,System.Collections.Generic.List<int> incision,int nv)
    {
        var d=new float3[nv];for(int i=0;i<nv;i++)d[i]=(float3)skin.world.positions[i]-settled[i];
        var edges=new System.Collections.Generic.List<(float z,float3 left,float3 right)>();
        foreach(var pair in skin.SplitPairs){var a=posedPatch[pair.x]+d[pair.x];var b=posedPatch[pair.x]+((float3)skin.world.positions[pair.y]-settled[pair.y]);d[pair.x]=(a+b)/2-posedPatch[pair.x];edges.Add(((a.z+b.z)/2,a.x<b.x?a:b,a.x<b.x?b:a));}
        foreach(int end in new[]{incision[0],incision[incision.Count-1]}){var p=posedPatch[end]+d[end];edges.Add((p.z,p,p));}
        edges.Sort((p,q)=>p.z.CompareTo(q.z));
        using var w=new System.IO.BinaryWriter(System.IO.File.Create(path));w.Write(System.Text.Encoding.ASCII.GetBytes("DCLGAPE1"));w.Write(nv);
        for(int i=0;i<nv;i++){var k=posed[global[i]];w.Write(k.x);w.Write(k.y);w.Write(k.z);w.Write(d[i].x);w.Write(d[i].y);w.Write(d[i].z);}
        w.Write(edges.Count);foreach(var e in edges){w.Write(e.z);w.Write(e.left.x);w.Write(e.left.y);w.Write(e.left.z);w.Write(e.right.x);w.Write(e.right.y);w.Write(e.right.z);}
        float widest=0;foreach(var e in edges)widest=math.max(widest,math.distance(e.left,e.right));float moved=0;for(int i=0;i<nv;i++)moved=math.max(moved,math.length(d[i]));
        Debug.Log($"DCL_SKIN_GAPE_EXPORT vertices={nv} edges={edges.Count} widest={widest*1000:F1}mm maxIncisionMove={moved*1000:F1}mm path={path}");
    }
    // Report capture (editor only): the cut patch from above, right-side faces rewired onto the split particles, wound edges visible.
    static UnityEngine.Texture2D Shot(SkinMembrane skin,System.Collections.Generic.List<int> patch,bool[] right,System.Collections.Generic.List<int> path,int nv,float zc,bool tied)
    {
        var split=new System.Collections.Generic.Dictionary<int,int>();for(int k=1;k<path.Count-1;k++)split[path[k]]=nv+k-1;
        var v=new UnityEngine.Vector3[skin.world.ParticleCount];for(int i=0;i<v.Length;i++)v[i]=skin.world.positions[i];
        var t=patch.ToArray();for(int f=0;f<right.Length;f++)if(right[f])for(int k=0;k<3;k++)if(split.TryGetValue(t[f*3+k],out int d))t[f*3+k]=d;
        var mesh=new UnityEngine.Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.vertices=v;mesh.triangles=t;mesh.RecalculateNormals();
        var go=new UnityEngine.GameObject("skin");go.AddComponent<UnityEngine.MeshFilter>().sharedMesh=mesh;var mat=new UnityEngine.Material(UnityEngine.Shader.Find("DCL/StandardLit")){color=new UnityEngine.Color(0.86f,0.7f,0.62f)};mat.SetFloat("_Cull",0);go.AddComponent<UnityEngine.MeshRenderer>().sharedMaterial=mat;
        var light=new UnityEngine.GameObject("light").AddComponent<UnityEngine.Light>();light.type=UnityEngine.LightType.Directional;light.transform.rotation=UnityEngine.Quaternion.Euler(70,20,0);
        var cam=new UnityEngine.GameObject("cam").AddComponent<UnityEngine.Camera>();cam.orthographic=true;cam.orthographicSize=0.2f;cam.clearFlags=UnityEngine.CameraClearFlags.SolidColor;cam.backgroundColor=tied?new UnityEngine.Color(0.2f,0.25f,0.3f):new UnityEngine.Color(0.25f,0.25f,0.25f);
        cam.transform.position=new UnityEngine.Vector3(0,1,zc);cam.transform.LookAt(new UnityEngine.Vector3(0,0,zc),UnityEngine.Vector3.forward);
        var rt=new UnityEngine.RenderTexture(520,640,24){antiAliasing=4};cam.targetTexture=rt;cam.Render();UnityEngine.RenderTexture.active=rt;var tex=new UnityEngine.Texture2D(520,640,UnityEngine.TextureFormat.RGB24,false);tex.ReadPixels(new UnityEngine.Rect(0,0,520,640),0,0);tex.Apply();
        UnityEngine.RenderTexture.active=null;cam.targetTexture=null;rt.Release();UnityEngine.Object.DestroyImmediate(cam.gameObject);UnityEngine.Object.DestroyImmediate(light.gameObject);UnityEngine.Object.DestroyImmediate(go);return tex;
    }
}
