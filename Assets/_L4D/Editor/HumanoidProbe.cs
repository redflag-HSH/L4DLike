using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 휴머노이드 머슬 보정용: 각 머슬을 +0.5 했을 때 손발/머리/어깨선이 어떻게 움직이는지 (루트 공간: x 오른쪽, y 위, z 앞)
    // invoke L4D.EditorTools.HumanoidProbe.Probe "모델 프리팹" → Temp/HumanoidProbe.txt
    public static class HumanoidProbe
    {
        static readonly string[] Test =
        {
            "Spine Front-Back", "Spine Left-Right", "Spine Twist Left-Right", "Chest Front-Back", "Chest Twist Left-Right", "UpperChest Twist Left-Right",
            "Neck Nod Down-Up", "Neck Turn Left-Right", "Head Nod Down-Up", "Head Turn Left-Right",
            "Left Upper Leg Front-Back", "Left Upper Leg In-Out", "Left Lower Leg Stretch", "Left Foot Up-Down",
            "Left Shoulder Down-Up", "Left Arm Down-Up", "Left Arm Front-Back", "Left Forearm Stretch",
            "Right Arm Down-Up", "Right Arm Front-Back", "Right Forearm Stretch",
        };

        public static string Probe(string prefabPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            GameObject go = Object.Instantiate(prefab);
            var sb = new StringBuilder();
            try
            {
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var anim = go.GetComponent<Animator>();
                var handler = new HumanPoseHandler(anim.avatar, go.transform);
                var pose = new HumanPose();
                handler.GetHumanPose(ref pose);
                string[] names = HumanTrait.MuscleName;
                sb.AppendLine($"humanScale {anim.humanScale:0.###} bodyPos {pose.bodyPosition} bodyRot {pose.bodyRotation.eulerAngles} muscles {names.Length}");
                float[] baseM = (float[])pose.muscles.Clone();
                Vector3 bodyPos = pose.bodyPosition;
                Quaternion bodyRot = pose.bodyRotation;
                foreach (string n in Test)
                {
                    int i = System.Array.IndexOf(names, n);
                    if (i >= 0) sb.AppendLine($"base {n} = {baseM[i]:0.###}");
                    else sb.AppendLine($"missing {n}");
                }
                sb.AppendLine("finger names: " + string.Join(" | ", names.Where(x => x.Contains("Left") && (x.Contains("Index") || x.Contains("Thumb")))));
                Snapshot(anim, out var b0);
                sb.AppendLine("bones(base): " + string.Join(" ", b0.Select(kv => $"{kv.Key}={F(kv.Value)}")));
                foreach (string n in Test)
                {
                    int i = System.Array.IndexOf(names, n);
                    if (i < 0) continue;
                    pose.muscles = (float[])baseM.Clone();
                    pose.bodyPosition = bodyPos;
                    pose.bodyRotation = bodyRot;
                    pose.muscles[i] = baseM[i] + 0.5f;
                    handler.SetHumanPose(ref pose);
                    Snapshot(anim, out var b1);
                    sb.AppendLine($"{n} +0.5: " + string.Join(" ", b1.Where(kv => (kv.Value - b0[kv.Key]).sqrMagnitude > 1e-6f).Select(kv => $"{kv.Key}{F(kv.Value - b0[kv.Key])}")));
                }
                // 부위별 기본 좌표 (어깨 높이 등)
            }
            finally { Object.DestroyImmediate(go); }
            string outPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp/HumanoidProbe.txt");
            File.WriteAllText(outPath, sb.ToString());
            return outPath;
        }

        // 플레이 중 생존자 모델의 주요 본 위치 (루트 공간): invoke L4D.EditorTools.HumanoidProbe.Bones "Survivor_도윤"
        public static string Bones(string rootName)
        {
            GameObject root = GameObject.Find(rootName.Trim());
            if (root == null) return "없음";
            var a = root.GetComponentsInChildren<Animator>(true).FirstOrDefault(x => x.isHuman);
            if (a == null) return "휴머노이드 없음";
            Snapshot(a, out var d);
            return string.Join(" ", d.Select(kv => $"{kv.Key}={F(root.transform.InverseTransformPoint(a.transform.TransformPoint(kv.Value)))}"));
        }

        // 플레이 중 총 애니메이션 상태: invoke L4D.EditorTools.HumanoidProbe.Gun "Survivor_하진"
        public static string Gun(string rootName)
        {
            GameObject root = GameObject.Find(rootName.Trim());
            if (root == null) return "없음";
            GunAnimator g = root.GetComponentInChildren<GunAnimator>(false);
            if (g == null || g.animator == null) return "총 애니메이터 없음";
            Animator a = g.animator;
            AnimatorStateInfo st = a.GetCurrentAnimatorStateInfo(0);
            string state = new[] { "Idle", "Fire", "MagOut", "MagIn", "ChargePull", "ChargeClose" }.FirstOrDefault(n => st.IsName(n)) ?? "?";
            Transform bolt = g.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "grytac_GSRbolt");
            Transform mag = g.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "GMAG20rnAni");
            string parts = string.Join(" ", g.GetComponentsInChildren<ParticleSystem>(true).Select(p => $"{p.name}:{p.particleCount}{(p.emission.enabled ? "*" : "")}"));
            return $"state={state} t={st.normalizedTime:0.00} bolt={(bolt != null ? F(bolt.localPosition) : "-")} mag={(mag != null ? mag.gameObject.activeSelf.ToString() : "-")} {parts}";
        }

        // 블렌드 셰이프 목록: invoke L4D.EditorTools.HumanoidProbe.BlendShapes "프리팹[,렌더러 이름 일부[,셰이프 이름 일부]]"
        public static string BlendShapes(string arg)
        {
            string[] p = arg.Split(',');
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (go == null) return "no prefab";
            string rf = p.Length > 1 ? p[1].Trim() : "", sf = p.Length > 2 ? p[2].Trim() : "";
            var sb = new System.Text.StringBuilder();
            foreach (SkinnedMeshRenderer r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh m = r.sharedMesh;
                if (m == null || m.blendShapeCount == 0) continue;
                if (rf.Length > 0 && r.name.IndexOf(rf, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                sb.Append($"[{r.name} mesh={m.name} n={m.blendShapeCount}: ");
                for (int i = 0; i < m.blendShapeCount; i++)
                {
                    string n = m.GetBlendShapeName(i);
                    if (sf.Length > 0 && n.IndexOf(sf, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    sb.Append($"{i}:{n}={r.GetBlendShapeWeight(i):0}/f{m.GetBlendShapeFrameCount(i)} ");
                }
                sb.Append("] ");
            }
            return sb.Length > 0 ? sb.ToString() : "no blend shapes";
        }

        // 프리팹 루트 기준 부품 위치·축: invoke L4D.EditorTools.HumanoidProbe.Parts "프리팹,이름;이름…"
        // 위치 · 로컬 회전(오일러) · 부모 로컬 y 축이 루트 좌표에서 가리키는 방향(크기 = 부모 스케일 포함)
        public static string Parts(string arg)
        {
            string[] p = arg.Split(',');
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (go == null) return "no prefab";
            Transform root = go.transform;
            var sb = new System.Text.StringBuilder();
            foreach (string n in p[1].Split(';'))
            {
                Transform t = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == n.Trim());
                if (t == null) { sb.Append($"[{n} 없음] "); continue; }
                Vector3 py = t.parent != null ? root.InverseTransformVector(t.parent.TransformVector(Vector3.up)) : Vector3.up;
                sb.Append($"[{n} pos={F(root.InverseTransformPoint(t.position))} localEuler={t.localEulerAngles:F1} localPos={t.localPosition:F4} parentY={py:F3} fwd={F(root.InverseTransformDirection(t.forward))}] ");
            }
            var wm = go.GetComponent<WeaponModel>();
            if (wm != null)
                sb.Append($"[gripR={(wm.gripRight != null ? F(root.InverseTransformPoint(wm.gripRight.position)) : "-")} gripL={(wm.gripLeft != null ? F(root.InverseTransformPoint(wm.gripLeft.position)) : "-")} muzzle={(wm.muzzle != null ? F(root.InverseTransformPoint(wm.muzzle.position)) : "-")}]");
            return sb.ToString();
        }

        // 블렌드 셰이프 프레임 진단: invoke L4D.EditorTools.HumanoidProbe.BlendFrames "프리팹,렌더러,셰이프번호"
        // 프레임마다 무게 · 움직이는 정점 수 · 최대 이동량 · 움직이는 정점들의 (메시 로컬) 바운즈
        public static string BlendFrames(string arg)
        {
            string[] p = arg.Split(',');
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (go == null) return "no prefab";
            SkinnedMeshRenderer r = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(x => x.name == p[1].Trim());
            if (r == null || r.sharedMesh == null) return "no renderer";
            Mesh m = r.sharedMesh;
            int s = int.Parse(p[2].Trim());
            int n = m.vertexCount;
            var dv = new Vector3[n];
            var verts = m.vertices;
            var sb = new System.Text.StringBuilder($"{m.GetBlendShapeName(s)} frames={m.GetBlendShapeFrameCount(s)} verts={n} meshBounds={m.bounds.center:F3}/{m.bounds.size:F3}\n");
            for (int f = 0; f < m.GetBlendShapeFrameCount(s); f++)
            {
                m.GetBlendShapeFrameVertices(s, f, dv, null, null);
                int moved = 0;
                float max = 0f;
                Bounds b = default;
                for (int i = 0; i < n; i++)
                {
                    float d = dv[i].magnitude;
                    if (d < 1e-5f) continue;
                    if (moved == 0) b = new Bounds(verts[i], Vector3.zero);
                    else b.Encapsulate(verts[i]);
                    moved++;
                    max = Mathf.Max(max, d);
                }
                sb.Append($"f{f} w={m.GetBlendShapeFrameWeight(s, f):0.##} moved={moved} max={max:F4} at={b.center:F3}/{b.size:F3}\n");
            }
            return sb.ToString();
        }

        // 프리팹 안 파티클 설정 요약: invoke L4D.EditorTools.HumanoidProbe.Particles "프리팹"
        public static string Particles(string prefabPath)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath.Trim());
            return string.Join("\n", go.GetComponentsInChildren<ParticleSystem>(true).Select(p =>
                $"{p.name}: rate={p.emission.rateOverTime.constant}/{p.emission.rateOverTime.constantMax} bursts={p.emission.burstCount} loop={p.main.loop} space={p.main.simulationSpace} life={p.main.startLifetime.constant}"));
        }

        static void Snapshot(Animator a, out System.Collections.Generic.Dictionary<string, Vector3> result)
        {
            var d = new System.Collections.Generic.Dictionary<string, Vector3>();
            result = d;
            void Add(string k, HumanBodyBones b) { Transform t = a.GetBoneTransform(b); if (t != null) d[k] = a.transform.InverseTransformPoint(t.position); }
            Add("head", HumanBodyBones.Head);
            Add("neck", HumanBodyBones.Neck);
            Add("Lsh", HumanBodyBones.LeftUpperArm);
            Add("Rsh", HumanBodyBones.RightUpperArm);
            Add("Lel", HumanBodyBones.LeftLowerArm);
            Add("Lhand", HumanBodyBones.LeftHand);
            Add("Rhand", HumanBodyBones.RightHand);
            Add("Lknee", HumanBodyBones.LeftLowerLeg);
            Add("Lfoot", HumanBodyBones.LeftFoot);
            Add("Ltoe", HumanBodyBones.LeftToes);
            Add("hips", HumanBodyBones.Hips);
        }

        static string F(Vector3 v) => $"({v.x:0.00},{v.y:0.00},{v.z:0.00})";
    }
}
