using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 크레센도 장애물: 버튼(PanicTrigger)을 누르면 패닉 이벤트가 시작되고, openDelay 동안 openOffset 만큼 천천히 움직인다
    // (셔터는 위로, 잔해 트럭은 옆으로 끌려감). 닫혀 있는 동안 NavMeshObstacle(carving)이 길을 막는다.
    // 네트워크: 서버가 열기 시작한 시각만 복제하고, 진행도/위치/모터 소리는 각 피어가 서버 시각으로 계산한다.
    public class CrescendoGate : NetBehaviour
    {
        public Transform shutter;
        [Tooltip("완전히 열렸을 때의 로컬 이동량")]
        public Vector3 openOffset = new Vector3(0f, 3.4f, 0f);
        public float openDelay = 40f;
        [Tooltip("{0} = 남은 초")]
        public string holdMessage = "셔터가 열릴 때까지 버텨라! ({0}초)";
        public string openedMessage = "셔터가 열렸다! 이동하라!";

        // 열기 시작한 서버 시각 (-1 = 닫힘)
        readonly NetworkVariable<float> _openStart = new NetworkVariable<float>(-1f, Everyone, ServerWrite);

        public bool IsOpening => _openStart.Value >= 0f && !IsOpen;
        public bool IsOpen => Progress >= 1f;
        public float Progress => _openStart.Value < 0f ? 0f : Mathf.Clamp01((Net.Now - _openStart.Value) / Mathf.Max(0.01f, openDelay));

        Vector3 _closedPos;
        NavMeshObstacle _obstacle;
        int _motorSound;
        bool _finished, _announced;

        void Awake()
        {
            if (shutter == null) shutter = transform;
            _closedPos = shutter.localPosition;
            _obstacle = shutter.GetComponent<NavMeshObstacle>();
            if (_obstacle != null) _obstacle.enabled = true; // 빌더는 꺼서 저장한다 (에디터 NavMesh 검증용)
        }

        // 서버
        public void BeginOpening()
        {
            if (!Auth || _openStart.Value >= 0f) return;
            _openStart.Value = Net.Now;
            NetFx.Toast(string.Format(holdMessage, Mathf.RoundToInt(openDelay)), 4f);
        }

        void Update()
        {
            if (_openStart.Value < 0f || _finished) return;
            float p = Progress;
            shutter.localPosition = _closedPos + openOffset * p;
            // 생존자가 기어 나갈 수 있을 만큼 열리면 길이 뚫린다
            if (_obstacle != null && p > 0.6f) _obstacle.enabled = false;

            if (p < 1f)
            {
                if (_motorSound == 0) _motorSound = Sfx.Loop(Sfx.Bank.shutterMotor, shutter, 1f, false, false);
                return;
            }
            _finished = true;
            Sfx.Stop(_motorSound, 0.1f);
            _motorSound = 0;
            // 중간 참가로 이미 열린 상태를 받았으면 정지음은 생략
            if (Time.timeSinceLevelLoad > 2f) Sfx.Play(Sfx.Bank.shutterStop, shutter.position);
            if (Auth && !_announced)
            {
                _announced = true;
                NetFx.Toast(openedMessage, 3f);
            }
        }

        void OnDisable() => Sfx.Stop(_motorSound, 0f);
    }
}
