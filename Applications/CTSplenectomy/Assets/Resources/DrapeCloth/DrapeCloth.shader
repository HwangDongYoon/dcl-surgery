// Drape cloth: one sheet seen from both sides. A settled drape folds over in places, so its back faces the camera; it is lit with the
// flipped normal there instead of the front normal, which turned folded-over patches black.
// Woven cotton (issue #225, user 2026-12-13 "녹색 면포"): a plain-weave tile and fine relief, both in world x/z so the
// cloth mesh, its cache and its UVs stay unchanged. Display only.
Shader "DCL/DrapeCloth"
{
 Properties{_ShadowEdge("Reach of the soft end of a shadow on it (m, 0 = off)",Float)=0 _WeaveMean("Mean brightness of the weave",Float)=1 _Fold("Lines from the pack: distance, reach (m), slope, roundness (m)",Vector)=(1,1,0,0) _Pucker("Folds beside the seam: height, distance, reach (m)",Vector)=(0,1,1,0) _Detail("Threads of the cloth",2D)="gray"{} _DetailSize("Width of that picture (m, 0 = off), mean square slope",Vector)=(0,0,0,0) _DetailForm("Shares of its relief, tone and gloss",Vector)=(0,0,0,0) _Soil("How far the drape is soiled at this stage",Range(0,1))=0 _SoilWindow("Window in the drape: half width, half length, centre z, shift of the stains (m)",Vector)=(1,1,0,0) _SoilColor("Cotton soaked with blood; alpha: how much of the cloth colour it hides",Color)=(0,0,0,0) _SoilShape("Blood stains: size, reach from the window (m), share of the cloth, drop size (m)",Vector)=(1,1,0,1) _SoilWet("Wet edge: reach (m), how much darker",Vector)=(1,0,0,0) _HemLight("Light the skin throws onto the hem of the window",Color)=(0,0,0,0) _Seam("Seam of the hem: stitch length, distance from the edge, thread width, height of the hem (m)",Vector)=(0,0,0,0) _FromUV("Weave from the mesh UV (m) instead of world x/z",Float)=0 _Bounce("Light thrown back onto hanging faces",Float)=0 _Color("Cloth",Color)=(1,1,1,1) _Glossiness("Smoothness",Range(0,1))=0 _MainTex("Weave",2D)="white"{} _WeaveScale("Weave tiles per metre",Float)=0 _CreaseTile("Slope of the creases, drawn once at start-up",2D)="black"{} _CreaseTileSize("Side of that picture (m)",Float)=1 _WrinkleWavelength("Wrinkle wavelength m",Float)=1 _WrinkleStretch("Wrinkle length over width",Float)=1 _WrinkleHeight("Fine wrinkle height m",Float)=0 _ShadowLift("Own shadow read this far off the sheet where it stands along the light (m)",Float)=0 _ShadowGraze("Own shadow is half where the cosine to the light is 0, whole from here",Range(0,1))=0 _Scatter("Light wrap",Range(0,1))=0}
 // Drawn before the other opaque surfaces: it covers most of the patient, whose costly skin then fails the depth test instead of being shaded.
 SubShader{Tags{"Queue"="Geometry-10" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline"} Cull Off
 HLSLINCLUDE
 #define DCL_BREATHES 1 // breathing offset, DCLLit.hlsl (#225)
 float _ShadowLift,_ShadowGraze,_ShadowEdge;
 #define DCL_SOFT_SHADOW_EDGE _ShadowEdge // N212, N569
 #define DCL_SHEET_SHADOW_LIFT _ShadowLift
 #define DCL_SHEET_SHADOW_GRAZE max(_ShadowGraze,1e-3)
 #include "Assets/Surgery/Runtime/DCLLit.hlsl"
 #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
 sampler2D _Detail;float4 _DetailSize,_DetailForm; // threads of the cloth, no two alike (tools/close_detail)
 fixed4 _Color;half _Glossiness;sampler2D _CreaseTile;float _WeaveMean,_CreaseTileSize,_WrinkleWavelength,_WrinkleHeight,_Scatter,_FromUV,_Bounce,_WrinkleStretch;float4 _Seam,_HemLight,_SoilWindow,_SoilColor,_SoilShape,_SoilWet;float _Soil;
 // Relief of the cloth: single creases with a beginning and an end, left by folding and handling, over soft unevenness. It tilts the normal, so every light
 // shows it; as a change of brightness alone it read as brush strokes (N22) or, weaker, as plastic (N238), and creases along the ridges of a noise closed into
 // loops. The slope is written out, so nothing is differenced between pixels; that of the creases lies in a picture (SurgeryWorld.CreaseTile). Shading only: the simulated sheet and its cache are untouched.
 float4 Random(float2 cell,float layer){float4 p=frac(float4(cell.xyx,layer)*float4(.1031,.1030,.0973,.1099));p+=dot(p,p.wzxy+33.33);return frac((p.xxyz+p.yzzw)*p.zywx);}
 // Slope of a smooth uneven surface of height 0 to 1 and period 1.
 float2 Swell(float2 p,float layer){float2 i=floor(p),f=p-i,u=f*f*f*(f*(f*6-15)+10),d=30*f*f*(f-1)*(f-1);
  float a=Random(i,layer).x,b=Random(i+float2(1,0),layer).x,c=Random(i+float2(0,1),layer).x,k=a-b-c+Random(i+1,layer).x;return d*float2(b-a+k*u.y,c-a+k*u.x);}
 // Lines a drape keeps from lying folded in its pack: straight, sharp, every second one the other way up, stronger here and weaker there (x: distance
 // between them, y: how far the bend reaches, z: slope beside the line).
 float4 _Fold,_Pucker;
 float2 Pressed(float2 at,float2 pixel){[branch]if(_Fold.z<=0)return 0;float2 k=round(at/_Fold.x),d=at-k*_Fold.x+.0012*sin(at.yx*41+k*1.7);
  return _Fold.z*(1-4*frac(k*.5))*(.6+.4*sin(at.yx*11+k*2.4))*exp(-abs(d)/_Fold.y)*d/(abs(d)+max(pixel,_Fold.w)+1e-5);} // w: the line is round, or the shade changes from one pixel to the next like a seam between two pictures (N476)
 // The seam of the hem draws the sheet in: short folds run out from the window and flatten within a few centimetres (x: height, y: distance between them, z: reach).
 float2 Puckers(float2 at){float2 p=at-float2(0,_SoilWindow.z),q=p/_SoilWindow.xy;float r=max(length(p),1e-4),far=r*max(0,1-1/max(length(q),1e-3));if(far>4*_Pucker.z)return 0;
  float2 away=p/r;float run=atan2(q.y,q.x)*.5*(_SoilWindow.x+_SoilWindow.y);
  return float2(-away.y,away.x)*(_Pucker.x/_Pucker.y*(Swell(float2(run,.12*far)/_Pucker.y,5).x+.6*Swell(float2(run,.12*far)*.43/_Pucker.y,6).x)*exp(-far/_Pucker.z));}
 float3 Relief(float2 at,float3 position,float3 n,bool window){float2 across=ddx(at),down=ddy(at);
  float2 grain=float2(1,1/_WrinkleStretch)/_WrinkleWavelength;
  float2 slope=_WrinkleHeight*grain*(Swell(at*grain,1)+.94*Swell(at*grain*2.5+7,2))
   +tex2D(_CreaseTile,at/_CreaseTileSize).rg+Pressed(at,.5*(abs(across)+abs(down)));
  if(window)slope+=Puckers(at);
  float3 sx=ddx(position),sy=ddy(position),r1=cross(sy,n),r2=cross(n,sx);float area=dot(sx,r1);return abs(area)>1e-14?-(dot(slope,across)*r1+dot(slope,down)*r2)/area:0;}
 // Uneven surface of height 0 to 1 and period 1, one look into the noise the skin uses (SurgeryWorld).
 sampler3D _DCLSkinNoise;float Uneven(float2 p,float layer){float2 i=floor(p),f=p-i;return tex3Dlod(_DCLSkinNoise,float4((float3(i+f*f*(3-2*f),layer)+0.5)/64,0)).r;}
 // Cloth round the window after the work in the belly (N311): wet from fluid along the edge, a few stains of blood that start at the edge and spread outward,
 // and single drops, round or drawn out. Blood in green cotton is a dark red brown, not red, and it dries darkest at its border.
 // Outside it creeps on along the threads (N407): each thread and each bundle of them a different way, or the
 // ends read as ruled lines (N460). A drop creeps along both threads, so no drop is a clean oval (N458). x: wet, y: blood, z: border, w: thickness.
 // slope: fall of the cloth per metre. A drop keeps its size on the cloth: laid down from above it grew into a stick where the cloth hangs steeply (N557).
 // y: height. The small shapes change with it: read from above only, a stain ended on the upright wall of the hem in a ruled line (N751).
 // The hem counts as high as the cloth beside it: at its step up the outline of a stain jumped sideways, as if painted on two sheets (N874).
 float4 Soil(float2 at,float y,float pixel,float2 slope){
  float2 p=at-float2(0,_SoilWindow.z);float r=length(p),e=length(p/_SoilWindow.xy),out_=r*max(0,1-1/max(e,1e-3));if(out_>2*_SoilShape.y)return 0;
  float2 away=p/max(r,1e-4);float size=_SoilShape.x,far=out_/_SoilShape.y;at=p+_SoilWindow.w;
  // The noise is read closer to the window than the point lies, which draws its shapes out along the way down.
  float2 q=(at-away*(.25*out_))/size,weft=float2(.0014,.0006),warp=weft.yx;
  // Height above the bar; the farther from the window, the higher the bar.
  // Short and weak: runs of 9 mm along both threads made a large stain a square with a cross on it (N657). -.002 keeps the area of the stains.
  // Threads finer than a pixel give their mean, or they flicker. Longer and stronger runs along them made the end of a stain a comb, and one depth inside made it paint (N593).
  float fine=saturate(2-pixel/.0005),a=Uneven(at/weft,13)*Uneven(at/(2.7*weft)+3,18),b=Uneven(at/warp,13)*Uneven(at/(2.7*warp)+3,18),creep=lerp(.25,.8*max(a,b),fine);
  // The squares of the noise are bent as well: from the operator's side a turned square still looked square (N657). The threads shift them too:
  // where a stain ends steeply the creep above cannot move its side, and it lay on the cloth like a strip of brown tape (N956).
  q+=.2*sin(q.yx*2.6+float2(1.3,4.1));q+=.11*sin(q.yx*6.7+float2(3.7,.6))+.09*fine*(a-b)*float2(1,-1);
  // Each noise lies turned: with its squares along the threads a stain had the straight sides of a brush stroke (N515).
  float over=.05+.6*Uneven(mul(float2x2(.8,-.6,.6,.8),q),11)+.24*Uneven(mul(float2x2(.28,.96,-.96,.28),q)*2.1,12+2.1*y/size)+.12*Uneven(mul(float2x2(.6,-.8,.8,.6),q)*4.7,15+4.7*y/size)+.03*creep-.002-lerp(.875,.82-1.3*_SoilShape.z,_Soil)-.4*smoothstep(.05,1,far);
  float blood=smoothstep(0,.05+pixel/size,over),part=Uneven(at/size*2.9,16),border=blood*(1-smoothstep(.02,.07+.14*part,over)),thick=smoothstep(0,.4,over+.3*(part-.5)+.12*(Uneven(at/size*7.3,21)-.5));
  float2 side=float2(-away.y,away.x);float cell=.57*_SoilShape.y,drops=0,rim=0,pale=0;float2 threads=lerp(.5,float2(Uneven(at/float2(.0022,.0006),19),Uneven(at/float2(.0006,.0022),20)),fine);float2 c=floor(at/cell-.5);
  // A drop is far smaller than its square of cloth: only the four nearest squares can reach here. The cloth draws a drop out into a pale edge along its
  // threads, the drop dries a little darker towards its border (no ring: that read as drawn round), and a large one throws small spots away from the wound (N516),
  // each to its own side: both straight ahead, every drop had the same two dots in line behind it (N827).
  [unroll]for(int x=0;x<2;x++)[unroll]for(int y=0;y<2;y++){float4 k=Random(c+float2(x,y),17);float big=_SoilShape.w*lerp(.35,1,k.w*k.w);float2 d=at-(c+float2(x,y)+k.yz)*cell;d-=away*(dot(d,away)*min(.6*k.w,.35));
   // Blood creeps as far along a thread from a small drop as from a large one: with a creep in proportion the smallest drops were smooth round dots (N885).
   // No farther than .6 of the drop: with twice that a small drop had the spikes of a drawn explosion (N988). Drawn out by a half at most, or the largest drops were leaves (N730).
   float2 way=d*d/max(dot(d,d),1e-12);float wide=length(float3(d,dot(d,slope)))/big,wick=min(.32*_SoilShape.w/big,.6),along=dot(way,threads-.5),reach=wide-.225-wick*along,lies=step(k.x,.22*_Soil),drop=lies*(1-smoothstep(.75,.9+pixel/big,reach));
   float spot=max(.2*big*k.w,1e-5),thrown=min(length(d-big*((1.1+4*k.x)*away+(5*k.y-2.5)*side)),(1+1.5*k.y)*length(d-big*((3-1.4*k.w)*away+(5*k.z-2.5)*side)));
   pale=max(pale,lies*(1-smoothstep(.8,1.25+pixel/big,wide-.275-(wick+.1)*along)));
   drop=max(drop,lies*step(.45,k.w)*min(1,spot/pixel)*(1-smoothstep(.7,1+pixel/spot,thrown/spot)));
   if(drop>drops){drops=drop;rim=drop*smoothstep(.2,.8,reach);}}
  float ends=smoothstep(2,1.4,far);drops*=ends;pale*=.4*ends;
  float wet=_Soil*smoothstep(1,.3,out_/(_SoilWet.x*(.35+1.3*Uneven(at/(1.6*size),14))));
  // Outside the drop itself only the thin edge is left.
  if(pale>max(blood,drops))return float4(max(max(wet,.6*pale),.7*smoothstep(-.1,0,over)*_Soil),pale,0,.6); // .6: no lighter than the cloth, wet or dry, or the creep drew a pale ring round the drop
  return float4(max(wet,.7*smoothstep(-.1,0,over)*_Soil),max(blood,drops),drops>blood?.7*rim:border,drops>blood?.72+.2*rim:lerp(.25+.6*thick,.92,border));} // dries darkest at its uneven border, thinner within (N657)
 // Tangent-space +z or -z: only the normal row of the tangent frame contributes, so meshes without tangents shade correctly.
 void DCLSurf(DCLInput IN,inout SurfaceOutputStandard o){float2 cloth=_FromUV>0?IN.uv:IN.worldPos.xz;CloseDetail threads=CloseDetailUV(_Detail,cloth/_DetailSize.x,IN.worldPos,IN.worldNormal,_DetailSize,_DetailForm);float weave=_WeaveMean*threads.tone;
  dclNormalTilt=Relief(cloth,IN.worldPos,IN.worldNormal,_FromUV<=0&&IN.color.b<.5)+threads.tilt;
  o.Albedo=_Color.rgb*weave;o.Smoothness=_Glossiness;o.Metallic=0;
  // Vertex colour blue is 0 on the full drape only.
  if(_Soil>0&&IN.color.b<.5){float2 across=fwidth(IN.worldPos.xz);float4 soil=Soil(IN.worldPos.xz,IN.worldPos.y-(1-IN.color.r)*_Seam.w,.5*max(across.x,across.y),IN.worldNormal.xz/max(IN.worldNormal.y,.25));
   // Wet cotton is darker and deeper in colour, not greyer.
   o.Albedo=lerp(o.Albedo,o.Albedo*(.6+.4*_Color.rgb/max(max(_Color.r,_Color.g),max(_Color.b,1e-3)))*(1-.8*_SoilWet.y),soil.x);
   // What still shows of the green comes out through the blood: mixed with it uncoloured it made olive mud (N747).
   // Soaked cotton swallows the light of the room as well: with the cloth's own sheen left on it a stain read as grey paint.
   float soaked=_SoilColor.a*soil.y*max(lerp(.6,1,soil.w),.92*soil.z);o.Albedo=lerp(o.Albedo*lerp(1,_SoilColor.rgb/max(_SoilColor.r,1e-3),soil.y),_SoilColor.rgb*(1-.2*soil.z)*weave*lerp(1.1,.22,soil.w),soaked);o.Occlusion*=1-.6*soaked;o.Smoothness*=1-.7*soaked;}
  // Seam that holds the turned hem of the window: UV is metres along the edge and away from it, red is 0 on the hem only. Threads lie bright on the
  // cloth and the cloth is drawn in a little between them; a thread thinner than a pixel fades instead of breaking into dots.
  if(_Seam.x>0&&IN.color.r<1){float2 size=max(fwidth(IN.uv),1e-6);float wide=max(_Seam.z,size.y),off=abs(IN.uv.y-_Seam.y)/wide,seam=(1-IN.color.r)*_Seam.z/wide; // no two stitches of one length or one brightness (N571)
   float4 sewn=Random(floor(IN.uv.x/_Seam.x).xx,31);float part=abs(frac(IN.uv.x/_Seam.x)-.5)*2+.22*(sewn.x-.5),soft=2*size.x/_Seam.x+.1;
   // A stitch lies in a shallow groove and runs thin into the cloth at both ends; the dark between two stitches stood out like a row of holes (N766).
   // The thread has the colour of the cloth: far brighter than it, with square ends, the seam was a row of painted bars. What shows is the groove (N955).
   o.Albedo*=(1-.3*seam*saturate(1-abs(off-1.5)/1.2)*(1-.5*part*part))*(1+seam*saturate(1.5-off*(1+1.4*part*part*part))*(.65+.7*sewn.y)*lerp(.16,-.2,smoothstep(.8-soft,.8+soft,part)));}
  // Thin woven cotton passes and scatters light: without it a steep side ended in a hard black edge where the lights fall behind the sheet (#225).
  o.Scatter=half4(1,1,1,_Scatter);o.Normal=float3(0,0,IN.front?1:-1);
  // Light that the drapes and the floor throw back onto a hanging face; the flat ambient light is too weak to show it.
  o.Emission=o.Albedo*_Bounce*(1-abs(IN.worldNormal.y));
  // The wall of the hem stands over bright skin, which lights it from below; without that light its shaded side was a black outline round the window (N282).
  // Skin in shade throws back only what is left there (alpha), or the hem beside it glowed (N604). The shadow is read a little off the wall, over that skin.
  float bare=_Seam.x>0?(1-IN.color.r)*IN.color.g*saturate(1-IN.worldNormal.y):0;
  [branch]if(bare>.01)o.Emission+=o.Albedo*_HemLight.rgb*bare*lerp(_HemLight.a,1,MainLightRealtimeShadow(TransformWorldToShadowCoord(IN.worldPos+.006*IN.worldNormal+float3(0,.003,0))));}
 ENDHLSL
 Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForward" }
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
  #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
  #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
  #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
  #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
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
 }
 Fallback Off
}
