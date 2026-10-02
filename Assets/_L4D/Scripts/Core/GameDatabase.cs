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

        [Header("Audio")]
        public SoundBank sounds;
    }
}
