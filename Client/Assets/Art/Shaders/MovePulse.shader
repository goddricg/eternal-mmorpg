Shader "Redweir/MovePulse"
{
    Properties { _Progress("Progress",Range(0,1))=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Progress;
            struct Varyings { float4 position:SV_POSITION; float2 p:TEXCOORD0; };
            Varyings Vert(float3 vertex:POSITION,float2 uv:TEXCOORD0)
            {
                Varyings o;
                o.position=TransformObjectToHClip(vertex);
                o.p=uv*2-1;
                return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                float t=_Progress;
                float2 p=abs(i.p);
                float r=length(p);
                float aa=max(fwidth(r),.003);
                float radius=.24+.52*(1-pow(1-t,3));
                float d=abs(r-radius);
                float ring=1-smoothstep(.022,.022+aa,d);
                float arc=1-smoothstep(.009,.009+aa,abs(r-radius*.74));
                float diamond=abs(max(p.x,p.y)-radius)+min(p.x,p.y);
                float accents=1-smoothstep(.088,.088+aa,diamond);
                float star=1-smoothstep(.13,.13+aa,max(p.x,p.y)+3*min(p.x,p.y));
                float intensity=max(max(ring,accents),max(star,arc*.72));
                float halo=.62*(1-smoothstep(.025,.15,d))+.28*(1-smoothstep(.0,radius,r));
                float3 color=lerp(float3(.015,.14,.13),float3(2.4,1.58,.44),intensity);
                return half4(color,saturate(intensity+halo)*(1-smoothstep(.36,1,t)));
            }
            ENDHLSL
        }
    }
}
