#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
#ifdef SPRITE
float4 _MainTex_TexelSize;
float _MarketSpriteDetail;
#endif
float4 _ShadowTint, _WaterColor;
float _Fade, _WindStrength, _ContactShadow;
struct Input {float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; float4 color:COLOR;};
struct V {float4 pos:SV_POSITION; float3 w:TEXCOORD0; float3 n:TEXCOORD1; float2 uv:TEXCOORD2; float4 col:COLOR; float fog:TEXCOORD3;};
V vert(Input a){
 V o;
 o.w=TransformObjectToWorld(a.vertex.xyz);
 #ifdef WIND
 o.w.x+=sin(2.1*_Time.y+o.w.z*2+o.w.y)*_WindStrength*saturate(o.w.y*.3);
 #endif
 o.n=TransformObjectToWorldNormal(a.normal);
 o.pos=TransformWorldToHClip(o.w);
 o.fog=ComputeFogFactor(o.pos.z);
 o.uv=a.uv; o.col=a.color;
 return o;
}
// Hand-placed brush marks in a repeating field. Each mark has a wide head and tapered tail.
float stroke(float2 uv,float2 origin,float2 size,float lean){
 float2 p=frac(uv-origin+.5)-.5;
 p.y-=lean*p.x;
 p/=size;
 return 1-smoothstep(.34,1,dot(p,p)*(1+.38*p.x));
}
float wash(float2 uv){
 float v=stroke(uv,float2(.23,.72),float2(.16,.032),-.22)
        +stroke(uv,float2(.37,.63),float2(.08,.02),-.24)
        +stroke(uv,float2(.73,.19),float2(.25,.04),.08)
        -stroke(uv,float2(.42,.27),float2(.2,.07),-.16)
        -stroke(uv,float2(.8,.68),float2(.14,.032),.21);
 return 1+.083*v;
}
float hash21(float2 p){
 float3 q=frac(float3(p.xyx)*.1031);
 q+=dot(q,q.yzx+33.33);
 return frac((q.x+q.y)*q.z);
}
float flowNoise(float2 p){
 float2 i=floor(p),f=frac(p);
 f=f*f*(3-2*f);
 return lerp(lerp(hash21(i),hash21(i+float2(1,0)),f.x),
             lerp(hash21(i+float2(0,1)),hash21(i+1),f.x),f.y);
}
half4 frag(V i):SV_Target {
 float3 n=normalize(i.n);
 Light sun=GetMainLight(TransformWorldToShadowCoord(i.w));
 float3 eye=GetWorldSpaceNormalizeViewDir(i.w);
 float3 c=i.col.rgb;
 #ifdef ENV
 if (_ContactShadow>.5) return half4(.115,.063,.076,1);
 #endif
 float diffuse=dot(n,sun.direction);
 #ifdef SPRITE
 half4 tex=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);
 clip(tex.a-.42);
 c=tex.rgb;
 // Sharpen opaque interior detail only. Keep alpha, contour and hue intact.
 if (_MarketSpriteDetail > 0 && tex.a > .98) {
    float2 dx=float2(_MainTex_TexelSize.x,0);
    float2 dy=float2(0,_MainTex_TexelSize.y);
    half4 nearSum=SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,i.uv+dx,0)
                + SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,i.uv-dx,0)
                + SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,i.uv+dy,0)
                + SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,i.uv-dy,0);
    if (nearSum.a > 3.95) {
       float3 weights=float3(.2126,.7152,.0722);
       float luma=dot(c,weights);
       float contrast=(luma-dot(nearSum.rgb*.25,weights))/(luma+.05);
       c=saturate(c*(1+clamp(contrast*_MarketSpriteDetail,-.12,.12)));
    }
 }
 diffuse=.6;
 n=float3(0,1,0);
 #else
 clip(_Fade-frac(52.982*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715)))));
 #endif
 float ramp=.15+.45*smoothstep(-.15,.18,diffuse)+.4*smoothstep(.45,.74,diffuse);
 float lit=ramp*lerp(.25,1,sun.shadowAttenuation);
 float3 fill=SampleSH(n)*.4+_ShadowTint.rgb*.68;
 float3 rgb=c*(fill+lit*sun.color*.73);
 #ifdef WATER
 float2 p=i.w.xz;
 float t=_Time.y;
 // Overlapping currents with different wavelengths break up repeating wave lines.
 float2 drift=float2(p.x+.2*sin(p.y*.72+t*.24),p.y-t*.23);
 float broad=flowNoise(drift*float2(.68,1.52));
 float small=flowNoise(drift*float2(2.9,6.2)+float2(-t*.19,t*.74)+broad);
 float ripple=flowNoise(drift*float2(5.2,18.1)+float2(t*.27,t*.43)+small*1.6);
 float bank=p.x-6;
 float underwater=smoothstep(.0,7.8,bank+.94*(broad-.5));
 float3 shallow=lerp(_WaterColor.rgb,float3(.16,.46,.41),.55);
 float3 deep=float3(.039,.174,.238);
 rgb=lerp(shallow,deep,underwater)*(.84+.19*broad+.09*small);
 float3 sky=float3(.62,.83,.90);
 float glint=smoothstep(.68,.86,ripple)*smoothstep(.48,.83,small);
 float fresnel=pow(1-saturate(eye.y),3);
 rgb=lerp(rgb,sky,.12*fresnel+.09*smoothstep(.43,.88,small)+.046*ripple);
 float edge=bank+.1*(ripple-.5)+.22*(small-.5);
 rgb*=.69+.31*smoothstep(.03,.84,edge);
 float foam=(1-smoothstep(.015,.11,abs(edge-.095)))*(.27+.57*broad);
 float fleck=1-smoothstep(.0,.024,abs(edge-.33-.09*sin(p.y*3+t)));
 rgb=lerp(rgb,float3(.84,.96,.93),saturate(foam+fleck*.43*small+.6*glint));
 rgb+=.013*sin(t+small*4+drift.y*12+ripple*2);
 #elif defined(SPRITE)
 rgb=lerp(rgb,c,.48);
 #else
 rgb+=.08*pow(1-saturate(dot(eye,n)),4)*lit;
 float2 uv=abs(n.y)>.6?i.w.xz:float2(i.w.x+i.w.z,i.w.y);
 rgb*=wash(uv*.8)*wash(uv.yx*1.6+.45);
 rgb*=.955+.09*flowNoise(uv*5)+.045*(flowNoise(uv*39)-.5);
 rgb=lerp(rgb,dot(rgb,float3(.2126,.7152,.0722)).xxx,.13);
 #endif
 return half4(MixFog(rgb,i.fog),1);
}
