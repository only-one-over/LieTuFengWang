using System;
using RiverMarch.Audio;
using UnityEngine;
using UnityEngine.UI;

namespace RiverMarch.Mobile
{
    /// <summary>
    /// Shared lacquer-and-brass audio mixer popup usable across Title, WorldMap, TownStreet, and Battle.
    /// Exposes 5 squared-dB bus sliders (Master/Music/Ambience/SFX/UI), mute toggle, preview button,
    /// library reload (for newly imported Tools/AudioRaw packs), and custom-slot count indicator.
    /// </summary>
    public sealed class AudioSettingsPanel : IDisposable
    {
        private readonly UiSkin _skin;
        private readonly bool _ownsSkin;
        private readonly Action _onChanged;
        private readonly Slider[] _sliders = new Slider[5];
        private readonly Text[] _valTexts = new Text[5];
        private GameObject _root;
        private Text _muteBtnText;
        private Text _statusText;
        private bool _syncing;

        private static readonly (AudioBus bus, string label)[] Rows =
        {
            (AudioBus.Master, "总音量"),
            (AudioBus.Music, "音　乐"),
            (AudioBus.Sfx, "音　效"),
            (AudioBus.Ambience, "环　境"),
            (AudioBus.Ui, "界　面"),
        };

        public bool IsOpen => _root != null && _root.activeSelf;

        public AudioSettingsPanel(UiSkin sharedSkin, RectTransform parent, Action onChanged = null)
        {
            _ownsSkin = sharedSkin == null;
            _skin = sharedSkin ?? new UiSkin();
            _onChanged = onChanged;
            Build(parent);
        }

        private void Build(RectTransform parent)
        {
            Image scrim = _skin.Img(parent, "AudioModalScrim", _skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(scrim.rectTransform);
            _root = scrim.gameObject;

            RectTransform panel = _skin.Box(scrim.transform, "AudioModal", UiSkin.LacquerSolid, UiSkin.Brass, 2.5f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(540f, 404f));

            Text title = _skin.Label(panel, "音 频 设 置", 22, UiSkin.BrassBright, TextAnchor.MiddleLeft, true, false);
            UiSkin.AnchorRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -14f), new Vector2(300f, 34f));

            Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.Crimson, Close, 15, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -13f), new Vector2(82f, 34f));

            float y = -68f;
            for (int i = 0; i < Rows.Length; i++)
            {
                AudioBus bus = Rows[i].bus;
                int slot = (int)bus;
                RectTransform row = _skin.CreateSliderRow(
                    panel,
                    "Row_" + bus,
                    Rows[i].label,
                    0.8f,
                    v =>
                    {
                        if (_syncing) return;
                        GameAudioManager mgr = GameAudioManager.Ensure();
                        mgr.SetVolume(bus, v, deferSave: true);
                        UpdateRowText(slot, v, mgr.IsMuted);
                        _onChanged?.Invoke();
                    },
                    out Slider sl,
                    out Text vt);
                row.anchorMin = new Vector2(0f, 1f);
                row.anchorMax = new Vector2(1f, 1f);
                row.pivot = new Vector2(0.5f, 1f);
                row.anchoredPosition = new Vector2(0f, y);
                row.sizeDelta = new Vector2(-44f, 40f);
                _sliders[slot] = sl;
                _valTexts[slot] = vt;
                y -= 46f;
            }

            _statusText = _skin.Label(panel, "", 13, UiSkin.Muted, TextAnchor.MiddleLeft, false, true);
            UiSkin.AnchorRect(_statusText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, y - 2f), new Vector2(496f, 34f));

            // Bottom action buttons
            var actGo = new GameObject("AudioActions");
            actGo.transform.SetParent(panel, false);
            var actRt = actGo.AddComponent<RectTransform>();
            actRt.anchorMin = new Vector2(0f, 0f);
            actRt.anchorMax = new Vector2(1f, 0f);
            actRt.pivot = new Vector2(0.5f, 0f);
            actRt.anchoredPosition = new Vector2(0f, 18f);
            actRt.sizeDelta = new Vector2(-40f, 40f);
            var hlg = actGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            Button muteBtn = _skin.Btn(actRt, "全部静音", UiSkin.Crimson, () =>
            {
                GameAudioManager.Ensure().ToggleMute();
                Refresh();
                _onChanged?.Invoke();
            }, 14, UiSkin.BrassBright);
            _muteBtnText = muteBtn.GetComponentInChildren<Text>();

            _skin.Btn(actRt, "试听音效", UiSkin.Jade, () =>
            {
                GameAudioManager mgr = GameAudioManager.Ensure();
                if (mgr.IsMuted) mgr.SetMuted(false);
                mgr.PlayTestPreview();
                Refresh();
                _onChanged?.Invoke();
            }, 14);

            _skin.Btn(actRt, "重载素材", UiSkin.Cobalt, () =>
            {
                GameAudioManager.Ensure().ReloadLibrary();
                Refresh();
            }, 14);

            _skin.Btn(actRt, "恢复默认", UiSkin.Slate, () =>
            {
                GameAudioManager.Ensure().ResetDefaults();
                Refresh();
                _onChanged?.Invoke();
            }, 14);

            _root.SetActive(false);
        }

        public void Open()
        {
            if (_root == null) return;
            _root.transform.SetAsLastSibling();
            _root.SetActive(true);
            Refresh();
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Close()
        {
            if (_root == null || !_root.activeSelf) return;
            _root.SetActive(false);
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Cancel);
        }

        public void Refresh()
        {
            GameAudioManager mgr = GameAudioManager.Ensure();
            _syncing = true;
            for (int i = 0; i < Rows.Length; i++)
            {
                int slot = (int)Rows[i].bus;
                float v = mgr.GetVolume(Rows[i].bus);
                if (_sliders[slot] != null) _sliders[slot].value = v;
                UpdateRowText(slot, v, mgr.IsMuted);
            }
            _syncing = false;

            if (_muteBtnText != null) _muteBtnText.text = mgr.IsMuted ? "取消静音" : "全部静音";
            if (_statusText != null)
            {
                _statusText.text = $"自定义素材：{mgr.CustomClipCount} 条（{mgr.CustomSlotCount} 槽） · 旧版 WAV：{mgr.LegacyClipCount} 条 · 替换目录 Tools/AudioRaw/";
            }
        }

        private void UpdateRowText(int slot, float slider01, bool muted)
        {
            if (_valTexts[slot] == null) return;
            if (muted || slider01 <= 0.001f)
            {
                _valTexts[slot].text = "静音";
                return;
            }
            int pct = Mathf.RoundToInt(slider01 * 100f);
            float db = GameAudioManager.LinearToDb(GameAudioManager.SliderToLinear(slider01));
            _valTexts[slot].text = $"{pct,3}% ({db:F0}dB)";
        }

        public void Dispose()
        {
            if (_root != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_root);
                else UnityEngine.Object.DestroyImmediate(_root);
                _root = null;
            }
            if (_ownsSkin) _skin?.Dispose();
        }
    }
}
