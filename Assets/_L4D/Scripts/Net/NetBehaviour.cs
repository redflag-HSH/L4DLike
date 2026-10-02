using Unity.Netcode;

namespace L4D
{
    // 게임 NetworkBehaviour 공용 베이스.
    //   Auth  = 게임 규칙을 실행하는 쪽 (서버/호스트, 또는 오프라인). Server 쓰기 NetworkVariable 은 여기서만 쓴다
    //   Owner = 이 오브젝트를 조종하는 쪽 (생존자: 그 플레이어의 클라이언트 / 봇·감염자: 서버). 오프라인이면 true
    public abstract class NetBehaviour : NetworkBehaviour
    {
        protected static bool Auth => Net.IsAuthority;
        protected bool Owner => IsSpawned ? IsOwner : Net.IsAuthority;

        // NetworkVariable 권한 축약
        protected const NetworkVariableReadPermission Everyone = NetworkVariableReadPermission.Everyone;
        protected const NetworkVariableWritePermission ServerWrite = NetworkVariableWritePermission.Server;
        protected const NetworkVariableWritePermission OwnerWrite = NetworkVariableWritePermission.Owner;
    }
}
