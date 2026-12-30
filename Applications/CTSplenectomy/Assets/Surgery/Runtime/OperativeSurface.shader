Shader "DCL/OperativeSurface"
{
 Properties{_StrandCount("Points of the thread being pulled through the wall",Float)=0 _HoleCount("Turns of the running suture in this layer",Float)=0 _HoleColor("Blood in the holes of the suture",Color)=(0,0,0,1) _Gap("Closing gap: blood and shade between the edges",Float)=0 _GapColor("Blood in the closing gap",Color)=(0,0,0,1) _GapWidth("Half width of a gap that is almost shut and of one that is wide",Vector)=(0.002,0.009,0,0) _Film("Blood film on the wall",Float)=0 _FilmColor("Blood film colour",Color)=(1,0,0,1) _Linea("Linea alba height, fraction of the wall",Float)=0 _LineaColor("Linea alba",Color)=(1,1,1,1) _MuscleBand("Muscle band: top, bottom",Vector)=(0,0,0,0) _EdgeMix("Layer edge interlock",Float)=0 _AboveColor("Tissue above",Color)=(1,1,1,1) _BelowColor("Tissue below",Color)=(1,1,1,1) _Muscle("Muscle strength",Float)=0 _MuscleColor("Muscle colour",Color)=(1,1,1,1) _SeamWidth("Closed fascia seam half width (m)",Float)=0 _BloodLeast("Share of the blood in the palest fat",Float)=0 _Blood("Closure blood stain",Float)=0 _BloodColor("Closure blood colour",Color)=(1,1,1,1) _Color("Surface",Color)=(1,1,1,1) _OrganMottle("Organ colour variation",Float)=0 _OrganMottleScale("Organ variation frequency (cycles per m)",Float)=1 _VesselColor("Serosal vessel colour",Color)=(1,1,1,1) _VesselStrength("Serosal vessel strength",Float)=0 _VesselScale("Serosal vessel frequency (cycles per m)",Float)=1 _SheenColor("Serosa sheen colour",Color)=(1,1,1,1) _Sheen("Serosa grazing sheen",Float)=0 _WetVariation("Wet highlight variation",Float)=0 _Relief("Fine relief: cycles per m; slope",Vector)=(0,0,0,0) _Serosa("Fine surface for close views",2D)="gray"{} _SerosaVessels("Thin vessels under the serosa (red)",2D)="black"{} _SerosaSize("Its width in m, mean square slope",Vector)=(0,0,0,0) _SerosaForm("Shares of its relief, tone, gloss",Vector)=(0,0,0,0) _LampCube("Surgical lamp images (reflection)",Cube)="black"{} _LampGlint("Lamp image strength",Float)=0 _LampPatch("Wet patches per m; share of the surface wet enough",Vector)=(0,0,0,0) _CavityShade("Deepest cavity brightness",Float)=1 _CavityDepth("Depth to the deepest shade (m)",Float)=1 _Glossiness("Wet highlight",Range(0,1))=0 _Layer("Access layer",Float)=0 _FieldZ("Field",Float)=0 _Unclipped("Organ drawn past the wound window",Float)=0 _Anatomy("Reference display",Float)=0 _IsOrgan("Original segmented organ",Float)=0 _IncisionMask("Swept incision",2D)="black"{} _Window("Window extent and ceiling",Vector)=(0,0,0,0) _WindowSlope("Window ceiling rise per m of z",Float)=0 _CavityBackdrop("Cavity backdrop: depth shade, no clip",Float)=0 _MovedWound("Moved wound",2D)="black"{} _MovedWoundRange("Moved wound range",Vector)=(0,0,0,0) _MovedWoundEnabled("Moved wound enabled",Float)=0 _NonuniformWound("Nonuniform wound",Float)=0 _Tissue("Cut tissue pattern: 0 flat, 1 fat lobules, 2 fascia fibres",Float)=0 _SeptumColor("Fat septum",Color)=(1,1,1,1) _LobuleSize("Fat lobule size (m)",Float)=1 _SeptumWidth("Septum width (ratio of lobule)",Float)=0 _FibreFrequency("Fascia fibre frequency (cycles per m)",Float)=1 _FibreContrast("Fascia fibre contrast",Float)=0 _ScatterColor("Organ subsurface tint (linear)",Vector)=(0,0,0,0) _ScatterWrap("Organ subsurface wrap",Float)=0}
 SubShader{Tags{"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline"} Cull Off
 HLSLINCLUDE
 #define DCL_SOFT_SHADOW_EDGE 0.012 // the body wall and the hands throw a soft-edged shadow on the loops; it ended like a ruler (N713), DCLLit.hlsl
 #define DCL_TISSUE 1 // room light on organs is tinted, DCLLit.hlsl (N401)
 #define DCL_REST 1 // IN.color = rest position of liver and bowel, for the fine surface
 #define DCL_BREATHES 1 // breathing offset, DCLLit.hlsl (#225)
 // URP port 2026-12-03: surf() body unchanged (DCLLit.hlsl, DCLSurfacePass.hlsl). Stage 2 (2026-12-04): organs get the subsurface wrap.
 #include "Assets/Surgery/Runtime/DCLLit.hlsl"
 #include "Assets/Surgery/Runtime/WoundOutline.cginc"
 #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
 #include "Assets/Surgery/Runtime/BloodMark.hlsl"
 sampler2D _Serosa,_SerosaVessels;float4 _SerosaSize,_SerosaForm; // fine surface of liver and bowel for close views (tools/close_detail)
 fixed4 _VesselColor,_SheenColor;samplerCUBE _LampCube;float _LampGlint;float4 _LampPatch,_Relief;float _OrganMottle,_OrganMottleScale,_VesselStrength,_VesselScale,_Sheen,_WetVariation,_CavityShade,_CavityDepth;fixed4 _Color;float _Glossiness,_Layer,_FieldZ,_Anatomy,_IsOrgan,_Unclipped;float4 _Window,_MovedWoundRange;float _WindowSlope,_CavityBackdrop;float _MovedWoundEnabled,_NonuniformWound;sampler2D _IncisionMask,_MovedWound;
 float _Gap;fixed4 _GapColor;float4 _GapWidth;float _Film;fixed4 _FilmColor;float _Linea;fixed4 _LineaColor;float4 _MuscleBand;float _EdgeMix,_Muscle;fixed4 _AboveColor,_BelowColor,_MuscleColor;float _SeamWidth;float _Blood,_BloodLeast;fixed4 _BloodColor;float4 _ScatterColor;float _ScatterWrap;fixed4 _SeptumColor;float _Tissue,_LobuleSize,_SeptumWidth,_FibreFrequency,_FibreContrast;
 // The holes of the running suture in this layer, two for each turn (N526): the thread draws the tissue into a hollow that is longer across the wound than
 // along it, with dark blood in its middle. Display choices: hollow 0.6 mm deep, less glossy than the tissue around it, 2.6 mm long, 1.5 mm wide; point 0.9 mm.
 float _HoleCount;fixed4 _HoleColor;float4 _Holes[96];float _StrandCount;float4 _Strand[16];
 float3 hash3(float3 c){c=float3(dot(c,float3(127.1,311.7,74.7)),dot(c,float3(269.5,183.3,246.1)),dot(c,float3(113.5,271.9,124.6)));return frac(sin(c)*43758.5453);}
 float valueNoise(float3 p){float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);float n=lerp(lerp(lerp(hash3(i).x,hash3(i+float3(1,0,0)).x,f.x),lerp(hash3(i+float3(0,1,0)).x,hash3(i+float3(1,1,0)).x,f.x),f.y),lerp(lerp(hash3(i+float3(0,0,1)).x,hash3(i+float3(1,0,1)).x,f.x),lerp(hash3(i+float3(0,1,1)).x,hash3(i+float3(1,1,1)).x,f.x),f.y),f.z);return n;}
 // Fine unevenness of a wet surface: the normal leans with a noise field. The noise lies on a grid: turned, its squares do not show.
 float3 relief(float3 normal,float3 p,float frequency,float slope)
 {
  float3x3 turn={0,.8,.6,-.8,.36,-.48,-.6,-.48,.64};
  float3 r=mul(turn,p*frequency);float h=valueNoise(r),e=0.25;float3 g=(float3(valueNoise(r+float3(e,0,0)),valueNoise(r+float3(0,e,0)),valueNoise(r+float3(0,0,e)))-h)/e,wn=normalize(normal);g=mul(g,turn);
  return normalize(wn-slope*(g-dot(g,wn)*wn));
 }
 float edgeSample(float z,bool right){int lo=0;int hi=(int)_MovedWoundRange.z-1;for(int i=0;i<11;i++){if(hi-lo<=1)break;int mid=(lo+hi)/2;float4 knot=tex2Dlod(_MovedWound,float4(0.5,(mid+0.5)/_MovedWoundRange.z,0,0));float kz=right?knot.a:knot.g;if(kz<z)lo=mid;else hi=mid;}float4 a=tex2Dlod(_MovedWound,float4(0.5,(lo+0.5)/_MovedWoundRange.z,0,0));float4 b=tex2Dlod(_MovedWound,float4(0.5,(hi+0.5)/_MovedWoundRange.z,0,0));float az=right?a.a:a.g,bz=right?b.a:b.g;return lerp(right?a.b:a.r,right?b.b:b.r,saturate((z-az)/(bz-az)));}
 // Negative where the surface is cut away: the cut layers outside the open cut, the organs outside the window. DCLFrag asks this first and returns
 // right after its one discard. With clip() calls spread through DCLSurf, a branch added after them left parts of clipped organs drawn (Metal).
 // Rule: every cut condition goes into DCLKeep, no clip() into DCLSurf.
 #define DCL_KEEP DCLKeep
 static float dclCover=1; // share of the pixel the organ covers at the side of the window
 float DCLKeep(DCLInput IN)
 {
  float3 p=IN.worldPos;p.z-=_FieldZ;float keep=1,depth=tex2Dlod(_IncisionMask,float4(0.5,(p.z/_Window.y+1)/2,0,0)).r;
  if(_Layer>0){keep=min(depth,_Window.x*depth-abs(p.x));if(depth>_Layer)keep=-1;}
  if(_IsOrgan>0.5 && _Anatomy<0.5 && _Unclipped<0.5)
  {
   float side; // metres inside the window, across the wound
   keep=min(keep,min(_Window.y-abs(p.z),depth-_Window.w));
   if(_MovedWoundEnabled>0.5)
   {
    float t=(p.z-_MovedWoundRange.x)/(_MovedWoundRange.y-_MovedWoundRange.x);keep=min(keep,min(t,1-t));
    float2 edges=_NonuniformWound>0.5?float2(edgeSample(p.z+_FieldZ,false),edgeSample(p.z+_FieldZ,true)):tex2Dlod(_MovedWound,float4(0.5,(saturate(t)*(_MovedWoundRange.z-1)+0.5)/_MovedWoundRange.z,0,0)).rg;
    side=min(p.x-edges.x,edges.y-p.x);
   }
   else side=_Window.x*(1-pow(saturate(abs(p.z)/_Window.y),_WoundSpindle))-abs(p.x); // without the pull of the retractor: past it the cut rim of the liver showed as a dark line under the wall (N308)
   // MSAA smooths the edges of triangles, not this cut: thrown away pixel by pixel, it ran in stairs (N837, as the skin in N124). The pixels on the line
   // cover a part of the samples (AlphaToMask in the forward pass), in whole samples of the four.
   dclCover=round(4*saturate(0.5+side/max(length(float2(ddx(side),ddy(side))),1e-6)))/4;keep=min(keep,dclCover-0.01);
  }
  return keep;
 }
 void DCLSurf(inout DCLInput IN,inout SurfaceOutputStandard o)
 {
  float3 p=IN.worldPos;p.z-=_FieldZ;
  o.Alpha=dclCover;
  o.Scatter=half4(_ScatterColor.rgb,_ScatterWrap*step(0.5,_IsOrgan)); // segmented organs only, not the cut layers
  float ceiling=_Window.z+_WindowSlope*p.z; // #225: the organ ceiling follows the skin along the cut. #274: it only sets the cavity shade now; clipping organs at it cut the cranial liver into floating pieces once the full window showed them.
  fixed3 albedo=_Color.rgb;
  float lump=0; // cut fat: -0.5 in the hollows, 0.5 on the lobules
  if(_Tissue>0.5&&_Tissue<1.5){float stain=valueNoise(p/_LobuleSize*0.45)*0.6+valueNoise(p/_LobuleSize*1.3+3.7)*0.4;
   // Cut fat is a soft, uneven mass: paler lobules that run into each other, blood in the hollows between them. Drawn as cells with borders it read as a cartoon (E3).
   float lobe=valueNoise(p/_LobuleSize*1.3+5.1)*0.55+valueNoise(p/_LobuleSize*3.1+1.9)*0.3+valueNoise(p/_LobuleSize*7.3)*0.15;albedo=lerp(albedo*(0.8+0.4*lobe),_SeptumColor.rgb,_SeptumWidth*0.6*(1-smoothstep(0.25,0.5,lobe))*(1-0.5*_Blood));lump=_Blood*(smoothstep(0.15,0.85,lobe)-0.5);
   albedo=lerp(albedo,_BloodColor.rgb,_Blood*lerp(_BloodLeast,1,smoothstep(0.2,0.75,stain)));}
  else if(_Tissue>1.5){float fibre=valueNoise(float3(p.x*_FibreFrequency,p.y*_FibreFrequency,p.z*_FibreFrequency*0.04));albedo*=1+_FibreContrast*(fibre*2-1);if(_Blood>0){float stain=valueNoise(p/0.004)*0.6+valueNoise(p/0.0015+3.7)*0.4;float seam=_SeamWidth>0?1-smoothstep(_SeamWidth*0.4,_SeamWidth*1.6,abs(p.x+(stain-0.5)*_SeamWidth*2)):0;albedo=lerp(albedo,_BloodColor.rgb,saturate(_Blood*smoothstep(0.25,0.8,stain)+0.8*seam));}}
  #ifdef DCL_WALL_MIX // wound walls only
  // Neighbouring tissues interlock at a ragged edge instead of meeting on a ruled line.
  // Abdominal wall (#225): a muscle band with fibres and pale septa, and above it the thin, broken pale edge of the linea alba and rectus sheath.
  float wander=(valueNoise(p/0.0045+6.2)*0.65+valueNoise(p/0.0016+1.4)*0.35-0.5)*0.5;
  if(_Muscle>0)
  {
   float v=IN.uv.y+wander,fibres=valueNoise(float3(p.x/0.0016,p.y/0.0007,p.z/0.012))*0.65+valueNoise(p/0.0011+3.1)*0.35;
   float3 meat=_MuscleColor.rgb*(0.85+0.75*fibres);meat=lerp(meat,_LineaColor.rgb,0.3*smoothstep(0.66,0.78,valueNoise(float3(p.x/0.003,p.y/0.0009,p.z/0.016)+7.7)));
   albedo=lerp(albedo,meat,_Muscle*smoothstep(_MuscleBand.x-0.06,_MuscleBand.x+0.06,v)*(1-smoothstep(_MuscleBand.y-0.06,_MuscleBand.y+0.06,v)));
  }
  if(_EdgeMix>0)
  {
   float ragged=valueNoise(p/0.0038)*0.6+valueNoise(p/0.0014+2.3)*0.4,other=valueNoise(p/0.0033+8.7)*0.6+valueNoise(p/0.0013+5.9)*0.4;
   // The neighbour fades in over almost half the layer and keeps a grain of its own: over 0.15 and in one flat colour it lay there in cut-out pieces (N263).
   float grain=0.75+0.5*(valueNoise(p/0.0021+3.3)*0.6+valueNoise(p/0.0008+7.1)*0.4);
   albedo=lerp(albedo,_AboveColor.rgb*grain,0.85*(1-smoothstep(0,0.45,IN.uv.y+0.45-(_EdgeMix+0.45)*saturate(ragged*1.6-0.4))));
   if(_SeamWidth<=0)albedo=lerp(albedo,_BelowColor.rgb*grain,0.85*(1-smoothstep(0,0.45,1-IN.uv.y+0.45-(_EdgeMix+0.45)*saturate(other*1.6-0.4))));
  }
  if(_Linea>0)albedo=lerp(albedo,_LineaColor.rgb*(0.93+0.14*valueNoise(float3(p.x/0.0012,p.y/0.0012,p.z/0.009))),0.95*smoothstep(0.3,0.5,valueNoise(p/0.007+4.4)*0.7+valueNoise(p/0.0025+8.1)*0.3)*smoothstep(0,0.1,IN.uv.y+wander*0.7-0.03)*(1-smoothstep(_Linea-0.08,_Linea+0.08,IN.uv.y+wander*1.1)));
  // A thin blood film over the whole cut wall: it runs across the layers in uneven patches, so they read as one wet surface.
  // On bloody fat the film is thin over the lobules and pools between them; spread evenly it hid them, and the wall was one flat orange band (N748).
  if(_Film>0)albedo=lerp(albedo,_FilmColor.rgb*(1+0.7*lump)*(0.75+0.6*dot(albedo,float3(0.35,0.45,0.2))),saturate(_Film*(1-lump)*(0.55+0.75*saturate(valueNoise(p/0.013+11.3)*0.6+valueNoise(p/0.0042+2.9)*0.55-0.15))));
  // Between edges that are being sewn together blood stands and little light comes in: the nearer the edges, the darker and redder (N483).
  if(_Gap>0){float shut=1-smoothstep(_GapWidth.x,_GapWidth.y,abs(p.x)),lump=valueNoise(p/0.0034+2.7)*0.6+valueNoise(p/0.0013+6.1)*0.4;albedo=lerp(albedo,_GapColor.rgb*(0.45+1.1*lump),_Gap*lerp(0.85,0.95,shut))*lerp(1,0.75,_Gap*shut);}
  float3 drawnIn=0;float hollow=0,pressed=0;float3 rest=p-DCLBreathOffset(IN.worldPos); // the holes are kept where the tissue lies between two breaths: compared with the breathing wall they slid beside their thread
  if(_HoleCount>0)
  {
   float blood=0;
   [loop]for(int k=0;k<(int)_HoleCount;k++)
   {
    float3 a=_Holes[2*k].xyz,b=_Holes[2*k+1].xyz;
    // The turn that lies open runs from this hole to the next: drawn tight it sinks into the tissue. Without its furrow it was a rod laid on top (N854).
    if(k+1<(int)_HoleCount){float2 run=_Holes[2*k+2].xz-b.xz,off2=rest.xz-b.xz;float far=dot(run,run);if(far>1e-6&&far<4e-4){off2-=saturate(dot(off2,run)/far)*run;float g=exp(-dot(off2,off2)/1.2e-6);pressed=max(pressed,g);drawnIn.xz+=2*0.00025*g*off2/1.2e-6;}}
    if(min(abs(rest.z-a.z),abs(rest.z-b.z))>0.007)continue; // nothing of a hollow is left there
    float3 along=normalize(a-b);
    for(int s=0;s<2;s++)
    {
     float3 off=rest-(s?b:a);float t=dot(off,along);float3 side=off-t*along;float h=exp(-t*t/6.76e-6-dot(side,side)/2.25e-6);
     hollow=max(hollow,h);blood=max(blood,exp(-dot(off,off)/8.1e-7));drawnIn+=2*0.0006*h*(t*along/6.76e-6+side/2.25e-6);
    }
   }
   albedo*=lerp(float3(1,1,1),float3(0.55,0.38,0.38),pressed);
   albedo*=lerp(float3(1,1,1),float3(0.72,0.5,0.48),0.8*hollow);albedo=lerp(albedo,_HoleColor.rgb,0.9*blood);
  }
  // The thread being pulled (N900): the wall sinks in where it runs close under or over the surface, and is red with blood where it goes through.
  // Display choices: 1.5 mm deep, 5 mm wide; blood 3 mm wide; less under the thread that only lies on the wall. Half that size was a few pixels in the near view.
  if(_StrandCount>1)
  {
   float near=1;float3 off=0;float inside=0;
   [loop]for(int k=0;k+1<(int)_StrandCount;k++)
   {
    float3 run=_Strand[k+1].xyz-_Strand[k].xyz,d=rest-_Strand[k].xyz;d-=saturate(dot(d,run)/max(dot(run,run),1e-10))*run;float d2=dot(d,d);
    if(d2<near){near=d2;off=d;}
    inside=max(inside,_Strand[k].w*exp(-d2/2e-6));
   }
   float h=exp(-near/6.25e-6)*(0.4+0.6*inside);hollow=max(hollow,h);drawnIn+=2*0.0015*h*off/6.25e-6;
   albedo*=lerp(float3(1,1,1),float3(0.62,0.3,0.28),h);albedo=lerp(albedo,_HoleColor.rgb,0.85*inside);
  }
  #endif
  float smooth=_Glossiness;
  #ifdef DCL_WALL_MIX
  // The cut is wet all over, with a fine torn grain: many small glints instead of one even stripe (live closure clips).
  IN.worldNormal=normalize(IN.worldNormal-(drawnIn-dot(drawnIn,normalize(IN.worldNormal))*normalize(IN.worldNormal)));
  IN.worldNormal=relief(relief(IN.worldNormal,p,300,0.12),p,1100,0.09);smooth=lerp(0.5+0.35*valueNoise(p/0.0035+4.7),0.3,saturate(1.6*max(hollow,pressed))); // the slope of every hole caught the lamp: a row of white beads
  o.Scatter=half4(0.45,0.12,0.05,0.35)*(1-0.7*_Gap); // less of it in a gap that closes, where the wall lies open to the lamp and turned fluorescent (N525); wet fat and muscle let the lamp through: the wall turned from it glows orange-red instead of going brown
  #endif
  // Organ serosa (user request 2026-11-10: organs read as plastic): two-octave colour variation, a warped ridge network for serosal vessels,
  // patchy wetness and a grazing sheen of the thin translucent serosa. World-space procedural, so the CT meshes need no UVs.
  if(_IsOrgan>0.5)
  {
   float3 q=p*_OrganMottleScale;float m=valueNoise(q)*0.6+valueNoise(q*2.7+5.3)*0.4;albedo*=1+_OrganMottle*(m*2-1);
   // Thin vessels under the serosa of the bowel: a picture of branching trees (tools/close_detail), laid from three sides on the place at rest.
   // The ridges of a noise that stood here ran in closed loops, like the lines of a map (N268). The liver keeps its faint ridges below.
   if(_SerosaSize.z>0)
   {
    float3 side=IN.worldNormal*IN.worldNormal;side*=side;side/=side.x+side.y+side.z;side=max(side-0.03,0);side/=side.x+side.y+side.z; // one or two sides nearly everywhere, as in CloseDetailAt
    float3 at=IN.color.xyz/_SerosaSize.z,atX=ddx(at),atY=ddy(at);float vessel=0;
    [branch]if(side.x>0)vessel+=side.x*tex2Dgrad(_SerosaVessels,at.yz,atX.yz,atY.yz).r;
    [branch]if(side.y>0)vessel+=side.y*tex2Dgrad(_SerosaVessels,at.xz+0.37,atX.xz,atY.xz).r;
    [branch]if(side.z>0)vessel+=side.z*tex2Dgrad(_SerosaVessels,at.xy+0.71,atX.xy,atY.xy).r;
    albedo=lerp(albedo,_VesselColor.rgb,vessel*_VesselStrength);
   }
   // Branching look: a warped trunk ridge plus two thinner, finer branch ridges, shown only where a slow mask is high so the net breaks into tapered segments.
   // #236 C2 (2026-12-23): organs with no serosal vessels (_VesselStrength 0) skip the vessel noise; the lerp below weighs it by 0, so
   // the colour is unchanged, only the noise evaluations are saved.
   else if(_VesselStrength>0)
   {
    float3 w=p*_VesselScale;float warp=valueNoise(w*0.35);w+=float3(warp,valueNoise(w*0.35+7.1),1-warp)*2.5;
    // A vessel thins towards its end and fades there: where the slow mask is low the ridge is cut narrower as well as weaker (E4).
    float full=smoothstep(0.1,0.75,valueNoise(p*_VesselScale*0.25+1.7));
    float vessel=0,amp=1,freq=1;for(int k=0;k<2;k++){vessel+=amp*pow(saturate(1-abs(valueNoise(w*freq+k*13.7)*2-1)),lerp(30,7,full)*(1+k));amp*=0.55;freq*=2.1;}
    // Vessels thin out from place to place but never stop: at 0 half a bowel loop was bare up to a straight line across it (N147).
    vessel*=lerp(0.3,1,full);
    albedo=lerp(albedo,_VesselColor.rgb,saturate(vessel)*_VesselStrength);
   }
   smooth*=1-_WetVariation*m;
   // The CT column of the stomach is straight and has no fine relief: each lamp drew one hard white bar down it. A slight unevenness of the
   // lit surface breaks the bars into wet spots; the mesh keeps its CT shape. The lighting reads this normal from IN (organs have no tangents).
   if(_Relief.y>0)
   {
    IN.worldNormal=relief(IN.worldNormal,p,_Relief.x,_Relief.y);
   }
   // Place at rest, normal as drawn: a pulled loop hardly turns, and the picture has no direction of its own.
   CloseDetail fine=CloseDetailAt(_Serosa,IN.color.xyz,IN.worldNormal,_SerosaSize,_SerosaForm);dclNormalTilt+=fine.tilt;albedo*=fine.tone;smooth=CloseGloss(smooth,fine);
   // Where the surface turns away within a pixel the highlight widens with the turn, as on the spleen (N163): the thin edge of the liver
   // carried a white sawtooth line of lamp light (N239).
   float3 turnX=ddx(IN.worldNormal),turnY=ddy(IN.worldNormal);float turned=min((dot(turnX,turnX)+dot(turnY,turnY))*0.5,0.18),rough=1-smooth;rough*=rough;smooth=1-sqrt(sqrt(saturate(rough*rough+turned)));
   float3 n=normalize(IN.worldNormal),v=normalize(_WorldSpaceCameraPos-IN.worldPos);o.Emission=_SheenColor.rgb*_Sheen*pow(1-saturate(abs(dot(n,v))),3);
   // Cavity shade: organs deeper below the opening receive less of the lamp and room light (cheap stand-in for occlusion by the body wall).
   float shade=lerp(1,_CavityShade,saturate((ceiling-p.y)/max(_CavityDepth,1e-4)));albedo*=shade;o.Occlusion=shade;
   // Small images of the surgical lamp on the wet film, as on the spleen (DCL/CapsuleSurface). They come from a map of lamp images and not from
   // _Glossiness: a glossy liver mirrored the whole bright sky as one white patch. Only part of the surface is wet enough to mirror a lamp, in
   // patches; evenly spread images read as a pattern.
   if(_LampGlint>0)
   {
    float wet=smoothstep(0.9-_LampPatch.y,1.1-_LampPatch.y,valueNoise(p*_LampPatch.x+3.1));
    if(wet>0)o.Emission+=texCUBElod(_LampCube,float4(reflect(-v,dot(n,v)<0?-n:n),0)).rgb*_LampGlint*shade*wet*(1-turned/0.18);
   }
  }
  // #225: the backdrop is what shows past every organ, so it takes the deepest cavity shade; between the raised loops it lay shallow
  // over the CT vessels, faced the lamp and read white.
  // The inner wall: muscle bundles behind a wet lining. Plain, it read as a brown board (E4, N107).
  if(_CavityBackdrop>0.5){float3 q=p;q.z+=0.012*valueNoise(p*24)+0.004*valueNoise(p*75+2.9);float bundle=(valueNoise(q*float3(33,33,330))+0.5*valueNoise(q*float3(76,76,760)+7.1)-0.75)*(0.25+1.1*valueNoise(p*27+5.3));albedo*=(1+0.18*bundle)*(0.86+0.28*valueNoise(p*48+1.7))*_CavityShade;smooth*=_CavityShade;o.Occlusion=_CavityShade;
   // Pale places and thin vessels as on the inside of the skin beside it (PatientCutaway.shader, N924).
   float pale=smoothstep(0.42,0.68,valueNoise(p*19+4.3));albedo=lerp(albedo,albedo.rrr*float3(1.1,0.55,0.45),0.22*pale);
   float3 way=p+0.01*float3(valueNoise(p*41+8.1),valueNoise(p*41+2.7),valueNoise(p*41+5.9));float vessel=saturate(1-abs(2*valueNoise(way*26+1.3)-1)*30)*smoothstep(0.4,0.6,valueNoise(p*15+9.7));
   albedo*=1-vessel*float3(0.25,0.5,0.45);}
  // Blood that has stood in the abdomen leaves its mark (N544). Liver and bowel are read at their place at rest, so that it stays on a loop that is pulled out.
  #ifdef DCL_WALL_MIX
  const float takes=1;
  #else
  float takes=step(0.5,_IsOrgan);
  #endif
  float still=step(0.5,_IsOrgan)*step(1e-6,_SerosaSize.x);half3 marked=albedo;
  BloodMark(lerp(IN.worldPos,mul(UNITY_MATRIX_M,float4(IN.color.xyz,1)).xyz,still),1-still,takes,marked);albedo=marked;
  o.Albedo=albedo;o.Smoothness=smooth;o.Metallic=0;
 }
 ENDHLSL
 Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForward" } AlphaToMask On
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
  #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
  #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
  #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
  #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
  #pragma multi_compile_local _ DCL_WALL_MIX
  #define DCL_PASS_FORWARD
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
 Pass { Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ZWrite On ZTest LEqual ColorMask 0
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
  #define DCL_PASS_SHADOW
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
 Pass { Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ZWrite On ColorMask R
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #define DCL_PASS_DEPTH
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
 }Fallback Off
}
