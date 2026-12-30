using System;
using DCL.Proposals.SutureSkin;
using UnityEngine;
public static class SutureSmallFaceResponseChecks
{
 static bool Run(Point3[] p,bool allow,Pull[] pulls,double[] weights=null){try{SutureSkinResponse.Evaluate("small",p,new[]{0,1,2},new[]{false,false,false},Array.Empty<Pull>(),pulls,new Limits(3,1,2,3,1,1e-12,1e-6,allow),null,weights);return true;}catch(ArgumentException){return false;}}
 public static void Check(){var small=new[]{new Point3(0,0,0),new Point3(1,0,0),new Point3(0,2e-13,0)};var degenerate=new[]{small[0],small[1],small[0]};var anchor=new SurfaceAnchor("small",0,new Point3(0,0,1));var pull=new Pull("collapse",anchor,anchor,new Point3(0,-1.2e-13,0),new Point3(0,0,0),.01,1);var flip=new Pull("flip",anchor,anchor,new Point3(0,-4e-13,0),new Point3(0,0,0),.01,1);if(Run(small,false,Array.Empty<Pull>())||!Run(small,true,Array.Empty<Pull>())||Run(degenerate,true,Array.Empty<Pull>())||Run(small,true,new[]{pull},new[]{0d,0d,1d})||Run(small,true,new[]{flip},new[]{0d,0d,1d}))throw new Exception("small face response guard regression");Debug.Log("DCL_SUTURE_SMALL_FACE_RESPONSE PASS defaultReject=true originalAllowed=true degenerateRejected=true collapseRejected=true inversionRejected=true synthetic=true clinical=false");}
}
