using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 생존자 레지스트리. 좀비/디렉터/봇이 타깃과 팀원을 찾을 때 쓴다.
    public class Survivor : MonoBehaviour, IShoveable
    {
        public static readonly List<Survivor> All = new List<Survivor>();

        public bool isPlayer;
        public string displayName = "생존자";
        public Color color = Color.white;

        public SurvivorMotor Motor { get; private set; }
        public WeaponHandler Weapons { get; private set; }
        public IDamageable Health { get; private set; }
        public SurvivorHealth SurvivorHealth { get; private set; }
        public SurvivorItems Items { get; private set; }

        public bool IsAlive => Health == null || Health.IsAlive;
        public bool IsIncapacitated => SurvivorHealth != null && SurvivorHealth.IsIncapacitated;
        public bool IsPinned => SurvivorHealth != null && SurvivorHealth.IsPinned;

        // 스모커 혀에 끌려가는 팀원은 밀쳐서 풀어줄 수 있다 (헌터는 헌터를 밀쳐야 함)
        public void Shove(Vector3 direction, GameObject by)
        {
            if (SurvivorHealth != null && SurvivorHealth.PinnedBy is Smoker smoker) smoker.ReleasePin();
        }

        public Vector3 Position => transform.position;
        public Vector3 ChestPosition => transform.position + Vector3.up * 1.2f;
        public Vector3 HeadPosition => transform.position + Vector3.up * 1.65f;

        void Awake()
        {
            Motor = GetComponent<SurvivorMotor>();
            Weapons = GetComponent<WeaponHandler>();
            Health = GetComponent<IDamageable>();
            SurvivorHealth = GetComponent<SurvivorHealth>();
            Items = GetComponent<SurvivorItems>();
        }

        public static Survivor Player
        {
            get
            {
                foreach (Survivor s in All)
                    if (s.isPlayer) return s;
                return null;
            }
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        public static Survivor NearestBiled(Vector3 from, float maxDistance)
        {
            Survivor best = null;
            float bestSqr = maxDistance * maxDistance;
            foreach (Survivor s in All)
            {
                if (!s.IsAlive || s.SurvivorHealth == null || !s.SurvivorHealth.IsBiled) continue;
                float d = (s.Position - from).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = s;
                }
            }
            return best;
        }

        public static Survivor Nearest(Vector3 from, float maxDistance = float.MaxValue)
        {
            Survivor best = null;
            float bestSqr = maxDistance * maxDistance;
            foreach (Survivor s in All)
            {
                if (!s.IsAlive) continue;
                float d = (s.Position - from).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = s;
                }
            }
            return best;
        }
    }
}
