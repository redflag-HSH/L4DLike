using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 달리는 열차의 규칙 (서버): 열차에서 떨어진 생존자는 피해를 입고 열차 위로 되돌아오고, 떨어진 감염자는 죽는다.
    // 열차 맨 앞이 터널에 들어갈 때마다 어둠 속에서 호드가 몰려온다 (디렉터가 켜진 뒤에만). 배경 연출은 TrainWorld(각 피어)
    public class TrainHazard : MonoBehaviour
    {
        [Tooltip("이 높이 아래 = 열차에서 떨어졌다")]
        public float fallY = -0.8f;
        public float fallDamage = 30f;
        [Tooltip("되돌아올 자리를 찾는 기준 (열차 갑판 높이, 열차의 z 범위)")]
        public float deckY = 1.2f;
        public float zMin = 0f, zMax = 200f;
        public string fallMessage = "선로로 떨어졌다! 간신히 열차에 매달려 올라왔다";

        [Header("Tunnel")]
        public string tunnelMessage = "터널이다! 어둠 속에서 감염자가 몰려온다!";
        public int tunnelWaves = 2;

        readonly Dictionary<Survivor, float> _recent = new Dictionary<Survivor, float>();
        float _next;
        long _lastTunnel = -1;
        bool _tunnelSeen;

        void Update()
        {
            if (!Net.IsAuthority || Time.time < _next) return;
            _next = Time.time + 0.1f;

            foreach (Survivor s in Survivor.All)
            {
                if (s == null || !s.IsAlive || s.Position.y > fallY) continue;
                if (_recent.TryGetValue(s, out float until) && Time.time < until) continue; // 원격 플레이어는 순간이동이 조금 늦게 적용된다
                _recent[s] = Time.time + 1.5f;
                Recover(s);
            }

            for (int i = CommonInfected.All.Count - 1; i >= 0; i--)
            {
                CommonInfected z = CommonInfected.All[i];
                if (z != null && z.transform.position.y < fallY) Kill(z.gameObject);
            }
            for (int i = SpecialInfected.All.Count - 1; i >= 0; i--)
            {
                SpecialInfected z = SpecialInfected.All[i];
                if (z != null && z.transform.position.y < fallY) Kill(z.gameObject);
            }

            TrainWorld w = TrainWorld.I;
            if (w == null) return;
            long k = w.TunnelIndexAt(w.trainLength);
            if (!_tunnelSeen)
            {
                // 씬이 시작됐을 때 이미 터널 안이면 그 터널은 건너뛴다
                _tunnelSeen = true;
                _lastTunnel = k;
                return;
            }
            if (k < 0 || k == _lastTunnel) return;
            _lastTunnel = k;
            if (AIDirector.I == null || !AIDirector.I.IsActive) return;
            AIDirector.I.TriggerPanic(tunnelMessage, tunnelWaves);
        }

        // 떨어진 자리에서 가장 가까운 열차 위로 되돌린 뒤 피해를 준다 (쓰러져도 열차 위에서 — 팀원이 소생할 수 있게)
        void Recover(Survivor s)
        {
            Vector3 p = new Vector3(0f, deckY, Mathf.Clamp(s.Position.z, zMin, zMax));
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 10f, NavMesh.AllAreas)) p = hit.position;
            if (s.Motor != null) s.Motor.Teleport(p + Vector3.up * 0.1f);
            if (s.SurvivorHealth == null || s.IsIncapacitated) return;
            var info = new DamageInfo { amount = fallDamage, type = DamageType.Fall, point = p };
            s.SurvivorHealth.TakeDamage(info);
            NetFx.ToastTo(s, fallMessage, 3f);
        }

        static void Kill(GameObject go)
        {
            var h = go.GetComponent<Health>();
            if (h == null || !h.IsAlive)
            {
                Net.Despawn(go); // 이미 죽은 몸은 치운다 (선로에 남으면 열차와 함께 달리는 것처럼 보인다)
                return;
            }
            var info = new DamageInfo { amount = 100000f, type = DamageType.Fall, point = go.transform.position };
            h.TakeDamage(info);
        }
    }
}
