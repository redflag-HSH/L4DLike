using UnityEngine;

namespace L4D
{
    // 열쇠 종류 (2026-12-01 열쇠 기믹): KeyPickup.key · SaferoomDoor.requiredKey 가 같은 번호면 그 문이 열린다.
    // 번호 = 빌더·네트워크 값 — 바꾸지 말 것 (0 = 열쇠 없음). 색 = 줍기 모형의 꼬리표·문의 자물쇠 판·HUD 표시
    public static class KeyCatalog
    {
        public const byte None = 0, Red = 1, Blue = 2, Yellow = 3, Green = 4, Card = 5;
        public const int Count = 6; // 0 포함 (GameDatabase.keyMaterials 길이)

        public static bool Valid(byte k) => k > None && k < Count;

        public static string Name(byte k) => k switch
        {
            Red => "빨간 열쇠",
            Blue => "파란 열쇠",
            Yellow => "노란 열쇠",
            Green => "초록 열쇠",
            Card => "보안 카드키",
            _ => "열쇠",
        };

        public static Color Tint(byte k) => k switch
        {
            Red => new Color(0.9f, 0.16f, 0.12f),
            Blue => new Color(0.16f, 0.42f, 0.95f),
            Yellow => new Color(0.96f, 0.78f, 0.14f),
            Green => new Color(0.22f, 0.8f, 0.3f),
            Card => new Color(0.3f, 0.88f, 0.95f),
            _ => Color.gray,
        };

        // 카드키는 납작한 카드 모양·문에는 카드 판독기
        public static bool IsCard(byte k) => k == Card;

        public static string Hex(byte k) => ColorUtility.ToHtmlStringRGB(Tint(k));

        // 한국어 조사: 마지막 글자에 받침이 있으면 withFinal, 없으면 withoutFinal ("으로"/"로" 는 ㄹ 받침도 "로").
        // 예) Josa("빨간 열쇠", "이", "가") = "가", Josa("하진", "이", "가") = "이"
        public static string Josa(string word, string withFinal, string withoutFinal)
        {
            if (string.IsNullOrEmpty(word)) return withoutFinal;
            char c = word[word.Length - 1];
            if (c < 0xAC00 || c > 0xD7A3) return withoutFinal;
            int final = (c - 0xAC00) % 28;
            if (withFinal == "으로") return final == 0 || final == 8 ? withoutFinal : withFinal;
            return final != 0 ? withFinal : withoutFinal;
        }

        // 단어 + 조사
        public static string With(string word, string withFinal, string withoutFinal) => word + Josa(word, withFinal, withoutFinal);
    }
}
