// 그라데이션 하늘 (스카이박스): 천정 ↔ 지평선 색 + 해(또는 달) 원반·빛무리 + 별 + 옅은 구름.
// 하늘에는 안개가 걸리지 않으므로 여기서 직접 섞는다 — 낮은 고도일수록 안개 층을 길게 지나므로 안개 색이 되고, 위로 갈수록 하늘이 드러난다.
// 그래서 지평선 = 씬 안개 색이고, 안개에 묻힌 먼 물체가 시야 끝에서 잘려도 튀지 않는다. 머티리얼·반사 큐브맵 = Editor/EnvSky.cs
Shader "L4D/GradientSky"
{
    Properties
    {
        _ZenithColor("Zenith", Color) = (0.1, 0.16, 0.3, 1)
        _MidColor("Above horizon", Color) = (0.35, 0.42, 0.55, 1)
        [HDR] _SunColor("Sun / Moon", Color) = (3, 2.6, 2, 1)
        _SunDir("Sun direction (to sun)", Vector) = (0.3, 0.5, 0.8, 0)
        _SunSize("Sun size (rad)", Range(0.005, 0.2)) = 0.035
        _SunGlow("Sun glow", Range(0, 2)) = 0.5
        _HazeGlow("Glow through fog", Range(0, 1)) = 0.15
        _StarAmount("Stars", Range(0, 1)) = 0
        _CloudColor("Clouds (a = opacity)", Color) = (0.6, 0.6, 0.65, 0.4)
        _CloudAmount("Cloud cover", Range(0, 1)) = 0.45
        _FogHeight("Fog layer height (m)", Float) = 25
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex SkyVertex
            #pragma fragment SkyFragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _MidColor;
                half4 _SunColor;
                float4 _SunDir;
                half4 _CloudColor;
                half _SunSize;
                half _SunGlow;
                half _HazeGlow;
                half _StarAmount;
                half _CloudAmount;
                float _FogHeight;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dir : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings SkyVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.dir = input.positionOS.xyz;
                return output;
            }

            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Hash2(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Noise2(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash2(i), Hash2(i + float2(1, 0)), f.x), lerp(Hash2(i + float2(0, 1)), Hash2(i + float2(1, 1)), f.x), f.y);
            }

            half4 SkyFragment(Varyings input) : SV_Target
            {
                float3 d = normalize(input.dir);
                float up = saturate(d.y);
                half3 sky = lerp(_MidColor.rgb, _ZenithColor.rgb, pow(up, 0.55));

                // 별: 방향을 칸으로 나눠 드문 칸에만 둥근 점
                if (_StarAmount > 0.001)
                {
                    float3 q = d * 140.0;
                    float3 cell = floor(q);
                    float rnd = Hash3(cell);
                    float3 off = frac(q) - 0.5 - (float3(Hash3(cell + 7.1), Hash3(cell + 13.7), Hash3(cell + 23.3)) - 0.5) * 0.6;
                    float star = smoothstep(0.16, 0.0, length(off)) * step(0.972, rnd) * (0.35 + 0.65 * Hash3(cell + 3.3));
                    sky += star * _StarAmount * saturate(d.y * 4.0) * 1.6;
                }

                // 해·달
                float3 sunDir = normalize(_SunDir.xyz);
                float c = dot(d, sunDir);
                float ang = acos(clamp(c, -1.0, 1.0));
                float disc = smoothstep(_SunSize * 1.12, _SunSize * 0.9, ang);
                float glow = pow(saturate(c), 48.0) * 0.6 + pow(saturate(c), 6.0) * 0.18;
                sky += _SunColor.rgb * (disc + glow * _SunGlow);

                // 구름: 위쪽 평면에 투영한 잡음 두 겹
                float2 cp = d.xz / max(d.y, 0.06) * 1.4;
                float n = Noise2(cp) * 0.6 + Noise2(cp * 2.3 + 11.0) * 0.28 + Noise2(cp * 5.1 + 3.0) * 0.12;
                float cloud = smoothstep(1.0 - _CloudAmount, 1.0 - _CloudAmount * 0.45, n) * saturate(d.y * 5.0) * (1.0 - disc);
                half3 cloudCol = _CloudColor.rgb + _SunColor.rgb * pow(saturate(c), 4.0) * 0.08 * _SunGlow;
                sky = lerp(sky, cloudCol, cloud * _CloudColor.a);

                // 안개 층: 고도가 낮을수록 길게 지난다 (씬 안개와 같은 exp² 식, 밀도·색은 그 순간의 씬 값)
                float path = _FogHeight / max(d.y, 0.012);
                float f = unity_FogParams.x * path;
                float see = d.y > 0.0 ? exp2(-f * f) : 0.0;
                half3 col = lerp(unity_FogColor.rgb, sky, see);
                col += _SunColor.rgb * pow(saturate(c), 10.0) * _HazeGlow * (1.0 - see) * 0.12;
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
