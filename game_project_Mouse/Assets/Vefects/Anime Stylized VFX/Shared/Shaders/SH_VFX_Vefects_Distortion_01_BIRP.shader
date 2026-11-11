// URP port of the imported Vefects effect. Material property names are preserved.
Shader "Vefects/SH_VFX_Vefects_Distortion_01_URP"
{
	Properties
	{
		[Space(33)][Header(Cutout)][Space(13)]_CutoutTexture("Cutout Texture", 2D) = "white" {}
		_CutoutMaskSelector("Cutout Mask Selector", Vector) = (0,1,0,0)
		[Space(33)][Header(Distortion Noise)][Space(13)]_DistortionNoise("Distortion Noise", 2D) = "white" {}
		_DistortionNoiseSelector("Distortion Noise Selector", Vector) = (0,1,0,0)
		_DistUVS("Dist UV S", Vector) = (1,1,0,0)
		_DistUVP("Dist UV P", Vector) = (0,0,0,0)
		_DistortionLerp("Distortion Lerp", Float) = 1
		[Space(33)][Header(Distortion Dist Noise)][Space(13)]_DistortionDist("Distortion Dist", 2D) = "white" {}
		_DistortionDistSelector("Distortion Dist Selector", Vector) = (0,1,0,0)
		_DistDistUVS("Dist Dist UV S", Vector) = (1,1,0,0)
		_DistDistUVP("Dist Dist UV P", Vector) = (0,0,0,0)
		_DistortionDistLerp("Distortion Dist Lerp", Float) = 0.1
		[Space(33)][Header(AR)][Space(13)]_Cull("Cull", Float) = 0
		_Src("Src", Float) = 5
		_Dst("Dst", Float) = 10
		_ZWrite("ZWrite", Float) = 0
		_ZTest("ZTest", Float) = 2
		[HideInInspector] _texcoord( "", 2D ) = "white" {}
		[HideInInspector] __dirty( "", Int ) = 1
	}

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Name "VefectsForward"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            Blend [_Src] [_Dst]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _USEDEPTHFADE_ON
            #pragma shader_feature_local _CUSTOMPANSWITCH_ON
            #pragma shader_feature_local _STEP_ON
            #pragma shader_feature_local _MESHVERTEXCOLOR_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                float2 uv4 : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                float2 uv4 : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            struct Input
            {
                float4 uv_texcoord;
                float2 uv2_texcoord2;
                float2 uv4_texcoord4;
                half4 vertexColor;
                float4 screenPos;
            };
            struct SurfaceOutput { half3 Emission; half Alpha; };
		uniform float _Cull;
		uniform float _Src;
		uniform float _Dst;
		uniform float _ZWrite;
		uniform float _ZTest;
		uniform sampler2D _DistortionNoise;
		uniform float2 _DistUVP;
		uniform float2 _DistUVS;
		uniform sampler2D _DistortionDist;
		uniform float2 _DistDistUVP;
		uniform float2 _DistDistUVS;
		uniform float4 _DistortionDistSelector;
		uniform float _DistortionDistLerp;
		uniform float4 _DistortionNoiseSelector;
		uniform sampler2D _CutoutTexture;
		uniform float4 _CutoutTexture_ST;
		uniform float4 _CutoutMaskSelector;
		uniform float _DistortionLerp;

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.screenPos = ComputeScreenPos(output.positionCS);
                output.color = input.color;
                output.uv = input.uv;
                output.uv2 = input.uv2;
                output.uv4 = input.uv4;
                return output;
            }
		void surf( Input i , inout SurfaceOutput o )
		{
			float4 ase_screenPos = float4( i.screenPos.xyz , i.screenPos.w + 0.00000000001 );
			float4 ase_grabScreenPos = ase_screenPos;
			float4 ase_grabScreenPosNorm = ase_grabScreenPos / ase_grabScreenPos.w;
			float2 appendResult18 = (float2(ase_grabScreenPosNorm.r , ase_grabScreenPosNorm.g));
			float2 panner35 = ( 1.0 * _Time.y * _DistUVP + ( i.uv_texcoord.xy * _DistUVS ));
			float2 panner50 = ( 1.0 * _Time.y * _DistDistUVP + ( i.uv_texcoord.xy * _DistDistUVS ));
			float dotResult55 = dot( tex2D( _DistortionDist, panner50 ) , _DistortionDistSelector );
			float2 temp_cast_1 = (saturate( dotResult55 )).xx;
			float2 lerpResult59 = lerp( float2( 0,0 ) , temp_cast_1 , _DistortionDistLerp);
			float dotResult37 = dot( tex2D( _DistortionNoise, ( panner35 + lerpResult59 ) ) , _DistortionNoiseSelector );
			float2 uv_CutoutTexture = i.uv_texcoord.xy * _CutoutTexture_ST.xy + _CutoutTexture_ST.zw;
			float dotResult41 = dot( tex2D( _CutoutTexture, uv_CutoutTexture ) , _CutoutMaskSelector );
			float2 temp_cast_4 = (saturate( ( saturate( dotResult37 ) * saturate( dotResult41 ) ) )).xx;
			float2 lerpResult21 = lerp( float2( 0,0 ) , temp_cast_4 , ( _DistortionLerp * i.uv_texcoord.z ));
			float4 screenColor12 = float4(SampleSceneColor(appendResult18 + lerpResult21), 1.0);
			o.Emission = screenColor12.rgb;
			o.Alpha = i.vertexColor.a;
		}

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                Input data;
                data.uv_texcoord = input.uv;
                data.uv2_texcoord2 = input.uv2;
                data.uv4_texcoord4 = input.uv4;
                data.vertexColor = input.color;
                data.screenPos = input.screenPos;
                SurfaceOutput surface = (SurfaceOutput)0;
                surf(data, surface);
                return half4(surface.Emission, surface.Alpha);
            }
            ENDHLSL
        }
    }
}
