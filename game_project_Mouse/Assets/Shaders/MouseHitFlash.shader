Shader "Mouse/HitFlash"
{
    Properties
    {
        _BaseMap ("Original Texture", 2D) = "white" {}
        _BaseColor ("Original Color", Color) = (1,1,1,1)
        _HitFlashColor ("Flash Color", Color) = (1,.95,.86,1)
        _HitFlashStrength ("Flash Strength", Range(0,1)) = .58
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "HitFlash"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _HitFlashColor;
                half _HitFlashStrength;
            CBUFFER_END
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half4 original = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                clip(original.a - .02h);
                half detail = dot(original.rgb, half3(.2126h,.7152h,.0722h));
                half3 ivory = _HitFlashColor.rgb * lerp(.68h,1.h,saturate(detail));
                Light light = GetMainLight();
                half shape = .65h + .35h * saturate(dot(normalize(input.normalWS), light.direction));
                return half4(lerp(original.rgb,ivory,_HitFlashStrength) * shape, 1);
            }
            ENDHLSL
        }
    }
}
