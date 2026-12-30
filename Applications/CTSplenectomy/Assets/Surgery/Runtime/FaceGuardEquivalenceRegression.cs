using System;
using DCL.Proposals.SutureSkin;
using UnityEngine;
public static class FaceGuardEquivalenceRegression
{
    public static void Check()
    {
        var random=new System.Random(4129);SutureSkinResponse.ReusableTopology cache=null;int checks=0,errors=0;
        for(int trial=0;trial<120;trial++)
        {
            int side=trial%3==0?8:9;var rest=new Point3[side*side];var protect=new bool[rest.Length];
            for(int z=0;z<side;z++)for(int x=0;x<side;x++){int i=z*side+x;rest[i]=new Point3(x*.01,(random.NextDouble()-.5)*.0001,z*.01);protect[i]=trial%5==0&&i%7==0;}
            var triangles=new int[(side-1)*(side-1)*6];int n=0;for(int z=0;z<side-1;z++)for(int x=0;x<side-1;x++){int a=z*side+x,b=a+1,c=a+side,d=c+1;triangles[n++]=a;triangles[n++]=b;triangles[n++]=c;triangles[n++]=b;triangles[n++]=d;triangles[n++]=c;}
            var a0=new SurfaceAnchor("grid",trial%(triangles.Length/3),new Point3(.2,.3,.5));var a1=new SurfaceAnchor("grid",(trial*7)%(triangles.Length/3),new Point3(.3,.3,.4));
            double amount=trial%4==0?0:trial%4==1?.2:trial%4==2?.7:1;double offset=trial%11==0?.1:.0002;
            var pull=new Pull("p",a0,a1,new Point3(offset,0,0),new Point3(-offset,0,0),.04,amount);var limits=new Limits(rest.Length,triangles.Length/3,2,rest.Length,.02,1e-12,1e-6);
            Exception ea=null,eb=null;Response first=null,second=null;
            try{first=SutureSkinResponse.Evaluate("grid",rest,triangles,protect,Array.Empty<Pull>(),new[]{pull},limits);}catch(Exception e){ea=e;}
            try{second=SutureSkinResponse.EvaluateCached("grid",rest,triangles,protect,Array.Empty<Pull>(),new[]{pull},limits,null,null,ref cache);}catch(Exception e){eb=e;}
            if((ea==null)!=(eb==null)||ea!=null&&(ea.GetType()!=eb.GetType()||ea.Message!=eb.Message))throw new InvalidOperationException("Failure differs trial="+trial);
            if(ea==null){for(int i=0;i<rest.Length;i++)if(first.PositionsMetres[i].ToString()!=second.PositionsMetres[i].ToString()||first.DisplacementsMetres[i].ToString()!=second.DisplacementsMetres[i].ToString())throw new InvalidOperationException("Output differs trial="+trial);}
            else errors++;checks++;
        }
        Debug.Log("DCL_FACE_GUARD_EQUIVALENCE PASS cases="+checks+" referenceFailures="+errors+" changedAndUnchangedFaces=true synthetic=true OSInput=false clinicalValidation=false");
    }
}
