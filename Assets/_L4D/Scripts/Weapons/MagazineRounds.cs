using UnityEngine;

namespace L4D
{
    // 탄창 안에 보이는 탄 (블렌드 셰이프, 각 피어 로컬): 남은 탄이 fullAt 이하이면 그만큼 탄이 빠진 프레임으로.
    // GSR 탄창 = GMAG20rnAni 의 "GMAG20rn_r19"(20 프레임, 무게 5 = 한 칸 빠짐 … 100 = 빈 탄창·급탄판이 위로) → 30발을 20칸에 나눠 보여 준다.
    // 총에 끼운 탄창은 WeaponHandler 가 지금 탄 수로, 장전 소품 탄창은 ReloadPropDriver 가 (뺀 탄창 = 남은 탄, 새 탄창 = 가득) 정한다
    public class MagazineRounds : MonoBehaviour
    {
        public SkinnedMeshRenderer target;
        [Tooltip("탄을 빼는 블렌드 셰이프 번호 (빌더가 이름에 '_r' 가 든 다중 프레임 셰이프를 찾는다)")]
        public int shape = -1;
        [Tooltip("이 수 이하부터 줄어든다 (그 위는 가득)")]
        public int fullAt = 30;

        int _shown = int.MinValue;

        // rounds < 0 = 가득. capacity = 무기 장탄수 — fullAt 보다 작으면 장탄수가 가득인 기준 (장탄수 17 이면 17발 = 가득, 0발 = 빈 탄창)
        public void Set(int rounds, int capacity = -1)
        {
            if (target == null || shape < 0 || target.sharedMesh == null) return;
            int full = capacity > 0 ? Mathf.Min(fullAt, capacity) : fullAt;
            rounds = Mathf.Clamp(rounds < 0 ? full : rounds, 0, full);
            int key = rounds * 1000 + full;
            if (key == _shown) return;
            _shown = key;
            Mesh m = target.sharedMesh;
            int frames = m.GetBlendShapeFrameCount(shape);
            int step = Mathf.RoundToInt((full - rounds) / (float)Mathf.Max(1, full) * frames);
            target.SetBlendShapeWeight(shape, step <= 0 ? 0f : m.GetBlendShapeFrameWeight(shape, Mathf.Min(step, frames) - 1));
        }

        public int Shown => _shown == int.MinValue ? -1 : _shown / 1000;
    }
}
