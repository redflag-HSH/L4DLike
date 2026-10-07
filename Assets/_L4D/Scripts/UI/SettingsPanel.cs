using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace L4D
{
    // 설정 화면 (ESC 메뉴와 메인 메뉴가 같이 쓴다). 탭: 소리 / 조작.
    //   소리: 전체·효과음·환경음·음악 볼륨 (즉시 적용, PlayerPrefs 저장)
    //   조작: 마우스 감도·Y 반전, 키 설정 (버튼을 누르고 새 키 입력 → 다른 동작과 겹치면 서로 맞바꿈, Esc = 취소)
    public class SettingsPanel : MonoBehaviour
    {
        // 키 입력을 기다리는 중 (Esc 가 메뉴 닫기로 처리되지 않게)
        public static bool IsRebinding { get; private set; }
        static int _rebindEndFrame = -10;
        static bool _waitEscRelease;

        // 키 입력 대기 중이거나, 대기를 끝낸 Esc 를 아직 누르고 있는 동안 (액션을 다시 켤 때 눌린 Esc 가 새 입력으로 들어와 메뉴가 닫히지 않게)
        public static bool BlocksEscape
        {
            get
            {
                if (IsRebinding || Time.frameCount - _rebindEndFrame <= 1) return true;
                if (!_waitEscRelease) return false;
                Keyboard kb = Keyboard.current;
                if (kb != null && kb.escapeKey.isPressed) return true;
                _waitEscRelease = false;
                return false;
            }
        }

        Action _onClose;
        GameObject _soundPage, _controlPage;
        Button _soundTab, _controlTab;
        readonly List<(Slider slider, Text value, Func<float> get)> _volumeRows = new List<(Slider, Text, Func<float>)>();
        Slider _sensitivity;
        Text _sensitivityValue, _status;
        Toggle _invert;
        readonly List<Text> _keyTexts = new List<Text>();
        InputActionRebindingExtensions.RebindingOperation _op;

        public static SettingsPanel Create(Transform parent, Action onClose)
        {
            var go = new GameObject("SettingsPanel", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.sizeDelta = Vector2.zero;
            var panel = go.AddComponent<SettingsPanel>();
            panel._onClose = onClose;
            panel.Build();
            return panel;
        }

        void Build()
        {
            Transform root = transform;
            UIKit.FullScreen(root, new Color(0f, 0f, 0f, 0.6f));
            UIKit.Panel(root, Vector2.zero, new Vector2(1180f, 860f), UIKit.PanelColor);
            UIKit.Label(root, "설정", new Vector2(0f, 375f), new Vector2(600f, 60f), 46, UIKit.Bold, Color.white);

            _soundTab = UIKit.Button(root, "소리", new Vector2(-110f, 305f), new Vector2(200f, 50f), () => ShowPage(true), 26);
            _controlTab = UIKit.Button(root, "조작 · 키 설정", new Vector2(110f, 305f), new Vector2(200f, 50f), () => ShowPage(false), 24);

            _soundPage = UIKit.Rect(root, "SoundPage", Vector2.zero, new Vector2(1180f, 860f)).gameObject;
            _controlPage = UIKit.Rect(root, "ControlPage", Vector2.zero, new Vector2(1180f, 860f)).gameObject;
            BuildSoundPage(_soundPage.transform);
            BuildControlPage(_controlPage.transform);

            _status = UIKit.Label(root, "", new Vector2(0f, -330f), new Vector2(1000f, 30f), 22, UIKit.Regular, UIKit.AccentColor);
            UIKit.Button(root, "닫기", new Vector2(0f, -385f), new Vector2(240f, 56f), Close);
            ShowPage(true);
        }

        // ---------------- 소리 ----------------

        void BuildSoundPage(Transform page)
        {
            VolumeRow(page, "전체", 190f, () => GameSettings.Master, v => GameSettings.Master = v);
            VolumeRow(page, "효과음", 110f, () => GameSettings.Sfx, v => GameSettings.Sfx = v);
            VolumeRow(page, "환경음 (바람·도시·불)", 30f, () => GameSettings.Ambience, v => GameSettings.Ambience = v);
            VolumeRow(page, "음악 (BGM)", -50f, () => GameSettings.Music, v => GameSettings.Music = v);
            UIKit.Label(page, "효과음 = 총성·좀비·목소리 등 / 환경음 = 배경 소음과 드럼통 불·전등 / 음악 = 배경 음악·스팅어·심장박동",
                new Vector2(0f, -135f), new Vector2(1000f, 30f), 20, UIKit.Regular, new Color(1f, 1f, 1f, 0.5f));
            UIKit.Button(page, "소리 기본값", new Vector2(0f, -210f), new Vector2(240f, 50f), () =>
            {
                GameSettings.ResetAudio();
                RefreshSound();
                SetStatus("소리 설정을 기본값으로 되돌렸습니다");
            }, 24);
        }

        void VolumeRow(Transform page, string label, float y, Func<float> get, Action<float> set)
        {
            // 이름(오른쪽 정렬, ~-270 까지) | 슬라이더(-230 ~ 290) | 값(310 ~)
            UIKit.Label(page, label, new Vector2(-420f, y), new Vector2(300f, 40f), 28, UIKit.Title, Color.white, TextAnchor.MiddleRight);
            Text value = UIKit.Label(page, "", new Vector2(380f, y), new Vector2(140f, 40f), 28, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            Slider slider = UIKit.Slider(page, new Vector2(30f, y), new Vector2(520f, 36f), 0f, 1f, get(), v =>
            {
                set(v);
                value.text = $"{Mathf.RoundToInt(v * 100f)}%";
            });
            value.text = $"{Mathf.RoundToInt(get() * 100f)}%";
            _volumeRows.Add((slider, value, get));
        }

        void RefreshSound()
        {
            foreach (var row in _volumeRows)
            {
                row.slider.SetValueWithoutNotify(row.get());
                row.value.text = $"{Mathf.RoundToInt(row.get() * 100f)}%";
            }
        }

        // ---------------- 조작 ----------------

        void BuildControlPage(Transform page)
        {
            UIKit.Label(page, "마우스 감도", new Vector2(-380f, 225f), new Vector2(240f, 40f), 26, UIKit.Title, Color.white, TextAnchor.MiddleRight);
            _sensitivity = UIKit.Slider(page, new Vector2(-60f, 225f), new Vector2(360f, 36f), 0.2f, 3f, GameSettings.Sensitivity, v =>
            {
                GameSettings.Sensitivity = v;
                _sensitivityValue.text = $"{GameSettings.Sensitivity:F2}x";
            });
            _sensitivityValue = UIKit.Label(page, $"{GameSettings.Sensitivity:F2}x", new Vector2(175f, 225f), new Vector2(100f, 40f), 26, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            UIKit.Label(page, "Y축 반전", new Vector2(330f, 225f), new Vector2(140f, 40f), 26, UIKit.Title, Color.white, TextAnchor.MiddleRight);
            _invert = UIKit.Toggle(page, new Vector2(430f, 225f), GameSettings.InvertY, v => GameSettings.InvertY = v);

            // 키 목록: 두 줄
            IReadOnlyList<GameInput.Rebindable> list = GameInput.I.Rebindables;
            int perColumn = (list.Count + 1) / 2;
            for (int i = 0; i < list.Count; i++)
            {
                int col = i / perColumn, row = i % perColumn;
                float x = col == 0 ? -290f : 290f;
                float y = 160f - row * 44f;
                UIKit.Label(page, list[i].label, new Vector2(x - 120f, y), new Vector2(220f, 40f), 24, UIKit.Title, Color.white, TextAnchor.MiddleRight);
                int index = i;
                Button b = UIKit.Button(page, "", new Vector2(x + 110f, y), new Vector2(220f, 38f), () => StartRebind(index), 22);
                _keyTexts.Add(UIKit.ButtonText(b));
            }
            float bottom = 160f - perColumn * 44f;
            UIKit.Label(page, "메뉴: Esc (고정)", new Vector2(-290f, bottom), new Vector2(400f, 36f), 20, UIKit.Regular, new Color(1f, 1f, 1f, 0.5f));
            UIKit.Button(page, "키 기본값", new Vector2(290f, bottom), new Vector2(220f, 40f), () =>
            {
                CancelRebind();
                GameInput.I.ResetBindings();
                RefreshKeys();
                SetStatus("키 설정을 기본값으로 되돌렸습니다");
            }, 22);
            RefreshKeys();
        }

        void RefreshKeys()
        {
            IReadOnlyList<GameInput.Rebindable> list = GameInput.I.Rebindables;
            for (int i = 0; i < list.Count && i < _keyTexts.Count; i++)
                _keyTexts[i].text = GameInput.KeyName(list[i].action, list[i].bindingIndex);
        }

        public void StartRebind(int index)
        {
            CancelRebind();
            GameInput.Rebindable r = GameInput.I.Rebindables[index];
            string oldPath = r.action.bindings[r.bindingIndex].effectivePath;
            _keyTexts[index].text = "키를 누르세요… (Esc 취소)";
            SetStatus("");
            IsRebinding = true;
            GameInput.I.SetEnabled(false); // 리바인딩 중엔 액션이 꺼져 있어야 한다
            _op = r.action.PerformInteractiveRebinding(r.bindingIndex)
                .WithControlsExcluding("<Pointer>/position")
                .WithControlsExcluding("<Pointer>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Keyboard>/anyKey")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnMatchWaitForAnother(0.05f)
                .OnComplete(op => FinishRebind(index, oldPath, false))
                .OnCancel(op => FinishRebind(index, oldPath, true))
                .Start();
        }

        void FinishRebind(int index, string oldPath, bool canceled)
        {
            _op?.Dispose();
            _op = null;
            IsRebinding = false;
            _rebindEndFrame = Time.frameCount;
            _waitEscRelease = true;
            GameInput.I.SetEnabled(true);
            IReadOnlyList<GameInput.Rebindable> list = GameInput.I.Rebindables;
            if (!canceled)
            {
                GameInput.Rebindable r = list[index];
                string newPath = r.action.bindings[r.bindingIndex].effectivePath;
                // 같은 키를 쓰던 다른 동작은 이 동작의 이전 키로 맞바꾼다
                for (int i = 0; i < list.Count; i++)
                {
                    if (i == index) continue;
                    GameInput.Rebindable o = list[i];
                    if (!string.Equals(o.action.bindings[o.bindingIndex].effectivePath, newPath, StringComparison.OrdinalIgnoreCase)) continue;
                    o.action.ApplyBindingOverride(o.bindingIndex, oldPath);
                    SetStatus($"'{o.label}'와(과) 키를 맞바꿨습니다");
                }
                GameInput.I.SaveBindings();
            }
            RefreshKeys();
        }

        void CancelRebind()
        {
            if (_op == null) return;
            _op.Cancel();
        }

        // ---------------- 공통 ----------------

        void ShowPage(bool sound)
        {
            CancelRebind();
            _soundPage.SetActive(sound);
            _controlPage.SetActive(!sound);
            UIKit.ButtonText(_soundTab).color = sound ? UIKit.AccentColor : Color.white;
            UIKit.ButtonText(_controlTab).color = !sound ? UIKit.AccentColor : Color.white;
            if (sound) RefreshSound();
            else
            {
                RefreshKeys();
                _sensitivity.SetValueWithoutNotify(GameSettings.Sensitivity);
                _invert.SetIsOnWithoutNotify(GameSettings.InvertY);
            }
        }

        public void ShowControls() => ShowPage(false);

        void SetStatus(string s)
        {
            if (_status != null) _status.text = s;
        }

        public void Close()
        {
            CancelRebind();
            GameSettings.Save();
            gameObject.SetActive(false);
            _onClose?.Invoke();
        }

        public void Open()
        {
            gameObject.SetActive(true);
            SetStatus("");
            ShowPage(true);
        }

        void OnDisable()
        {
            CancelRebind();
            if (IsRebinding)
            {
                IsRebinding = false;
                GameInput.I.SetEnabled(true);
            }
        }
    }
}
