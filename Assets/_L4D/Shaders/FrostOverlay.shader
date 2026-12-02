// 동상 오버랩 (FrostOverlay — 2026-12-02, Project SDS 의 동상 오버랩을 옮김): 화면 전체 RawImage 에 쓰는 UI 셰이더.
// SDS 는 진행도로 비네트 지수(_vignettePow 15 → 0)를 낮춰 가장자리부터 서리를 덮었다. 여기서는 같은 생각을 "서리 경계"로:
//   d     = 화면 가운데에서의 거리(타원 0 → 모서리 1)와 가장자리까지의 거리를 섞은 값 + 큰 잡음(B) → 울퉁불퉁한 경계
//   front = 서리 경계 자리. _Amount 0 → 모서리(_FrontFrom 1.0), 1 → _FrontTo 0.42 (가운데는 남긴다 — 0.22 는 화면이 거의 다 덮였다)
//   t     = (d - front) / _Soft : 0 보다 크면 서리 안
//   결정(R) = 경계보다 _Lead 만큼 앞서 자란다 — 진행도가 오를수록 문턱이 내려가 굵은 줄기 → 잔가지 순서로 보인다
//   뿌연 서리(G) = 경계 안쪽을 서서히 채운다
// 결정 무늬는 화면 비율을 맞춰(정사각) 화면 높이당 _Tiling 장, 두 번 다른 크기로 겹쳐 반복이 덜 보이게.
// _Pulse = 얼어붙는 중 맥박(0~1, C# 이 넣음) — 경계를 조금 안으로 밀고 결정을 밝힌다
Shader "L4D/FrostOverlay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Frost (R crystal, G haze, B edge noise)", 2D) = "black" {}
        _Amount ("Amount", Range(0, 1)) = 0
        _Pulse ("Pulse", Range(0, 1)) = 0
        _Aspect ("Screen Aspect", Float) = 1.7777
        _Tiling ("Tiling (per screen height)", Float) = 1.15
        _EdgeNoise ("Edge Noise", Float) = 0.28
        _Soft ("Front Softness", Float) = 0.22
        _Lead ("Crystal Lead", Float) = 0.16
        _FrontFrom ("Front at Amount 0", Float) = 1.0
        _FrontTo ("Front at Amount 1", Float) = 0.42
        _CrystalAlpha ("Crystal Alpha", Float) = 0.85
        _IceColor ("Ice Color", Color) = (0.66, 0.8, 0.93, 1)
        _CrystalColor ("Crystal Color", Color) = (0.96, 0.99, 1, 1)
        _HazeAlpha ("Haze Alpha", Float) = 0.6
        _Opacity ("Opacity", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "False" }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };

            sampler2D _MainTex;
            float _Amount, _Pulse, _Aspect, _Tiling, _EdgeNoise, _Soft, _Lead, _FrontFrom, _FrontTo, _CrystalAlpha, _HazeAlpha, _Opacity;
            fixed4 _IceColor, _CrystalColor;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 suv = float2(uv.x * _Aspect, uv.y) * _Tiling;
                fixed4 f1 = tex2D(_MainTex, suv);
                fixed4 f2 = tex2D(_MainTex, suv * 0.43 + float2(0.37, 0.71));

                // 가운데에서의 거리(타원, 모서리 1)와 가장자리까지의 거리(가장자리 1)를 섞어 화면 테두리를 따라 덮이게
                float2 c = (uv - 0.5) * float2(_Aspect, 1);
                float ellipse = length(c) / length(float2(_Aspect, 1) * 0.5);
                float border = 1 - 2 * min(min(uv.x, 1 - uv.x) * _Aspect, min(uv.y, 1 - uv.y)) / _Aspect;
                float d = lerp(ellipse, saturate(border), 0.45);
                d += (f2.b - 0.5) * _EdgeNoise + (f1.b - 0.5) * _EdgeNoise * 0.35;

                float amount = saturate(_Amount + _Pulse * 0.05);
                float front = lerp(_FrontFrom, _FrontTo, amount);
                float t = (d - front) / _Soft;

                // 결정: 경계보다 앞서 — 앞쪽일수록 높은 문턱(굵은 줄기만), 안쪽으로 갈수록 잔가지까지
                float crystal = max(f1.r, f2.r * 0.85);
                float grow = saturate((d - front + _Lead) / (_Lead + _Soft));
                float aCrystal = saturate((crystal - (1 - grow)) * 3.5) * saturate(grow * 3) * _CrystalAlpha;
                // 뿌연 서리: 경계 안을 서서히
                float aHaze = saturate(t) * (0.45 + 0.55 * f1.g) * _HazeAlpha;

                float a = saturate(max(aCrystal, aHaze) + aCrystal * aHaze * 0.5);
                a *= _Opacity * i.color.a * saturate(amount * 8);
                fixed3 col = lerp(_IceColor.rgb, _CrystalColor.rgb, saturate(aCrystal * 1.3 + f1.g * 0.25 + _Pulse * 0.15));
                return fixed4(col, a);
            }
            ENDCG
        }
    }
}
