using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 크레센도 장애물: 버튼(PanicTrigger)을 누르면 패닉 이벤트가 시작되고, openDelay 동안 openOffset 만큼 천천히 움직인다
    // (셔터는 위로, 잔해 트럭은 옆으로 끌려감). 닫혀 있는 동안 NavMeshObstacle(carving)이 길을 막는다.
    public class CrescendoGate : MonoBehaviour
    {
        public Transform shutter;
        [Tooltip("완전히 열렸을 때의 로컬 이동량")]
        public Vector3 openOffset = new Vector3(0f, 3.4f, 0f);
        public float openDelay = 40f;
        [Tooltip("{0} = 남은 초")]
        public string holdMessage = "셔터가 열릴 때까지 버텨라! ({0}초)";
        public string openedMessage = "셔터가 열렸다! 이동하라!";

        public bool IsOpening { get; private set; }
        public bool IsOpen { get; private set; }
        public float Progress => _progress;

        Vector3 _closedPos;
        float _progress;
        NavMeshObstacle _obstacle;
        int _motorSound;

        void Awake()
        {
            if (shutter == null) shutter = transform;
            _closedPos = shutter.localPosition;
            _obstacle = shutter.GetComponent<NavMeshObstacle>();
            if (_obstacle != null) _obstacle.enabled = true; // 빌더는 꺼서 저장한다 (에디터 NavMesh 검증용)
        }

        public void BeginOpening()
        {
            if (IsOpening || IsOpen) return;
            IsOpening = true;
            _motorSound = Sfx.Loop(Sfx.Bank.shutterMotor, shutter, 1f, false, false);
            if (HUD.I != null) HUD.I.Toast(string.Format(holdMessage, Mathf.RoundToInt(openDelay)), 4f);
        }

        void Update()
        {
            if (!IsOpening || IsOpen) return;
            _progress = Mathf.MoveTowards(_progress, 1f, Time.deltaTime / openDelay);
            shutter.localPosition = _closedPos + openOffset * _progress;
            // 생존자가 기어 나갈 수 있을 만큼 열리면 길이 뚫린다
            if (_obstacle != null && _progress > 0.6f) _obstacle.enabled = false;
            if (_progress >= 1f)
            {
                IsOpen = true;
                Sfx.Stop(_motorSound, 0.1f);
                Sfx.Play(Sfx.Bank.shutterStop, shutter.position);
                if (HUD.I != null) HUD.I.Toast(openedMessage, 3f);
            }
        }
    }
}
