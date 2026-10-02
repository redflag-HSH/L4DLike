using System;
using UnityEngine;

namespace L4D
{
    public enum ItemType { None, Medkit, Pills }

    // 슬롯 4 구급상자 / 슬롯 5 진통제. 꺼내면 총을 집어넣고, 사용은 홀드 방식.
    //   구급상자: 자기 치료(LMB 홀드) / 앞의 팀원 치료(RMB 홀드), 5초, 이동 불가
    //   진통제:   복용(LMB) / 앞의 팀원에게 전달(RMB)
    public class SurvivorItems : MonoBehaviour
    {
        public float medkitUseTime = 5f;
        public float pillsUseTime = 0.6f;
        public float giveRange = 2.2f;
        public float pillsTempHealth = 50f;
        public GameObject medkitModel;
        public GameObject pillsModel;

        public bool HasMedkit { get; private set; }
        public bool HasPills { get; private set; }
        public ItemType Equipped { get; private set; }
        public bool IsUsing => _useTarget != null;
        public float UseProgress { get; private set; }
        public SurvivorHealth UseTarget => _useTarget;
        public bool UsingOnOther => _useTarget != null && _useTarget != _health;

        public event Action Changed;

        WeaponHandler _weapons;
        SurvivorHealth _health;
        SurvivorHealth _useTarget;
        float _useDuration;

        void Awake()
        {
            _weapons = GetComponent<WeaponHandler>();
            _health = GetComponent<SurvivorHealth>();
            if (_weapons != null) _weapons.WeaponChanged += () => { if (Equipped != ItemType.None) Holster(); };
            RefreshModels();
        }

        public bool Give(ItemType type)
        {
            if (type == ItemType.Medkit && !HasMedkit) HasMedkit = true;
            else if (type == ItemType.Pills && !HasPills) HasPills = true;
            else return false;
            Changed?.Invoke();
            return true;
        }

        public bool Has(ItemType type) => type == ItemType.Medkit ? HasMedkit : type == ItemType.Pills && HasPills;

        public void Equip(ItemType type)
        {
            if (!Has(type) || Equipped == type) return;
            CancelUse();
            Equipped = type;
            if (_weapons != null) _weapons.Holstered = true;
            RefreshModels();
            PlaySound(type == ItemType.Medkit ? Sfx.Bank.medkitOpen : Sfx.Bank.pillsRattle);
            Changed?.Invoke();
        }

        // 총으로 돌아간다
        public void Holster()
        {
            CancelUse();
            Equipped = ItemType.None;
            if (_weapons != null) _weapons.Holstered = false;
            RefreshModels();
            Changed?.Invoke();
        }

        // 컨트롤러가 매 프레임 호출: selfHeld = LMB, otherHeld = RMB
        public void Tick(bool selfHeld, bool otherHeld, float dt)
        {
            if (Equipped == ItemType.None || _health == null) return;

            if (_useTarget == null)
            {
                if (selfHeld) BeginUse(_health);
                else if (otherHeld)
                {
                    SurvivorHealth other = FindTeammateInFront();
                    if (other != null)
                    {
                        if (Equipped == ItemType.Pills) GivePillsTo(other);
                        else BeginUse(other);
                    }
                }
                return;
            }

            bool held = _useTarget == _health ? selfHeld : otherHeld;
            bool targetOk = !_useTarget.IsDead && !_useTarget.IsIncapacitated &&
                            (_useTarget == _health || Vector3.Distance(_useTarget.transform.position, transform.position) <= giveRange + 0.5f);
            if (!held || !targetOk || _health.IsIncapacitated)
            {
                CancelUse();
                return;
            }

            UseProgress += dt / _useDuration;
            if (UseProgress >= 1f) CompleteUse();
        }

        void BeginUse(SurvivorHealth target)
        {
            if (target.IsIncapacitated || target.IsDead) return;
            // 가득 찬 상태에선 구급상자를 쓰지 않는다
            if (Equipped == ItemType.Medkit && target.Current >= target.maxHealth - 0.5f) return;
            _useTarget = target;
            _useDuration = Equipped == ItemType.Medkit ? medkitUseTime : pillsUseTime;
            UseProgress = 0f;
        }

        public void CancelUse()
        {
            _useTarget = null;
            UseProgress = 0f;
        }

        void CompleteUse()
        {
            SurvivorHealth target = _useTarget;
            ItemType used = Equipped;
            _useTarget = null;
            UseProgress = 0f;

            if (used == ItemType.Medkit)
            {
                target.HealWithMedkit();
                HasMedkit = false;
                PlaySound(Sfx.Bank.medkitDone);
            }
            else if (used == ItemType.Pills)
            {
                target.AddTempHealth(pillsTempHealth);
                HasPills = false;
                PlaySound(Sfx.Bank.pillsUse);
            }
            Holster();
        }

        void GivePillsTo(SurvivorHealth other)
        {
            var items = other.GetComponent<SurvivorItems>();
            if (items == null || !items.Give(ItemType.Pills)) return;
            HasPills = false;
            PlaySound(Sfx.Bank.pillsRattle);
            Holster();
        }

        void PlaySound(SoundDef def)
        {
            var s = GetComponent<Survivor>();
            Sfx.PlayAttached(def, transform, Vector3.up * 1.2f, 1f, 1f, 0f, s != null && s.isPlayer);
        }

        public SurvivorHealth FindTeammateInFront()
        {
            SurvivorHealth best = null;
            float bestDot = 0.5f;
            foreach (Survivor s in Survivor.All)
            {
                if (s.transform == transform) continue;
                var h = s.GetComponent<SurvivorHealth>();
                if (h == null || h.IsDead || h.IsIncapacitated) continue;
                Vector3 to = s.Position - transform.position;
                float d = to.magnitude;
                if (d > giveRange) continue;
                Vector3 fwd = _weapons != null ? _weapons.AimForward : transform.forward;
                fwd.y = 0f;
                to.y = 0f;
                float dot = Vector3.Dot(fwd.normalized, to.normalized);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = h;
                }
            }
            return best;
        }

        void RefreshModels()
        {
            if (medkitModel != null) medkitModel.SetActive(Equipped == ItemType.Medkit);
            if (pillsModel != null) pillsModel.SetActive(Equipped == ItemType.Pills);
        }
    }
}
