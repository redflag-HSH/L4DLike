using UnityEngine;

namespace L4D
{
    // 전진 기지(PVP 로비)의 시설 (E). 내 화면만 바뀌므로 각 피어에서 바로 쓴다 (UseLocally — 서버를 거치지 않음, 준비·시작 요청은 PvpLobby 가 RPC 로).
    //   작전 지시(지휘 천막 탁자)·분대 게시판 = 로비 메뉴 열기 (방식·맵·봇 / 참가자·팀 변경)
    //   출격 콘솔(헬기 앞) = 참가자: 준비 / 준비 취소 · 호스트: 모두 준비했으면 출격(카운트다운), 카운트다운 중이면 취소, 막혔으면 로비 메뉴로 이유를 보여 준다
    //   통신 장비 = 로비 메뉴의 통신 칸 (닉네임 바꾸기 · 다른 분대(IP:포트)에 참가 · 내 기지로)
    public class LobbyStation : Interactable
    {
        public enum Kind { Orders, Squad, Deploy, Comms }

        public Kind kind;
        [Tooltip("포커스 점 높이 (탁자·게시판 높이 — 바닥 원점 기준)")]
        public float focusHeight = 1f;

        public override Vector3 FocusPoint => transform.position + Vector3.up * focusHeight;

        public override bool CanInteract(Interactor who) => isActiveAndEnabled && PvpLobby.I != null;
        public override bool UseLocally => true;
        public override void Interact(Interactor who) { } // 서버를 거치지 않는다

        public override string GetPrompt(Interactor who)
        {
            PvpLobby l = PvpLobby.I;
            if (l == null) return prompt;
            switch (kind)
            {
                case Kind.Orders: return l.IsHost ? "작전 지시 · 방식·맵 고르기" : "작전 지시 · 방식·맵 보기";
                case Kind.Squad: return "분대 게시판 · 참가자·팀 변경";
                case Kind.Comms: return l.IsHost ? "통신 장비 · 닉네임 · 다른 분대에 참가" : "통신 장비 · 닉네임 · 내 기지로";
            }
            if (l.IsHost)
            {
                if (l.Counting) return "출격 취소";
                int waiting = l.HumanCount - l.ReadyCount;
                if (waiting > 0) return $"출격 대기 (준비 {l.ReadyCount}/{l.HumanCount}) · 로비 메뉴";
                return l.StartBlock != null ? "출격 (인원 부족) · 로비 메뉴" : "출격!";
            }
            int me = l.LocalSlot;
            if (l.Counting) return "출격 준비 중...";
            return me >= 0 && l.Ready(me) ? "준비 취소" : "출격 준비";
        }

        public override void LocalInteract(Interactor who)
        {
            PvpLobby l = PvpLobby.I;
            if (l == null) return;
            if (kind != Kind.Deploy)
            {
                if (PvpLobbyUI.I == null) return;
                if (kind == Kind.Comms) PvpLobbyUI.I.OpenComms();
                else PvpLobbyUI.I.Open();
                return;
            }
            if (l.IsHost)
            {
                if (l.Counting) l.CancelStart();
                else if (l.CanStart) l.StartMatch();
                else if (PvpLobbyUI.I != null) PvpLobbyUI.I.Open(); // 왜 못 하는지 (준비 대기·인원 부족)
                return;
            }
            if (!l.Counting) l.ToggleReady();
        }
    }
}
