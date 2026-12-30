// Exact operative wound clipping; checked against PatientCutaway in the fixture.
#include "Assets/Surgery/Runtime/WoundOutline.cginc"
 float edgeSample(float z,bool right){
  int lo=0;int hi=(int)_MovedWoundRange.z-1;
  for(int i=0;i<11;i++) { if(hi-lo<=1) break; int mid=(lo+hi)/2;float4 knot=tex2Dlod(_MovedWound,float4(0.5,(mid+0.5)/_MovedWoundRange.z,0,0));float kz=right?knot.a:knot.g;if(kz<z)lo=mid;else hi=mid; }
  float4 a=tex2Dlod(_MovedWound,float4(0.5,(lo+0.5)/_MovedWoundRange.z,0,0));float4 b=tex2Dlod(_MovedWound,float4(0.5,(hi+0.5)/_MovedWoundRange.z,0,0));
  float az=right?a.a:a.g,bz=right?b.a:b.g;return lerp(right?a.b:a.r,right?b.b:b.r,saturate((z-az)/(bz-az)));
 }

 // 0 where the wound or the cutaway removes the coat, 1 elsewhere. The coat is blended without depth writes, so opacity 0 draws the same picture
 // as clip(); with a clip() in the fragment an Apple GPU ran it once per MSAA sample instead of once per pixel (issue #236).
 float FibreWoundVisible(float3 world){
 float3 p=DCLPatientPoint(world);p.z-=_FieldZ;
 if (_Anatomy>0.5&&_CutLimits.x<p.y)return 0;
 [branch]if(_MovedWoundEnabled<=0.5&&_Open<=0)return 1; // no wound yet
 float localOpening=tex2D(_ClosureMask,float2(0.5,(p.z/_CutLimits.w+1)/2)).r;
 float depth=tex2D(_IncisionMask,float2(0.5,(p.z/_CutLimits.w+1)/2)).r;
 if(_MovedWoundEnabled>0.5){float t=(p.z-_MovedWoundRange.x)/(_MovedWoundRange.y-_MovedWoundRange.x);float2 edges=_NonuniformWound>0.5?float2(edgeSample(p.z+_FieldZ,false),edgeSample(p.z+_FieldZ,true)):tex2D(_MovedWound,float2(0.5,(saturate(t)*(_MovedWoundRange.z-1)+0.5)/_MovedWoundRange.z)).rg;if(_Open>0 && p.y>_CutLimits.y && t>=0 && t<=1 && p.x>edges.x && p.x<edges.y)return 0;}
 else if(_Open>0 && depth>0 && p.y>_CutLimits.y && abs(p.x)<woundHalfWidth(p.z,_CutLimits.z*_Open*localOpening*depth,_CutLimits.w) && abs(p.z)<_CutLimits.w) return 0;
 return 1;
 }
