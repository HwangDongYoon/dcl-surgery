using System;
using System.Linq;
using DCL.Surgery;
using UnityEngine;
public static class SkinCompliantSpreadChecks
{
 public static void Check(){const int side=5;var rest=new Vector3[side*side];var moved=new Vector3[rest.Length];for(int z=0;z<side;z++)for(int x=0;x<side;x++){int i=z*side+x;rest[i]=new Vector3(x,0,z);moved[i]=rest[i];}moved[2*side+2]+=Vector3.up*.01f;var vertices=new[]{new Vector3(-1,0,0),new Vector3(1,0,0),new Vector3(0,0,-1),new Vector3(0,0,1),new Vector3(-.5f,0,0),Vector3.zero};var smooth=new TissueSkinGridEmbedding(rest.Length,vertices,Vector3.zero,1,1,side,true);var serial=smooth.Offsets(rest,moved,1);var parallel=smooth.Offsets(rest,moved,4);if(!serial.SequenceEqual(parallel))throw new Exception("parallel embedding differs");for(int i=0;i<4;i++)if(serial[i].magnitude>1e-7f)throw new Exception("influence crossed fixed boundary");if(serial[4].y<=0||serial[5].y<=serial[4].y)throw new Exception("localized compliant displacement did not spread");foreach(var p in serial)if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z))throw new Exception("nonfinite spread");Debug.Log("DCL_SKIN_COMPLIANT_SPREAD PASS boundary=true localSpread=true parallel=true synthetic=true clinical=false");}
}
