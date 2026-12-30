#ifndef DCL_COAT_FIELD
#define DCL_COAT_FIELD
// Shared by V59Fibre.shader (alpha) and DrapeFibreCull.compute (drops the strands clipped away). The includer declares _FieldZ. p is the patient point
// (DCLPatientPoint of the world position).
// Same prepared-field weight as PatientCutaway's authored path: coat fibres thin out where the skin reads clipped.
#include "Assets/Surgery/Runtime/ClipEdge.hlsl"
float _AuthoredField,_Prepared;float4 _ClipA,_ClipB,_FieldExtent,_VentralFade;float4 _ClipPoints[6];
float ClipAreaValue(int index){if(index==0)return _ClipA.x;if(index==1)return _ClipA.y;if(index==2)return _ClipA.z;if(index==3)return _ClipA.w;if(index==4)return _ClipB.x;return _ClipB.y;}
float PreparedFieldAt(float3 p,float over){
 if(_AuthoredField<0.5)return 0;
 p.z-=_FieldZ;
 float field=ClipField(p,_FieldExtent,_VentralFade,over);
 [branch]if(field<=0)return 0; // most of the coat
 float best=1e20;int chosen=0;
 for(int i=0;i<6;i++){float distance=length(p.xz-_ClipPoints[i].xy);if(distance<best){best=distance;chosen=i;}}
 return field*_Prepared*ClipAreaValue(chosen);
}
#endif
