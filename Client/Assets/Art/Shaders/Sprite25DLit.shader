Shader "Redweir/Sprite25DLit" {
 Properties {
 [MainTexture] _MainTex("Texture",2D)="white"{}
 _Fade("Coverage",Range(0,1))=1
 }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
 Pass {
 Tags { "LightMode"="UniversalForward" }
 Cull Off
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_fog
 #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
 #pragma multi_compile_fragment _ _SHADOWS_SOFT
 #define SPRITE
 #include "Market.hlsl"
 ENDHLSL
 }
 Pass {
 Tags { "LightMode"="ShadowCaster" }
 Cull Off
 ColorMask 0
 ZWrite On
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment cast
 #define SPRITE
 #include "Market.hlsl"
 half4 cast(V i):SV_Target {
    clip(SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).a-.42);
    return 0;
 }
 ENDHLSL
 }

 }
}
