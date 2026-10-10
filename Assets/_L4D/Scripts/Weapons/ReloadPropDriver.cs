using UnityEngine;

namespace L4D
{
    // 장전 소품 표시 (각 피어 로컬, 손 IK 가 끝난 뒤 매 프레임): 무기 팔 자세(WeaponArmPose.reloadProps)의 구간마다 소품을 손바닥 기준 자리에 띄우고,
    // 떨어뜨리는 구간이 끝나면 물리 사본을 놓고(빈 탄창), 그동안 총의 탄창 부품(WeaponModel.magazine)을 숨긴다.
    // SurvivorModel · HumanNpcModel · AnimEditRig(미리보기, 떨어뜨리기 없음)가 같이 쓴다
    public sealed class ReloadPropDriver
    {
        const float DropLifetime = 8f;

        readonly Transform _parent;
        WeaponArmPose _pose;
        ReloadProp[] _propSet; // 지금 쓰는 소품 목록 (기본 ↔ 전술 재장전이 바뀌면 다시 만든다)
        GameObject[] _inst = new GameObject[0];
        GameObject[] _source = new GameObject[0];
        MagazineRounds[] _rounds = new MagazineRounds[0];
        int[] _held = new int[0];        // 지금 들고 있는 구간 번호 (-1 = 없음)
        WeaponModel _gun;
        bool _gunMagHidden;

        public ReloadPropDriver(Transform parent) { _parent = parent; }

        public int ActiveCount
        {
            get
            {
                int n = 0;
                foreach (GameObject g in _inst) if (g != null && g.activeSelf) n++;
                return n;
            }
        }

        // progress < 0 = 재장전 아님. hands/middle/index/little = [왼, 오른] 손 뼈, allowDrop = 실제 재장전(미리보기는 false)
        // rounds = 지금 탄창의 탄 수 (-1 = 모름/가득): 끼운 탄창·뺀 탄창 소품의 탄 표시(MagazineRounds), 새 탄창은 가득. capacity = 장탄수 (가득의 기준)
        // tac = 전술 재장전 (WeaponArmPose.tactical 의 소품·숨김 구간·손잡이 시점, 없으면 기본)
        public void Update(WeaponArmPose pose, WeaponModel gun, float progress, Transform[] hand, Transform[] middle, Transform[] index, Transform[] little,
                           float palmLength, bool allowDrop, int rounds = -1, int capacity = -1, bool tac = false)
        {
            if (gun != _gun) { ShowGunMag(true); _gun = gun; }
            if (gun != null && gun.reloadRig != null) gun.reloadRig.Apply(pose != null ? pose.Charge(tac) : new Vector4(-1f, 0f, 0f, 0f), progress);
            Vector2 hideMag = pose != null ? pose.HideMagazine(tac) : new Vector2(-1f, -1f);
            // 끼운 탄창: 새 탄창을 끼운 뒤(숨김 구간 끝)부터는 가득
            if (gun != null && gun.rounds != null)
                gun.rounds.Set(progress >= 0f && hideMag.x >= 0f && progress >= hideMag.y ? -1 : rounds, capacity);
            ReloadProp[] props = pose != null ? pose.Props(tac) : null;
            if (pose != _pose || props != _propSet) { Clear(); _pose = pose; _propSet = props; }
            int n = props != null ? props.Length : 0;
            if (_inst.Length != n) Resize(n);
            for (int i = 0; i < n; i++)
            {
                ReloadProp p = props[i];
                int w = progress >= 0f && p != null && p.prefab != null ? WindowAt(p, progress) : -1;
                // 구간이 끝남 → 떨어뜨리기
                if (_held[i] >= 0 && w != _held[i] && allowDrop && p != null && p.dropWindow == _held[i] && _inst[i] != null && _inst[i].activeSelf)
                    Drop(_inst[i]);
                _held[i] = w;
                if (w < 0)
                {
                    if (_inst[i] != null && _inst[i].activeSelf) _inst[i].SetActive(false);
                    continue;
                }
                if (_inst[i] == null || _source[i] != p.prefab) Spawn(i, p.prefab);
                // 탄창 소품의 탄: 뺀 탄창(spent, 또는 구간이 둘 이상일 때 첫 구간) = 지금 남은 탄, 새 탄창 = 가득
                if (_rounds[i] != null) _rounds[i].Set(p.spent || (w == 0 && p.windows.Length > 1) ? rounds : -1, capacity);
                int s = Mathf.Clamp(p.hand, 0, 1);
                if (hand == null || hand[s] == null || middle[s] == null) continue;
                Vector3 f = HumanoidIK.FingerDir(hand[s], middle[s]);
                Vector3 nrm = HumanoidIK.PalmNormal(s == 0, hand[s], middle[s], index[s], little[s]);
                Vector3 pc = HumanoidIK.PalmCenter(hand[s], f, nrm, palmLength);
                Quaternion r = Quaternion.LookRotation(f, nrm);
                _inst[i].transform.SetPositionAndRotation(pc + r * p.position, r * Quaternion.Euler(p.rotation));
                if (!_inst[i].activeSelf) _inst[i].SetActive(true);
            }
            // 총의 탄창: 빠져 있는 구간 동안 숨김
            bool hide = progress >= 0f && hideMag.x >= 0f && progress >= hideMag.x && progress < hideMag.y;
            ShowGunMag(!hide);
        }

        static int WindowAt(ReloadProp p, float t)
        {
            if (p.windows == null) return -1;
            for (int w = 0; w < p.windows.Length; w++)
                if (t >= p.windows[w].x && t < p.windows[w].y) return w;
            return -1;
        }

        // 매 프레임 실제 상태와 비교한다 (총 Animator 가 탄창 오브젝트를 다시 켤 수 있음)
        void ShowGunMag(bool show)
        {
            if (_gun == null || _gun.magazine == null) return;
            _gunMagHidden = !show;
            if (_gun.magazine.activeSelf != show) _gun.magazine.SetActive(show);
        }

        void Resize(int n)
        {
            Clear();
            _inst = new GameObject[n];
            _source = new GameObject[n];
            _rounds = new MagazineRounds[n];
            _held = new int[n];
            for (int i = 0; i < n; i++) _held[i] = -1;
        }

        void Spawn(int i, GameObject prefab)
        {
            if (_inst[i] != null) Kill(_inst[i]);
            GameObject g = Object.Instantiate(prefab, _parent);
            g.name = "ReloadProp_" + prefab.name;
            g.hideFlags = HideFlags.DontSave;
            foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) Kill(c);
            foreach (Rigidbody rb in g.GetComponentsInChildren<Rigidbody>(true)) Kill(rb);
            foreach (Transform t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layers.Debris;
            _inst[i] = g;
            _source[i] = prefab;
            _rounds[i] = g.GetComponentInChildren<MagazineRounds>(true);
        }

        // 손에서 놓은 사본: 물리로 떨어지고 몇 초 뒤 사라진다 (시체 레이어 — 캐릭터와 부딪히지 않음)
        static void Drop(GameObject held)
        {
            if (!Application.isPlaying) return;
            GameObject g = Object.Instantiate(held, held.transform.position, held.transform.rotation);
            g.name = "DroppedProp";
            g.hideFlags = HideFlags.None;
            Bounds b = new Bounds(g.transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in g.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            var box = g.AddComponent<BoxCollider>();
            box.center = g.transform.InverseTransformPoint(b.center);
            Vector3 ls = g.transform.lossyScale;
            box.size = new Vector3(b.size.x / Mathf.Max(1e-4f, ls.x), b.size.y / Mathf.Max(1e-4f, ls.y), b.size.z / Mathf.Max(1e-4f, ls.z));
            var rb = g.AddComponent<Rigidbody>();
            rb.mass = 0.3f;
            rb.linearVelocity = Vector3.down * 0.5f;
            rb.angularVelocity = Random.insideUnitSphere * 4f;
            Object.Destroy(g, DropLifetime);
        }

        public void Clear()
        {
            ShowGunMag(true);
            foreach (GameObject g in _inst) if (g != null) Kill(g);
            _inst = new GameObject[0];
            _source = new GameObject[0];
            _rounds = new MagazineRounds[0];
            _held = new int[0];
        }

        static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }
    }
}
