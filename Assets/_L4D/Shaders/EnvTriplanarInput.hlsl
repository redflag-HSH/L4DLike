#ifndef L4D_ENV_TRIPLANAR_INPUT_INCLUDED
#define L4D_ENV_TRIPLANAR_INPUT_INCLUDED

// 레벨 환경 머티리얼 공용 입력 (L4D/EnvTriplanar 의 모든 패스가 같은 UnityPerMaterial 을 쓴다 — SRP Batcher · GPU Resident Drawer 조건)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half4 _PatternColor;   // rgb = 무늬(줄눈·틈·녹·얼룩) 색, a = 세기
    float _Tiling;         // 1m 에 텍스처가 몇 번 반복되는가
    half _Cutoff;
    half _BumpScale;
    half _DetailStrength;
    half _PatternSmooth;   // 무늬 자리의 매끈함 배율
    half _Smoothness;
    half _Metallic;
    half _ObjectSpace;     // 0 = 월드에 고정(이웃한 상자끼리 무늬가 이어짐) · 1 = 오브젝트에 고정(움직이는 물체)
    half _MacroStrength;   // 큰 얼룩(같은 텍스처를 6배쯤 크게 한 번 더) — 넓은 벽에서 타일 반복이 덜 보이게
CBUFFER_END

#ifdef UNITY_DOTS_INSTANCING_ENABLED
UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
    UNITY_DOTS_INSTANCED_PROP(float4, _BaseColor)
UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)

static float4 unity_DOTS_Sampled_BaseColor;

void SetupDOTSEnvMaterialPropertyCaches()
{
    unity_DOTS_Sampled_BaseColor = UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT(float4, _BaseColor);
}

#undef UNITY_SETUP_DOTS_MATERIAL_PROPERTY_CACHES
#define UNITY_SETUP_DOTS_MATERIAL_PROPERTY_CACHES() SetupDOTSEnvMaterialPropertyCaches()

#define _BaseColor unity_DOTS_Sampled_BaseColor
#endif

// 3면 투영. 투영 축 = 오브젝트의 축(회전한 물체도 무늬가 면에 맞게), 좌표 = 미터.
// _ObjectSpace 0 이면 월드 위치를 그대로 써서 회전하지 않은 이웃 상자끼리 무늬가 이어지고, 1 이면 오브젝트 원점 기준이라 움직여도 무늬가 붙어 다닌다
void EnvTriplanar(float3 positionWS, half3 normalWS, out half3 albedo, out half3 outNormalWS, out half metallic, out half smoothness)
{
    float4x4 m = UNITY_MATRIX_M;
    float3 c0 = float3(m._m00, m._m10, m._m20);
    float3 c1 = float3(m._m01, m._m11, m._m21);
    float3 c2 = float3(m._m02, m._m12, m._m22);
    float3 ax = c0 * rsqrt(max(dot(c0, c0), 1e-12));
    float3 ay = c1 * rsqrt(max(dot(c1, c1), 1e-12));
    float3 az = c2 * rsqrt(max(dot(c2, c2), 1e-12));
    float3 origin = float3(m._m03, m._m13, m._m23);

    float3 rel = positionWS - origin * _ObjectSpace;
    float3 p = float3(dot(ax, rel), dot(ay, rel), dot(az, rel)) * _Tiling;
    half3 n = normalize(half3(dot(ax, normalWS), dot(ay, normalWS), dot(az, normalWS)));

    half3 w = abs(n);
    w = w * w; w = w * w; w = w * w; // 면이 바뀌는 모서리에서만 짧게 섞인다
    w /= max(w.x + w.y + w.z, 1e-4);

    float2 uvX = p.zy, uvY = p.xz, uvZ = p.xy;

    half4 d = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX) * w.x
            + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY) * w.y
            + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ) * w.z;

    half3 tX = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvX), _BumpScale);
    half3 tY = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvY), _BumpScale);
    half3 tZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvZ), _BumpScale);
    // 면 법선과 섞기 (whiteout): 접선 공간 xy 를 그 면의 두 축에 더한다
    tX = half3(tX.xy + n.zy, abs(tX.z) * n.x);
    tY = half3(tY.xy + n.xz, abs(tY.z) * n.y);
    tZ = half3(tZ.xy + n.xy, abs(tZ.z) * n.z);
    half3 nl = normalize(tX.zyx * w.x + tY.xzy * w.y + tZ.xyz * w.z);
    outNormalWS = normalize(ax * nl.x + ay * nl.y + az * nl.z);

    half macro = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX * 0.171 + 0.37).g * w.x
               + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY * 0.171 + 0.37).g * w.y
               + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ * 0.171 + 0.37).g * w.z;

    // rgb = 밝기·색 변화(0.5 = 그대로, 바탕색에 ×2 로 곱함), a = 무늬 자리
    half3 detail = lerp(half3(0.5, 0.5, 0.5), d.rgb, _DetailStrength) * 2.0;
    detail *= 1.0 + (macro - 0.5) * 2.0 * _MacroStrength * _DetailStrength;
    half mask = saturate(d.a * _PatternColor.a * _DetailStrength);
    albedo = lerp(_BaseColor.rgb, _PatternColor.rgb, mask) * detail;
    half lum = dot(detail, half3(0.3333, 0.3333, 0.3333));
    smoothness = saturate(_Smoothness * lerp(1.0, _PatternSmooth, mask) * (0.55 + 0.45 * lum));
    metallic = _Metallic * (1.0 - mask);
}

#endif
