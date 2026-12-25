using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.Exd;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace PlateStudio;

internal sealed unsafe class PlateGame(IGameGui gui, IPlayerState player, IDataManager data) : IDesignHost
{
    internal const string DesignWindow = "CharaCardDesignSetting";
    private Func<ushort, byte>? component;

    private static bool Visible(AtkUnitBase* addon) =>
        addon != null && addon->IsReady && addon->IsVisible && addon->RootNode != null;

    // Only value types leave this frame. In particular no game node is cached by the overlay.
    public Attachment Find()
    {
        if (!player.IsLoaded || gui.GameUiHidden) return default;
        var banner = AgentBannerEditor.Instance();
        if (banner != null && banner->IsAgentActive())
        {
            var portrait = gui.GetAddonByName<AtkUnitBase>("BannerEditor"u8);
            if (Visible(portrait) && portrait->Id == banner->GetAddonId())
                return Place(QuickMode.Portrait, portrait, player.ContentId);
        }

        var agent = AgentCharaCard.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->Data == null) return default;
        var card = agent->Data;
        if (card->CanEdit)
        {
            var design = gui.GetAddonByName<AtkUnitBase>(DesignWindow);
            if (Visible(design) && OwnEditor(card, design))
                return Place(QuickMode.Design, design, player.ContentId) with { Hidden = !DesignPage(design) };
            return default;
        }
        if (!Attachment.OtherPlayer(player.ContentId, card->ContentId, card->CanEdit, card->EditAddonId)
            || card->IsNotCreated || !agent->IsAddonShown()) return default;
        var id = agent->GetAddonId();
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null || id is 0 or > ushort.MaxValue ||
            AtkUnitManager.MemberFunctionPointers.GetAddonById == null) return default;
        var view = manager->GetAddonById((ushort)id);
        return Visible(view) && view->Id == id ? Place(QuickMode.Capture, view, card->ContentId) : default;
    }

    private static Attachment Place(QuickMode mode, AtkUnitBase* ui, ulong owner) =>
        new(mode, ui->Id, owner, new(ui->X, ui->Y),
            new(ui->RootNode->Width * ui->Scale, ui->RootNode->Height * ui->Scale));

    private bool OwnEditor(AgentCharaCard.Storage* card, AtkUnitBase* addon) =>
        card->CanEdit && !card->IsNotCreated && card->EditAddonId == addon->Id &&
        player.ContentId != 0 && (card->ContentId == 0 || card->ContentId == player.ContentId);

    private static bool OnPage(AtkUnitBase* window, uint nodeId)
    {
        var page = window->GetNodeById(nodeId);
        return page != null && page->IsVisible();
    }

    // CharacterCardDesignSetting.uld: #17 hosts #20 (design) and #79 (other page), #2 is the gallery.
    private static bool DesignPage(AtkUnitBase* window) =>
        AtkUnitBase.MemberFunctionPointers.GetNodeById != null && AtkResNode.MemberFunctionPointers.IsVisible != null &&
        OnPage(window, 17) && OnPage(window, 20) && !OnPage(window, 2) && !OnPage(window, 79);

    private bool Ready(out AtkUnitBase* addon, out AgentCharaCard.Storage* card, out DesignSession session)
    {
        addon = null;
        card = null;
        session = default;
        if (!player.IsLoaded || gui.GameUiHidden) return false;
        var agent = AgentCharaCard.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->Data == null) return false;
        card = agent->Data;
        addon = gui.GetAddonByName<AtkUnitBase>(DesignWindow);
        if (!Visible(addon) || !OwnEditor(card, addon) || addon->NumBlockingAddons != 0 ||
            addon->CurrentDropDownOwnerNode != null || Visible(gui.GetAddonByName<AtkUnitBase>("SelectYesno"u8)) ||
            AtkUnitBase.MemberFunctionPointers.FireCallback == null || AtkUnitBase.MemberFunctionPointers.FireCallbackInt == null ||
            !DesignPage(addon))
            return false;
        session = new(player.ContentId, addon->Id, (nint)card);
        return true;
    }

    public byte Component(ushort id) =>
        data.GetExcelSheet<CharaCardDecoration>().GetRowOrDefault(id)?.Component ?? 0;

    public bool Available(int slot, ushort id)
    {
        if (id == 0) return slot is > 0 and < DesignSlots.Flip;
        uint key;
        if (slot == 0)
        {
            if (data.GetExcelSheet<CharaCardBase>().GetRowOrDefault(id) is not { } row ||
                row.Image == 0 || row.SortKey == 0) return false;
            key = row.UnlockCondition.RowId;
        }
        else if (slot is 1 or 2)
        {
            if (data.GetExcelSheet<CharaCardHeader>().GetRowOrDefault(id) is not { } row ||
                (slot == 1 ? row.TopImage : row.BottomImage) == 0 || row.Name.IsEmpty) return false;
            key = row.UnlockCondition.RowId;
        }
        else
        {
            if (slot is < 3 or > 7 || data.GetExcelSheet<CharaCardDecoration>().GetRowOrDefault(id) is not { } row ||
                row.Component != slot - 2 || row.Image == 0 || row.SortKey == 0) return false;
            key = row.UnlockCondition.RowId;
        }
        if (key == 0) return true;
        var sheet = data.GetExcelSheet<BannerCondition>();
        if (key >= sheet.Count || sheet.GetRowAt((int)key).RowId != key ||
            ExdModule.MemberFunctionPointers.GetBannerConditionByIndex == null ||
            ExdModule.MemberFunctionPointers.GetBannerConditionUnlockState == null) return false;
        var requirement = ExdModule.GetBannerConditionByIndex(key);
        return requirement != null && ExdModule.GetBannerConditionUnlockState(requirement) == 0;
    }

    public bool Read(Span<ushort> result, out DesignSession session)
    {
        if (!Ready(out _, out var card, out session)) return false;
        ref var live = ref card->PlateDesign;
        var ids = live.Decorations;
        return live.NumDecorations <= ids.Length && DesignSlots.Decode(live.BasePlate, live.TopBorder,
            live.BottomBorder, ids[..live.NumDecorations], card->InvertPortraitPlacement, component ??= Component, result);
    }

    public bool Preview(DesignSession expected, int slot, ushort value)
    {
        if (!Ready(out var ui, out _, out var now) || expected != now) return false;
        if (slot == DesignSlots.Flip)
        {
            if (value > 1) return false;
            ui->FireCallbackInt(value + 1);
        }
        else
        {
            if (slot is < 0 or >= DesignSlots.Flip || !Available(slot, value)) return false;
            // Native picker accepts (select, one-based field, sheet row ID), never a menu index.
            var args = stackalloc AtkValue[3];
            args[0] = new() { Type = AtkValueType.Int, Int = 0 };
            args[1] = new() { Type = AtkValueType.Int, Int = slot + 1 };
            args[2] = new() { Type = AtkValueType.Int, Int = value };
            ui->FireCallback(3, args, false);
        }
        return true; // The next frame must independently confirm the new ID before moving on.
    }
}
