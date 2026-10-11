using UnityEngine;

namespace L4D
{
    // Resources/L4DDatabase.asset : 런타임에 코드로 찾는 공용 에셋 레퍼런스 (빌더가 채움)
    [CreateAssetMenu(menuName = "L4DLike/Game Database", fileName = "L4DDatabase")]
    public class GameDatabase : ScriptableObject
    {
        const string ResourcePath = "L4DDatabase";
        static GameDatabase _instance;

        public static GameDatabase I
        {
            get
            {
                if (_instance == null) _instance = Resources.Load<GameDatabase>(ResourcePath);
                return _instance;
            }
        }

        [Header("UI Fonts (Freesentation)")]
        public Font uiFont;      // Regular
        public Font uiFontBold;  // ExtraBold: 숫자/강조
        public Font uiFontTitle; // SemiBold: 제목/알림

        [Header("FX")]
        public Material particleMaterial;
        public Material tracerMaterial;
        [Tooltip("탄피 메시 (CasingType 번호: 1 권총 · 2 소총 · 3 산탄) — 길이 1 로 맞춘 메시, CasingFactory")]
        public Mesh[] casingMeshes = new Mesh[4];
        public Material[] casingMaterials = new Material[4];
        [Tooltip("탄피 실제 크기 (x = 길이, y = 지름, m)")]
        public Vector2[] casingSizes = new Vector2[4];

        [Header("Weapons")]
        public WeaponData pistol;
        public WeaponData smg;
        public WeaponData pumpShotgun;
        public WeaponData assaultRifle;
        public WeaponData huntingRifle;
        [Tooltip("벡터 (KRISS Vector .45, 소음기 기관단총 — 2026-10-11 추가된 새 무기)")]
        public WeaponData vector;
        [Tooltip("근접무기 (보조 슬롯, 권총 대신)")]
        public WeaponData fireAxe;
        public WeaponData baseballBat;
        public WeaponData machete;
        [Tooltip("조준경 PiP 렌즈 (ScopeView): 조준경 카메라 렌더 텍스처를 보여 주는 원판 (Unlit, 양면) / 십자선·렌즈 그늘 (Unlit 반투명, 양면)")]
        public Material scopeLensMaterial;
        public Material scopeReticleMaterial;

        [Header("Infected")]
        public GameObject commonInfected;
        [Tooltip("카메라를 가리는 캐릭터용 디더 반투명 셰이더 그래프 (OcclusionFader)")]
        public Shader occlusionFadeShader;
        [Tooltip("상호작용 대상 하이라이트: 외곽선 / 림 글로우 셰이더 그래프 (InteractHighlight)")]
        public Shader highlightOutlineShader;
        public Shader highlightRimShader;
        public GameObject hunter;
        public GameObject boomer;
        public GameObject smoker;
        public GameObject tank;

        [Header("Network")]
        [Tooltip("NetworkManager + UnityTransport + NetSession 프리팹 (NetBootstrap 이 생성)")]
        public GameObject networkManager;
        [Tooltip("생존자 4명 공용 프리팹 (슬롯 번호로 이름/색/목소리를 입힌다)")]
        public GameObject survivor;
        public GameObject tankRock;
        [Tooltip("슬롯별 생존자 표현 모델 (휴머노이드, SurvivorModel 이 입힘). 비어 있으면 프리미티브 몸")]
        public GameObject[] survivorModels = new GameObject[4];
        [Tooltip("생존자 이동 클립 세트 (비면 절차 애니)")]
        public SurvivorAnimSet survivorAnims;
        [Tooltip("비교용 이동 클립 세트 후보 (개발 중 F8 / DevTools.AnimSet 로 순환, 기본 세트 포함)")]
        public SurvivorAnimSet[] survivorAnimCandidates;
        [Tooltip("동작 클립: 뛰어들기·엎드림·일어서기 / 파쿠르 / 다운·사망·제압 (모든 세트 공용, 묶음이 비면 절차 자세)")]
        [UnityEngine.Serialization.FormerlySerializedAs("diveClips")]
        public SurvivorActionClips actionClips = new SurvivorActionClips();
        [Tooltip("떨군 무기 (줍기)")]
        public GameObject droppedWeapon;
        [Header("Humans")]
        [Tooltip("인간형 적 프리팹 (HumanFactory) — 적대(약탈자) / 중립(떠돌이 생존자), 남·여")]
        public GameObject[] humanHostile = new GameObject[0];
        public GameObject[] humanNeutral = new GameObject[0];
        [Tooltip("NetworkManager 에 등록할 네트워크 프리팹 전체")]
        public GameObject[] networkPrefabs;

        [Header("Gear (인벤토리: 방탄복·가방·벨트)")]
        [Tooltip("장비 전체 — 네트워크 번호 = 이 배열 순서 (GearFactory 가 채움)")]
        public GearData[] gear = new GearData[0];
        [Tooltip("장비 줍기 모형의 바탕 머티리얼 (URP Lit, 색은 장비마다 복사본)")]
        public Material gearMaterial;

        [Header("Audio")]
        public SoundBank sounds;

        [Header("Scenes")]
        public string menuScene = "L4D_Menu";
        public string firstChapterScene = "L4D_Chapter1";

        // 네트워크로 무기를 주고받을 때 쓰는 번호 순서 (모든 피어 동일)
        public WeaponData[] Weapons => new[] { pistol, smg, pumpShotgun, assaultRifle, huntingRifle, fireAxe, baseballBat, machete, vector };

        public int IndexOf(WeaponData data)
        {
            if (data == null) return -1;
            if (data == pistol) return 0;
            if (data == smg) return 1;
            if (data == pumpShotgun) return 2;
            if (data == assaultRifle) return 3;
            if (data == huntingRifle) return 4;
            if (data == fireAxe) return 5;
            if (data == baseballBat) return 6;
            if (data == machete) return 7;
            if (data == vector) return 8;
            return -1;
        }

        public WeaponData WeaponAt(int index) => index switch
        {
            0 => pistol, 1 => smg, 2 => pumpShotgun, 3 => assaultRifle, 4 => huntingRifle, 5 => fireAxe, 6 => baseballBat, 7 => machete, 8 => vector, _ => null,
        };

        public int IndexOf(GearData g) => g == null || gear == null ? -1 : System.Array.IndexOf(gear, g);
        public GearData GearAt(int index) => gear != null && index >= 0 && index < gear.Length ? gear[index] : null;

        // 에셋 이름 또는 표시 이름 일부로 찾기 (DevTools·빌더)
        public GearData FindGear(string key)
        {
            if (gear == null || string.IsNullOrEmpty(key)) return null;
            foreach (GearData g in gear)
                if (g != null && string.Equals(g.name, key, System.StringComparison.OrdinalIgnoreCase)) return g;
            foreach (GearData g in gear)
                if (g != null && (g.name.IndexOf(key, System.StringComparison.OrdinalIgnoreCase) >= 0 || g.displayName.Contains(key))) return g;
            return null;
        }
    }
}
