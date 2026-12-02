using UnityEngine;

namespace L4D
{
    public enum WeaponSlot { Primary = 0, Secondary = 1 }
    public enum FireMode { Semi, Auto }

    [CreateAssetMenu(menuName = "L4DLike/Weapon Data", fileName = "Weapon")]
    public class WeaponData : ScriptableObject
    {
        public string displayName = "Weapon";
        public WeaponSlot slot = WeaponSlot.Primary;
        public GameObject modelPrefab;
        [Tooltip("조준 피벗(어깨) 기준 총 모델 위치")]
        public Vector3 holdOffset = new Vector3(0f, -0.06f, 0.22f);

        [Header("Damage")]
        public float damage = 30f;
        [Min(1)] public int pellets = 1;
        public float range = 120f;
        [Tooltip("이 거리부터 피해가 줄어 range 에서 minDamageScale 이 된다")]
        public float falloffStart = 40f;
        [Range(0f, 1f)] public float minDamageScale = 0.5f;
        [Tooltip("감염자 몸을 관통하는 횟수")]
        public int penetration = 0;
        [Tooltip("맞은 좀비의 경직 세기")]
        public float stagger = 0f;

        [Header("Fire")]
        public FireMode fireMode = FireMode.Auto;
        public float roundsPerMinute = 600f;
        public int magazineSize = 30;
        public int maxReserve = 300;
        public bool infiniteReserve = false;
        public float reloadTime = 2.2f;
        [Tooltip("펌프 샷건처럼 한 발씩 장전")]
        public bool shellReload = false;
        public float shellReloadTime = 0.45f;
        public float drawTime = 0.45f;

        [Header("Spread (degrees)")]
        public float hipSpread = 2.5f;
        public float aimSpread = 0.8f;
        public float bloomPerShot = 0.35f;
        public float maxBloom = 3f;
        public float bloomRecovery = 6f;

        [Header("Drag Inertia (HD2 style)")]
        [Tooltip("총구가 크로스헤어를 따라가는 SmoothDamp 시간. 클수록 무겁다")]
        public float aimSmoothTime = 0.1f;
        [Tooltip("총구 최대 회전 속도 (도/초)")]
        public float maxAimSpeed = 900f;
        [Tooltip("제자리 흔들림 크기 (도)")]
        public float sway = 0.6f;
        [Tooltip("이동 시 조준점 보빙 배율 (WeaponHandler 의 bobPitch/bobYaw 에 곱함). 이동은 탄퍼짐 대신 보빙으로 조준을 흔든다")]
        public float moveBobScale = 1f;
        [Tooltip("총성이 좀비·인간형 적에게 들리는 거리 (m, 0 = 기본 총성 35m) — 소음기 무기는 짧게")]
        public float noiseRadius;

        [Header("Sniper Steady (저격소총 — 팔 스테미나)")]
        [Tooltip("가만히 있으면 흔들림(보빙)과 조준 관성이 없다 (조준점이 움직인 만큼 총구도 바로 — 반동은 그대로 끌려 돌아온다). 팔 스테미나가 0 이 되면 다시 생긴다")]
        public bool steadyWhenStill;
        [Tooltip("steadyWhenStill 무기: 조준(RMB) 중 팔 스테미나가 줄어드는 양 (초당, 1 = 전부)")]
        public float aimHoldStaminaDrain = 0.16f;

        [Header("Recoil (총구에 가해지고 드래그로 복귀)")]
        public float recoilPitch = 1.2f;
        public float recoilYaw = 0.5f;
        [Tooltip("카메라 자체의 작은 킥")]
        public float cameraKick = 0.25f;

        [Header("Scope (조준하면 어깨 너머 대신 조준경 1인칭 시점 — ScopeView)")]
        public bool scoped;
        [Tooltip("조준경 시야각 (도). 작을수록 배율이 높다")]
        public float scopeFov = 11f;
        [Tooltip("눈 위치 (총 모델 로컬, +Z 총구). WeaponFactory 가 모델의 Scope 부품 뒤쪽으로 계산해 넣는다")]
        public Vector3 scopeEye;
        [Tooltip("PiP 렌즈: 조준경 부품 뒤끝(렌즈 원판 자리) / 앞끝(조준경 카메라 자리), 총 모델 로컬. WeaponFactory 가 Scope 부품에서 계산")]
        public Vector3 scopeRear, scopeFront;
        [Tooltip("PiP 렌즈 반지름 (m). 0 이면 예전 방식 — 본 카메라를 scopeFov 로 줌하고 화면 전체를 조준경 텍스처로 덮음")]
        public float scopeLensRadius;

        [Header("Casing (탄피 배출 — WeaponFactory 가 총 모델 표면에서 매 빌드 계산)")]
        public CasingType casing;
        [Tooltip("배출구 (총 모델 로컬)")]
        public Vector3 ejectPos;
        [Tooltip("배출 방향 회전 (로컬 +x 가 탄피가 나가는 쪽 — 0 = 오른쪽)")]
        public Vector3 ejectEuler;
        [Tooltip("사격 후 배출까지 (펌프 액션 = 펌프를 당길 때)")]
        public float ejectDelay;
        [Tooltip("다음 탄을 장전할 때만 배출 (펌프 액션: 마지막 탄은 남는다)")]
        public bool ejectOnCycle;
        [Tooltip("탄피 크기 배율 (같은 종류의 메시를 키워 쓴다 — .45·대구경)")]
        public float casingScale = 1f;

        [Header("Melee (근접무기: 보조 슬롯, 탄약 없음, roundsPerMinute = 휘두르는 주기)")]
        public bool melee;
        [Tooltip("휘두르는 반경 (가슴 높이에서)")]
        public float meleeRange = 2f;
        [Tooltip("휘두르는 수평 각도 (도)")]
        public float meleeArc = 100f;
        [Tooltip("휘두르기 시작 → 판정까지 (초)")]
        public float meleeHitDelay = 0.16f;
        [Tooltip("한 번에 맞히는 최대 대상 수")]
        public int meleeMaxTargets = 5;

        [Header("Mounted (거치 무기 — MountedGun 이 쓰는 데이터. 탄약 대신 과열, GameDatabase.mounted)")]
        public bool mounted;
        [Tooltip("한 발마다 오르는 과열 (0~1, 1 = 과열 — 식을 때까지 못 쏨)")]
        public float heatPerShot = 0.01f;
        [Tooltip("초당 식는 양 (마지막 사격 뒤 coolDelay 가 지나면)")]
        public float coolRate = 0.3f;
        public float coolDelay = 0.4f;
        [Tooltip("과열되면 이 값까지 식어야 다시 쏜다")]
        [Range(0f, 0.9f)] public float overheatResume = 0.2f;
        [Tooltip("총열 회전 (미니건): 이 시간 동안 돌아야 쏘기 시작한다 (0 = 바로)")]
        public float spinUpTime;
        [Tooltip(">0 = 유탄 발사 (히트스캔 대신 ThrowableType.Grenade40 투사체를 이 속도로, m/s)")]
        public float launchSpeed;
        [Tooltip("연사 소리를 한 발씩이 아니라 루프로 (미니건 — sounds.fireLoop)")]
        public bool loopFireSound;
        [Tooltip("트레이서를 그리는 간격 (n 발마다 한 번)")]
        [Min(1)] public int tracerEvery = 1;

        [Header("Audio (AudioFactory 가 매 빌드 덮어씀)")]
        public WeaponSounds sounds = new WeaponSounds();

        [Header("Arms (SurvivorAnimationBuilder: 클립 연결 + 손 자세 굽기)")]
        public WeaponArmPose arms = new WeaponArmPose();

        public float FireInterval => 60f / Mathf.Max(1f, roundsPerMinute);
        // 휘두르는 모션 길이 (다음 휘두르기보다 짧게)
        public float SwingDuration => Mathf.Min(FireInterval * 0.9f, meleeHitDelay * 3.2f);
    }

    // 무기 소리 한 벌. 재장전은 시작(탄창 빼기) → 60% 지점(탄창 끼우기) → 완료(장전 손잡이/펌프) 3단계
    [System.Serializable]
    public class WeaponSounds
    {
        public SoundDef fire;
        [Tooltip("먼 총성 층 (둔탁한 퍽 + 긴 메아리): 멀리서 들리는 소리 — 가까이에서는 페이드 인으로 0, 음속만큼 늦게 (Sfx.PlayGunshot)")]
        public SoundDef fireFar;
        public SoundDef dryFire;
        public SoundDef draw;
        public SoundDef reloadStart;
        public SoundDef reloadMid;
        public SoundDef reloadEnd;
        [Tooltip("장전 손잡이·슬라이드를 당기기 시작할 때 (WeaponArmPose.charge.y — 장전 손잡이가 있는 총만, 놓는 소리는 reloadEnd)")]
        public SoundDef chargePull;
        [Tooltip("샷건: 한 발 넣을 때마다")]
        public SoundDef shellInsert;
        [Tooltip("발사 후 cycleDelay 뒤에 재생 (펌프 액션)")]
        public SoundDef cycle;
        public float cycleDelay = 0.3f;
        [Header("거치 무기")]
        [Tooltip("연사 루프 (미니건 — WeaponData.loopFireSound)")]
        public SoundDef fireLoop;
        public SoundDef spinUp;
        public SoundDef spinDown;
        [Tooltip("과열됐을 때 (증기 쉭)")]
        public SoundDef overheat;
        [Tooltip("붙잡을 때 / 놓을 때 (철컥)")]
        public SoundDef mount;
    }

    // 무기 1정의 런타임 탄약 상태
    public class WeaponInstance
    {
        public readonly WeaponData data;
        public int magazine;
        public int reserve;

        public WeaponInstance(WeaponData data)
        {
            this.data = data;
            magazine = data.magazineSize;
            reserve = data.maxReserve;
        }

        public bool HasReserve => data.infiniteReserve || reserve > 0;
        public bool CanReload => magazine < data.magazineSize && HasReserve;

        public void Refill()
        {
            magazine = data.magazineSize;
            reserve = data.maxReserve;
        }
    }
}
