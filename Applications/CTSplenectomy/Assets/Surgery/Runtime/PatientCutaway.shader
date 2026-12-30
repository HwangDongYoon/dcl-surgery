Shader "DCL/PatientCutaway" {
 Properties { _NippleSkin("Creases round a nipple, paler tip",Vector)=(0,0,0,0) _SkinBlood("Blood wiped off beside the wound: strength, reach (m)",Vector)=(0,1,0,0) _SkinBloodTint("Its colour over the skin",Color)=(1,1,1,1) _ClippedShadowEdge("Reach of the soft end of a shadow on clipped skin (m, 0 = off)",Float)=0 _ClippedSoften("Half width of the soft light edge on clipped skin (N.L)",Float)=0 _SkinDetail("Fine surface of clipped skin",2D)="gray"{} _SkinDetailSize("Width of that picture (m, 0 = off), mean square slope",Vector)=(0,0,0,0) _SkinDetailForm("Shares of its relief, tone and gloss",Vector)=(0,0,0,0) _DriedPrep("Dried stain on the whole prepared field",Float)=0 _LiningColor("Inside of the body wall",Color)=(1,1,1,1) _LiningLitColor("Inside of the body wall in the light",Color)=(1,1,1,1) _Lining("Belly open, lining in view",Float)=0 _LiningFibre("Muscle behind the lining: bundles per m across, along, and strength",Vector)=(0,0,0,0) _IncisionMask("Swept incision",2D)="black"{} _ClosureMask("Local skin opening",2D)="white"{} _MovedWound("Moved wound boundary",2D)="black"{} _MovedWoundEnabled("Moved wound enabled",Float)=0 _GapeAmount("Skin gape preview",Float)=0 _NonuniformWound("Nonuniform wound",Float)=0 _MovedWoundRange("Moved wound range",Vector)=(0,0,0,0) _SweptPrep("Swept preparation",2D)="black"{} _SweepExtent("Swept field extent",Vector)=(0,0,0,0) _Color("Skin", Color)=(1,1,1,1) _CutFace("Dermis cut face",Float)=0 _DermisColor("Cut dermis",Color)=(1,1,1,1) _DermisGloss("Cut dermis wet highlight",Float)=0 _RimWidth("Wound rim width (m)",Float)=0 _RimColor("Wound rim blood tint",Color)=(1,1,1,1) _RimGloss("Wound rim wet highlight",Float)=0 _RimStrength("Wound rim blood strength",Float)=0 _PoreFrequency("Skin pore frequency (cycles per m)",Float)=1 _PoreContrast("Skin pore contrast",Float)=0 _Nipples("Nipples: first (m from the xiphoid), step, half width, stagger",Vector)=(0,1,0,0) _NippleForm("Nipple radius, height, areola radius, reach of the drawn aside skin (m)",Vector)=(1,0,1,1) _NippleTint("Nipple tint, variation",Vector)=(1,1,1,0) _Navel("Navel from the xiphoid, half length, half width, depth (m)",Vector)=(0,1,1,0) _Stubble("Clipped hair: strength, spacing across (m), length (m), skin mottling",Vector)=(0,0.0003,0.0015,0) _MottleSize("Size of a pink patch (m)",Float)=0.018 _Open("Opening", Range(0,1))=0 _Anatomy("Anatomy", Float)=0 _FieldZ("Existing field centre",Float)=0 _MainTex("Existing clipped skin",2D)="white"{} _BumpMap("Authored normal",2D)="bump"{} _BumpScale("Authored normal strength",Float)=1 _MetallicGlossMap("Authored metallic and smoothness",2D)="black"{} _GlossMapScale("Authored smoothness scale",Float)=1 _HasAuthoredGlossMap("Authored smoothness map present",Float)=0 _UseAuthoredUV("Authored UV mapping",Float)=0 _AuthoredField("Clip the authored coat inside the prepared field",Float)=0 _PreparedByField("Prepared gloss only inside the prepared field",Float)=0 _ClippedTint("Clipped skin tint",Color)=(1,1,1,1) _ClippedSkinTex("Clipped skin for the prepared field",2D)="white"{} _CoatTex("Existing coat",2D)="white"{} _UseTextures("Authored textures",Float)=0 _Prepared("Prepared area",Range(0,1))=0 _ClipA("Clipped areas A",Vector)=(0,0,0,0) _ClipB("Clipped areas B",Vector)=(0,0,0,0) _PrepA("Prepared areas A",Vector)=(0,0,0,0) _PrepB("Prepared areas B",Vector)=(0,0,0,0) _CutLimits("Cutaway limits",Vector)=(0,0,0,0) _FieldExtent("Prepared field",Vector)=(0,0,0,0) _VentralFade("Ventral fade",Vector)=(0,0,0,0) _SurfaceValues("Mapping and surface",Vector)=(0,0,0,0) _CoatTint("Coat tint",Color)=(1,1,1,1) _CoatRange("Coat shade range",Vector)=(0,0,0,0) _StainTint("Prepared tint",Color)=(1,1,1,1) _ClippedFill("Clipped skin fill in shade",Float)=0 _CoatShadeFill("Coated skin fill in shade",Float)=0 }
 SubShader { Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" } Cull Off
 HLSLINCLUDE
 #define DCL_BREATHES 1 // breathing offset, DCLLit.hlsl (#225)
 // URP port 2026-12-03: surf() body unchanged (DCLLit.hlsl, DCLSurfacePass.hlsl); the vertex: gape runs in every pass, as addshadow did.
 static float dclShadowEdge; // m; clipped skin only, set in ClippedShadeFill
 #define DCL_SOFT_SHADOW_EDGE dclShadowEdge
 #define DCL_SHADOW_TINT half3(1.08,0.74,0.6)
 #include "Assets/Surgery/Runtime/DCLLit.hlsl"
 #include "Assets/Surgery/Runtime/WoundOutline.cginc"
 #include "Assets/Surgery/Runtime/ClipEdge.hlsl"
 #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
 sampler2D _SkinDetail;float4 _SkinDetailSize,_SkinDetailForm; // creases, pits of the hairs and tone of clipped skin (tools/close_detail)
 float4 _MainTex_ST;
 #define DCL_UV_ST _MainTex_ST
 #define DCL_VERTEX_MOD(v) v.positionOS.xyz+=_GapeAmount*v.uv3.xyz
 fixed4 _Color,_DermisColor,_RimColor,_LiningColor,_LiningLitColor;float4 _LiningFibre;float _Lining; float _CutFace,_DermisGloss,_RimWidth,_RimGloss,_RimStrength,_PoreFrequency,_PoreContrast;
 float poreHash(float3 c){return frac(sin(dot(c,float3(127.1,311.7,74.7)))*43758.5453);}
 // Value noise from a small tiling block of random numbers (SurgeryWorld.SkinNoise): one read instead of eight hashes with a sine each. The marks of the
 // clipped skin need about ten of these for every pixel; hashed, they cost 1.1 to 1.8 ms per picture (2026-12-27).
 sampler3D _DCLSkinNoise;
 float poreNoise(float3 p){float3 i=floor(p),f=frac(p);return tex3Dlod(_DCLSkinNoise,float4((i+f*f*(3-2*f)+0.5)/64,0)).r;} float _Open,_Anatomy,_FieldZ,_UseTextures,_Prepared,_UseAuthoredUV,_AuthoredField;sampler2D _ClippedSkinTex;float _BumpScale,_GlossMapScale,_HasAuthoredGlossMap;sampler2D _MetallicGlossMap,_BumpMap,_MainTex,_CoatTex,_IncisionMask,_SweptPrep,_ClosureMask,_MovedWound;float _MovedWoundEnabled,_NonuniformWound;float4 _MovedWoundRange;float4 _SweepExtent;float4 _ClipA,_ClipB,_PrepA,_PrepB,_CutLimits,_FieldExtent,_VentralFade,_SurfaceValues,_StainTint,_CoatTint,_CoatRange;float4 _ClipPoints[6],_PrepPoints[6];float _CoatShadeFill,_ClippedFill,_ClippedSoften,_ClippedShadowEdge;
 // Clipped skin where the key light does not reach (own flank, limb shadow) gets extra ambient fill: bare pink skin there read as a dark
 // red-brown smear next to coat that the strand lighting keeps bright (PR #256 review, golden p0-p3 near flank). Lit skin is unchanged.
 // Coated skin gets its own fill (_CoatShadeFill): the strands carry no lamp shadow, so in the armpits near-black skin showed between them.
 // It has the brightness of the ambient light, not its blue: that turned the pink inner ear purple.
 // Forward pass only (DCL_FORWARD_SURFACE), and facing only: a main-light shadow lookup here (GetMainLight with a shadow coord) made the
 // opened window draw black over the organs, even at fill 0 (PR #256 re-verify, golden p5 76k black px; 0 without the lookup).
 static float dclClipped,dclLining;
 void ClippedShadeFill(DCLInput IN,inout SurfaceOutputStandard o){
  if(_CutFace>0.5)return;
  float3 n=normalize(IN.worldNormal+dclNormalTilt);float nl=dot(n,_MainLightPosition.xyz),lit=saturate(nl);half3 sky=EvaluateAmbientProbe(n);
  // Skin that slants away from the lamp behind the belly met the shade in a line like a paper fold (N567): there the shadow runs out 1.7 times as far. Not on
  // skin that faces the lamp, where the shadow of a thin instrument would fall apart between the reads.
  // On the lining the shadow of the wound edge falls far down and ended in a torn, hard line (N924).
  dclShadowEdge=dclLining>0.5?0.012:dclClipped>0.5?_ClippedShadowEdge*lerp(1.7,1,smoothstep(0.25,0.65,nl)):0;
  o.Emission+=o.Albedo*(1-lit)*lerp(_CoatShadeFill*Luminance(sky),_ClippedFill*sky,saturate(dclClipped));
  // Light passes a little way through skin: its edge is soft over N.L = -w..w. Without this every small crease near the edge was a light or a dark stripe.
  float w=_ClippedSoften,soft=nl>w?nl:nl<-w?0:(nl+w)*(nl+w)/(4*w);
  o.Emission+=o.Albedo*_MainLightColor.rgb*((soft-lit)*saturate(dclClipped));
 }
 #define DCL_FORWARD_SURFACE(IN,o) ClippedShadeFill(IN,o)

 // The swept prep mask is sampled with Clamp: outside its rect the edge texels would smear into stripes (PR #256 review), so it reads zero there.
 float sweptStain(float2 xz){float2 uv=xz/_SweepExtent.xy/2+0.5;return all(uv==saturate(uv))?tex2D(_SweptPrep,uv).r:0;}
 // Povidone-iodine on the skin: a film that takes light away, so a thicker film is darker and browner. It dries unevenly, in patches of several sizes, none stretched (N441);
 // _StainTint.a is how much thinner it is where it is thinnest.
 // Once the scrub is over the whole prepared field carries the dried film (_DriedPrep), weaker than what the learner wiped. Drawn from the wiped
// strokes alone, the skin stayed bare after a skipped scrub and between the strokes (#212 N45).
float _DriedPrep;
float3 iodine(float3 p,float stain,float field){stain=max(stain,_DriedPrep*field);if(stain<=0)return 1;float film=0.4*poreNoise(p*28)+0.35*poreNoise(p*85+4.7)+0.25*poreNoise(p*260+9.2);return pow(max(_StainTint.rgb,0.01),stain*(1-_StainTint.a*smoothstep(0.25,0.75,film)));}

 float edgeSample(float z,bool right){
  int lo=0;int hi=(int)_MovedWoundRange.z-1;
  for(int i=0;i<11;i++) { if(hi-lo<=1) break; int mid=(lo+hi)/2;float4 knot=tex2Dlod(_MovedWound,float4(0.5,(mid+0.5)/_MovedWoundRange.z,0,0));float kz=right?knot.a:knot.g;if(kz<z)lo=mid;else hi=mid; }
  float4 a=tex2Dlod(_MovedWound,float4(0.5,(lo+0.5)/_MovedWoundRange.z,0,0));float4 b=tex2Dlod(_MovedWound,float4(0.5,(hi+0.5)/_MovedWoundRange.z,0,0));
  float az=right?a.a:a.g,bz=right?b.a:b.g;return lerp(right?a.b:a.r,right?b.b:b.r,saturate((z-az)/(bz-az)));
 }
 fixed3 triplanar(sampler2D tex,float3 p,float3 normal,float scale){float3 w=abs(normal);w/=max(w.x+w.y+w.z,0.0001);return tex2D(tex,p.yz*scale).rgb*w.x+tex2D(tex,p.xz*scale).rgb*w.y+tex2D(tex,p.xy*scale).rgb*w.z;}
 float areaValue(float4 a,float4 b,int index){if(index==0)return a.x;if(index==1)return a.y;if(index==2)return a.z;if(index==3)return a.w;if(index==4)return b.x;return b.y;}
 float coverage(float3 p,bool prep){float best=1e20;int chosen=0;for(int i=0;i<6;i++){float2 target=prep?_PrepPoints[i].xy:_ClipPoints[i].xy;float distance=length(p.xz-target);if(distance<best){best=distance;chosen=i;}}return prep?areaValue(_PrepA,_PrepB,chosen):areaValue(_ClipA,_ClipB,chosen);}

 // Clipped skin of a live dog is unevenly pink, with the grain of the cut hair along the body, denser towards the edges of the clip; one even
 // tone read as rubber (2026-12-26). The skin is unrolled from the midline, so the grain keeps its size on the flanks. Hair ends narrower than
 // a pixel fade to their mean instead of flickering; the wider layer still shows from the usual distance. Albedo only.
 float4 _Stubble;float _MottleSize;
 // One layer of cut hair ends, seen from above: a round, slightly long speck at a random place in each cell, no two of one size or darkness.
 // Noise on the cells themselves drew their square outlines in a close view (N232). Each column of cells is shifted and about a fifth of the cells
 // stay empty: with one speck near the middle of every cell they stood in rows (N281).
 float rootLayer(float2 s,float2 cell,float2 wide){float2 q=s/cell;q.y+=frac(abs(floor(q.x))*0.618)+0.35*sin(floor(q.x)*2.4);float2 i=floor(q);float n=tex3Dlod(_DCLSkinNoise,float4((float3(i,7+dot(floor(i/64),float2(1,5)))+0.5)/64,0)).r;float4 r=frac(n*float4(1,37,101,59));
  float size=lerp(0.17,0.34,r.x);float2 at=0.5+(0.5-size)*(2*r.yz-1);float px=max(wide.x/cell.x,wide.y/cell.y);
  return lerp(max(0,lerp(-0.5,2,r.w))*smoothstep(size,size*0.35,length(q-i-at)),0.2,saturate(px*1.5-0.5));}
 void clippedSkinLook(float3 p,float3 n,float2 s,float4 wide,float field,float edgeHair,inout SurfaceOutputStandard o){
  // The way over the skin from the midline: across on the belly, down on the flank. By the angle round one axis the belly, more than twice as far from
  // it as the flank, drew each hair end out into a stroke across the body, while the flank kept dots: two kinds of skin (N552).
  // Turned out of the directions of the grid: along x, y and z a blotch ended in a straight line across the belly (N777).
  float3 m=mul(float3x3(0.36,0.48,-0.80,-0.80,0.60,0,0.48,0.64,0.60),p)/_MottleSize;float pink=0.65*poreNoise(m)+0.35*poreNoise(m*3+5.1);
  o.Albedo*=lerp(float3(1,1,1),lerp(float3(1.04,1.02,1.0),float3(0.98,0.80,0.84),smoothstep(0.25,0.75,pink)),_Stubble.w*field);
  float2 cell=_Stubble.yz;float bend=0.0015*poreNoise(p*60);s.x+=bend;
  float hair=0.6*rootLayer(s,cell*float2(2,1),wide.xy)+0.6*rootLayer(mul(float2x2(0.8,-0.6,0.6,0.8),s)+0.37,3*cell.x,wide.zw);
  // Where the skin runs along the one direction that s cannot tell apart, as on the steep tail end of a sheath, each hair end was drawn out into a bar: there the mean tone (N826).
  hair=lerp(0.24,hair,smoothstep(0.25,0.55,abs(n.x*(p.x<0?-1:1)+n.y)));
  float dense=lerp(0.45,0.8,smoothstep(0.2,0.8,0.6*poreNoise(m*2/3+2.7)+0.4*saturate(abs(p.x)/_FieldExtent.x)));
  o.Albedo*=lerp(float3(1,1,1),float3(0.42,0.38,0.38),saturate(_Stubble.x*max(dense,edgeHair)*hair)*field);
 }
 // Nipples (five pairs) and navel (#212 N35): colour and relief only, so skin height, cloth and cut stay as they are. z runs from the xiphoid,
 // the cranial end of the cut, towards the tail. Skin beside an open wound was drawn aside with its marks: x is taken back to where it lay when
 // closed, so a navel that is cut through stays as two halves on the wound edges. Distances are measured along the slope of the flank.
 float4 _NippleSkin,_Nipples,_NippleForm,_NippleTint,_Navel;float _DCLClipShift;
 void bellyMarks(float3 p,float field,float left,float right,DCLInput IN,inout SurfaceOutputStandard o){
  float side=p.x<(left+right)/2?-1:1,edge=side<0?max(-left,0):max(right,0),reach=_NippleForm.w,x=side*p.x;
  x=x<reach?max(x-edge,0)*reach/max(reach-edge,1e-3):x;
  float z=_CutLimits.w-(p.z-_DCLClipShift),k=clamp(round((z-side*_Nipples.w-_Nipples.x)/_Nipples.y),0,4);
  // No two alike: place, size and tone differ a little by number and side, always the same way.
  float3 own=float3(poreHash(float3(k,side,3)),poreHash(float3(k,side,7)),poreHash(float3(k,side,11)))-0.5;float size=1+_NippleTint.a*own.z;float3 tone=_NippleTint.rgb*(1+_NippleTint.a*own.x);
  float3 n=DCLPatientDirection(IN.worldNormal);float2 at=float2(x-_Nipples.z,z-side*_Nipples.w-_Nipples.x-k*_Nipples.y)+own.xy*_Nipples.w,scar=float2(x,z-_Navel.x);
  float3 to=float3(side*at.x,0,-at.y);to.y=-dot(n.xz,to.xz)/max(n.y,0.2);
  // A low cone: flat tip, even side, and a foot that runs out into the skin; the colour runs over the foot. A round dome that ended with its colour at one line read as a ball laid on the skin (N260).
  float d=length(to)/size,r=d/_NippleForm.x,crease=0;
  // Skin gathers round a nipple in a few uneven creases and is paler on the tip: an even dark dot read as a mole (N541).
  [branch]if(r<2.2){float turn=atan2(at.x,at.y);crease=(0.6*sin(5*turn+12*own.x)+0.4*sin(8*turn+12*own.y))*saturate(2*r);r*=1+_NippleSkin.x*crease;tone=lerp(tone*(1-0.5*_NippleSkin.x*crease),float3(1,1,1),_NippleSkin.y*(1-smoothstep(0.1,0.6,r)));}
  o.Albedo*=lerp(float3(1,1,1),lerp(tone,float3(1,1,1),0.6),(1-smoothstep(_NippleForm.x,_NippleForm.z,d))*field);
  o.Albedo*=lerp(float3(1,1,1),tone,(1-smoothstep(0.5,1.7,r))*field);
  float3 tilt=to/max(d*size,1e-5)*(_NippleForm.y/_NippleForm.x*smoothstep(0,0.45,r)*(1-smoothstep(0.7,1.8,r)));
  // The incision runs through the navel: split in two halves it lay beside the wound like two smears of dirt (N365).
  float q=saturate(length(scar/_Navel.zy)),hollow=_Open>0&&abs(p.z)<_CutLimits.w?0:1-q*q;
  o.Albedo*=lerp(1,0.82,hollow*field);
  tilt-=float3(side*scar.x/(_Navel.z*_Navel.z),0,-scar.y/(_Navel.y*_Navel.y))*(4*_Navel.w*hollow);
  dclNormalTilt=tilt*field; // the skin mesh has no tangents, so the relief goes straight onto the world normal
 }
 // Ultrasound gel under the probe (UltrasoundGuide): _DCLGelAt = middle of the probe's face and half the straight part of its length,
 // _DCLGelAlong = direction of that length and how far the film reaches from it; 0 = no gel. The outline wavers, as spread gel does.
float4 _DCLGelAt,_DCLGelAlong;
 // Leather of the nose (N635): small round bumps with grooves between them. _DCLNoseAt = tip of the nose on the patient and reach (m); _DCLNoseForm = size of a bump (m), its
 // steepness, darkness of the grooves in dark and in pale leather. Hair covers the skin round it, so the reach needs no mask. Too fine for the screen the bumps fade.
 float4 _DCLNoseAt,_DCLNoseForm;
 float3 noseSeed(float3 c){c=frac(c*float3(0.1031,0.1030,0.0973));c+=dot(c,c.yxz+33.33);return frac((c.xxy+c.yxx)*c.zyx);}
 void noseLeather(float3 p,float near,inout SurfaceOutputStandard o){
  // The 8 nearest cells, not 27: a seed keeps 0.2 from the wall of its cell, so a nearer one is missed on 1 pixel in 500 (27 cells with sines cost 0.7 ms, m529). Turned, so that no row of bumps follows the head.
  float3 q=mul(float3x3(0.36,0.48,-0.8,-0.8,0.6,0,0.48,0.64,0.6),p/_DCLNoseForm.x),cell=floor(q-0.5),best=0;float first=9,second=9;
  [unroll]for(int i=0;i<8;i++){float3 c=cell+float3(i&1,(i>>1)&1,i>>2),g=q-c-0.2-0.6*noseSeed(c);float d=dot(g,g);if(d<first){second=first;first=d;best=g;}else second=min(second,d);}
  float groove=1-smoothstep(0.04,0.3,sqrt(second)-sqrt(first));dclNormalTilt+=near*_DCLNoseForm.y*mul(best,float3x3(0.36,0.48,-0.8,-0.8,0.6,0,0.48,0.64,0.6))*(0.5+groove);
  o.Albedo*=1-near*lerp(_DCLNoseForm.z,_DCLNoseForm.w,smoothstep(0.02,0.08,dot(o.Albedo,float3(0.2126,0.7152,0.0722))))*groove; // drawn as dark on pale leather, the grooves read as the scales of a lizard
  o.Smoothness*=1-0.5*near*groove;
 }
 void gelFilm(float3 p,float field,inout SurfaceOutputStandard o){
  // A clear wet blob: it stands highest under the probe and runs out flat at an uneven edge; the light it catches makes the skin under it a little paler. Raised only along
  // the rim and darkened, the film read as a red ring round the probe (N244).
  const float rim=0.002,relief=0.55,shade=1.08,haze=0.05,gloss=0.94,ripple=0.5,facing=0.85; // m, width over which the edge thins out; slope of the blob at its edge; shade and haze: skin through the gel, times and plus; ripple breaks up the lamp's mirror image; facing: the probe hides part of the room from the film; display choices
  float3 g=p-_DCLGelAt.xyz+float3(0,0,_FieldZ-_DCLClipShift),out3=g-_DCLGelAlong.xyz*clamp(dot(g,_DCLGelAlong.xyz),-_DCLGelAt.w,_DCLGelAt.w);
  float d=length(out3),far=d*(0.65+0.35*poreNoise(p*35)+0.35*poreNoise(p*90+4)),film=(1-smoothstep(_DCLGelAlong.w-rim,_DCLGelAlong.w,far))*field;
  o.Albedo=lerp(o.Albedo,o.Albedo*shade+haze,film);o.Smoothness=lerp(o.Smoothness,gloss,film);o.Occlusion*=lerp(1,facing,film);
  dclNormalTilt+=(float3(poreNoise(p*140),poreNoise(p*140+9.1),poreNoise(p*140+17.3))-0.5)*(ripple*film);
  dclNormalTilt+=(out3+mul(out3,(float3x3)_DCLPatientShift))/max(d,1e-4)*(relief*far/_DCLGelAlong.w*film); // back to the patient as shown
 }
 float _GapeAmount;
 // Sutured skin (N160): between two stitches the skin stands up along the seam as a soft low ridge, under each stitch the thread presses a dent across it.
 // Relief only: the skin mesh, its height and the stitches stay as they are. _SeamForm: number of stitches, rise, half width of the ridge, half width of a dent.
 float4 _SeamForm;float _SeamReach,_SeamStitch[64];
 // The holes of each stitch (x and z of both, in the field) and the colour of the blood in them (N326): a hollow the thread draws into the skin,
 // a dark red point in it and a faint red ring. Display choices: hollow 0.6 mm deep and 1.6 mm wide, point 0.8 mm.
 float4 _SeamHoles[64],_SeamHoleColor;
 void stitchHole(float2 off,float field,inout SurfaceOutputStandard o){
  float r2=dot(off,off),hollow=exp(-r2/2.56e-6)*field;
  dclNormalTilt-=float3(off.x,0,off.y)*(2*0.0006/2.56e-6*hollow);
  o.Albedo=lerp(o.Albedo,_SeamHoleColor.rgb,0.9*exp(-r2/6.4e-7)*field);o.Albedo*=lerp(float3(1,1,1),float3(0.95,0.72,0.70),0.7*hollow);
 }
 // The stitch in hand: its two holes, and a low cone where the taut thread draws the skin up (N656). _SeamOpenPull: 0 none, 1 slack, 2 taut.
 // Display choice: cone 1.5 mm high and 3.5 mm wide.
 float4 _SeamOpen;float _SeamOpenPull;
 void openStitch(float2 at,float field,inout SurfaceOutputStandard o){
  if(_SeamOpenPull<=0)return;float2 up=at-_SeamOpen.zw;
  stitchHole(at-_SeamOpen.xy,field,o);stitchHole(up,field,o);dclNormalTilt+=float3(up.x,0,up.y)*(2*0.0015/1.225e-5*exp(-dot(up,up)/1.225e-5)*(_SeamOpenPull-1)*field);
 }
 void seamRelief(float x,float2 at,float field,inout SurfaceOutputStandard o){
  openStitch(at,field,o);
  if(_SeamForm.x<1||abs(x)>4*_SeamForm.z)return;
  float near=1e3;int stitch=0;for(int i=0;i<(int)_SeamForm.x;i++){float d=at.y-_SeamStitch[i];if(abs(d)<abs(near)){near=d;stitch=i;}}
  stitchHole(at-_SeamHoles[stitch].xy,field,o);stitchHole(at-_SeamHoles[stitch].zw,field,o);
  float u=x/_SeamForm.z,v=near/_SeamForm.w,ridge=exp(-u*u),dent=exp(-v*v),held=1-smoothstep(0.7*_SeamReach,1.3*_SeamReach,abs(near));
  float up=_SeamForm.y*ridge*held*(1-dent);
  dclNormalTilt+=float3(up*2*u/_SeamForm.z,0,-_SeamForm.y*ridge*held*dent*2*v/_SeamForm.w)*field;
 }
// Pharaoh (issue #212): the whole exterior is one prepared-skin mesh, so the prepared (scrubbed) gloss is limited to the field mask;
// the V59 patch keeps the whole-material _Prepared gloss (flag 0).
float _PreparedByField;
fixed4 _ClippedTint;   // clipped skin colour of the patient (white = the shared clipped texture as it is)
 // The skin is cut per pixel, the wound wall per station, so single background pixels showed between them (#225, half-tied closure). The skin
 // laps 0.2 mm over the wall's top edge; there is no lap where the gap is under 2 mm, so a closed seam and the thread across it stay as they are.
 // Once the skin is sutured (_SeamClosed, #225) the edges are drawn together where the solved gap between two stitches is still wider than 0.6 mm;
 // live edges touch along the whole line. Display only: contact and stitches keep the solved edges. Sound stitches leave at most 3.7 mm (golden) and 2.2 mm (Pharaoh); a gap of 5 mm or more is left alone, and the app switches this on only when every stitch holds (SurgeryWorld.ClosureTissueLook).
 float _SeamClosed;
 float joinLap(float gap){return max(min(0.0002,0.1*max(gap-0.002,0)),_SeamClosed*0.5*max(gap-0.0006,0)*(1-smoothstep(0.004,0.005,gap)));}
 // Once the belly is open, the skin beside the wound keeps a thin film where blood was wiped away from the wound, and a few dried specks: washed clean next to a
 // stained drape it looked unused (N534). away: metres from the edge of the wound. The wipe runs across the wound, so the film is drawn out along x.
 float4 _SkinBlood;fixed4 _SkinBloodTint;
 void woundBlood(float3 p,float away,float clipped,inout SurfaceOutputStandard o){
  float far=away/_SkinBlood.y;[branch]if(_SkinBlood.x<=0||far>=1)return;
  float3 q=float3(p.x+0.006*poreNoise(p*40+2.1),p.yz);float patch=0.65*poreNoise(q*float3(26,26,60)+5.7)+0.35*poreNoise(q*float3(55,55,330)+1.9);
  float film=smoothstep(0.42,0.85,patch+0.3*(1-far))*(1-smoothstep(0.25,1,far)),speck=smoothstep(0.80,0.88,poreNoise(p*float3(300,300,340)+9.3))*smoothstep(1,0.6,far)*step(0.4,patch);
  o.Albedo*=lerp(1,_SkinBloodTint.rgb,_SkinBlood.x*clipped*film)*lerp(1,_SkinBloodTint.rgb*_SkinBloodTint.rgb,saturate(1.6*_SkinBlood.x)*clipped*speck);}
 // Skin gape preview (SkinGape): per-vertex incision displacement in uv3, object space.
 void DCLSurf(inout DCLInput IN,inout SurfaceOutputStandard o) {
 float3 p=DCLPatientPoint(IN.worldPos);p.z-=_FieldZ;
 // MSAA smooths the edges of triangles, not this cut: thrown away pixel by pixel, it ran along the open wound in stairs (N124). Over the
 // first pixel inside the cut the skin now covers a part of the samples (AlphaToMask in the forward pass), and never less than all of them outside it, where
 // nothing lies under the skin and the dark would show. In the shadow and depth passes the cut only lies one pixel further in.
 float acrossPixel=max(length(float2(ddx(p.x),ddy(p.x))),1e-6);float inside=-1,halfGap=1;
 if (_Anatomy>0.5) clip(_CutLimits.x-p.y);
 float localOpening=tex2D(_ClosureMask,float2(0.5,(p.z/_CutLimits.w+1)/2)).r;
 float depth=tex2D(_IncisionMask,float2(0.5,(p.z/_CutLimits.w+1)/2)).r;
 float cutHalf=woundHalfWidth(p.z,_CutLimits.z*_Open*localOpening*depth,_CutLimits.w);
 halfGap=cutHalf;float2 movedEdges=float2(0,0);bool moved=false;
 if(_MovedWoundEnabled>0.5){float t=(p.z-_MovedWoundRange.x)/(_MovedWoundRange.y-_MovedWoundRange.x);float2 edges=_NonuniformWound>0.5?float2(edgeSample(p.z+_FieldZ,false),edgeSample(p.z+_FieldZ,true)):tex2D(_MovedWound,float2(0.5,(saturate(t)*(_MovedWoundRange.z-1)+0.5)/_MovedWoundRange.z)).rg;if(_Open>0 && p.y>_CutLimits.y && t>=0 && t<=1 && edges.y-edges.x>2*joinLap(edges.y-edges.x)){inside=min(p.x-edges.x,edges.y-p.x)-joinLap(edges.y-edges.x);halfGap=(edges.y-edges.x)/2;}if(t>=0&&t<=1){movedEdges=edges;moved=true;}}
 else if(_Open>0 && depth>0 && p.y>_CutLimits.y && cutHalf>joinLap(2*cutHalf) && abs(p.z)<_CutLimits.w) inside=cutHalf-joinLap(2*cutHalf)-abs(p.x);
 // A slit narrower than a pixel and a half was hit by some pixel centres and missed by others: the closed seam and the ends of the wound ran as a dashed
 // line (N551). There the skin stays whole and takes the colour of the slit by the share of the pixel the slit covers. Line colour: display choice.
 float slit=halfGap-joinLap(2*halfGap),seamLine=0;
 if(_CutFace<0.5&&slit>0&&slit<0.75*acrossPixel&&inside>-acrossPixel){float off=slit-inside,half1=0.5*acrossPixel;seamLine=saturate((min(off+half1,slit)-max(off-half1,-slit))/acrossPixel);inside=-1;}
 // In a slit of a few pixels the two covers met and hid the red line of the closed seam: there each takes at most a quarter of the slit.
 float cover=saturate(1-inside/max(min(acrossPixel,halfGap/2),1e-6));cover=round(cover*4)/4;clip(cover-0.01);o.Alpha=cover; // whole samples of the four: a share between two of them is scattered over neighbouring pixels as dots
 fixed3 color=_Color.rgb;float3 shadingNormal=DCLPatientDirection(IN.worldNormal);float wet=_Prepared;float clipped=0,edgeHair=0,scrubbed=0;
 if(_UseTextures>0.5){float field=ClipField(p,_FieldExtent,_VentralFade,0)*_Prepared*coverage(p,false);clipped=field;fixed3 coat=triplanar(_CoatTex,p,shadingNormal,_SurfaceValues.x);coat=_CoatTint.rgb*lerp(_CoatRange.x,_CoatRange.y,(coat.r+coat.g+coat.b)/3);fixed3 skin=triplanar(_MainTex,p,shadingNormal,_SurfaceValues.y);float stain=sweptStain(p.xz);skin*=iodine(p,stain,field);color=lerp(coat,skin,field);}
 if(_UseAuthoredUV>0.5){color=tex2D(_MainTex,IN.uv).rgb*_Color.rgb;
 // V59 exterior inside the prepared field shows the same clipped skin as the default patient: the asset's baked clip patch
 // ends at the field centre, so without this the cranial half of the window stayed coated (2026-11-19 window probe).
 if(_AuthoredField>0.5){const float stubbleBand=0.004,scrubWet=0.005,scrubDamp=0.02;float4 flank=_VentralFade;ClipLine cut=ClipLineAt(p,_FieldExtent,flank,-scrubDamp,0.006);
 float area=_Prepared*coverage(p,false),field=ClipLineField(cut,_FieldExtent,flank,0)*area;clipped=field;fixed3 coat=color,bare=triplanar(_ClippedSkinTex,p,shadingNormal,_SurfaceValues.y)*_ClippedTint.rgb;color=lerp(coat,bare,field);
 // The clip runs out in short stubble of the coat's colour (N306). In metres of height or length, which a slanting flank stretches several times: wide and in
 // patches the stubble read as a skin disease. The scrub runs past the clip into the hair and thins out there in two uneven steps; where it stopped
 // short, a rim of bare pink skin outlined the field like a border on a map (N416). Display choices.
 // All of it happens within a few millimetres of the edge: farther in, one look at the outline is enough.
 scrubbed=field;if(ClipLineField(cut,_FieldExtent,flank,-scrubDamp)>0&&ClipLineField(cut,_FieldExtent,flank,0.006)<1){edgeHair=field-ClipLineField(cut,_FieldExtent,flank,stubbleBand*(0.6+0.8*poreNoise(p*70)))*area;
 // No two hairs are cut at one place: up close the coat ends in single tips, not in a blurred line of paint (N435). Tips finer than a pixel fade to their mean.
 const float tips=0.009;float3 along=float3(p.xy*1400,p.z*230);float tip=lerp(0.6*poreNoise(along)+0.4*poreNoise(along*1.9+4.1),0.5,saturate(length(fwidth(p))*1000-0.4));
 float shorn=ClipLineField(cut,_FieldExtent,flank,tips*(tip-0.45))*area;color=lerp(coat,bare,shorn);color=lerp(color,coat,0.55*edgeHair*(0.4+0.6*poreNoise(p*900)));
 float damp=ClipLineField(cut,_FieldExtent,flank,-scrubDamp*(0.1+0.9*smoothstep(0.25,0.75,0.6*poreNoise(p*13+8.1)+0.4*poreNoise(p*47))));
 scrubbed=(0.4*damp+0.6*ClipLineField(cut,_FieldExtent,flank,-scrubWet*poreNoise(p*60+2.3)))*area*lerp(0.55,1,shorn);} // hair hides part of the film: at full strength on it a dark band of one width ran round the field like the rim of a sticker (N583)
 if(_PreparedByField>0.5)wet=field;}
float stain=sweptStain(p.xz);color*=iodine(p,stain,scrubbed);o.Normal=UnpackScaleNormal(tex2D(_BumpMap,IN.uv),_BumpScale);}
 o.Albedo=lerp(color,fixed3(0.18,0.02,0.015),seamLine);o.Metallic=0;o.Smoothness=lerp(_SurfaceValues.z,_SurfaceValues.w,wet);
 if(_UseAuthoredUV>0.5 && _HasAuthoredGlossMap>0.5){fixed4 pbr=tex2D(_MetallicGlossMap,IN.uv);o.Metallic=pbr.r;o.Smoothness=lerp(pbr.a*_GlossMapScale,_SurfaceValues.w,wet);}
 // Painted nearly black, the skin is the depth of a nostril or of the mouth: no light comes back from there. With the gloss of the leather its wall mirrored the room as a grey plate (N629).
 if(_CutFace<0.5&&_AuthoredField>0.5&&clipped<=0){float open=smoothstep(0.003,0.010,dot(color,float3(0.2126,0.7152,0.0722)));o.Smoothness*=open;o.Occlusion*=lerp(0.15,1,open);
  float near=_DCLNoseAt.w>0?(1-smoothstep(0.75,1,distance(p+float3(0,0,_FieldZ),_DCLNoseAt.xyz)/_DCLNoseAt.w))*(1-smoothstep(0.25,0.6,length(fwidth(p))/_DCLNoseForm.x)):0;[branch]if(near>0)noseLeather(p,near*open,o);}
 // Skin surface grain: fine pores and creases modulate albedo and highlight (user review 2026-11-08: the skin read as plastic).
 // Under the coat the pores cannot be seen.
 [branch]if(_CutFace<0.5&&_PoreContrast>0&&_SkinDetailSize.x<=0&&(clipped>0||_AuthoredField<0.5)){
  // The noise has its values on a grid along x, y and z; seen straight on it lay over the skin like the threads of a cloth (N320). Turned out of those directions and mixed
  // from two sizes that never fall together, no rows are left.
  const float3x3 turned=float3x3(0.36,0.48,-0.80,-0.80,0.60,0,0.48,0.64,0.60);float3 q=mul(turned,p)*_PoreFrequency;
  float pore=0.5+1.25*(0.6*(poreNoise(q)-0.5)+0.4*(poreNoise(mul(turned,q)*1.62+3.7)-0.5));float crease=poreNoise(float3(p.x*_PoreFrequency*0.25,p.y*_PoreFrequency*0.25,p.z*_PoreFrequency*0.04));float grain=(pore-0.5)+0.5*(crease-0.5);o.Albedo*=1+_PoreContrast*grain;o.Smoothness*=1-_PoreContrast*abs(grain);}
 // Only clipped skin pays for its hair ends: the widths of a pixel are taken here, so everything else can really be skipped where there is coat.
 {float2 s=float2(abs(p.x)-p.y,p.z);float4 wide=fwidth(float4(s,mul(float2x2(0.8,-0.6,0.6,0.8),s)));[branch]if(_CutFace<0.5&&clipped>0.01)clippedSkinLook(p,shadingNormal,s,wide,clipped,edgeHair,o);}
 if(_CutFace<0.5&&clipped>0.01){float half0=_Open>0&&abs(p.z)<_CutLimits.w?cutHalf:0;bellyMarks(p,clipped,moved&&_Open>0?movedEdges.x:-half0,moved&&_Open>0?movedEdges.y:half0,IN,o);seamRelief(moved?p.x-(movedEdges.x+movedEdges.y)/2:p.x,p.xz,clipped,o);woundBlood(p,max(moved&&_Open>0?max(movedEdges.x-p.x,p.x-movedEdges.y):abs(p.x)-half0,0)+max(abs(p.z)-_CutLimits.w,0),clipped,o);dclNormalTilt+=mul(dclNormalTilt,(float3x3)_DCLPatientShift);if(_DCLGelAlong.w>0)gelFilm(p,clipped,o);
  CloseDetail d=CloseDetailAt(_SkinDetail,p,shadingNormal,_SkinDetailSize,_SkinDetailForm*clipped);dclNormalTilt+=d.tilt+mul(d.tilt,(float3x3)_DCLPatientShift);o.Albedo*=d.tone;o.Smoothness=CloseGloss(o.Smoothness,d);}
 // The inside of the skin mesh shows past the organs under the edge of the open wound. In life that is the lining of the body wall with muscle
 // behind it, not skin (#225). It has a brightness of its own: at the skin's, the spots and pores of the outside showed on the inside (N267). It reaches three half cuts from the middle: at one and a half the coat showed on the inside of the chest under the retractor (N926).
 if(!IN.front&&_CutFace<0.5&&_Lining>0.5&&abs(p.z)<_CutLimits.w*3){
  // It is lit from the side that is seen: under the outer side's light it stood as a bright curtain over the shaded tissue beside it (N267).
  IN.worldNormal=-IN.worldNormal;IN.vertexLight=DCLVertexLighting(IN.worldPos,IN.worldNormal);
  // Turned to the lamp it keeps the paler hue of the lining sheet behind the organs; the deep red is for the shade only.
  float lit=saturate(3*dot(IN.worldNormal,_MainLightPosition.xyz));float3 lining=lerp(_LiningColor.rgb,_LiningLitColor.rgb,0.4*lit);
  o.Albedo=lining*(0.22/max(Luminance(lining),1e-4));o.Normal=float3(0,0,1);
  // The transverse muscle shows through the thin lining as bundles that run around the body: plain, the inside read as a board (N42).
  // Bundles bend, and are plain in one place and faint in the next: straight and even they read as printed stripes (N230).
  float3 q=p;q.z+=0.012*poreNoise(p*24)+0.004*poreNoise(p*75+2.9);
  float bundle=(poreNoise(q*_LiningFibre.yyx)+0.5*poreNoise(q*_LiningFibre.yyx*2.3+7.1)-0.75)*(0.25+1.1*poreNoise(p*27+5.3));
  o.Albedo*=(1+_LiningFibre.z*bundle)*(0.86+0.28*poreNoise(p*48+1.7)); // and a soft unevenness of the lining itself
  // Paler where the lining is thick, with a few thin vessels under it: in one hue it read as a painted wall (N924).
  float pale=smoothstep(0.42,0.68,poreNoise(p*19+4.3));o.Albedo=lerp(o.Albedo,o.Albedo.rrr*float3(1.1,0.55,0.45),0.22*pale);dclLining=1;
  float3 way=p+0.01*float3(poreNoise(p*41+8.1),poreNoise(p*41+2.7),poreNoise(p*41+5.9));float vessel=saturate(1-abs(2*poreNoise(way*26+1.3)-1)*30)*smoothstep(0.4,0.6,poreNoise(p*15+9.7));
  o.Albedo*=1-vessel*float3(0.25,0.5,0.45);
  // The normal of a back face points away from the camera, where the edge reflection is strongest: the shaded inside must not mirror the sky.
  // Where the lamp reaches it the lining is wet, with a wide dim shine that is broken up.
  o.Smoothness=lerp(0.4*o.Smoothness,0.26+0.18*poreNoise(p*31+6.1),lit)*lit;
 }
 // Elsewhere the inner side shows only where the skin folds over itself, in front of the shoulders. Lit by the outer side's normal such a strip shone
 // orange in the shade (N139, N140): it takes the normal of the side that is seen.
 // In the tail half (p.z<0) not where the normal faces the camera already: in the groin tiny triangles are turned over under smoothed normals, and turning
 // those showed as dark cracks (N149). The head half has real folds, whose lit inner side drew a bright line at the armpit (N156).
 else if(!IN.front&&_CutFace<0.5&&(p.z>0||dot(IN.worldNormal,_WorldSpaceCameraPos-IN.worldPos)<0)){IN.worldNormal=-IN.worldNormal;IN.vertexLight=DCLVertexLighting(IN.worldPos,IN.worldNormal);}
 // Wet, blood-tinted rim along the open incision edge. #225 F3 (2026-12-16): its strength also rises with the opening half-width over the
 // first rim width, so it runs out at the spindle commissures (WoundOutline.cginc). Cut off at |z| = half length it ended in a hard line
 // across each tip that ran on into the skin. A moved wound uses half its edge gap.
 // N300: with one width and strength from end to end it read as a brushed line. Over runs of one to three centimetres, each side for itself, it narrows and nearly breaks off.
 if(_CutFace<0.5&&_RimWidth>0&&_Open>0&&depth>0&&abs(p.z)<_CutLimits.w){float halfOpen=woundHalfWidth(p.z,_CutLimits.z*_Open*localOpening*depth,_CutLimits.w);float edgeDistance=moved?max(movedEdges.x-p.x,p.x-movedEdges.y):abs(p.x)-halfOpen;float edgeOnly=edgeDistance;edgeDistance+=_RimWidth*(0.5*poreNoise(p*160)+0.25*poreNoise(p*420)-0.375);float3 along=float3(p.x>0?3.7:9.1,0,p.z);float patch=smoothstep(0.35,0.65,0.65*poreNoise(along*35)+0.35*poreNoise(along*130+5.3));edgeDistance/=lerp(0.4,1.3,patch);float rim=(1-smoothstep(0,_RimWidth,edgeDistance))*smoothstep(0,_RimWidth,moved?(movedEdges.y-movedEdges.x)/2:halfOpen);o.Albedo=lerp(o.Albedo,_RimColor.rgb,rim*_RimStrength*lerp(0.2,1,patch));o.Smoothness=lerp(o.Smoothness,_RimGloss,rim);
  // The cut skin has a thickness: its border rounds over into the wound and shows the wet dermis. Seen from a low side the coat's colour ran flat up to the
  // last pixel and the skin lay on the bowel like cut paper (N942). Along the whole edge, also where the blood of the rim breaks off.
  float opened=smoothstep(0,_RimWidth,moved?(movedEdges.y-movedEdges.x)/2:halfOpen),turn=(1-smoothstep(0,0.0025,edgeOnly))*opened,cut=(1-smoothstep(0.0002,0.0006+0.0005*patch,edgeOnly))*opened*(1-0.6*rim);
  dclNormalTilt+=float3((moved?p.x<(movedEdges.x+movedEdges.y)/2:p.x<0)?1:-1,0,0)*(0.6*turn*turn);
  o.Albedo=lerp(o.Albedo,_DermisColor.rgb*float3(0.6,0.42,0.38),0.7*cut);o.Smoothness=lerp(o.Smoothness,_DermisGloss,cut);}
 // The wound wall copy of the skin shows the cut dermis, not the coat or the outer skin texture.
 if(_CutFace>0.5){o.Albedo=_DermisColor.rgb*(0.7+0.6*(0.6*poreNoise(p*500)+0.4*poreNoise(p*1500+3.3)));o.Normal=float3(0,0,1);o.Metallic=0;o.Smoothness=_DermisGloss;}
 dclClipped=clipped;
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
 } FallBack Off
}
