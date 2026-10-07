using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 총 정렬 규칙 (2026-10-07, 사용자 요청 "모든 총의 정렬 기준을 오른쪽 어깨로"):
    //  조준 피벗 = 오른쪽 어깨 관절 그대로(SurvivorModel/HumanNpcModel.shoulderToPivot = 0) — 총은 이 점을 중심으로 조준 방향으로 돈다.
    //  총(피벗 아래 holdOffset): 좌우 0 = 총열이 오른쪽 어깨와 같은 세로면. 긴 총(개머리 있는 SMG·샷건·소총·헌팅)은 모두 같은 자리에 개머리(원점)를 댄다,
    //  권총은 어깨 선 그대로 팔을 뻗은 앞. 근접무기는 총이 아니므로 피벗이 옮겨진 만큼 보정해 예전 월드 자리를 유지한다.
    //  WeaponFactory 가 매 빌드 적용한다 (스탯 프리셋과 달리 규칙이라 덮어씀). 바꾸면 무기 팔 클립의 손도 옮겨야 한다 → Migrate
    public static class GunAlignment
    {
        public static readonly Vector3 Pivot = Vector3.zero;                       // 오른쪽 어깨 관절 기준 조준 피벗
        public static readonly Vector3 LongGunStock = new Vector3(0f, -0.10f, 0.09f); // 개머리 끝: 어깨 관절 10cm 아래, 9cm 앞
        public static readonly Vector3 PistolHold = new Vector3(0f, -0.13f, 0.47f);   // 권총(원점 = 손잡이 뒤): 어깨 선 그대로 앞으로 뻗음
        static readonly Vector3 AxeBat = new Vector3(-0.01f, -0.23f, 0.19f);
        static readonly Vector3 Machete = new Vector3(0.01f, -0.25f, 0.25f);

        public static Vector3 HoldFor(GameDatabase db, WeaponData d)
        {
            if (d == db.pistol) return PistolHold;
            if (d == db.fireAxe || d == db.baseballBat) return AxeBat;
            if (d == db.machete) return Machete;
            return LongGunStock;
        }

        // 무기 데이터에 정렬 규칙 적용 (WeaponFactory.BuildAll 끝에서)
        public static void Apply(GameDatabase db)
        {
            foreach (WeaponData d in db.Weapons)
            {
                if (d == null) continue;
                Vector3 h = HoldFor(db, d);
                if (d.holdOffset == h) continue;
                d.holdOffset = h;
                EditorUtility.SetDirty(d);
            }
        }

        // 한 번: 지금 값(피벗·holdOffset) → 새 규칙. 총이 옮겨지는 만큼 무기 팔 클립의 손을 같이 옮기고(원본 백업) 프리팹을 다시 만들고 손 자세를 다시 굽는다.
        // invoke L4D.EditorTools.GunAlignment.MigrateNow
        public static string MigrateNow(string _) => Migrate();

        public static string Migrate()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(L4DBuildUtil.Root + "/Resources/L4DDatabase.asset");
            if (db == null) return "no database";
            Vector3 oldPivot = db.survivor != null && db.survivor.TryGetComponent(out SurvivorModel sm) ? sm.shoulderToPivot : Pivot;
            var deltas = new Dictionary<WeaponData, Vector3>();
            var sb = new System.Text.StringBuilder($"pivot {oldPivot:F2} → {Pivot:F2} | ");
            foreach (WeaponData d in db.Weapons)
            {
                if (d == null) continue;
                Vector3 delta = (Pivot - oldPivot) + (HoldFor(db, d) - d.holdOffset);
                if (delta.sqrMagnitude > 1e-6f) deltas[d] = delta;
                sb.Append($"{d.name} {d.holdOffset:F2}→{HoldFor(db, d):F2} Δ{delta:F2} · ");
            }
            // 1) 팔 클립 손 옮기기 (지금 굽힌 gunWeight 기준) 2) 무기 값 3) 생존자·인간형 적 프리팹(피벗 0) 4) 손 자세 다시 굽기
            sb.Append(" | ").Append(SurvivorAnimationBuilder.ShiftArmClips(deltas));
            Apply(db);
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
            NetBuildUtil.BuildAll(db);
            HumanFactory.BuildAll(db);
            NetBuildUtil.BuildAll(db);
            sb.Append(" | ").Append(SurvivorAnimationBuilder.BakeArmsOnly());
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] 총 정렬(오른쪽 어깨): " + sb);
            return sb.ToString();
        }
    }
}
