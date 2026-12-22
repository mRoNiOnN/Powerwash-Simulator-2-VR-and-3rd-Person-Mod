using Il2CppFuturLab;
using Il2CppFuturLab.PW2;
using Il2CppFuturLab.PW2.UI;
using Il2CppFuturLab.Settings;
using Il2CppInterop.Runtime;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;

namespace PowerWashVR.Game;

// Without VR (SteamVR not running, or no headset), the game's own settings
// keep two rows of the mod's, first on the General page: "Auto Detect SteamVR"
// and "Third Person". Each is a copy of one of the game's toggle rows with its
// setting binding removed; the mouse or pad toggles it as usual and the value
// is read back here twice a second.
internal sealed class FlatSettings
{
    private const string Label = "Auto Detect SteamVR";

    private readonly MelonLogger.Instance log;
    private float nextCheck;

    private sealed class ToggleRow
    {
        internal string Label = "";
        internal string Note = "";
        internal Func<Settings, bool> Get = null!;
        internal Action<Settings, bool> Set = null!;
        internal GameObject? Row;
        internal UnityEngine.UI.Toggle? Toggle;
        internal TextMeshProUGUI? Text;
        internal float LastFlip = -1f;
        internal bool Failed;
    }

    // In the order they appear.
    private readonly ToggleRow[] toggles =
    {
        new()
        {
            Label = "Auto Detect SteamVR", Note = " (takes effect next start)",
            Get = s => s.AutoDetectSteamVR, Set = (s, value) => s.SetAutoDetectSteamVR(value),
        },
        new()
        {
            Label = "Third Person",
            Get = s => s.ThirdPerson, Set = (s, value) => s.SetThirdPerson(value),
        },
    };

    internal FlatSettings(MelonLogger.Instance log)
    {
        this.log = log;
    }

    // Third person is for flat play only: its row is put away in VR.
    internal void HideForVr()
    {
        var row = toggles[1].Row;
        if (row is not null && row != null && row.activeSelf)
            row.SetActive(false);
    }

    // FSR 1 for flat play: a dropdown first on the game's Video page, off
    // by default, applied straight away (and again if the game swaps its
    // render pipeline, which a quality change does).
    private const string FsrLabel = "FSR 1";
    private static readonly string[] FsrOptions = { "Off", "Ultra Quality", "Quality", "Balanced", "Performance" };
    private GameObject? fsrRow;
    private Il2CppTMPro.TMP_Dropdown? fsrDropdown;
    private TextMeshProUGUI? fsrText;
    private float nextFsrCheck;
    private bool fsrApplied, fsrFailed;

    private void UpdateFsr(Settings settings, float now)
    {
        if (now >= nextFsrCheck)
        {
            nextFsrCheck = now + 2f;
            var want = Settings.FsrScale(settings.FlatFsr);
            var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline
                ?.TryCast<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>();
            var onNow = urp is not null && urp != null && urp.upscalingFilter == UnityEngine.Rendering.Universal.UpscalingFilterSelection.FSR
                && Mathf.Abs(urp.renderScale - want) < 1e-3f;
            if (want > 0f && !onNow)
                RenderTweaks.ApplyFsr(want, log);
            else if (want <= 0f && fsrApplied)
                RenderTweaks.ApplyFsr(0f, log);
            fsrApplied = want > 0f;
        }

        if (fsrRow is not null && fsrRow != null)
        {
            if (fsrText is not null && fsrText != null && fsrText.text != FsrLabel)
                fsrText.text = FsrLabel;
            if (fsrDropdown is not null && fsrDropdown != null)
            {
                var index = fsrDropdown.value;
                if (index != settings.FlatFsr && index >= 0 && index < FsrOptions.Length)
                {
                    settings.SetFlatFsr(index);
                    log.Msg($"settings: {FsrLabel} -> {FsrOptions[index]}");
                    nextFsrCheck = 0f;
                }
            }

            FirstIn(fsrRow);
            return;
        }

        if (fsrFailed)
            return;
        var anchor = Row(SettingType.RenderScale);
        if (anchor is null || !anchor.gameObject.activeInHierarchy)
            return;
        BuildFsr(anchor, settings);
    }

    private void BuildFsr(SettingUIElement anchor, Settings settings)
    {
        SettingDropdown? template = null;
        var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<SettingDropdown>());
        for (var index = 0; all is not null && index < all.Length; index++)
        {
            var candidate = all[index]?.TryCast<SettingDropdown>();
            if (candidate is not null && candidate != null && candidate.gameObject.scene.IsValid() && candidate.m_dropdown is { } d && d != null
                && candidate.TryCast<SettingLanguageDropdown>() is null && !candidate.gameObject.name.StartsWith("PowerWashVR", StringComparison.Ordinal))
            {
                template = candidate;
                break;
            }
        }

        if (template is null)
            return;

        var holder = new GameObject("PowerWashVR Holder");
        holder.SetActive(false);
        try
        {
            var copy = UnityEngine.Object.Instantiate(template.gameObject, holder.transform, false);
            copy.name = $"PowerWashVR {FsrLabel}";
            var element = copy.GetComponent<SettingUIElement>();
            fsrText = element?.m_option?.GetComponent<TextMeshProUGUI>();
            fsrDropdown = element?.TryCast<SettingDropdown>()?.m_dropdown;
            var bound = copy.GetComponentsInChildren<SettingUIElement>(true);
            for (var index = 0; bound is not null && index < bound.Length; index++)
                UnityEngine.Object.DestroyImmediate(bound[index]);
            var localizers = copy.GetComponentsInChildren<UnityEngine.Localization.Components.LocalizeStringEvent>(true);
            for (var index = 0; localizers is not null && index < localizers.Length; index++)
                UnityEngine.Object.DestroyImmediate(localizers[index]);

            copy.transform.SetParent(anchor.transform.parent, false);
            copy.SetActive(true);
            if (fsrText is not null && fsrText != null)
                fsrText.text = FsrLabel;
            if (fsrDropdown is not null && fsrDropdown != null)
            {
                fsrDropdown.ClearOptions();
                var options = new Il2CppSystem.Collections.Generic.List<string>();
                foreach (var option in FsrOptions)
                    options.Add(option);
                fsrDropdown.AddOptions(options);
                fsrDropdown.interactable = true;
                fsrDropdown.SetValueWithoutNotify(settings.FlatFsr);
            }

            fsrRow = copy;
            FirstIn(copy);
            log.Msg($"settings: \"{FsrLabel}\" added to the game's Video settings (copied from \"{template.name}\")");
        }
        catch (Exception exception)
        {
            fsrFailed = true;
            log.Msg($"settings: {FsrLabel} row not added ({exception.GetType().Name}: {exception.Message})");
        }
        finally
        {
            UnityEngine.Object.Destroy(holder);
        }
    }

    // First among the setting rows of its list.
    private static void FirstIn(GameObject node)
    {
        var parent = node.transform.parent;
        if (parent is null)
            return;
        for (var index = 0; index < parent.childCount; index++)
        {
            var child = parent.GetChild(index);
            if (child is null || child == null || child.Pointer == node.transform.Pointer)
                continue;
            if (child.GetComponent<SettingUIElement>() is not null)
            {
                if (node.transform.GetSiblingIndex() > index)
                    node.transform.SetSiblingIndex(index);
                return;
            }
        }
    }

    internal void Update(Settings settings)
    {
        // Clicks: a copied row lost the game's click handling with its
        // setting binding, so a click on the row (anywhere on it) flips the
        // value here.
        foreach (var item in toggles)
        {
            var row = item.Row;
            if (row is null || row == null || !row.activeInHierarchy)
                continue;
            try
            {
                if (UnityEngine.Input.GetMouseButtonDown(0) && Over(row, UnityEngine.Input.mousePosition))
                    Flip(item, settings);
            }
            catch
            {
                // No legacy mouse input: the toggle's own click is read below.
            }
        }

        var now = Time.unscaledTime;
        if (now < nextCheck)
            return;
        nextCheck = now + 0.5f;
        try
        {
            UpdateFsr(settings, now);
        }
        catch (Exception exception)
        {
            if (!fsrFailed)
            {
                fsrFailed = true;
                log.Msg($"settings: {FsrLabel} failed ({exception.GetType().Name}: {exception.Message})");
            }
        }

        foreach (var item in toggles)
        {
            try
            {
                Sync(item, settings);
            }
            catch (Exception exception)
            {
                if (!item.Failed)
                {
                    item.Failed = true;
                    log.Msg($"settings: {item.Label} row not added ({exception.GetType().Name}: {exception.Message})");
                }
            }
        }
    }

    private void Sync(ToggleRow item, Settings settings)
    {
        var row = item.Row;
        if (row is null || row == null)
        {
            // Only while the General page (one of its rows) is on screen.
            var anchor = GeneralRow();
            if (anchor is not null)
                Build(item, anchor, settings);
            return;
        }

        if (!row.activeSelf)
            row.SetActive(true);
        var text = item.Text;
        if (text is not null && text != null && text.text != item.Label)
            text.text = item.Label;

        var toggle = item.Toggle;
        var value = item.Get(settings);
        if (toggle is not null && toggle != null && toggle.isOn != value)
        {
            // Just flipped by a click here: the toggle shows that.
            if (Time.unscaledTime - item.LastFlip < 0.6f)
                toggle.SetIsOnWithoutNotify(value);
            else
            {
                // Toggled by the toggle's own click (pad or mouse).
                item.Set(settings, toggle.isOn);
                log.Msg($"settings: {item.Label} -> {(toggle.isOn ? "On" : "Off")}{item.Note}");
            }
        }

        First(row);
    }

    private void Flip(ToggleRow item, Settings settings)
    {
        // One click may also reach the toggle itself: one flip per click.
        if (Time.unscaledTime - item.LastFlip < 0.2f)
            return;
        item.LastFlip = Time.unscaledTime;
        var value = !item.Get(settings);
        item.Set(settings, value);
        if (item.Toggle is { } toggle && toggle != null)
            toggle.SetIsOnWithoutNotify(value);
        log.Msg($"settings: {item.Label} -> {(value ? "On" : "Off")}{item.Note}");
    }

    private static bool Over(GameObject row, Vector3 screen)
    {
        var rect = row.transform.TryCast<RectTransform>();
        if (rect is null)
            return false;
        var canvas = row.GetComponentInParent<Canvas>();
        var root = canvas is not null && canvas != null ? canvas.rootCanvas : null;
        var camera = root is not null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint(rect, new Vector2(screen.x, screen.y), camera);
    }

    // First on the General page: before every one of the game's rows there.
    private static void First(GameObject row)
    {
        var parent = row.transform.parent;
        if (parent is null)
            return;
        var first = -1;
        for (var index = 0; index < parent.childCount; index++)
        {
            var child = parent.GetChild(index);
            if (child is null || child == null || child.Pointer == row.transform.Pointer)
                continue;
            if (child.GetComponent<SettingUIElement>() is not null)
            {
                first = index;
                break;
            }
        }

        if (first >= 0 && row.transform.GetSiblingIndex() > first)
            row.transform.SetSiblingIndex(first);
    }

    private void Build(ToggleRow item, SettingUIElement anchor, Settings settings)
    {
        SettingToggle? template = null;
        var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<SettingToggle>());
        for (var index = 0; all is not null && index < all.Length; index++)
        {
            var candidate = all[index]?.TryCast<SettingToggle>();
            if (candidate is not null && candidate != null && candidate.gameObject.scene.IsValid()
                && candidate.m_toggle is { } t && t != null && !candidate.gameObject.name.StartsWith("PowerWashVR", StringComparison.Ordinal))
            {
                template = candidate;
                break;
            }
        }

        if (template is null)
            return;

        var holder = new GameObject("PowerWashVR Holder");
        holder.SetActive(false);
        try
        {
            var copy = UnityEngine.Object.Instantiate(template.gameObject, holder.transform, false);
            copy.name = $"PowerWashVR {item.Label}";
            var element = copy.GetComponent<SettingUIElement>();
            var text = element?.m_option?.GetComponent<TextMeshProUGUI>();
            var toggle = element?.TryCast<SettingToggle>()?.m_toggle;
            var bound = copy.GetComponentsInChildren<SettingUIElement>(true);
            for (var index = 0; bound is not null && index < bound.Length; index++)
                UnityEngine.Object.DestroyImmediate(bound[index]);
            var localizers = copy.GetComponentsInChildren<UnityEngine.Localization.Components.LocalizeStringEvent>(true);
            for (var index = 0; localizers is not null && index < localizers.Length; index++)
                UnityEngine.Object.DestroyImmediate(localizers[index]);

            copy.transform.SetParent(anchor.transform.parent, false);
            copy.transform.SetSiblingIndex(anchor.transform.GetSiblingIndex() + 1);
            copy.SetActive(true);
            if (text is not null && text != null)
                text.text = item.Label;
            if (toggle is not null && toggle != null)
            {
                toggle.interactable = true;
                toggle.SetIsOnWithoutNotify(item.Get(settings));
            }

            item.Row = copy;
            item.Text = text;
            item.Toggle = toggle;
            First(copy);
            log.Msg($"settings: \"{item.Label}\" added to the game's General settings (copied from \"{template.name}\")");
        }
        finally
        {
            UnityEngine.Object.Destroy(holder);
        }
    }

    private static readonly SettingType[] GeneralRows =
    {
        SettingType.Language, SettingType.HudPrompts, SettingType.ReticleVisibility,
        SettingType.TaskMarkers, SettingType.AutoSave, SettingType.Crossplay,
    };

    // One look over the rows on screen for any of the General page's.
    private static SettingUIElement? GeneralRow()
    {
        var rows = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<SettingUIElement>());
        for (var index = 0; rows is not null && index < rows.Length; index++)
        {
            var row = rows[index]?.TryCast<SettingUIElement>();
            if (row is not null && row != null && Array.IndexOf(GeneralRows, row.m_type) >= 0 && row.gameObject.activeInHierarchy)
                return row;
        }

        return null;
    }

    private static SettingUIElement? Row(SettingType type)
    {
        var rows = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<SettingUIElement>());
        for (var index = 0; rows is not null && index < rows.Length; index++)
        {
            var row = rows[index]?.TryCast<SettingUIElement>();
            if (row is not null && row != null && row.m_type == type)
                return row;
        }

        return null;
    }
}
