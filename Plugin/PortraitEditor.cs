using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using State = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentBannerEditorState;

namespace PlateStudio;

/// <summary>Only the live editor preview is changed. Final confirmation belongs to the game.</summary>
internal sealed unsafe class PortraitEditor : IDisposable
{
    private const string Window = "BannerEditor";
    private readonly IGameGui gui;
    private readonly IAddonLifecycle lifecycle;
    private Snapshot? undo;
    private bool disposed;

    // Addresses are compared as identity tokens only. Never dereference a pointer kept across frames.
    private readonly record struct Session(nint StateId, uint AddonId, uint ObjectId,
        State.EditorOpenType Type, int Gearset, byte Banner);
    private sealed record Snapshot(Session Session, PortraitLook Look, bool Dirty, bool Play, bool Head, bool Eyes);

    public PortraitEditor(IGameGui gameGui, IAddonLifecycle lifecycle)
    {
        gui = gameGui;
        this.lifecycle = lifecycle;
        lifecycle.RegisterListener(AddonEvent.PostSetup, Window, Reset);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, Window, Reset);
    }

    public bool CanUndo => undo != null;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        undo = null;
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, Window, Reset);
        lifecycle.UnregisterListener(AddonEvent.PostSetup, Window, Reset);
    }

    private void Reset(AddonEvent _, AddonArgs args) => undo = null;

    public bool TryApply(PortraitLook look, out string message) => Update(look, out message);
    public bool TryUndo(out string message) => Update(null, out message);

    private bool Update(PortraitLook? requested, out string message)
    {
        message = "請先開啟自己的肖像編輯器，等角色顯示後再試。";
        if (disposed) return false;
        var addon = gui.GetAddonByName<AddonBannerEditor>(Window);
        if (addon == null || !addon->IsReady || !addon->IsVisible) return false;
        var agent = AgentBannerEditor.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->GetAddonId() != addon->Id) return false;
        var state = agent->EditorState;
        if (state == null || state->AgentBannerEditor != agent || state->CharaView == null) return false;
        var view = state->CharaView;
        if (view->Camera == null || !(view->CharacterLoaded || view->CharaViewPortraitCharacterLoaded)) return false;

        var session = new Session((nint)state, addon->Id, view->ClientObjectId, state->OpenType,
            state->OpenerEnabledGearsetIndex, state->BannerEntry.BannerId);
        if (undo?.Session != session) undo = null;
        var restore = requested == null ? undo : null;
        if (requested == null && restore == null)
        {
            message = "目前這個肖像沒有可還原的預覽。";
            return false;
        }

        message = "請關閉肖像編輯器的選單或確認視窗，等控制項載入完成後再試。";
        if (state->CloseDialogAddonId > 0 || addon->NumBlockingAddons != 0 ||
            addon->PlayAnimationCheckbox == null || addon->HeadFacingCameraCheckbox == null ||
            addon->EyesFacingCameraCheckbox == null || addon->NumPresets <= 0 || addon->Dropdowns.Length < 6)
            return false;
        for (var i = 0; i < 6; i++)
        {
            var menu = addon->Dropdowns[i].Dropdown;
            // A hidden tab may not yet have populated its list. Check row bounds only
            // for the controls this particular preview needs to change.
            if (menu == null || menu->IsOpen || menu->List == null) return false;
        }

        if (!BindingsReady())
        {
            message = "遊戲肖像編輯功能尚未就緒，請確認 Dalamud 版本。";
            return false;
        }

        ExportedPortraitData before = default;
        view->ExportPortraitData(&before);
        var original = new PortraitLook(before, state->BannerEntry.BannerFrame, state->BannerEntry.BannerDecoration);
        var target = restore?.Look ?? requested.GetValueOrDefault();
        if (!original.IsUsable() || !target.IsUsable() ||
            !SyncSliders(addon, before, false) || !SyncSliders(addon, target.Data, false))
        {
            message = "肖像座標、動畫或滑桿數值超出編輯器範圍，未套用。";
            return false;
        }

        // Resolve the editor's actual menus before changing anything. Preserve an unavailable
        // field instead of substituting row zero or trying to unlock inaccessible resources.
        Span<int> selections = stackalloc int[6];
        selections.Fill(-1);
        var skipped = new List<string>();
        target = Resolve(state, addon, original, target, selections, skipped);
        if (restore != null && skipped.Count != 0)
        {
            message = $"目前無法還原{string.Join("、", skipped)}，未更動預覽。";
            return false;
        }
        if (target.Equals(original) && restore == null)
        {
            message = skipped.Count == 0 ? "目前的肖像已相同。" : $"其餘項目相同。未解鎖或不適用的{string.Join("、", skipped)}保留原值。";
            return false;
        }

        var next = target.Data;
        if (selections[1] >= 0 || selections[2] >= 0 || selections[3] >= 0)
        {
            var preset = state->GetPresetIndex(next.BannerBg, target.Frame, target.Decoration);
            if (preset >= addon->NumPresets || addon->Dropdowns[0].Dropdown->List->ListLength <= 0)
            {
                message = "請等肖像編輯器的設計預設載入完成後再試。";
                return false;
            }
            selections[0] = preset < 0 ? addon->NumPresets - 1 : preset;
        }

        undo = new Snapshot(session, original, state->HasDataChanged, addon->PlayAnimationCheckbox->IsChecked,
            addon->HeadFacingCameraCheckbox->IsChecked, addon->EyesFacingCameraCheckbox->IsChecked);
        // Work exclusively through the preview and controls. Do not modify gear or the saved banner module.
        if (selections[2] >= 0) state->SetFrame(target.Frame);
        if (selections[3] >= 0) state->SetAccent(target.Decoration);
        view->ImportPortraitData(&next);
        for (var i = 5; i >= 0; i--)
        {
            var index = selections[i];
            if (index < 0) continue;
            var menu = addon->Dropdowns[i].Dropdown;
            // The game's custom preset is hidden until a non-standard combination is used.
            if (i == 0 && index >= menu->List->ListLength) menu->List->SetItemCount(addon->NumPresets);
            menu->SelectItem(index);
        }
        SyncSliders(addon, next, true);
        addon->PlayAnimationCheckbox->IsChecked = restore?.Play ?? false;
        addon->HeadFacingCameraCheckbox->IsChecked = restore?.Head ?? false;
        addon->EyesFacingCameraCheckbox->IsChecked = restore?.Eyes ?? false;
        if (restore is { Play: true }) view->ToggleAnimationPlayback(false);
        state->SetHasChanged(restore?.Dirty ?? true);
        if (restore != null) undo = null;
        message = restore != null ? "已還原上一次套用前的肖像預覽。"
            : skipped.Count != 0 ? $"已預覽。未解鎖或不適用的{string.Join("、", skipped)}保留原值。請在遊戲內確認後儲存。"
            : "已套用至預覽，請在遊戲內確認後儲存。";
        return true;
    }

    private static bool BindingsReady() =>
        CharaViewPortrait.MemberFunctionPointers.ExportPortraitData != null &&
        CharaViewPortrait.MemberFunctionPointers.ImportPortraitData != null &&
        CharaViewPortrait.MemberFunctionPointers.ToggleAnimationPlayback != null &&
        State.MemberFunctionPointers.SetFrame != null && State.MemberFunctionPointers.SetAccent != null &&
        State.MemberFunctionPointers.GetPresetIndex != null && State.MemberFunctionPointers.SetHasChanged != null &&
        AtkComponentDropDownList.MemberFunctionPointers.SelectItem != null &&
        AtkComponentButton.MemberFunctionPointers.SetChecked != null &&
        AtkComponentList.MemberFunctionPointers.SetItemCount != null &&
        AtkComponentSlider.MemberFunctionPointers.SetValue != null;

    private static PortraitLook Resolve(State* state, AddonBannerEditor* addon, PortraitLook old,
        PortraitLook wanted, Span<int> indices, List<string> skipped)
    {
        var next = wanted.Data;
        var frame = wanted.Frame;
        var accent = wanted.Decoration;
        if (!Choose(addon, 1, &state->Backgrounds, next.BannerBg, old.Data.BannerBg, indices))
        {
            next.BannerBg = old.Data.BannerBg;
            skipped.Add("背景");
        }
        if (!Choose(addon, 2, &state->Frames, frame, old.Frame, indices))
        {
            frame = old.Frame;
            skipped.Add("外框");
        }
        if (!Choose(addon, 3, &state->Accents, accent, old.Decoration, indices))
        {
            accent = old.Decoration;
            skipped.Add("裝飾");
        }
        if (!Choose(addon, 4, &state->Poses, next.BannerTimeline, old.Data.BannerTimeline, indices))
        {
            next.BannerTimeline = old.Data.BannerTimeline;
            next.AnimationProgress = old.Data.AnimationProgress;
            skipped.Add("動作與時間");
        }
        if (!Choose(addon, 5, &state->Expressions, next.Expression, old.Data.Expression, indices))
        {
            next.Expression = old.Data.Expression;
            skipped.Add("表情");
        }
        return new PortraitLook(next, frame, accent);
    }

    private static bool Choose(AddonBannerEditor* addon, int slot, State.Dataset* options,
        ushort requested, ushort current, Span<int> indices)
    {
        if (requested == current) return true;
        // Expressions use the full sorted menu, the other controls list only unlocked rows.
        var sorted = slot == 5;
        var items = sorted ? options->SortedEntries : options->UnlockedEntries;
        var count = sorted ? options->SortedEntriesCount : options->UnlockedEntriesCount;
        var capacity = sorted ? options->MaxSortedEntriesCount : options->MaxUnlockedEntriesCount;
        if (items == null || count > capacity || count > ushort.MaxValue) return false;
        for (var i = 0; i < count; i++)
        {
            var entry = items[i];
            if (entry == null || entry->Row == 0 || entry->RowId != requested) continue;
            if (entry->BannerConditionUnlockState != 0 || (slot == 4 && !entry->ClassJobMatches) ||
                i >= addon->Dropdowns[slot].Dropdown->List->ListLength) return false;
            indices[slot] = i;
            return true;
        }
        return false;
    }

    private static bool SyncSliders(AddonBannerEditor* ui, ExportedPortraitData data, bool apply)
    {
        static bool Slider(AtkComponentSlider* slider, int value, bool write)
        {
            if (slider == null || value < slider->MinValue || value > slider->MaxValue) return false;
            if (write && slider->Value != value) slider->SetValue(value, false);
            return true;
        }

        return Slider(ui->ImageRotation, data.ImageRotation, apply) &&
               Slider(ui->CameraZoomSlider, data.CameraZoom, apply) &&
               Slider(ui->AmbientLightingBrightnessSlider, data.AmbientLightingBrightness, apply) &&
               Slider(ui->AmbientLightingColorRedSlider, data.AmbientLightingColorRed, apply) &&
               Slider(ui->AmbientLightingColorGreenSlider, data.AmbientLightingColorGreen, apply) &&
               Slider(ui->AmbientLightingColorBlueSlider, data.AmbientLightingColorBlue, apply) &&
               Slider(ui->DirectionalLightingBrightnessSlider, data.DirectionalLightingBrightness, apply) &&
               Slider(ui->DirectionalLightingColorRedSlider, data.DirectionalLightingColorRed, apply) &&
               Slider(ui->DirectionalLightingColorGreenSlider, data.DirectionalLightingColorGreen, apply) &&
               Slider(ui->DirectionalLightingColorBlueSlider, data.DirectionalLightingColorBlue, apply) &&
               Slider(ui->DirectionalLightingVerticalAngleSlider, data.DirectionalLightingVerticalAngle, apply) &&
               Slider(ui->DirectionalLightingHorizontalAngleSlider, data.DirectionalLightingHorizontalAngle, apply);
    }
}
