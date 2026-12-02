using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace L4D
{
    // 부트 씬 (L4D_Boot, 빌드 순서 0 — 빈 화면 한 프레임): 곧바로 전진 기지(시작 화면, GameDatabase.menuScene)를 로드한다.
    // 왜 따로 있나: 빌드에서 NGO 의 NetworkVariable 직렬화기는 첫 씬이 로드된 뒤(AfterSceneLoad)에야 준비되는데,
    // 전진 기지의 씬 오브젝트(PvpLobby·TargetDummy 등)는 Awake 에서 NetworkVariable 을 쓴다 → 기지가 첫 씬이면 NullReference.
    // 명령줄로 호스트/참가를 이미 시작했으면(NetBootstrap) 그 씬 전환에 맡기고 아무것도 하지 않는다.
    public class BootLoader : MonoBehaviour
    {
        void Start()
        {
            NetworkManager m = NetworkManager.Singleton;
            if (m != null && m.IsListening) return;
            GameDatabase db = GameDatabase.I;
            SceneManager.LoadScene(db != null && !string.IsNullOrEmpty(db.menuScene) ? db.menuScene : PvpMatch.LobbyScene);
        }
    }
}
