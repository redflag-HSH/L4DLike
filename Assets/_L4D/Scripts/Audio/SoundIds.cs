using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace L4D
{
    // 네트워크로 소리를 보낼 때 쓰는 번호표: SoundBank(목소리 포함) + 모든 무기 소리의 SoundDef 를 id 순으로 정렬해 번호를 매긴다.
    // 모든 피어가 같은 에셋을 쓰므로 번호가 일치한다. 스팅어(AudioClip)도 SoundBank 필드 순서로 번호를 매긴다.
    public static class SoundIds
    {
        public const ushort None = ushort.MaxValue;

        static List<SoundDef> _defs;
        static Dictionary<SoundDef, ushort> _index;
        static List<AudioClip> _stingers;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _defs = null;
            _index = null;
            _stingers = null;
        }

        public static ushort Of(SoundDef def)
        {
            Build();
            return def != null && _index.TryGetValue(def, out ushort i) ? i : None;
        }

        public static SoundDef Get(ushort id)
        {
            Build();
            return id < _defs.Count ? _defs[id] : null;
        }

        public static byte StingerOf(AudioClip clip)
        {
            Build();
            int i = clip != null ? _stingers.IndexOf(clip) : -1;
            return i >= 0 ? (byte)i : byte.MaxValue;
        }

        public static AudioClip Stinger(byte id)
        {
            Build();
            return id < _stingers.Count ? _stingers[id] : null;
        }

        static void Build()
        {
            if (_defs != null) return;
            var found = new HashSet<SoundDef>();
            SoundBank bank = Sfx.Bank;
            Collect(bank, found, 0);
            GameDatabase db = GameDatabase.I;
            if (db != null)
                foreach (WeaponData w in db.Weapons)
                    if (w != null) Collect(w.sounds, found, 0);
            if (db != null && db.mounted != null)
                foreach (WeaponData w in db.mounted)
                    if (w != null) Collect(w.sounds, found, 0); // 거치 무기 (붙잡는 철컥 — NetFx)

            _defs = new List<SoundDef>(found);
            _defs.Sort((a, b) => string.CompareOrdinal(a.id ?? "", b.id ?? ""));
            _index = new Dictionary<SoundDef, ushort>();
            for (int i = 0; i < _defs.Count; i++) _index[_defs[i]] = (ushort)i;

            _stingers = new List<AudioClip>();
            foreach (FieldInfo f in typeof(SoundBank).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (f.FieldType == typeof(AudioClip) && f.Name.StartsWith("stinger")) _stingers.Add(f.GetValue(bank) as AudioClip);
        }

        // SoundDef 필드와 SoundDef 를 담은 직렬화 클래스(SurvivorVoice, WeaponSounds)를 따라간다
        static void Collect(object owner, HashSet<SoundDef> into, int depth)
        {
            if (owner == null || depth > 2) return;
            foreach (FieldInfo f in owner.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType == typeof(SoundDef))
                {
                    if (f.GetValue(owner) is SoundDef d && d.IsValid) into.Add(d);
                }
                else if (f.FieldType == typeof(SurvivorVoice) || f.FieldType == typeof(WeaponSounds))
                    Collect(f.GetValue(owner), into, depth + 1);
            }
        }
    }
}
