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

        [Header("Weapons")]
        public WeaponData pistol;
        public WeaponData smg;
        public WeaponData pumpShotgun;
        public WeaponData assaultRifle;
        public WeaponData huntingRifle;

        [Header("Infected")]
        public GameObject commonInfected;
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
        [Tooltip("떨군 무기 (줍기)")]
        public GameObject droppedWeapon;
        [Tooltip("NetworkManager 에 등록할 네트워크 프리팹 전체")]
        public GameObject[] networkPrefabs;

        [Header("Audio")]
        public SoundBank sounds;

        [Header("Scenes")]
        public string menuScene = "L4D_Menu";
        public string firstChapterScene = "L4D_Chapter1";

        // 네트워크로 무기를 주고받을 때 쓰는 번호 순서 (모든 피어 동일)
        public WeaponData[] Weapons => new[] { pistol, smg, pumpShotgun, assaultRifle, huntingRifle };

        public int IndexOf(WeaponData data)
        {
            if (data == null) return -1;
            if (data == pistol) return 0;
            if (data == smg) return 1;
            if (data == pumpShotgun) return 2;
            if (data == assaultRifle) return 3;
            if (data == huntingRifle) return 4;
            return -1;
        }

        public WeaponData WeaponAt(int index) => index switch
        {
            0 => pistol, 1 => smg, 2 => pumpShotgun, 3 => assaultRifle, 4 => huntingRifle, _ => null,
        };
    }
}
