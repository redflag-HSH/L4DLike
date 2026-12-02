// 동료 체력 테두리 (TeamOutline — 2026-11-30). 렌더러에 덧붙이는 머티리얼로 쓴다 (스키닝은 원본과 공유). 두 패스:
// 1) 테두리 (UniversalForward): 뒷면을 법선 방향으로 _Width(m) 부풀린 껍데기를 반투명 단색으로. 껍데기를 카메라 광선을 따라 _Push(m) 만큼
//    뒤로 밀어(화면 자리는 그대로) 몸 안쪽 부품의 선은 자기 몸 뒷면에 가려지고 바깥 실루엣(뒤가 먼 배경)만 남는다.
// 2) 가려진 실루엣 (SRPDefaultUnlit — URP 가 같은 단계에서 둘 다 그린다): 몸 메시를 카메라 쪽으로 _Pull(0.9m) 만큼 당겨 깊이가 "더 멀 때만" 그린다(ZTest Greater)
//    → 자기 몸에 가려진 부분(배낭·총 포함 몸 두께 < _Pull)은 빠지고, 그보다 앞의 벽·물체에 가려진 부분만 칠해진다.
//    (0.35m 로는 제트팩처럼 몸 뒤로 튀어나온 부품이 앞몸에 가려진 것까지 칠해졌다. 누운 몸을 길이 방향으로 보면 여전히 안쪽이 칠해질 수 있다)
//    칠 = 가장자리가 진한 프레넬 (_HiddenAlpha 가운데 · _HiddenEdge 가장자리)
Shader "L4D/TeamOutline"
{
    Properties
    {
        _Color ("Color", Color) = (0.3, 0.95, 0.35, 1)
        _Intensity ("Intensity", Float) = 1
        _Width ("Width (m)", Float) = 0.012
        _Push ("Depth Push (m)", Float) = 0.35
        _Pull ("Hidden Pull (m)", Float) = 0.9
        _HiddenAlpha ("Hidden Fill Alpha", Float) = 0.12
        _HiddenEdge ("Hidden Edge Alpha", Float) = 0.75
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half _Intensity;
            float _Width;
            float _Push;
            float _Pull;
            half _HiddenAlpha;
            half _HiddenEdge;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        ENDHLSL

        Pass
        {
            Name "TeamOutline"
            Tags { "LightMode" = "UniversalForward" }
            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float3 n = SafeNormalize(TransformObjectToWorldNormal(v.normalOS));
                p += n * _Width;
                p += SafeNormalize(p - GetCameraPositionWS()) * _Push;
                o.positionCS = TransformWorldToHClip(p);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                return half4(_Color.rgb, saturate(_Color.a * _Intensity));
            }
            ENDHLSL
        }

        Pass
        {
            Name "TeamOutlineHidden"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Back
            ZWrite Off
            ZTest Greater
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float3 toCam = GetCameraPositionWS() - p;
                float dist = length(toCam);
                // 카메라 쪽으로 당김 (카메라에 아주 가까우면 거리의 절반까지만 — 카메라 뒤로 넘어가지 않게)
                p += toCam / max(dist, 1e-4) * min(_Pull, dist * 0.5);
                o.positionCS = TransformWorldToHClip(p);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = toCam;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float ndv = saturate(abs(dot(SafeNormalize(i.normalWS), SafeNormalize(i.viewWS))));
                half rim = pow(1.0 - ndv, 2.0);
                half a = lerp(_HiddenAlpha, _HiddenEdge, rim);
                return half4(_Color.rgb, saturate(a * _Color.a * _Intensity));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
