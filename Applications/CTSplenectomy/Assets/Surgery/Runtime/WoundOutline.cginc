// GPU copy of WoundOutline.cs (#225 spindle wound): half-width W*(1-|z/L|^p) at z from the cut centre, 0 at |z| >= L.
#ifndef DCL_WOUND_OUTLINE
#define DCL_WOUND_OUTLINE
float _WoundSpindle;float4 _WoundPull; // pull of the retractor blades, WoundOutline.Pull (N308)
float woundHalfWidth(float z,float width,float length){float along=_WoundPull.x>0?(z-_WoundPull.y)/_WoundPull.z:0;along*=along;return width*min(1,(1-pow(saturate(abs(z)/length),_WoundSpindle))*(1+_WoundPull.x/(1+along*along)));}
#endif
