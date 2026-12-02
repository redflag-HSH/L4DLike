using System.IO;
using L4D;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 동상 오버랩 (모닥불 체온 — FrostOverlay, 2026-12-02 · Project SDS 의 동상 오버랩을 옮김) 용 서리 무늬 텍스처.
    // 1024² · 이어 붙여도 이음새 없음(좌표를 감아 그림) · 선형(sRGB 끔):
    //   R = 얼음 결정 가지 (6갈래 별 결정 + 깃털처럼 뻗는 수지상 결정 — 가지 끝으로 갈수록 가늘고 옅다 → 셰이더가 진행도로 문턱을 내리면 굵은 줄기부터 자란다)
    //   G = 뿌연 서리 (결정을 넓게 흐린 것 + 고운 얼음 알갱이)
    //   B = 큰 잡음 (서리 경계를 울퉁불퉁하게)
    // 셰이더(Shaders/FrostOverlay.shader)와 텍스처는 GameDatabase 가 참조 (빌드 포함). 다시 만들기 invoke L4D.EditorTools.FrostOverlayFactory.BuildNow force
    public static class FrostOverlayFactory
    {
        public const string ShaderPath = L4DBuildUtil.Root + "/Shaders/FrostOverlay.shader";
        public const string TexturePath = L4DBuildUtil.Root + "/Generated/Textures/FrostOverlay.png";
        const int N = 1024;

        // 씬 빌드(AssignShaders)가 부른다 — 텍스처가 없을 때만 만든다
        public static void Ensure(GameDatabase db, bool force = false)
        {
            if (force || !File.Exists(TexturePath)) Generate();
            db.frostOverlayShader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            db.frostOverlayTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            if (db.frostOverlayShader == null) Debug.LogError("[L4D] 셰이더가 없습니다: " + ShaderPath);
            if (db.frostOverlayTexture == null) Debug.LogError("[L4D] 서리 텍스처가 없습니다: " + TexturePath);
            EditorUtility.SetDirty(db);
        }

        // invoke L4D.EditorTools.FrostOverlayFactory.BuildNow [force]
        public static string BuildNow(string arg)
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(L4DBuildUtil.Root + "/Resources/L4DDatabase.asset");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Ensure(db, (arg ?? "").Trim() == "force");
            AssetDatabase.SaveAssets();
            Shader s = db.frostOverlayShader;
            return $"shader={(s == null ? "missing" : s.name + " supported=" + s.isSupported)} texture={(db.frostOverlayTexture == null ? "missing" : db.frostOverlayTexture.width + "px")} ({sw.ElapsedMilliseconds}ms)";
        }

        // ---------------- 생성 ----------------

        static float[] _r;
        static System.Random _rng;

        static float Rnd(float a, float b) => a + (float)_rng.NextDouble() * (b - a);
        static int Wrap(int v) => ((v % N) + N) % N;

        static void Generate()
        {
            _rng = new System.Random(20261202);
            _r = new float[N * N];

            // 깃털 결정: 화면 가장자리 성에처럼 한쪽으로 길게 뻗으며 양옆으로 60° 가지를 친다
            for (int i = 0; i < 60; i++)
                Branch(Rnd(0, N), Rnd(0, N), Rnd(0, Mathf.PI * 2f), Rnd(60f, 150f), Rnd(1.0f, 1.6f), Rnd(0.6f, 0.9f), 0);
            // 별 결정: 6갈래 (얼음의 육각 대칭)
            for (int i = 0; i < 34; i++)
            {
                float x = Rnd(0, N), y = Rnd(0, N), rot = Rnd(0, Mathf.PI / 3f), len = Rnd(14f, 40f), v = Rnd(0.5f, 0.8f);
                for (int k = 0; k < 6; k++)
                    Branch(x, y, rot + k * Mathf.PI / 3f, len * Rnd(0.85f, 1.1f), Rnd(0.9f, 1.3f), v, 1);
            }
            // 잔 결정 부스러기 (얼음 알갱이 결)
            for (int i = 0; i < 2600; i++)
                Branch(Rnd(0, N), Rnd(0, N), Rnd(0, Mathf.PI * 2f), Rnd(3f, 10f), Rnd(0.5f, 0.9f), Rnd(0.2f, 0.45f), 3);

            float[] haze = Blur(Blur(_r, 7), 7);
            float hmax = 0.0001f;
            for (int i = 0; i < haze.Length; i++) hmax = Mathf.Max(hmax, haze[i]);

            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int i = y * N + x;
                    float grain = Hash(x, y) * 0.35f + PeriodicNoise(x, y, 128) * 0.65f;
                    float g = Mathf.Clamp01(Mathf.Pow(haze[i] / hmax, 0.6f) * 0.85f + grain * 0.3f);
                    float b = Fbm(x, y);
                    px[i] = new Color32(B8(_r[i]), B8(g), B8(b), 255);
                }
            tex.SetPixels32(px);
            tex.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(TexturePath));
            File.WriteAllBytes(TexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.alphaSource = TextureImporterAlphaSource.None;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.mipmapEnabled = true;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 2;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
            _r = null;
            Debug.Log("[L4D] 서리 텍스처 생성: " + TexturePath);
        }

        static byte B8(float v) => (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);

        // 가지 하나: 0.7px 간격으로 둥근 붓을 찍으며 나아간다. 끝으로 갈수록 가늘고 옅다. 깊이 3 까지 양옆으로 번갈아 60° 가지
        static void Branch(float x, float y, float ang, float len, float width, float val, int depth)
        {
            const float step = 0.7f;
            int n = Mathf.Max(2, Mathf.CeilToInt(len / step));
            float nextSub = Rnd(len * 0.12f, len * 0.25f);
            int side = _rng.Next(2) == 0 ? 1 : -1;
            float bend = Rnd(-0.006f, 0.006f); // 가지마다 한쪽으로 휘게 (곧은 선은 유리 금처럼 보였다)
            for (int k = 0; k <= n; k++)
            {
                float t = k * step;
                float u = t / len;
                ang += bend + Rnd(-0.012f, 0.012f);
                float px = x + Mathf.Cos(ang) * step, py = y + Mathf.Sin(ang) * step;
                x = px; y = py;
                Splat(x, y, Mathf.Lerp(width, width * 0.3f, u), val * Mathf.Lerp(1f, 0.45f, u));
                if (depth < 3 && t >= nextSub && u < 0.9f)
                {
                    float subLen = len * Rnd(0.22f, 0.42f) * (1f - u * 0.6f);
                    Branch(x, y, ang + side * Rnd(0.95f, 1.15f), subLen, Mathf.Lerp(width, width * 0.3f, u) * 0.8f, val * 0.82f, depth + 1);
                    side = -side;
                    nextSub += Rnd(len * 0.05f, len * 0.12f);
                }
            }
        }

        // 둥근 붓 (가장자리 1px 안티앨리어싱), 좌표를 감아 이음새 없게 — 겹치면 큰 값
        static void Splat(float cx, float cy, float rad, float val)
        {
            int r = Mathf.CeilToInt(rad + 1.5f);
            int ix = Mathf.FloorToInt(cx), iy = Mathf.FloorToInt(cy);
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    float d = Mathf.Sqrt((ix + dx + 0.5f - cx) * (ix + dx + 0.5f - cx) + (iy + dy + 0.5f - cy) * (iy + dy + 0.5f - cy));
                    float w = Mathf.Clamp01(rad + 0.5f - d);
                    if (w <= 0f) continue;
                    int i = Wrap(iy + dy) * N + Wrap(ix + dx);
                    float v = val * w;
                    if (v > _r[i]) _r[i] = v;
                }
        }

        // 가로·세로 상자 흐림 (감아서)
        static float[] Blur(float[] src, int rad)
        {
            var tmp = new float[N * N];
            var dst = new float[N * N];
            float inv = 1f / (rad * 2 + 1);
            for (int y = 0; y < N; y++)
            {
                float sum = 0f;
                for (int k = -rad; k <= rad; k++) sum += src[y * N + Wrap(k)];
                for (int x = 0; x < N; x++)
                {
                    tmp[y * N + x] = sum * inv;
                    sum += src[y * N + Wrap(x + rad + 1)] - src[y * N + Wrap(x - rad)];
                }
            }
            for (int x = 0; x < N; x++)
            {
                float sum = 0f;
                for (int k = -rad; k <= rad; k++) sum += tmp[Wrap(k) * N + x];
                for (int y = 0; y < N; y++)
                {
                    dst[y * N + x] = sum * inv;
                    sum += tmp[Wrap(y + rad + 1) * N + x] - tmp[Wrap(y - rad) * N + x];
                }
            }
            return dst;
        }

        static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263) ^ 0x5bd1e995u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffffff) / 16777215f;
        }

        // 주기 값 잡음: 격자 칸 크기 cell (N 의 약수) → 텍스처 크기마다 반복
        static float PeriodicNoise(int x, int y, int cell)
        {
            int p = N / cell;
            float fx = (float)x / cell, fy = (float)y / cell;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);
            float H(int a, int b) => Hash(((a % p) + p) % p + cell * 7919, ((b % p) + p) % p + cell * 104729);
            float a0 = Mathf.Lerp(H(x0, y0), H(x0 + 1, y0), tx);
            float a1 = Mathf.Lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), tx);
            return Mathf.Lerp(a0, a1, ty);
        }

        static float Fbm(int x, int y)
        {
            float v = PeriodicNoise(x, y, 256) * 0.5f + PeriodicNoise(x, y, 128) * 0.3f + PeriodicNoise(x, y, 64) * 0.2f;
            return Mathf.Clamp01((v - 0.5f) * 1.6f + 0.5f);
        }
    }
}
