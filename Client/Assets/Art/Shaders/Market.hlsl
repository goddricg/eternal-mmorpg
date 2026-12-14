#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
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
 float meander=sin(p.x*2.6+p.y*2.3+t*.3)+cos(p.y*5-t*.55);
 float w=sin(p.y*15+t*1.3+sin(p.x*6+t)*1.7+meander)+.6*sin(p.x*9+p.y*7-t+meander);
 w*=.76+.24*cos(p.x*3-p.y*2+t);
 float depth=saturate((p.x-6)*.32+w*.04);
 rgb=lerp(_WaterColor.rgb*1.6,float3(.015,.18,.31),depth);
 rgb+=.48*smoothstep(1.23,1.56,w)+.48*(1-smoothstep(.06,.35,p.x-6+w*.1));
 rgb+=.04*sin(p.y*23+w);
 #elif defined(SPRITE)
 rgb=lerp(rgb,c,.48);
 #else
 rgb+=.08*pow(1-saturate(dot(eye,n)),4)*lit;
 float2 uv=abs(n.y)>.6?i.w.xz:float2(i.w.x+i.w.z,i.w.y);
 rgb*=wash(uv*.8)*wash(uv.yx*1.6+.45);
 rgb*=1+.024*sin(i.w.x*17+i.w.z*31+sin(i.w.y*32+i.w.z*11));
 #endif
 return half4(MixFog(rgb,i.fog),1);
}
