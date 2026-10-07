using System;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 커먼 좀비 프리미티브 리그용 애니메이션 클립 생성 (Generated/Animations/Infected/Z_*.anim).
    // 포즈를 위상 u(0~1) 함수로 정의하고 샘플링해 키프레임으로 굽는다 (루프 클립은 이음새 탄젠트를 감아서 이음매 없음).
    // 런타임(InfectedVisual)이 이 클립들을 섞고 개체별 보정/노이즈를 덧씌운다.
    // 리그 (루트 기준): Hips(0,0.9,0) → Body → Neck / ArmL→ForeArmL / ArmR→ForeArmR,  Hips → LegL→ShinL / LegR→ShinR (허벅지·정강이 0.45m)
    // 각도 규약 (로컬 오일러, 도): 엉덩이/몸/목 +X = 앞으로 숙임, 팔/허벅지 −X = 앞으로 듦, 정강이 +X = 무릎 굽힘, 아래팔 −X = 팔꿈치 굽힘,
    //   왼팔 −Z / 오른팔 +Z = 바깥으로 벌림, 몸 +Z = 왼쪽으로 기울임, 몸 +Y = 오른쪽으로 비틂
    // 보행 위상: u = 0 에 왼발 착지, 오른발은 u + 0.5
    public static class InfectedAnimations
    {
        const string Dir = Generated + "/Animations/Infected";
        const float ThighLen = 0.45f, ShinLen = 0.45f;
        const float ToeZ = 0.15f, HeelZ = -0.07f; // 발 상자 앞/뒤 끝 (정강이 끝 기준)
        const float Tau = Mathf.PI * 2f;

        public struct Pose
        {
            public Vector3 hipsPos; // ground != 0 이면 발 높이로 정한 값에 더하는 오프셋
            public Vector3 hips, body, neck, armL, armR, foreL, foreR, legL, legR, shinL, shinR;
            public int ground;      // 0 = hipsPos 그대로, 1 = 두 다리 중 낮게 닿는 발을 바닥에, 2 = 왼다리만, 3 = 오른다리만
        }

        static readonly string[] Paths =
        {
            "Hips", "Hips/Body", "Hips/Body/Neck", "Hips/Body/ArmL", "Hips/Body/ArmR", "Hips/Body/ArmL/ForeArmL", "Hips/Body/ArmR/ForeArmR",
            "Hips/LegL", "Hips/LegR", "Hips/LegL/ShinL", "Hips/LegR/ShinR",
        };

        static Vector3 Rot(in Pose p, int i) => i switch
        {
            0 => p.hips, 1 => p.body, 2 => p.neck, 3 => p.armL, 4 => p.armR, 5 => p.foreL, 6 => p.foreR,
            7 => p.legL, 8 => p.legR, 9 => p.shinL, _ => p.shinR,
        };

        public static void BuildAll(InfectedVisual v)
        {
            EnsureFolder(Dir);
            v.idle = Make("Z_Idle", 3f, true, Idle);
            v.shamble = Make("Z_Shamble", 1.3f, true, Shamble);
            v.sprint = Make("Z_Sprint", 0.62f, true, Sprint);
            v.sprintFlail = Make("Z_SprintFlail", 0.62f, true, SprintFlail);
            v.limpL = Make("Z_LimpL", 0.85f, true, LimpL);
            v.limpR = Make("Z_LimpR", 0.85f, true, u => Mirror(LimpL(u)));
            v.crawl = Make("Z_Crawl", 1.2f, true, Crawl);
            v.attackR = Make("Z_AttackR", 0.65f, false, AttackR);
            v.attackL = Make("Z_AttackL", 0.65f, false, u => Mirror(AttackR(u)));
            v.headbutt = Make("Z_Headbutt", 0.9f, false, Headbutt);
            v.crawlAttackR = Make("Z_CrawlAttackR", 0.75f, false, CrawlAttackR);
            v.crawlAttackL = Make("Z_CrawlAttackL", 0.75f, false, u => Mirror(CrawlAttackR(u)));
            v.crawlBite = Make("Z_CrawlBite", 0.8f, false, CrawlBite);
            v.stagger = Make("Z_Stagger", 0.9f, false, Stagger);
            AssetDatabase.SaveAssets();
        }

        // ---------------- 클립 굽기 ----------------

        static AnimationClip Make(string name, float length, bool loop, Func<float, Pose> f)
        {
            int n = loop ? 32 : 40;
            var poses = new Pose[n + 1];
            for (int k = 0; k <= n; k++) poses[k] = Ground(f(loop && k == n ? 0f : (float)k / n));

            string path = $"{Dir}/{name}.anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null)
            {
                clip = new AnimationClip { name = name };
                AssetDatabase.CreateAsset(clip, path);
            }
            else clip.ClearCurves();
            clip.frameRate = 60f;

            var values = new float[n + 1];
            for (int axis = 0; axis < 3; axis++)
            {
                for (int k = 0; k <= n; k++) values[k] = poses[k].hipsPos[axis];
                Write(clip, "Hips", "m_LocalPosition." + "xyz"[axis], values, length, loop);
            }
            for (int i = 0; i < Paths.Length; i++)
            for (int axis = 0; axis < 3; axis++)
            {
                for (int k = 0; k <= n; k++) values[k] = Rot(poses[k], i)[axis];
                Write(clip, Paths[i], "localEulerAnglesRaw." + "xyz"[axis], values, length, loop);
            }

            AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(clip);
            s.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, s);
            EditorUtility.SetDirty(clip);
            return clip;
        }

        // 중앙 차분 탄젠트 (루프는 끝과 처음을 이어서)
        static void Write(AnimationClip clip, string path, string prop, float[] v, float length, bool loop)
        {
            int n = v.Length - 1;
            float dt = length / n;
            var keys = new Keyframe[n + 1];
            for (int k = 0; k <= n; k++)
            {
                float slope;
                if (k > 0 && k < n) slope = (v[k + 1] - v[k - 1]) / (2f * dt);
                else if (loop) slope = (v[1] - v[n - 1]) / (2f * dt);
                else if (k == 0) slope = (v[1] - v[0]) / dt;
                else slope = (v[n] - v[n - 1]) / dt;
                keys[k] = new Keyframe(k * dt, v[k], slope, slope);
            }
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), prop), new AnimationCurve(keys));
        }

        // 엉덩이 높이 = 디딘 발이 바닥에 닿는 높이 (+ 오프셋)
        static Pose Ground(Pose p)
        {
            if (p.ground == 0) return p;
            float dl = Drop(p.hips.x, p.legL, p.shinL), dr = Drop(p.hips.x, p.legR, p.shinR);
            float drop = p.ground == 2 ? dl : p.ground == 3 ? dr : Mathf.Max(dl, dr);
            p.hipsPos.y += drop;
            return p;
        }

        // 엉덩이 → 발 바닥의 가장 낮은 점(발끝/뒤꿈치 포함, 발목 관절이 없어 정강이 기울기대로 발이 기운다)
        static float Drop(float hipPitch, Vector3 thigh, Vector3 shin)
        {
            float a = (hipPitch + thigh.x) * Mathf.Deg2Rad;
            float b = (hipPitch + thigh.x + shin.x) * Mathf.Deg2Rad;
            float foot = ShinLen * Mathf.Cos(b) + Mathf.Max(ToeZ * Mathf.Sin(b), HeelZ * Mathf.Sin(b));
            return (ThighLen * Mathf.Cos(a) + foot) * Mathf.Cos(thigh.z * Mathf.Deg2Rad);
        }

        // 좌우 반전 (왼팔 없는 공격 → 오른팔 공격 반전 등)
        static Pose Mirror(Pose p)
        {
            static Vector3 M(Vector3 e) => new Vector3(e.x, -e.y, -e.z);
            return new Pose
            {
                hipsPos = new Vector3(-p.hipsPos.x, p.hipsPos.y, p.hipsPos.z),
                hips = M(p.hips), body = M(p.body), neck = M(p.neck),
                armL = M(p.armR), armR = M(p.armL), foreL = M(p.foreR), foreR = M(p.foreL),
                legL = M(p.legR), legR = M(p.legL), shinL = M(p.shinR), shinR = M(p.shinL),
                ground = p.ground == 2 ? 3 : p.ground == 3 ? 2 : p.ground,
            };
        }

        static Pose Lerp(in Pose a, in Pose b, float t)
        {
            return new Pose
            {
                hipsPos = Vector3.Lerp(a.hipsPos, b.hipsPos, t),
                hips = Vector3.Lerp(a.hips, b.hips, t), body = Vector3.Lerp(a.body, b.body, t), neck = Vector3.Lerp(a.neck, b.neck, t),
                armL = Vector3.Lerp(a.armL, b.armL, t), armR = Vector3.Lerp(a.armR, b.armR, t),
                foreL = Vector3.Lerp(a.foreL, b.foreL, t), foreR = Vector3.Lerp(a.foreR, b.foreR, t),
                legL = Vector3.Lerp(a.legL, b.legL, t), legR = Vector3.Lerp(a.legR, b.legR, t),
                shinL = Vector3.Lerp(a.shinL, b.shinL, t), shinR = Vector3.Lerp(a.shinR, b.shinR, t),
                ground = a.ground,
            };
        }

        // 키 포즈 사이를 부드럽게 (1회성 동작)
        static Pose Seq(float u, params (float t, Pose p)[] keys)
        {
            if (u <= keys[0].t) return keys[0].p;
            for (int i = 1; i < keys.Length; i++)
                if (u <= keys[i].t) return Lerp(keys[i - 1].p, keys[i].p, Mathf.SmoothStep(0f, 1f, (u - keys[i - 1].t) / (keys[i].t - keys[i - 1].t)));
            return keys[keys.Length - 1].p;
        }

        static Vector3 X(float x, float y = 0f, float z = 0f) => new Vector3(x, y, z);
        static float Sin(float a) => Mathf.Sin(a);
        static float Cos(float a) => Mathf.Cos(a);
        static float Pos(float a) => Mathf.Max(0f, a);
        static float Wave01(float a) => 0.5f + 0.5f * Mathf.Sin(a);

        // 한 다리의 (허벅지, 무릎). p = 이 다리의 위상 (0 = 착지), duty = 디딤 비율.
        // 디딤: 앞(contact) → 뒤(toeOff)로 밀고, 스윙: 무릎을 크게 굽혀 앞으로 차올린다(overshoot)
        static (float thigh, float knee) Gait(float p, float duty, float contact, float toeOff, float overshoot, float kneeStance, float kneeSwing)
        {
            p -= Mathf.Floor(p);
            if (p < duty)
            {
                float q = p / duty;
                return (Mathf.Lerp(contact, toeOff, q), kneeStance * (1f + 0.8f * Sin(q * Mathf.PI)));
            }
            float r = (p - duty) / (1f - duty);
            return (Mathf.Lerp(toeOff, contact, Mathf.SmoothStep(0f, 1f, r)) - overshoot * Sin(r * Mathf.PI),
                kneeStance + kneeSwing * Sin(r * Mathf.PI));
        }

        static void Legs(ref Pose p, float u, float duty, float contact, float toeOff, float overshoot, float kneeStance, float kneeSwing, float rightKneeScale = 1f)
        {
            var (tl, kl) = Gait(u, duty, contact, toeOff, overshoot, kneeStance, kneeSwing);
            var (tr, kr) = Gait(u + 0.5f, duty, contact, toeOff, overshoot * rightKneeScale, kneeStance, kneeSwing * rightKneeScale);
            p.legL = X(tl, 0f, -3f);
            p.shinL = X(kl);
            p.legR = X(tr, 0f, 3f);
            p.shinR = X(kr);
        }

        // ---------------- 보행 (루프) ----------------

        // 제자리: 숨 쉬듯 흔들, 고개를 떨군 채 두리번
        static Pose Idle(float u)
        {
            float s = u * Tau;
            return new Pose
            {
                ground = 1,
                hips = X(2f, 3f * Sin(s), 2f * Sin(s + 1f)),
                body = X(12f + 3f * Sin(s), 4f * Sin(s + 1f), 5f * Sin(s)),
                neck = X(18f + 6f * Sin(s + 2f), 12f * Sin(s * 1f + 0.4f), 12f * Sin(s + 0.5f)),
                armL = X(-6f + 5f * Sin(s + 0.5f), 0f, -6f - 3f * Sin(s)),
                armR = X(-4f + 5f * Sin(s + 2.1f), 0f, 7f + 3f * Sin(s + 1f)),
                foreL = X(-18f + 6f * Sin(s + 1f)),
                foreR = X(-12f + 6f * Sin(s + 3f)),
                legL = X(3f, 0f, -3f), shinL = X(7f),
                legR = X(-3f, 0f, 3f), shinR = X(4f),
            };
        }

        // 배회: 오른발을 끌며 비틀비틀
        static Pose Shamble(float u)
        {
            float s = u * Tau;
            var p = new Pose
            {
                ground = 1,
                hips = X(2f, 4f * Cos(s), 4f * Sin(s)),
                body = X(16f + 3f * Cos(2f * s), -6f * Cos(s), 7f * Sin(s)),
                neck = X(24f + 4f * Cos(2f * s), 6f * Sin(s), -12f + 8f * Sin(s + 1f)),
                armL = X(-14f + 12f * Sin(s + Mathf.PI + 0.7f), 0f, -10f - 4f * Sin(s)),
                armR = X(-22f + 10f * Sin(s + 0.7f), 0f, 12f + 4f * Sin(s)),
                foreL = X(-25f + 8f * Sin(s)),
                foreR = X(-35f + 8f * Sin(s + 1f)),
            };
            Legs(ref p, u, 0.62f, -20f, 16f, 6f, 6f, 30f, 0.4f);
            return p;
        }

        // 질주: 크게 숙이고 다리를 차올리며, 팔은 비대칭으로 휘두른다
        static Pose Sprint(float u)
        {
            float s = u * Tau;
            var p = new Pose
            {
                ground = 1,
                hipsPos = X(0f, 0.025f * Cos(2f * s)),
                hips = X(4f, 6f * Cos(s), 3f * Sin(s)),
                body = X(26f + 5f * Cos(2f * s), -12f * Cos(s), 5f * Sin(s)),
                neck = X(-14f + 5f * Cos(2f * s + 1f), 6f * Sin(s + 1f), 9f * Sin(s + 2f)),
                armR = X(-45f - 55f * Cos(s) + 15f * Sin(2f * s + 1f), 0f, 30f + 18f * Sin(2f * s + 0.6f)),
                armL = X(-55f + 50f * Cos(s + 0.4f) + 12f * Sin(2f * s + 2.4f), 0f, -(38f + 20f * Sin(2f * s + 2f))),
                foreR = X(-35f - 35f * Wave01(s + 2f)),
                foreL = X(-25f - 45f * Wave01(s + 3.5f)),
            };
            Legs(ref p, u, 0.38f, -30f, 28f, 28f, 18f, 95f);
            return p;
        }

        // 질주 변형: 팔을 머리 위로 치켜들고 마구 할퀴며 달려든다
        static Pose SprintFlail(float u)
        {
            float s = u * Tau;
            var p = new Pose
            {
                ground = 1,
                hipsPos = X(0f, 0.03f * Cos(2f * s)),
                hips = X(3f, 8f * Cos(s), 4f * Sin(s)),
                body = X(20f + 4f * Cos(2f * s), -16f * Cos(s), 9f * Sin(s)),
                neck = X(-6f + 8f * Cos(2f * s + 0.5f), 8f * Sin(s), 14f * Sin(s + 1.3f)),
                armR = X(-105f + 40f * Sin(2f * s + 0.3f) - 15f * Cos(s), 15f * Sin(s), 38f + 22f * Sin(s + 1.1f)),
                armL = X(-95f + 45f * Sin(2f * s + 2.2f) + 15f * Cos(s), -15f * Sin(s + 0.5f), -(42f + 22f * Sin(s + 2.6f))),
                foreR = X(-25f - 55f * Wave01(2f * s + 1.4f)),
                foreL = X(-20f - 60f * Wave01(2f * s + 3.1f)),
            };
            Legs(ref p, u, 0.38f, -34f, 30f, 26f, 18f, 90f);
            return p;
        }

        // 왼다리 없음: 오른다리로 깡충, 몸은 오른쪽으로 쏠리고 양팔로 균형
        static Pose LimpL(float u)
        {
            float s = u * Tau;
            var (tr, kr) = Gait(u, 0.55f, -22f, 18f, 6f, 22f, 40f);
            float hop = u > 0.55f ? 0.07f * Sin((u - 0.55f) / 0.45f * Mathf.PI) : 0f;
            return new Pose
            {
                ground = 3,
                hipsPos = X(0f, hop),
                hips = X(4f, 5f * Cos(s), 10f),
                body = X(22f + 10f * Cos(s), -6f * Cos(s), -18f + 6f * Sin(s)),
                neck = X(-10f + 8f * Cos(s), 0f, 14f * Sin(s + 1f)),
                armL = X(-45f + 35f * Sin(s + 0.5f), 0f, -(60f + 18f * Sin(s))),
                armR = X(-55f + 25f * Sin(s + 2f), 0f, 42f + 14f * Sin(s + 1f)),
                foreL = X(-30f - 25f * Wave01(s + 1f)),
                foreR = X(-40f - 15f * Wave01(s + 2.5f)),
                legL = X(10f), shinL = X(0f),
                legR = X(tr, 0f, 2f), shinR = X(kr),
            };
        }

        // 기어오기 (다리 둘 없음): 엎드려 양팔로 번갈아 바닥을 짚고 끌어당긴다
        static (float shoulder, float elbow) CrawlArm(float p)
        {
            p -= Mathf.Floor(p);
            if (p < 0.55f)
            {
                float q = p / 0.55f;
                return (Mathf.Lerp(-165f, -122f, q), Mathf.Lerp(-10f, -55f, q));
            }
            float r = (p - 0.55f) / 0.45f;
            return (Mathf.Lerp(-122f, -165f, Mathf.SmoothStep(0f, 1f, r)) - 22f * Sin(r * Mathf.PI),
                Mathf.Lerp(-55f, -10f, r) - 30f * Sin(r * Mathf.PI));
        }

        static Pose Crawl(float u)
        {
            float s = u * Tau;
            var (al, el) = CrawlArm(u);
            var (ar, er) = CrawlArm(u + 0.5f);
            return new Pose
            {
                ground = 0,
                hipsPos = X(0.02f * Sin(s), 0.22f + 0.025f * Sin(2f * s), -0.42f + 0.03f * Cos(2f * s)),
                hips = X(80f, 0f, 4f * Sin(s)),
                body = X(4f * Sin(2f * s), 10f * Sin(s), 6f * Sin(s)),
                neck = X(-58f + 5f * Cos(2f * s), 8f * Sin(s), 6f * Sin(s + 1f)),
                armL = X(al, 0f, -18f), foreL = X(el),
                armR = X(ar, 0f, 18f), foreR = X(er),
                legL = X(12f + 6f * Sin(s), 0f, -6f), shinL = X(15f),
                legR = X(12f - 6f * Sin(s), 0f, 6f), shinR = X(15f),
            };
        }

        // ---------------- 동작 (1회성, u = 진행도 0~1) ----------------

        static Pose Ready() => new Pose
        {
            ground = 1,
            hips = X(4f),
            body = X(24f),
            neck = X(-12f),
            armR = X(-70f, 0f, 28f), foreR = X(-30f),
            armL = X(-75f, 0f, -28f), foreL = X(-30f),
            legL = X(-18f, 0f, -4f), shinL = X(18f),
            legR = X(16f, 0f, 4f), shinR = X(14f),
        };

        // 오른팔을 머리 위로 치켜들었다가 내리친다 (판정 = 예비동작 끝 ≈ 0.46)
        static Pose AttackR(float u)
        {
            Pose ready = Ready();
            Pose wind = ready;
            wind.hips = X(2f, 6f);
            wind.body = X(6f, 20f, -4f);
            wind.neck = X(-18f, -10f);
            wind.armR = X(-168f, 0f, 18f);
            wind.foreR = X(-75f);
            wind.armL = X(-85f, 0f, -22f);
            wind.foreL = X(-25f);
            Pose strike = ready;
            strike.hipsPos = X(0f, -0.03f, 0.08f);
            strike.hips = X(8f, -8f);
            strike.body = X(36f, -22f, 4f);
            strike.neck = X(8f, 8f);
            strike.armR = X(-15f, 0f, 22f);
            strike.foreR = X(-20f);
            strike.armL = X(-45f, 0f, -30f);
            strike.foreL = X(-40f);
            return Seq(u, (0f, ready), (0.42f, wind), (0.62f, strike), (1f, ready));
        }

        // 팔 둘 없음: 고개를 뒤로 젖혔다가 머리로 들이받는다 (판정 ≈ 0.56)
        static Pose Headbutt(float u)
        {
            Pose ready = Ready();
            ready.body = X(22f);
            ready.neck = X(-14f);
            ready.armR = X(-30f, 0f, 20f);
            ready.armL = X(-30f, 0f, -20f);
            ready.foreR = ready.foreL = X(-20f);
            Pose wind = ready;
            wind.hipsPos = X(0f, 0f, -0.08f);
            wind.hips = X(-4f);
            wind.body = X(-14f);
            wind.neck = X(-38f);
            Pose strike = ready;
            strike.hipsPos = X(0f, -0.05f, 0.16f);
            strike.hips = X(10f);
            strike.body = X(50f);
            strike.neck = X(28f);
            return Seq(u, (0f, ready), (0.5f, wind), (0.66f, strike), (1f, ready));
        }

        // 기어오는 좀비: 상체를 들어 오른팔로 할퀸다
        static Pose CrawlAttackR(float u)
        {
            Pose ready = Crawl(0f);
            Pose wind = ready;
            wind.hipsPos = X(0f, 0.34f, -0.5f);
            wind.hips = X(66f);
            wind.armR = X(-215f, 0f, 22f);
            wind.foreR = X(-60f);
            wind.armL = X(-140f, 0f, -18f);
            wind.foreL = X(-20f);
            wind.neck = X(-70f);
            Pose strike = wind;
            strike.hipsPos = X(0f, 0.2f, -0.32f);
            strike.hips = X(84f);
            strike.armR = X(-140f, 0f, 12f);
            strike.foreR = X(-35f);
            strike.neck = X(-45f);
            return Seq(u, (0f, ready), (0.44f, wind), (0.62f, strike), (1f, ready));
        }

        // 팔다리 없음: 몸을 튕겨 문다
        static Pose CrawlBite(float u)
        {
            Pose ready = Crawl(0f);
            Pose wind = ready;
            wind.hipsPos = X(0f, 0.25f, -0.55f);
            wind.hips = X(72f);
            wind.neck = X(-75f);
            Pose strike = ready;
            strike.hipsPos = X(0f, 0.2f, -0.15f);
            strike.hips = X(86f);
            strike.neck = X(-15f);
            return Seq(u, (0f, ready), (0.5f, wind), (0.68f, strike), (1f, ready));
        }

        // 경직: 뒤로 젖혀지며 팔이 들리고 한 발 물러선다
        static Pose Stagger(float u)
        {
            Pose start = Ready();
            start.body = X(22f);
            start.armR = X(-60f, 0f, 28f);
            start.armL = X(-60f, 0f, -28f);
            Pose hit = start;
            hit.hipsPos = X(0f, 0f, -0.12f);
            hit.hips = X(-6f);
            hit.body = X(-28f, 0f, 6f);
            hit.neck = X(-30f);
            hit.armR = X(-130f, 0f, 55f);
            hit.foreR = X(-60f);
            hit.armL = X(-115f, 0f, -60f);
            hit.foreL = X(-50f);
            hit.legR = X(28f, 0f, 6f);
            hit.shinR = X(35f);
            hit.legL = X(-12f, 0f, -4f);
            hit.shinL = X(10f);
            Pose catchUp = start;
            catchUp.hipsPos = X(0f, 0f, -0.05f);
            catchUp.body = X(8f, 0f, -3f);
            catchUp.neck = X(-10f);
            catchUp.armR = X(-70f, 0f, 40f);
            catchUp.armL = X(-70f, 0f, -40f);
            catchUp.legR = X(12f, 0f, 4f);
            catchUp.shinR = X(20f);
            catchUp.legL = X(-8f, 0f, -4f);
            Pose end = start;
            end.body = X(20f);
            end.legL = end.legR = X(0f);
            end.shinL = end.shinR = X(5f);
            return Seq(u, (0f, start), (0.22f, hit), (0.55f, catchUp), (1f, end));
        }
    }
}
