using System;
using System.Linq;
using DCL.Proposals.SutureSkin;
// Pure numerical contract checks only: no Unity upload, native input or clinical claim.
class SutureSkinResponseChecks
{
    static int checks;
    static void Need(bool ok,string label){checks++;if(!ok)throw new Exception(label);}
    static bool Equal(Point3[] a,Point3[] b)=>a.Zip(b,(x,y)=>x.X==y.X&&x.Y==y.Y&&x.Z==y.Z).All(x=>x);
    static void Reject(Action action,string label){try{action();}catch(ArgumentException){checks++;return;}throw new Exception("Accepted "+label);}
    static int Main()
    {
        var rest=new Point3[50];var protect=new bool[50];
        for(int sheet=0;sheet<2;sheet++)for(int z=0;z<5;z++)for(int x=0;x<5;x++)
        {int i=sheet*25+z*5+x;rest[i]=new Point3((x-2)*.015,sheet*.0001,(z-2)*.015);protect[i]=x==0||x==4||z==0||z==4;}
        var indices=new System.Collections.Generic.List<int>();
        for(int sheet=0;sheet<2;sheet++)for(int z=0;z<4;z++)for(int x=0;x<4;x++)
        {int a=sheet*25+z*5+x;indices.AddRange(new[]{a,a+5,a+1,a+1,a+5,a+6});}
        var triangles=indices.ToArray();int corner=Array.IndexOf(triangles,12),triangle=corner/3;var weights=new[]{new Point3(1,0,0),new Point3(0,1,0),new Point3(0,0,1)};
        var anchor=new SurfaceAnchor("fixture-m",triangle,weights[corner%3]);
        var limits=new Limits(50,triangles.Length/3,4,50,.03,1e-12,1e-5);
        var original=(Point3[])rest.Clone();var originalTriangles=(int[])triangles.Clone();var originalMask=(bool[])protect.Clone();
        var empty=Array.Empty<Pull>();
        Response Run(Pull[] locked,Pull[] active)=>SutureSkinResponse.Evaluate("fixture-m",rest,triangles,protect,locked,active,limits);
        Pull Pull(float amount)=>new Pull("active",anchor,anchor,new Point3(0,-.001,0),new Point3(0,0,0),.033,amount);
        var zero=Run(empty,empty);Need(Equal(zero.PositionsMetres,rest),"empty exact rest");
        var active=Run(empty,new[]{Pull(.5f)});Need(active.PositionsMetres[12].Y<rest[12].Y,"actual attached vertex moves");
        Need(Equal(active.PositionsMetres.Skip(25).ToArray(),rest.Skip(25).ToArray()),"near disconnected sheet unchanged");
        for(int i=0;i<rest.Length;i++)if(protect[i])Need(Equal(new[]{active.PositionsMetres[i]},new[]{rest[i]}),"protected "+i);
        var locked=new[]{SutureSkinResponse.Freeze(Pull(.5f))};Need(Equal(active.PositionsMetres,Run(locked,empty).PositionsMetres),"freeze exact field");
        var additional=new Pull("additional",anchor,anchor,new Point3(0,-.001,0),new Point3(0,0,0),.033,.25);
        Need(Run(locked,new[]{additional}).PositionsMetres[12].Y<active.PositionsMetres[12].Y,"overlap adds");
        Need(Equal(active.PositionsMetres,Run(locked,empty).PositionsMetres),"cancel preserves locked");
        Need(Equal(Run(empty,empty).PositionsMetres,rest),"new case exact reset");
        var attached=active.Anchors[0];Need(attached.DeformedPositionMetres.Y==active.PositionsMetres[12].Y,"anchor follows returned triangle");
        Need(attached.ResidualMetres.Length<1e-12,"vertex anchor residual explicit");
        Reject(()=>Run(empty,new[]{Pull(float.NaN)}),"NaN");
        Reject(()=>Run(empty,new[]{new Pull("bad",new SurfaceAnchor("wrong",triangle,weights[corner%3]),anchor,new Point3(0,-.001,0),new Point3(0,0,0),.033,1)}),"binding");
        Reject(()=>Run(empty,new[]{Pull(.5f),Pull(.5f)}),"duplicate");
        Reject(()=>Run(empty,new[]{new Pull("cap",anchor,anchor,new Point3(0,-.1,0),new Point3(0,0,0),.033,1)}),"displacement cap");
        var invalidTaper=new double[rest.Length];invalidTaper[0]=double.NaN;
        Reject(()=>SutureSkinResponse.Evaluate("fixture-m",rest,triangles,protect,empty,new[]{Pull(.5f)},limits,invalidTaper),"nonfinite support taper");
        var identityTaper=Enumerable.Repeat(1d,rest.Length).ToArray();
        Need(Equal(active.PositionsMetres,SutureSkinResponse.Evaluate("fixture-m",rest,triangles,protect,empty,new[]{Pull(.5f)},limits,identityTaper).PositionsMetres),"identity taper preserves original response");
        Reject(()=>SutureSkinResponse.Evaluate("fixture-m",rest,triangles,protect,empty,new[]{Pull(.5f)},limits,null,invalidTaper),"nonfinite kernel weight");
        Reject(()=>SutureSkinResponse.Evaluate("fixture-m",rest,triangles,protect,empty,new[]{Pull(.5f)},limits,null,new double[1]),"kernel length");
        Need(Equal(rest,SutureSkinResponse.Evaluate("fixture-m",rest,triangles,protect,empty,new[]{Pull(.5f)},limits,null,new double[rest.Length]).PositionsMetres),"explicit zero visual response preserves actual rest");
        Need(Equal(rest,original)&&triangles.SequenceEqual(originalTriangles)&&protect.SequenceEqual(originalMask),"all caller inputs immutable after accepts/rejects");
        Console.WriteLine("SUTURE_SKIN_RESPONSE PASS assertions="+checks+" synthetic=true UnityUpload=false clinicalValidation=false");return 0;
    }
}
