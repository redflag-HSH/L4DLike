using UnityEngine;

namespace L4D
{
    // 레이캐스트가 맞는 콜라이더에 붙인다. owner 체력으로 배율을 곱해 전달.
    public class Hitbox : MonoBehaviour
    {
        public Health owner;
        public float damageMultiplier = 1f;
        public bool isHead;
        public BodyPart part;

        public BodyPart Part => isHead ? BodyPart.Head : part;

        void Awake()
        {
            if (owner == null) owner = GetComponentInParent<Health>();
        }

        // 콜라이더 → 피해 대상 (Hitbox 우선, 없으면 부모의 IDamageable)
        public static IDamageable Resolve(Collider c, out Hitbox hitbox)
        {
            hitbox = c.GetComponent<Hitbox>();
            if (hitbox != null && hitbox.owner != null) return hitbox.owner;
            return c.GetComponentInParent<IDamageable>();
        }
    }
}
