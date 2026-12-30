using System;
using System.Collections.Generic;
using DCL.SoftTissue;
using DCL.Surgery;
using UnityEngine;

// Geometry fixture for the drape settle: a square sheet dropped centred on a smaller square tabletop must keep its length, rest on the
// top and hang below it at the sides, but no further than its fabric reaches. A fixture, not canine anatomy or fabric calibration.
public static class ClothDrapeChecks
{
    internal static ClothDrape.Settings Settings(SurgeryProfile p)
    {float F(string id,string unit)=>p.Get(id,unit);return new ClothDrape.Settings{gravity=F("softtissue.gravity","m"),duration=F("drape.cloth.duration","s"),substeps=(int)F("drape.cloth.substeps","count"),iterations=(int)F("drape.cloth.iterations","count"),bend=F("drape.cloth.bend_stiffness","ratio"),shear=F("drape.cloth.shear_stiffness","ratio"),compress=F("drape.cloth.compress_stiffness","ratio"),damping=F("drape.cloth.damping","ratio"),friction=F("drape.cloth.friction","ratio"),spacing=F("drape.cloth.sim_spacing","m"),cell=F("drape.cloth.grid_cell","m"),strainLimit=F("drape.cloth.strain_limit","ratio"),ply=F("drape.cloth.ply_gap","m"),self=F("drape.cloth.self_distance","m"),tentWidth=F("drape.cloth.tent_width","m"),tentSlope=F("drape.cloth.tent_slope","ratio"),shearLock=F("drape.cloth.shear_lock_angle","deg")};}
    public static void Check()
    {
        // The grid-only checks run first, so a failing settle fixture below does not hide them.
        // Unpeak drops a one-column fin that hangs free at one end over its whole length, stopping at what lies under it; it keeps a
        // two-column fold and a fin that is supported all along.
        var g=new Vector3[25];g[0*5+3].y=1;g[1*5+2].y=1;g[2*5+1].y=g[2*5+2].y=1;g[3*5+2].y=g[4*5+2].y=1;g[3*5+1].y=0.5f;
        ClothDrape.Unpeak(g,5,k=>k==0*5+3?0:k==3*5+2?0.75f:float.NegativeInfinity);
        if(g[0*5+3].y!=1||g[1*5+2].y!=0||g[2*5+1].y!=1||g[2*5+2].y!=1||g[3*5+2].y!=0.75f||g[4*5+2].y!=0)throw new InvalidOperationException("Unpeak changed the wrong vertices");
        // OpenRim spreads cloth that slid inward over the window ring between the ring and the next vertex outside it; other columns stay.
        var w=new Vector3[25];for(int k=0;k<25;k++){float t=k%5*Mathf.PI/2;w[k]=new Vector3(Mathf.Sin(t),0,Mathf.Cos(t))*(1+k/5);}
        w[1*5+1]=new Vector3(0.6f,2,0);if(ClothDrape.OpenRim(w,5)!=1||(w[1*5+1]-new Vector3(2,0,0)).magnitude>1e-5f||(w[2*5+1]-new Vector3(3,0,0)).magnitude>1e-5f||(w[1*5+2]-new Vector3(0,0,-2)).magnitude>1e-5f)throw new InvalidOperationException("OpenRim moved the wrong vertices");
        // QuadShortfall: a spike at one quad's centre, between four flat vertices, raises exactly that quad's corners by its height.
        var f=new Vector3[9];for(int k=0;k<9;k++)f[k]=new Vector3(k%3,0,k/3);
        var rise=ClothDrape.QuadShortfall(f,3,(x,z)=>Mathf.Abs(x-0.5f)<0.1f&&Mathf.Abs(z-0.5f)<0.1f?0.2f:float.NegativeInfinity);
        for(int k=0;k<9;k++)if(rise[k]!=(k==0||k==1||k==3||k==4?0.2f:0))throw new InvalidOperationException("QuadShortfall raised the wrong vertices");
        // A spike on the edge midpoint two quads share raises both quads' corners.
        rise=ClothDrape.QuadShortfall(f,3,(x,z)=>Mathf.Abs(x-1)<0.1f&&Mathf.Abs(z-0.5f)<0.1f?0.2f:float.NegativeInfinity);
        for(int k=0;k<9;k++)if(rise[k]!=(k<6?0.2f:0))throw new InvalidOperationException("QuadShortfall missed a shared edge midpoint");
        // Widen grows a one-cell post to a square of margin/cell cells on every side and leaves the rest of the grid empty.
        var post=new ClothDrape.HeightGrid(0,0,0.024f,0.024f,0.004f);post.h[3*post.nx+3]=1;post.Widen(0.008f);
        for(int k=0;k<post.nz;k++)for(int i=0;i<post.nx;i++)if((post.h[k*post.nx+i]==1)!=(Mathf.Abs(i-3)<=2&&Mathf.Abs(k-3)<=2))throw new InvalidOperationException("Widen reached the wrong cells");
        // Tent spreads a narrow post into a cone and leaves a wide block, and everything beside it, as it was.
        var pole=new ClothDrape.HeightGrid(0,0,1,1,0.01f);pole.Fill((x,z)=>Mathf.Abs(x-0.5f)<0.02f&&Mathf.Abs(z-0.5f)<0.02f?0.3f:0);pole.Tent(0.1f,1.5f);
        if(pole.Sample(0.5f,0.5f)!=0.3f||!(pole.Sample(0.6f,0.5f)>0.1f&&pole.Sample(0.6f,0.5f)<0.3f)||!(pole.Sample(0.65f,0.5f)<pole.Sample(0.6f,0.5f))||pole.Sample(0.9f,0.5f)!=0)throw new InvalidOperationException("Tent did not span from a narrow post");
        var block=new ClothDrape.HeightGrid(0,0,1,1,0.01f);block.Fill((x,z)=>Mathf.Abs(x-0.5f)<0.2f&&Mathf.Abs(z-0.5f)<0.2f?0.3f:0);var kept=(float[])block.h.Clone();block.Tent(0.1f,1.5f);
        for(int i=0;i<kept.Length;i++)if(block.h[i]!=kept[i])throw new InvalidOperationException("Tent changed a part wider than its width");
        var p=SurgeryProfile.Load();float F(string id,string unit)=>p.Get(id,unit);
        var s=Settings(p);
        float half=F("drape.half_x","m"),table=half/2;int n=(int)F("drape.mesh_stations","count")+1;
        var support=new ClothDrape.HeightGrid(-2*half,-2*half,2*half,2*half,s.cell);support.Fill((x,z)=>Mathf.Abs(x)<=table&&Mathf.Abs(z)<=table?0:float.NegativeInfinity);
        var v=new Vector3[n*n];for(int r=0;r<n;r++)for(int c=0;c<n;c++)v[r*n+c]=new Vector3(Mathf.Lerp(-half,half,(float)c/(n-1)),0,Mathf.Lerp(-half,half,(float)r/(n-1)));
        var clock=System.Diagnostics.Stopwatch.StartNew();var (max,p99)=ClothDrape.Settle(v,(x,z)=>false,(x,z)=>0,support,s);
        float low=float.PositiveInfinity,centre=v[(n/2)*n+n/2].y;foreach(var q in v)low=Mathf.Min(low,q.y);
        Debug.Log($"DCL_CLOTH_CHECK maxStrain={max:F4} p99Strain={p99:F4} centre={centre:F4} lowest={low:F4} ms={clock.ElapsedMilliseconds}");
        if(!(p99<=s.strainLimit))throw new InvalidOperationException("Fixture sheet stretched "+p99);
        if(!(centre>=0&&centre<s.cell*2))throw new InvalidOperationException("Fixture sheet does not rest on the tabletop: "+centre);
        if(!(low<-half/4))throw new InvalidOperationException("Fixture sheet does not hang below the tabletop: "+low);
        // Threads hardly stretch, but the weave shears: hanging on the bias, the sheet corner can move away from the tabletop corner by up to the
        // length of the threads between them (one side plus the other), not only by their flat diagonal distance. Allow the accepted stretch.
        if(!(low>=-2*(half-table)*(1+s.strainLimit)))throw new InvalidOperationException("Fixture sheet hangs further than its threads reach: "+low);
        // Self-collision: the same sheet held up by a small patch at its centre hangs like a handkerchief, its quarters bunched together
        // below the patch. Without self-collision the layers pass through each other; with it they stay about drape.cloth.self_distance apart.
        float Gap(ClothDrape.Settings t)
        {
            int m=Mathf.RoundToInt(2*half/t.spacing)+1;var air=new ClothDrape.HeightGrid(-2*half,-2*half,2*half,2*half,t.cell);float hold=t.spacing*1.5f;bool Held(float x,float z)=>Mathf.Abs(x)<=hold&&Mathf.Abs(z)<=hold;
            var u=new Vector3[m*m];for(int r=0;r<m;r++)for(int c=0;c<m;c++)u[r*m+c]=new Vector3(Mathf.Lerp(-half,half,(float)c/(m-1)),0,Mathf.Lerp(-half,half,(float)r/(m-1)));
            var flat=(Vector3[])u.Clone();ClothDrape.Settle(u,Held,(x,z)=>0,air,t);float gap=float.PositiveInfinity;
            // The display grid here is the simulated grid, so this measures particles: pairs more than four cells apart in the flat fabric, below the patch.
            for(int a=0;a<u.Length;a++)if(u[a].y<-half/3)for(int b=a+1;b<u.Length;b++)if(u[b].y<-half/3&&(flat[a]-flat[b]).sqrMagnitude>16*t.spacing*t.spacing)gap=Mathf.Min(gap,(u[a]-u[b]).sqrMagnitude);
            return Mathf.Sqrt(gap);
        }
        var off=s;off.self=0;float apart=Gap(s),touching=Gap(off);
        Debug.Log($"DCL_CLOTH_CHECK selfGap={apart:F4} noSelfGap={touching:F4} self={s.self:F4}");
        if(!(touching<s.self/4))throw new InvalidOperationException("Handkerchief fixture no longer brings the layers together: "+touching);
        if(!(apart>=s.self/2))throw new InvalidOperationException("Self-collision let the layers meet: "+apart);
        // Shear lock (#339): on the tabletop fixture the threads turn against each other by drape.cloth.shear_lock_angle at most (display grid = simulated grid).
        float Turn(ClothDrape.Settings t)
        {
            int m=Mathf.RoundToInt(2*half/t.spacing)+1;var u=new Vector3[m*m];for(int r=0;r<m;r++)for(int c=0;c<m;c++)u[r*m+c]=new Vector3(Mathf.Lerp(-half,half,(float)c/(m-1)),0,Mathf.Lerp(-half,half,(float)r/(m-1)));
            ClothDrape.Settle(u,(x,z)=>false,(x,z)=>0,support,t);var turns=new List<float>();
            for(int r=0;r<m-1;r++)for(int c=0;c<m-1;c++)turns.Add(Mathf.Abs(90-Vector3.Angle(u[r*m+c+1]-u[r*m+c],u[(r+1)*m+c]-u[r*m+c])));
            turns.Sort();return turns[turns.Count*99/100];
        }
        var free=s;free.shearLock=89;float locked=Turn(s),loose=Turn(free);
        Debug.Log($"DCL_CLOTH_CHECK shearLocked={locked:F1} shearFree={loose:F1} limit={s.shearLock:F1}");
        if(!(loose>s.shearLock+10))throw new InvalidOperationException("Tabletop fixture no longer shears past the locking angle: "+loose);
        if(!(locked<=s.shearLock+5))throw new InvalidOperationException("Threads turned past the locking angle: "+locked);
        // Separate (issue #200): a later sheet that passes 1 mm behind an earlier steep-sided tent moves out to one ply in front of it.
        Vector3[] Tent(float drop){var t=new Vector3[81];for(int r=0;r<9;r++)for(int c=0;c<9;c++){float x=Mathf.Lerp(-half,half,c/8f);t[r*9+c]=new Vector3(x,-2*Mathf.Abs(x)-drop,Mathf.Lerp(-half,half,r/8f));}return t;}
        var under=Tent(0);var over=Tent(0.001f);var nr=ClothDrape.GridNormals(under,9);
        ClothDrape.Separate(over,9,false,new List<(Vector3[],Vector3[])>{(under,nr)},s.ply);float front=float.PositiveInfinity;
        for(int k=0;k<81;k++)front=Mathf.Min(front,Vector3.Dot(over[k]-under[k],nr[k]));
        Debug.Log($"DCL_CLOTH_CHECK separateFront={front:F4} ply={s.ply:F4}");
        if(!(front>=0.9f*s.ply))throw new InvalidOperationException("Separate left the later sheet behind the earlier one: "+front);
        // The inner face of a fold points away from a later sheet lying two plies clear of it, and must not push that sheet (golden full drape).
        var fold=new Vector3[81];for(int k=0;k<81;k++)fold[k]=new Vector3(Mathf.Lerp(-half,half,k%9/8f),0,Mathf.Lerp(-half,half,k/9/8f));
        int moved=ClothDrape.Separate(Array.ConvertAll(fold,v=>v+Vector3.up*(2*s.ply)),9,false,new List<(Vector3[],Vector3[])>{(fold,Array.ConvertAll(fold,v=>Vector3.down))},s.ply);
        if(moved!=0)throw new InvalidOperationException("Separate pushed a later sheet along the inner face of a fold: "+moved);
        // Cache: a recorded sheet comes back vertex for vertex, and a changed pass description or support height misses it.
        string file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"dcl-cloth-check.bytes");System.IO.File.Delete(file);
        try
        {
            var floor=new ClothDrape.HeightGrid(-half,-half,half,half,s.cell);ClothDrape.Pending Sheet(Vector3[] v,ClothDrape.Cache c,string passes)=>ClothDrape.Begin(v,(x,z)=>Mathf.Abs(x)<s.spacing,(x,z)=>0,floor,s,c,passes);
            var record=ClothDrape.Cache.Recording(file);var settled=Tent(0);var fresh=Sheet(settled,record,"passes");fresh.Complete();fresh.Store();record.Save(file);
            var read=ClothDrape.Cache.Read(System.IO.File.ReadAllBytes(file));var again=Tent(0);var hit=Sheet(again,read,"passes");hit.Complete();
            if(!hit.Cached)throw new InvalidOperationException("Cache missed the sheet it recorded");
            for(int k=0;k<settled.Length;k++)if(settled[k]!=again[k])throw new InvalidOperationException("Cached sheet differs from the settled one");
            var otherPass=Sheet(Tent(0),read,"passes changed");otherPass.Complete();if(otherPass.Cached)throw new InvalidOperationException("Cache ignored a changed pass description");
            for(int k=0;k<floor.h.Length;k++)floor.h[k]=-half;var otherFloor=Sheet(Tent(0),read,"passes");otherFloor.Complete();if(otherFloor.Cached)throw new InvalidOperationException("Cache ignored a changed support height");
        }
        finally{System.IO.File.Delete(file);}
        Debug.Log("DCL_CLOTH_CHECK PASS");
    }
}
