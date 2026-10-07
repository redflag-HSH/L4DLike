using UnityEngine;

namespace L4D
{
    // 오픈 미션 (MW3 오픈 전투 미션식): 넓은 필드의 목표들을 아무 순서로 끝내면 탈출 지점이 열린다.
    //   목표 = MissionObjective (각자 상태를 복제), 탈출 = FinaleController(헬기) + FinaleRadio(신호) + RescueZone.
    // 씬에 하나 (빌더가 배치). 진행 판정은 서버, 목표 목록/마커는 각 피어가 복제된 목표 상태로 그린다 (MissionHUD).
    public class OpenMission : NetBehaviour
    {
        public static OpenMission I { get; private set; }

        public string title = "외곽 농촌 지대";
        [TextArea] public string briefing = "중계기 3곳을 가동해 구조 헬기를 불러라 (순서 자유)";
        public MissionObjective[] objectives = new MissionObjective[0];

        [Header("Extraction")]
        public FinaleController extraction;
        public Transform extractionPoint;
        public string extractionName = "헬기 착륙장";
        public string extractionTitle = "헬기 착륙장에서 신호탄으로 구조 요청";

        public bool AllObjectivesDone => DoneCount >= objectives.Length;
        public int DoneCount
        {
            get
            {
                int n = 0;
                foreach (MissionObjective o in objectives)
                    if (o != null && o.IsDone) n++;
                return n;
            }
        }

        bool _briefed;

        void Awake()
        {
            I = this;
            // 오픈 미션은 캠페인과 별개: 이전 챕터에서 넘어온 팀 상태를 쓰지 않는다 (생존자 스폰 전, 서버)
            if (Net.IsAuthority) Campaign.Reset();
        }

        public override void OnDestroy()
        {
            if (I == this) I = null;
            base.OnDestroy();
        }

        void Update()
        {
            if (!Auth || _briefed || Time.timeSinceLevelLoad < 5f) return;
            _briefed = true;
            NetFx.Toast(briefing, 6f);
        }

        // 목표 완료 알림 문장 (목표가 완료 상태로 바뀐 뒤 호출)
        public string CompletionMessage(MissionObjective o) => AllObjectivesDone
            ? $"{o.doneMessage} · 모든 목표 완료! {extractionName}으로 가서 구조를 요청하라"
            : $"{o.doneMessage} ({DoneCount}/{objectives.Length})";

        // MissionObjective 가 완료 시 호출 (서버)
        public void OnObjectiveDone(MissionObjective o)
        {
            if (!Auth || !AllObjectivesDone) return;
            NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerRescue : null, 0.8f);
        }
    }
}
