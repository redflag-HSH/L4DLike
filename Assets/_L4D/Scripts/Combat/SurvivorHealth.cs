using System;
using UnityEngine;

namespace L4D
{
    // L4D 생존자 체력: 영구 HP + 임시 HP(진통제/소생), 다운(incap) → 소생, 3번째 다운은 사망, 흑백 상태.
    public class SurvivorHealth : Health
    {
        [Header("Temp Health")]
        [Tooltip("임시 HP 감소 속도 (초당)")]
        public float tempDecayRate = 0.27f;

        [Header("Incapacitation")]
        public float maxIncapHealth = 300f;
        [Tooltip("다운 중 출혈 (초당)")]
        public float incapBleedRate = 3f;
        [Tooltip("이 횟수만큼 다운된 뒤 다시 쓰러지면 사망 (흑백 상태)")]
        public int maxIncaps = 2;
        public float reviveTempHealth = 30f;

        [Header("Modifiers")]
        [Range(0f, 1f)] public float friendlyFireScale = 0.1f;
        public float limpThreshold = 40f;
        [Range(0.3f, 1f)] public float limpSpeed = 0.7f;
        [Tooltip("피격 시 잠깐 둔화")]
        [Range(0.3f, 1f)] public float hitSlow = 0.8f;
        public float hitSlowTime = 0.35f;

        public float TempHealth { get; private set; }
        public float Total => Current + TempHealth;
        public bool IsIncapacitated { get; private set; }
        public float IncapHealth { get; private set; }
        public int IncapCount { get; private set; }
        public bool IsBlackAndWhite => IncapCount >= maxIncaps;
        public bool IsDead { get; private set; }
        public float LastDamageTime { get; private set; } = -99f;
        // 소생 받는 중 (HUD 표시용, ReviveTarget 이 설정)
        public float BeingRevivedProgress { get; set; }
        // 끌면서 소생해 주는 팀원 (끌려가는 동안 스스로 몸을 돌리지 않는다)
        public Survivor DraggedBy { get; set; }

        // 특수 감염자에게 제압됨 (헌터/스모커). 팀원이 풀어줘야 한다
        public SpecialInfected PinnedBy { get; set; }
        public bool IsPinned => PinnedBy != null;
        // 부머 담즙: 시야 방해 + 좀비 집중 공격
        public float BiledUntil { get; private set; } = -1f;
        public bool IsBiled => Time.time < BiledUntil;

        public void ApplyBile(float duration)
        {
            if (IsDead) return;
            BiledUntil = Mathf.Max(BiledUntil, Time.time + duration);
        }

        public override bool IsAlive => !IsDead;

        public event Action Incapacitated;
        public event Action Revived;
        public event Action Healed;

        SurvivorMotor _motor;

        protected override void Awake()
        {
            base.Awake();
            team = Team.Survivor;
            _motor = GetComponent<SurvivorMotor>();
        }

        public override void TakeDamage(in DamageInfo info)
        {
            if (IsDead || info.amount <= 0f) return;
            float amount = info.amount;
            if (info.attackerTeam == Team.Survivor && info.attacker != gameObject) amount *= friendlyFireScale;
            if (amount <= 0f) return;

            LastDamageTime = Time.time;
            if (IsIncapacitated)
            {
                IncapHealth -= amount;
                RaiseDamaged(info);
                if (IncapHealth <= 0f) Kill(info);
                return;
            }

            // 임시 HP 부터 깎는다
            float fromTemp = Mathf.Min(TempHealth, amount);
            TempHealth -= fromTemp;
            Current = Mathf.Max(0f, Current - (amount - fromTemp));
            RaiseDamaged(info);

            if (Current <= 0f && TempHealth <= 0f)
            {
                if (IncapCount >= maxIncaps) Kill(info);
                else Incapacitate();
            }
        }

        void Incapacitate()
        {
            IsIncapacitated = true;
            IncapHealth = maxIncapHealth;
            IncapCount++;
            Current = 0f;
            TempHealth = 0f;
            Incapacitated?.Invoke();
        }

        void Kill(in DamageInfo info)
        {
            if (PinnedBy != null) PinnedBy.ReleasePin();
            IsDead = true;
            IsIncapacitated = false;
            Current = 0f;
            TempHealth = 0f;
            IncapHealth = 0f;
            RaiseDied(info);
        }

        public void Revive()
        {
            if (!IsIncapacitated || IsDead) return;
            IsIncapacitated = false;
            BeingRevivedProgress = 0f;
            Current = 1f;
            TempHealth = reviveTempHealth - 1f;
            Revived?.Invoke();
        }

        // 구급상자: 잃은 체력의 80% 회복, 임시 HP 제거, 흑백 해제
        public void HealWithMedkit()
        {
            if (IsDead || IsIncapacitated) return;
            Current = Mathf.Min(maxHealth, Current + (maxHealth - Current) * 0.8f);
            TempHealth = 0f;
            IncapCount = 0;
            Healed?.Invoke();
        }

        // 이전 챕터에서 이어받은 상태 (Campaign.ApplyTo)
        public void ApplyCarriedState(float health, float temp, int incapCount)
        {
            IsDead = false;
            IsIncapacitated = false;
            Current = Mathf.Clamp(health, 1f, maxHealth);
            TempHealth = Mathf.Clamp(temp, 0f, maxHealth - Current);
            IncapCount = Mathf.Clamp(incapCount, 0, maxIncaps);
        }

        public void AddTempHealth(float amount)
        {
            if (IsDead || IsIncapacitated) return;
            TempHealth = Mathf.Min(TempHealth + amount, maxHealth - Current);
            Healed?.Invoke();
        }

        public override void ResetHealth()
        {
            base.ResetHealth();
            IsDead = false;
            IsIncapacitated = false;
            TempHealth = 0f;
            IncapCount = 0;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (IsDead) return;

            if (IsIncapacitated)
            {
                IncapHealth -= incapBleedRate * dt;
                if (IncapHealth <= 0f) Kill(new DamageInfo { type = DamageType.Bleed, attacker = gameObject, attackerTeam = Team.Neutral });
            }
            else if (TempHealth > 0f)
            {
                TempHealth = Mathf.Max(0f, TempHealth - tempDecayRate * dt);
            }

            if (_motor != null)
            {
                float speed = Total < limpThreshold ? limpSpeed : 1f;
                if (Time.time - LastDamageTime < hitSlowTime) speed *= hitSlow;
                _motor.SpeedMultiplier = speed;
                _motor.InputLocked = IsIncapacitated || IsPinned;
                _motor.Prone = IsIncapacitated || (PinnedBy != null && PinnedBy.Type == SpecialType.Hunter);
            }
        }
    }
}
