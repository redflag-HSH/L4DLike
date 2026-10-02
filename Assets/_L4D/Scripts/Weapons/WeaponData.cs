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

        [Header("Recoil (총구에 가해지고 드래그로 복귀)")]
        public float recoilPitch = 1.2f;
        public float recoilYaw = 0.5f;
        [Tooltip("카메라 자체의 작은 킥")]
        public float cameraKick = 0.25f;

        [Header("Audio (AudioFactory 가 매 빌드 덮어씀)")]
        public WeaponSounds sounds = new WeaponSounds();

        public float FireInterval => 60f / Mathf.Max(1f, roundsPerMinute);
    }

    // 무기 소리 한 벌. 재장전은 시작(탄창 빼기) → 60% 지점(탄창 끼우기) → 완료(장전 손잡이/펌프) 3단계
    [System.Serializable]
    public class WeaponSounds
    {
        public SoundDef fire;
        public SoundDef dryFire;
        public SoundDef draw;
        public SoundDef reloadStart;
        public SoundDef reloadMid;
        public SoundDef reloadEnd;
        [Tooltip("샷건: 한 발 넣을 때마다")]
        public SoundDef shellInsert;
        [Tooltip("발사 후 cycleDelay 뒤에 재생 (펌프 액션)")]
        public SoundDef cycle;
        public float cycleDelay = 0.3f;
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
