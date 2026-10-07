using System;
using UnityEngine;

namespace L4D
{
    // 생존자 이동 클립 세트 (외부 휴머노이드 클립: Quaternius UAL / KayKit / CMU 모션캡처 / Kevin Iglesias …).
    // SurvivorAnimationBuilder 가 팩마다 임포트 설정 + 클립 측정(발이 땅을 미는 속도, 왼발 위상, 걸음 주기 수)을 채운다. 비어 있으면 절차 애니로 돌아간다.
    // 게임은 GameDatabase.survivorAnims 를 쓰고, 비교용 후보(GameDatabase.survivorAnimCandidates)는 개발 중 F8 / DevTools.AnimSet 로 바꿔 끼운다 (각 피어 로컬)
    // 동작 클립 (휴머노이드 머슬, 모든 세트 공용): 뛰어들기·파쿠르·다운 계열. 처음엔 절차 자세를 플레이 중에 구워 만든다
    // (DevTools.BakeActionClips → SurvivorAnimationBuilder.WriteActionClips), 이후엔 Animation 창에서 손으로 다듬는 에셋.
    // 묶음(뛰어들기 / 파쿠르 / 다운)마다 다 있으면 클립, 하나라도 비면 그 묶음은 SurvivorModel 의 절차 자세
    [Serializable]
    public class SurvivorActionClips
    {
        [Header("뛰어들기")]
        [Tooltip("뛰어든 공중 자세 (슈퍼맨) — 8방향(airDirs)이 없을 때")]
        public AnimationClip air;
        [Tooltip("뛰어든 공중 8방향: 총구가 뛰어든 방향(몸)에서 돌아간 각도 0 = 앞으로 뛰어듦(배), 90 = 옆(모로), 180 = 뒤로 뛰어듦(등), 시계 방향 45°씩. 엎드림처럼 이웃한 두 클립을 섞는다")]
        public AnimationClip[] airDirs = new AnimationClip[SurvivorAnimSet.Dirs];
        [Tooltip("엎드림 조준 8방향: 0 = 다리 반대쪽(머리 방향), 시계 방향 45°씩 (0·45·90·135·180·-135·-90·-45). 이웃한 두 클립을 조준 각도로 섞는다")]
        public AnimationClip[] prone = new AnimationClip[SurvivorAnimSet.Dirs];
        [Tooltip("일어서기 (진행도로 시각)")]
        public AnimationClip getUp;
        [Header("파쿠르 (손 짚는 위치는 클립 위에 IK)")]
        [Tooltip("뛰어넘기 (진행도로 시각)")]
        public AnimationClip vault;
        [Tooltip("올라서기 (진행도로 시각)")]
        public AnimationClip mantle;
        [Tooltip("슬라이딩 (고정 자세)")]
        public AnimationClip slide;
        [Header("다운 계열 (고정 자세)")]
        [Tooltip("다운: 주저앉아 뒤로 기대 권총")]
        public AnimationClip down;
        [Tooltip("사망: 옆으로 누움")]
        public AnimationClip dead;
        [Tooltip("헌터에게 깔림: 등을 대고 얼굴을 막음 (손은 IK)")]
        public AnimationClip pinned;

        public bool HasDive
        {
            get
            {
                if ((air == null && !HasAirDirs) || getUp == null || prone == null || prone.Length != SurvivorAnimSet.Dirs) return false;
                foreach (AnimationClip c in prone) if (c == null) return false;
                return true;
            }
        }

        public bool HasAirDirs
        {
            get
            {
                if (airDirs == null || airDirs.Length != SurvivorAnimSet.Dirs) return false;
                foreach (AnimationClip c in airDirs) if (c == null) return false;
                return true;
            }
        }

        // 공중 d 번 방향 클립 (8방향이 없으면 한 장을 모든 방향에)
        public AnimationClip AirDir(int d) => HasAirDirs ? airDirs[d] : air;
        public bool HasParkour => vault != null && mantle != null && slide != null;
        public bool HasDown => down != null && dead != null && pinned != null;
    }

    [CreateAssetMenu(menuName = "L4DLike/Survivor Anim Set", fileName = "SurvivorAnimSet")]
    public class SurvivorAnimSet : ScriptableObject
    {
        [Serializable]
        public class Loco
        {
            public AnimationClip clip;
            [Tooltip("이 클립이 미끄러짐 없이 보이는 이동 속도 (기준 마네킹, m/s). 런타임은 모델마다 다시 잰다")]
            public float speed;
            [Tooltip("왼발이 가장 앞에 오는 정규화 시각 (모든 걸음 클립의 위상을 맞춘다)")]
            public float phaseOffset;
            [Tooltip("클립 한 바퀴 안의 걸음 주기 수 (왼발 → 다시 왼발). 모션캡처를 여러 주기로 잘라 루프하면 2 이상")]
            public int cycles = 1;
            public float Length => clip != null ? clip.length : 1f;
            public int Cycles => Mathf.Max(1, cycles);
        }

        // 차분한 걸음 보정 값 (SurvivorModel). 세트마다 원본의 체공·출렁임이 달라 따로 맞춘다
        [Serializable]
        public class Gait
        {
            [Tooltip("달리기 속도에서 걷기 클립을 섞는 정도 (체공·바운스가 줄어든다)")]
            [Range(0f, 1f)] public float grounded = 1f;
            [Tooltip("이동 중 골반이 평균보다 위로 튀는 흔들림을 남기는 비율")]
            [Range(0f, 1f)] public float hipBobKeep = 0.2f;
            [Tooltip("이동 중 골반이 디딜 때 아래로 꺼지는 흔들림을 남기는 비율")]
            [Range(0f, 1f)] public float hipDipKeep = 0.5f;
            [Tooltip("이동 중 골반을 낮추는 양 (m)")]
            public float movingCrouch = 0.08f;
            [Tooltip("스윙하는 발이 4cm 위로 드는 높이를 남기는 비율")]
            [Range(0f, 1f)] public float footLiftKeep = 0.35f;
            [Tooltip("척추·목·머리의 출렁임을 걸러내는 비율")]
            [Range(0f, 1f)] public float upperBodyCalm = 0.8f;
            [Tooltip("이동 중 총(조준 피벗) 높이의 출렁임을 걸러내는 비율")]
            [Range(0f, 1f)] public float gunSteady = 0.75f;
        }

        // 8방향 순서: 0 = 앞, 시계 방향 45°씩 (앞·앞오른·오른·뒤오른·뒤·뒤왼·왼·앞왼)
        public const int Dirs = 8;

        [Tooltip("비교 화면/토스트에 보이는 이름")]
        public string displayName;
        [TextArea(2, 4)] public string credit;
        public Loco idle = new Loco(), walk = new Loco(), jog = new Loco(), sprint = new Loco();
        public Loco crouchIdle = new Loco(), crouchWalk = new Loco();
        [Tooltip("8방향 걷기/달리기 (0 = 앞 = walk/jog, 시계 방향 45°씩). 비면 앞 클립 + 다리 비틀기·거꾸로 재생")]
        public Loco[] walkDirs = new Loco[0], jogDirs = new Loco[0];
        public AnimationClip jumpLoop, jumpLand;
        [Tooltip("기준 마네킹의 다리 길이 (엉덩이~발목, m)")]
        public float referenceLegLength = 0.9f;
        [Tooltip("켜면 이 세트의 차분한 걸음 값, 끄면 SurvivorModel 컴포넌트 값")]
        public bool overrideGait;
        public Gait gait = new Gait();

        public bool IsValid => idle.clip != null && walk.clip != null && jog.clip != null && sprint.clip != null &&
                               crouchIdle.clip != null && crouchWalk.clip != null && jumpLoop != null;

        public bool Directional => Full(walkDirs) && Full(jogDirs);

        static bool Full(Loco[] d)
        {
            if (d == null || d.Length != Dirs) return false;
            foreach (Loco l in d) if (l == null || l.clip == null) return false;
            return true;
        }

        public string Label => string.IsNullOrEmpty(displayName) ? name : displayName;

        // ---- 지금 쓰는 세트 (개발 비교용 덮어쓰기) ----
        static SurvivorAnimSet _override;
        public static int Version { get; private set; }

        public static SurvivorAnimSet Active =>
            _override != null && _override.IsValid ? _override : GameDatabase.I != null ? GameDatabase.I.survivorAnims : null;

        // null = 기본 세트로. SurvivorModel 이 Version 변화를 보고 클립 그래프를 다시 만든다
        public static void SetOverride(SurvivorAnimSet set)
        {
            _override = set;
            Version++;
        }

        // 비교 후보 중 다음 세트 (기본 세트 포함, 순환)
        // 클립 에셋을 고쳤을 때 (애니메이션 편집기 저장) 모든 생존자가 클립 그래프를 다시 만들게
        public static void Refresh() => Version++;

        public static SurvivorAnimSet Cycle(int dir)
        {
            GameDatabase db = GameDatabase.I;
            if (db == null || db.survivorAnimCandidates == null || db.survivorAnimCandidates.Length == 0) return Active;
            SurvivorAnimSet[] list = db.survivorAnimCandidates;
            int i = Array.IndexOf(list, Active);
            for (int k = 0; k < list.Length; k++)
            {
                i = (i + dir + list.Length) % list.Length;
                if (list[i] != null && list[i].IsValid) break;
            }
            SetOverride(list[i]);
            return list[i];
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _override = null;
    }
}
