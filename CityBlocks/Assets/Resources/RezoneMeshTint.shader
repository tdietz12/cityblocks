Shader "CityBlocks/Rezone Mesh Tint"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1,1,1,1)
        _ZoneColor("Zone Color", Color) = (1,1,1,1)
        _TintStrength("Zone Tint Strength", Range(0,1)) = 0.2
        _FlatZoneColor("Flat Zone Color", Float) = 0
        _Cutoff("Cutoff", Range(0,1)) = 0.5
        _RezoneLit("Use Lighting", Float) = 1
        _VertexTint("Use Vertex Color", Float) = 0
        _SrcBlend("Source Blend", Float) = 1
        _DstBlend("Destination Blend", Float) = 0
        _ZWrite("Write Depth", Float) = 1
        _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "RezoneForward"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor, _ZoneColor;
                half _Cutoff, _AlphaClip, _RezoneLit, _VertexTint;
                half _TintStrength, _FlatZoneColor;
            CBUFFER_END
            struct Attributes{ float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half3 normal : TEXCOORD1; float3 world : TEXCOORD2; half4 color : COLOR; };
            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.position.xyz);
                output.position = TransformWorldToHClip(output.world);
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = lerp(half4(1,1,1,1), input.color, _VertexTint);
                return output;
            }
            half4 Fragment(Varyings input) : SV_Target
            {
                half4 original = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor * input.color;
                if (_AlphaClip > 0.5h) clip(original.a - _Cutoff);
                if (_FlatZoneColor > 0.5h) return half4(_ZoneColor.rgb, 1.0h);
                half luminance = dot(original.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                half3 color = lerp(original.rgb, _ZoneColor.rgb * luminance, _TintStrength);
                if (_RezoneLit > 0.5h)
                {
                    half3 normal = normalize(input.normal);
                    #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                        float4 shadowCoord = ComputeScreenPos(TransformWorldToHClip(input.world));
                    #else
                        float4 shadowCoord = TransformWorldToShadowCoord(input.world);
                    #endif
                    Light light = GetMainLight(shadowCoord);
                    half3 incident = max(half3(0.20h,0.20h,0.20h), SampleSH(normal)) +
                        light.color * saturate(dot(normal, light.direction)) * light.shadowAttenuation;
                    color *= incident;
                }
                return half4(color, original.a);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
