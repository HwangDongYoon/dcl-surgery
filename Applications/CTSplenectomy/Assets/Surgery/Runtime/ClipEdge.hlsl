#ifndef DCL_CLIP_EDGE
#define DCL_CLIP_EDGE
// Outline of the clipped area, shared by the skin (PatientCutaway) and the coat (CoatField.hlsl) so both end at the same line.
float4 _DCLClipEdge; // x: how far the outline strays from the ellipse (m), as clipper strokes leave it; y: how far hair rooted outside hangs in (m);
// z: how much deeper the lower edge lies between the thighs (m); w: radius of the corners on the flanks (m), 0 = sharp
// The outline at one patient point p (about the field centre), once for all the lengths hair hangs in there: the skin asks for up to eight of them, and with the
// waves written out for each its shader grew so long that skin far from the clip got slower too. extent and flank: _FieldExtent, _VentralFade (x, y: fade of the
// lower edge, m); from, to: the smallest and the largest length that will be asked for (m).
struct ClipLine{float2 deep;float ellipse,slope,ends,low,fade;}; // deep: metres inside the ellipse and above the lower edge; ends, low: how far the waves move the two
ClipLine ClipLineAt(float3 p,float4 extent,inout float4 flank,float from,float to){
 float2 e=p.xz/extent.xy;ClipLine c;
 // The front end slants back down the flank, as a clipper follows the ribs. The plain ellipse left a round lobe of coat on the bulge of the
 // Pharaoh's ribs with bare skin under it (N133). flank.z: height where the slant starts (m); flank.w: depth below it that halves the length (m); 0 = off.
 if(flank.w>0&&e.y>0)e.y*=1+max(flank.z-p.y,0)/flank.w;
 // The hind end is blunt: the ellipse ran on between the thighs, and with the near thigh before one half of it the other half looked like the tip of a plate (N787).
 if(flank.w>0&&e.y<0){float centre=saturate(1-4*e.x*e.x);e.y*=1+0.1*centre;}
 // Between the thighs the skin dips under the lower edge, which is meant for the flanks: coat grew in that hollow and cut a pointed tooth into the
 // hind end of the clip (N148). There the edge lies deeper, still far above the back. The ultrasound field (flank.w 0) stays as it is.
 // The depth is round across the midline: as a tent it drew the hind end of the clip out into a point (N510).
 if(flank.w>0){float mid=saturate(1-2.2*e.x*e.x);flank.xy-=_DCLClipEdge.z*smoothstep(0.7,0.95,-e.y)*mid*mid;}
 c.ellipse=dot(e,e);c.slope=2*length(e/extent.xy); // of the squared radius, per metre
 c.deep=float2((0.5*(extent.z+extent.w)-c.ellipse)/max(c.slope,0.001),p.y-0.5*(flank.x+flank.y));c.ends=0;c.low=0;
 float end=saturate(e.y*e.y); // no more than 1: past the end the weight grew without limit and clipped spots on the ears and a paw
 float chest=e.y>0?end*end:0;c.fade=0.002+0.003*chest; // toward the chest the hair shortens over a centimetre
 // The waves are worked out only near the edge. stray: the farthest they can move it here. Beyond lies the coat, nearly every strand and pixel, or bare skin.
 float stray=_DCLClipEdge.x*(end*end+4*chest+2*(1-end));
 bool near=c.ellipse+c.slope*(from-stray-c.fade)<extent.w&&p.y-from+stray+c.fade>flank.x;
 if(flank.w>0&&_DCLClipEdge.w>0)near=near&&length(max(_DCLClipEdge.w-c.deep+to+stray,0))>_DCLClipEdge.w-c.fade;
 [branch]if(near){
  // Toward the chest the clip ended in one smooth bow, like a patch stuck on the coat (N764): each pass of the clipper stops a few mm further or shorter.
  float strokes=0;
  [branch]if(chest>0.001)strokes=1.7*sin(205*p.x+150*p.y+1.3)+1.4*sin(430*p.x+310*p.y+2.1*sin(90*p.x))+0.9*sin(1100*p.x+760*p.y);
  c.ends=_DCLClipEdge.x*end*end*(0.85*sin(95*p.z+70*p.x+60*p.y)+0.15*sin(310*p.z-250*p.x)+strokes); // at the ends only: down the steep flank a few mm would swing the line by centimetres
  // The lower edge on the flanks was one painted line (N306): there each stroke of the clipper ends a few mm higher or lower than the last.
  c.low=2*_DCLClipEdge.x*(1-end)*(0.55*sin(84*p.z+sign(p.x))+0.3*sin(205*p.z+2.6*sign(p.x))+0.15*sin(690*p.z));
 }
 return c;
}
// 1 inside the clip, 0 outside, for a strand that hangs in by over (m).
float ClipLineField(ClipLine c,float4 extent,float4 flank,float over){
 over+=c.ends;
 // Where the ellipse meets the lower edge on a flank the two lines crossed in a sharp corner; a clipper turns there in a curve. Both edges in metres,
 // joined by an arc of radius _DCLClipEdge.w. The coat fades over 4 mm, as at the lower edge before.
 if(flank.w>0&&_DCLClipEdge.w>0)return smoothstep(-c.fade,c.fade,_DCLClipEdge.w-length(max(_DCLClipEdge.w-c.deep+float2(over,over+c.low),0)));
 return (1-smoothstep(extent.z,extent.w,c.ellipse+c.slope*over))*smoothstep(flank.x,flank.y,c.deep.y+0.5*(flank.x+flank.y)-over-c.low);
}
float ClipField(float3 p,float4 extent,float4 flank,float over){ClipLine c=ClipLineAt(p,extent,flank,over,over);return ClipLineField(c,extent,flank,over);}
#endif
