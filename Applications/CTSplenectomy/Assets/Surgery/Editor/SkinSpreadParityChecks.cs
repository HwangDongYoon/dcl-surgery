using System;
using DCL.Surgery;
using UnityEngine;
public static class SkinSpreadParityChecks
{
 static float Weight(float d){float t=Mathf.Abs(d);if(t>=2)return 0;if(t>=1){float q=2-t;return q*q*q/6;}return (4-6*t*t+3*t*t*t)/6;}
 public static void Check(){var random=new System.Random(47);for(int side=3;side<=9;side+=2){var rest=new Vector3[side*side];var moved=new Vector3[rest.Length];for(int i=0;i<rest.Length;i++)moved[i]=new Vector3((float)random.NextDouble(),(float)random.NextDouble(),(float)random.NextDouble());var points=new Vector3[500];for(int i=0;i<points.Length;i++)points[i]=new Vector3((float)random.NextDouble()*2.2f-1.1f,0,(float)random.NextDouble()*2.2f-1.1f);var actual=new TissueSkinGridEmbedding(rest.Length,points,Vector3.zero,1,1,side,true).Offsets(rest,moved,1);for(int i=0;i<points.Length;i++){int half=side/2;float gx=(Mathf.Clamp(points[i].x,-1,1)+1)*half,gz=(Mathf.Clamp(points[i].z,-1,1)+1)*half;int bx=Mathf.FloorToInt(gx),bz=Mathf.FloorToInt(gz);Vector3 expected=Vector3.zero;for(int z=bz-1;z<=bz+2;z++)for(int x=bx-1;x<=bx+2;x++){int rx=x<0?-x:x>=side?2*(side-1)-x:x,rz=z<0?-z:z>=side?2*(side-1)-z:z;float sign=(x<0||x>=side?-1:1)*(z<0||z>=side?-1:1);expected+=moved[rz*side+rx]*(sign*Weight(gx-x)*Weight(gz-z));}if(Vector3.Distance(expected,actual[i])>1e-6f)throw new Exception("cached interpolation changed");}}Debug.Log("DCL_SKIN_SPREAD_PARITY PASS sides=3,5,7,9 randomized=true synthetic=true clinical=false");}
}
