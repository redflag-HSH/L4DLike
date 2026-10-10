using UnityEngine;

namespace L4D
{
    // 박스 영역 안의 생존자를 폴링으로 추적 (CharacterController 트리거 이벤트에 의존하지 않음)
    // 네트워크: 판정은 서버에서만 (게임 진행을 바꾸므로). 안내 메시지(HintZone)처럼 각자 화면에만 영향을 주는 영역은 LocalOnly.
    [RequireComponent(typeof(BoxCollider))]
    public abstract class SurvivorZone : NetBehaviour
    {
        // 감염자 스폰 금지 영역 (세이프룸). SpawnFinder 가 검사한다
        public static readonly System.Collections.Generic.List<SurvivorZone> SpawnBlockers = new System.Collections.Generic.List<SurvivorZone>();

        BoxCollider _box;
        float _nextCheck;

        protected virtual bool BlocksSpawns => false;
        public bool IsSpawnBlocker => BlocksSpawns;
        // true = 모든 피어가 각자 판정 (자기 화면 전용 효과)
        protected virtual bool LocalOnly => false;

        protected virtual void Awake()
        {
            _box = GetComponent<BoxCollider>();
            _box.isTrigger = true;
        }

        void OnEnable()
        {
            if (BlocksSpawns) SpawnBlockers.Add(this);
        }

        void OnDisable() => SpawnBlockers.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => SpawnBlockers.Clear();

        public bool Contains(Survivor s) => ContainsPoint(s.Position + Vector3.up * 0.5f);

        // margin: 박스를 사방으로 넓혀 검사 (m)
        public bool ContainsPoint(Vector3 point, float margin = 0f)
        {
            if (_box == null) _box = GetComponent<BoxCollider>();
            Vector3 local = transform.InverseTransformPoint(point) - _box.center;
            Vector3 half = _box.size * 0.5f + Vector3.one * margin;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        public bool AnyInside()
        {
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && Contains(s)) return true;
            return false;
        }

        // 살아있는 생존자가 전원 안에 있는가 (다운된 생존자도 안에 있어야 함)
        public bool AllAliveInside()
        {
            int alive = 0;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                alive++;
                if (!Contains(s)) return false;
            }
            return alive > 0;
        }

        protected virtual void Update()
        {
            if (!LocalOnly && !Auth) return;
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.25f;
            Check();
        }

        protected abstract void Check();
    }
}
