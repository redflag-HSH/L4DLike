using UnityEngine;

namespace L4D
{
    // 탄피 종류 (WeaponData.casing, GameDatabase.casingMeshes 의 번호)
    public enum CasingType : byte { None, Pistol, Rifle, Shell }

    // 탄피 배출 (각 피어 로컬, 첫 사용 시 [Casings] 생성 — 씬이 바뀌면 다시).
    //   종류마다 메시 파티클 시스템 하나(CasingSystem): 배출구에서 옆·위·뒤로 튀어 월드 콜라이더에 튕기고 구르다 멈춘다, 튕길 때 소리.
    //   WeaponModel.Eject 가 부른다 — 사격 연출과 같은 경로(소유자 사격 · 원격 ShotRpc · 인간형 적)라 모든 피어에서 같은 순간에 나온다 (위치·튕김은 각자 무작위)
    public static class Casings
    {
        static CasingSystem[] _systems;
        static GameObject _host;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _systems = null;
            _host = null;
        }

        // model = 총 모델 (배출 지연 동안 움직이면 그 순간 자리에서), localPos/localRot = 총 로컬 배출구 (+x = 나가는 쪽)
        public static void Eject(CasingType type, Transform model, Vector3 localPos, Quaternion localRot, Vector3 inherit, float delay, float scale)
        {
            if (type == CasingType.None || model == null) return;
            CasingSystem s = SystemFor(type);
            if (s != null) s.Eject(model, localPos, localRot, inherit, delay, scale);
        }

        // 지금 살아 있는 탄피 수 (DevTools)
        public static string Describe()
        {
            if (_host == null || _systems == null) return "casings: none yet";
            var sb = new System.Text.StringBuilder("casings:");
            for (int i = 1; i < _systems.Length; i++)
                if (_systems[i] != null) sb.Append($" {(CasingType)i}={_systems[i].Count}/{_systems[i].Max}");
            return sb.ToString();
        }

        static CasingSystem SystemFor(CasingType type)
        {
            if (_host == null)
            {
                GameDatabase db = GameDatabase.I;
                if (db == null || db.casingMeshes == null || db.casingMeshes.Length < 4) return null;
                _host = new GameObject("[Casings]");
                _systems = new CasingSystem[4];
                SoundBank bank = Sfx.Bank;
                for (int i = 1; i < 4; i++)
                {
                    Mesh mesh = db.casingMeshes[i];
                    Material mat = db.casingMaterials != null && i < db.casingMaterials.Length ? db.casingMaterials[i] : null;
                    if (mesh == null || mat == null) continue;
                    var go = new GameObject(((CasingType)i).ToString());
                    go.transform.SetParent(_host.transform, false);
                    _systems[i] = go.AddComponent<CasingSystem>();
                    Vector2 size = db.casingSizes != null && i < db.casingSizes.Length ? db.casingSizes[i] : new Vector2(0.02f, 0.01f);
                    SoundDef sound = bank != null ? (i == (int)CasingType.Shell ? bank.casingShell : bank.casingBrass) : null;
                    _systems[i].Init(mesh, mat, size.x, size.y, (CasingType)i, sound);
                }
            }
            int k = (int)type;
            return _systems != null && k < _systems.Length ? _systems[k] : null;
        }
    }
}
