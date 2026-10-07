using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 오픈 미션 목표 (순서 자유). E 홀드로 작동한다.
    //   Hold   = 홀드가 끝나면 완료 (+ 선택적으로 패닉: 발전기처럼 시끄러운 장치)
    //   Defend = 홀드로 시작 → 반경 안에 생존자가 있는 동안 진행도가 오른다 (MW3 의 업로드 방어), 그동안 호드가 끝없이 온다
    // 네트워크: 판정은 서버. 상태/진행도를 복제해 HUD 목표 목록·마커와 작동 표시(activeVisual)를 모든 피어가 같게 본다.
    public class MissionObjective : Interactable
    {
        public enum Kind : byte { Hold, Defend }
        public enum State : byte { Available, Defending, Done }

        [Header("Objective")]
        [Tooltip("목표 목록에 쓰는 문장")]
        public string title = "목표";
        [Tooltip("화면 마커 이름 (짧게)")]
        public string markerName = "목표";
        public Kind kind = Kind.Hold;
        [Tooltip("Hold: 완료 시 패닉 웨이브 수 (0 = 없음)")]
        public int panicWaves = 0;
        public string startMessage = "";
        public string doneMessage = "목표 완료";

        [Header("Defend")]
        public float defendDuration = 45f;
        public float defendRadius = 12f;

        [Header("Presentation")]
        [Tooltip("작동 중/완료 후 켜지는 표시 (불빛, 소리 등)")]
        public GameObject activeVisual;
        [Tooltip("마커 위치 (없으면 이 오브젝트 + 2m)")]
        public Transform markerPoint;

        readonly NetworkVariable<byte> _state = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<float> _progressNet = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public State CurrentState => (State)_state.Value;
        public bool IsDone => CurrentState == State.Done;
        public float Progress01 => IsDone ? 1f : Auth ? _progress : _progressNet.Value;
        public Vector3 MarkerPosition => markerPoint != null ? markerPoint.position : transform.position + Vector3.up * 2f;
        // 방어 중인데 근처에 아무도 없음 (진행 멈춤)
        public bool Stalled => CurrentState == State.Defending && (Auth ? _stalled : _stalledNet.Value);

        readonly NetworkVariable<bool> _stalledNet = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        float _progress, _nextPublish, _nextStallToast;
        bool _stalled;
        State _shown = (State)255;

        void Reset() => prompt = "작동";

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && CurrentState == State.Available;

        // 장치 높이 (바닥 기준이면 그 위에 서서 앞을 볼 때 시선 판정에서 빠진다)
        public override Vector3 FocusPoint => transform.position + Vector3.up * 0.9f;

        // 서버
        public override void Interact(Interactor who)
        {
            if (!Auth || CurrentState != State.Available) return;
            NetFx.Sound(Sfx.Bank.panicButton, transform.position);
            if (kind == Kind.Hold)
            {
                Complete();
                return;
            }
            _state.Value = (byte)State.Defending;
            _progress = 0f;
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic(string.IsNullOrEmpty(startMessage) ? null : startMessage);
            else if (!string.IsNullOrEmpty(startMessage)) NetFx.Toast(startMessage, 4f);
        }

        void Complete()
        {
            _state.Value = (byte)State.Done;
            _progress = 1f;
            _progressNet.Value = 1f;
            if (kind == Kind.Defend && AIDirector.I != null) AIDirector.I.StopPanic();
            string msg = OpenMission.I != null ? OpenMission.I.CompletionMessage(this) : doneMessage;
            // 시끄러운 장치(발전기 등)는 켜는 순간 패닉
            if (kind == Kind.Hold && panicWaves > 0 && AIDirector.I != null) AIDirector.I.TriggerPanic(msg + " · 소음에 감염자가 몰려온다!", panicWaves);
            else NetFx.Toast(msg, 5f);
            if (OpenMission.I != null) OpenMission.I.OnObjectiveDone(this);
        }

        void Update()
        {
            State s = CurrentState;
            if (s != _shown)
            {
                _shown = s;
                if (activeVisual != null) activeVisual.SetActive(s != State.Available);
            }
            if (!Auth || s != State.Defending || (GameFlow.I != null && GameFlow.I.IsGameOver)) return;

            bool near = false;
            foreach (Survivor sv in Survivor.All)
            {
                if (!sv.IsAlive || sv.IsIncapacitated) continue;
                if ((sv.Position - transform.position).sqrMagnitude <= defendRadius * defendRadius) { near = true; break; }
            }
            _stalled = !near;
            if (near) _progress = Mathf.Min(1f, _progress + Time.deltaTime / Mathf.Max(1f, defendDuration));
            else if (Time.time >= _nextStallToast)
            {
                _nextStallToast = Time.time + 8f;
                NetFx.Toast($"{markerName}: 진행이 멈췄다! 가까이 돌아가라", 3f);
            }
            if (Time.time >= _nextPublish)
            {
                _nextPublish = Time.time + 0.2f;
                _progressNet.Value = _progress;
                if (_stalledNet.Value != _stalled) _stalledNet.Value = _stalled;
            }
            if (_progress >= 1f) Complete();
        }

        // 테스트용 (DevTools.MissionDone)
        public void DebugComplete()
        {
            if (!Auth || IsDone) return;
            Complete();
        }
    }
}
