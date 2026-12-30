using System;
using DCL.Proposals.SutureSkin;
using DCL.Surgery;
using UnityEngine;
public static class TopologyCacheRegression
{
    public static void Check()
    {
        var rest=new[]{new Point3(0,0,0),new Point3(.02,0,0),new Point3(0,0,.02),new Point3(.02,0,.02)};
        var indices=new[]{0,1,2,1,3,2};var protect=new[]{false,false,false,false};var limits=new Limits(4,2,3,4,.02,1e-12,1e-6);
        var a=new SurfaceAnchor("fixture",0,new Point3(.2,.4,.4));var b=new SurfaceAnchor("fixture",1,new Point3(.4,.2,.4));
        var pull=new Pull("p",a,b,new Point3(.001,0,0),new Point3(-.001,0,0),.05,.5);
        SutureSkinResponse.ReusableTopology cache=null;int checks=0;
        void Compare(int[] faces,Point3[] points,Limits cap,Pull active,double[] taper=null,double[] weights=null)
        {
            Exception ea=null,eb=null;Response x=null,y=null;
            try{x=SutureSkinResponse.Evaluate("fixture",points,faces,protect,Array.Empty<Pull>(),new[]{active},cap,taper,weights);}catch(Exception e){ea=e;}
            try{y=SutureSkinResponse.EvaluateCached("fixture",points,faces,protect,Array.Empty<Pull>(),new[]{active},cap,taper,weights,ref cache);}catch(Exception e){eb=e;}
            if((ea==null)!=(eb==null)||ea!=null&&(ea.GetType()!=eb.GetType()||ea.Message!=eb.Message))throw new InvalidOperationException("Failure semantics differ");
            if(ea==null){for(int i=0;i<x.PositionsMetres.Length;i++)if(x.PositionsMetres[i].ToString()!=y.PositionsMetres[i].ToString()||x.DisplacementsMetres[i].ToString()!=y.DisplacementsMetres[i].ToString())throw new InvalidOperationException("Output differs");}
            checks++;
        }
        Compare(indices,rest,limits,pull);Compare(indices,rest,limits,pull);
        var altered=(Point3[])rest.Clone();altered[3]=new Point3(.02,.002,.02);Compare(indices,altered,limits,pull);Compare(indices,rest,limits,pull);
        indices[3]=0;indices[4]=3;indices[5]=2;Compare(indices,rest,limits,pull);indices[3]=1;indices[4]=3;indices[5]=2;Compare(indices,rest,limits,pull);
        var changed=(int[])indices.Clone();changed[3]=0;changed[4]=3;changed[5]=2;Compare(changed,rest,limits,pull);
        var held=cache;var invalid=(int[])indices.Clone();invalid[1]=99;Compare(invalid,rest,limits,pull);if(!ReferenceEquals(cache,held))throw new InvalidOperationException("Failure changed cache");
        var bad=(Point3[])rest.Clone();bad[1]=new Point3(double.NaN,0,0);Compare(indices,bad,limits,pull);if(!ReferenceEquals(cache,held))throw new InvalidOperationException("Failure changed cache");
        SutureSkinResponse.ReusableTopology empty=null;try{SutureSkinResponse.EvaluateCached("fixture",rest,indices,protect,Array.Empty<Pull>(),new[]{pull},new Limits(4,2,3,4,.000001,1e-12,1e-6),null,null,ref empty);throw new InvalidOperationException("Expected cap error");}catch(ArgumentException){}if(empty!=null)throw new InvalidOperationException("Failed response retained topology");
        Compare(indices,rest,new Limits(4,2,3,4,.000001,1e-12,1e-6),pull);
        protect[3]=true;Compare(indices,rest,limits,pull,new[]{.5,.5,.5,.5},new[]{.8,.8,.8,.8});protect[3]=false;
        Compare(indices,rest,limits,pull,new[]{double.NaN,1.0,1.0,1.0},null);
        var zero=new Pull("zero",a,b,new Point3(0,0,0),new Point3(0,0,0),.05,1);Compare(indices,rest,limits,zero);
        var tiny=new[]{new Point3(0,0,0),new Point3(1e-160,0,0),new Point3(0,0,1e-160),new Point3(1e-160,0,1e-160)};
        var tinyLimits=new Limits(4,2,3,4,.02,1e-322,1e-6);bool tinyFailed=false;try{SutureSkinResponse.Evaluate("fixture",tiny,indices,protect,Array.Empty<Pull>(),new[]{zero},tinyLimits);}catch(ArgumentException){tinyFailed=true;}if(!tinyFailed)throw new InvalidOperationException("Tiny numerical reference did not fail");Compare(indices,tiny,tinyLimits,zero);
        var beforeFailure=cache;try{SutureSkinResponse.EvaluateCached("fixture",rest,changed,protect,Array.Empty<Pull>(),new[]{pull},new Limits(4,2,3,4,.000001,1e-12,1e-6),null,null,ref cache);throw new InvalidOperationException("Expected topology replacement failure");}catch(ArgumentException){}
        if(!ReferenceEquals(cache,beforeFailure))throw new InvalidOperationException("Failed replacement changed existing topology");Compare(indices,rest,limits,pull);
        var edgeScale=1e-154;var edge=new[]{new Point3(0,0,0),new Point3(edgeScale,0,0),new Point3(0,0,edgeScale),new Point3(edgeScale,0,edgeScale)};
        var edgeLimits=new Limits(4,2,3,4,.02,1.0/double.MaxValue,1e-6);SutureSkinResponse.Evaluate("fixture",edge,indices,protect,Array.Empty<Pull>(),new[]{zero},edgeLimits);Compare(indices,edge,edgeLimits,zero);
        var oldProtect=protect;protect=new bool[5];
        var larger=new[]{rest[0],rest[1],rest[2],rest[3],new Point3(.04,0,.02)};var largerFaces=new[]{0,1,2,1,3,2,1,4,3};
        Compare(largerFaces,larger,new Limits(5,3,3,5,.02,1e-12,1e-6),pull);protect=oldProtect;Compare(indices,rest,limits,pull);
        if(!SutureSkinBridge.CacheEligible(131072,262144)||SutureSkinBridge.CacheEligible(131073,1)||SutureSkinBridge.CacheEligible(1,262145)||SutureSkinBridge.CacheEligible(0,1))throw new InvalidOperationException("Topology cache limit boundary incorrect");
        int faceLimit=262144;var dense=new int[faceLimit*3];for(int i=0;i<dense.Length;i+=3){dense[i]=0;dense[i+1]=1;dense[i+2]=2;}
        var denseRest=new[]{rest[0],rest[1],rest[2]};var denseLimits=new Limits(3,faceLimit,3,3,.02,1e-12,1e-6);var densePull=new Pull("dense",a,a,new Point3(0,0,0),new Point3(0,0,0),.05,1);
        SutureSkinResponse.ReusableTopology denseCache=null;SutureSkinResponse.EvaluateCached("fixture",denseRest,dense,new bool[3],Array.Empty<Pull>(),new[]{densePull},denseLimits,null,null,ref denseCache);
        if(denseCache==null||denseCache.neighbors.Length!=faceLimit*6||denseCache.offsets[3]!=faceLimit*6||denseCache.offsets[1]!=faceLimit*2||denseCache.offsets[2]!=faceLimit*4)throw new InvalidOperationException("Topology offset overflow or order failed");
        var reference=SutureSkinResponse.Evaluate("fixture",rest,indices,protect,Array.Empty<Pull>(),new[]{pull},limits);
        System.Threading.Tasks.Parallel.For(0,2,instance=>{SutureSkinResponse.ReusableTopology own=null;for(int n=0;n<30;n++){var result=SutureSkinResponse.EvaluateCached("fixture",rest,indices,protect,Array.Empty<Pull>(),new[]{pull},limits,null,null,ref own);for(int i=0;i<result.PositionsMetres.Length;i++)if(result.PositionsMetres[i].ToString()!=reference.PositionsMetres[i].ToString())throw new InvalidOperationException("Independent concurrent cache differs");}});
        Debug.Log("DCL_TOPOLOGY_CACHE_REGRESSION PASS checks="+checks+" exactOutput=true changedTopology=true changedRest=true changedVertexCount=true inPlaceIndexChange=true invalidIndex=true invalidRest=true capFailure=true failedCacheUnchanged=true failedReplacementPreserved=true protectedMask=true taperWeights=true unchangedFaces=true tinyNumericGuard=true numericBoundary=true maxTriangleOffsets=true fixedStructuralCap=true independentCachesParallel=true sharedBridgeThreads=false synthetic=true OSInput=false clinicalValidation=false");
    }
}
