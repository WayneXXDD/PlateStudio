using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.Exd;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace PlateStudio;

internal sealed unsafe class PlateGame(IGameGui gui, IPlayerState player, IDataManager data) : IDesignHost
{
    private Func<ushort, byte>? component;
    public string UnavailableReason { get; private set; } = "";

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

        // The shortcut only opens the picker. Check ownership and page state at import time.
        var agent = AgentCharaCard.Instance();
        var active = agent != null && agent->IsAgentActive();
        var card = active ? agent->Data : null;
        var design = FindDesign(card);
        if (design != null) return Place(QuickMode.Design, design, player.ContentId);
        if (card == null || card->IsNotCreated || !agent->IsAddonShown()) return default;
        var owner = Attachment.CaptureOwner(player.ContentId, card->ContentId, card->CanEdit);
        if (owner == 0) return default;
        var view = VisibleById(agent->GetAddonId());
        if (view == null) return default;
        var capture = Place(QuickMode.Capture, view, owner);
        if (owner != player.ContentId) return card->EditAddonId == 0 ? capture : default;
        if (VisibleById(card->SelectOkAddonId) != null || VisibleById(card->PermissionSettingAddonId) != null ||
            VisibleById(card->InputSearchCommentAddonId) != null) return default;

        // The local plate can be visible alongside its ordinary edit menu. A stale ID
        // does not block the shortcut. The actual editors above keep their import actions.
        var menu = VisibleById(card->EditAddonId);
        if (menu == null || menu == view) return capture;
        if (!menu->Name.StartsWith("CharaCardEditMenu\0"u8) && !menu->Name.StartsWith("CharacterCardEditMenu\0"u8))
            return default;
        return capture with { MenuBounds = new(menu->X, menu->Y, menu->X + menu->RootNode->Width * menu->Scale,
            menu->Y + menu->RootNode->Height * menu->Scale) };
    }

    private static Attachment Place(QuickMode mode, AtkUnitBase* ui, ulong owner) =>
        new(mode, ui->Id, owner, new(ui->X, ui->Y),
            new(ui->RootNode->Width * ui->Scale, ui->RootNode->Height * ui->Scale));

    private static AtkUnitBase* VisibleById(uint id)
    {
        if (id is 0 or > ushort.MaxValue || AtkUnitManager.MemberFunctionPointers.GetAddonById == null)
            return null;
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return null;
        var ui = manager->GetAddonById((ushort)id);
        return Visible(ui) && ui->Id == id ? ui : null;
    }

    private AtkUnitBase* FindDesign(AgentCharaCard.Storage* card)
    {
        var named = gui.GetAddonByName<AtkUnitBase>("CharaCardDesignSetting"u8);
        if (Visible(named)) return named;
        if (card == null) return null;
        if (card->EditAddonId == 0 && !card->CanEdit) return null;
        var byLayoutName = gui.GetAddonByName<AtkUnitBase>("CharacterCardDesignSetting"u8);
        if (Visible(byLayoutName)) return byLayoutName;
        // The same ID slot is used for the menu, profile and portrait editors.
        // When looking up by ID, require the actual Edit Plate control hierarchy.
        var edit = VisibleById(card->EditAddonId);
        return edit != null && DesignLayout.Inspect(edit).IsDesignWindow ? edit : null;
    }

    private bool Block(string reason)
    {
        UnavailableReason = reason;
        return false;
    }

    private bool Ready(out AtkUnitBase* addon, out AgentCharaCard.Storage* card, out DesignSession session)
    {
        addon = null;
        card = null;
        session = default;
        UnavailableReason = "";
        if (!player.IsLoaded || gui.GameUiHidden) return Block("請先顯示遊戲介面。");
        var agent = AgentCharaCard.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->Data == null)
            return Block("請先開啟自己的冒險者名片，選擇 Edit Plate Design。");
        card = agent->Data;
        addon = FindDesign(card);
        if (addon == null) return Block("找不到 Edit Plate 視窗。請點名片選單的 Edit Plate Design。");
        if (!DesignLayout.CanEdit(player.ContentId, card))
            return Block("未確認為自己的可編輯名片，已停止匯入。");
        if (addon->Id == 0 || VisibleById(addon->Id) != addon)
            return Block("目前的 Edit Plate 視窗尚未就緒，請稍後再試。");
        if (addon->NumBlockingAddons != 0 || addon->CurrentDropDownOwnerNode != null ||
            Visible(gui.GetAddonByName<AtkUnitBase>("SelectYesno"u8)))
            return Block("請先關閉遊戲的下拉選單或確認視窗。");
        if (AtkUnitBase.MemberFunctionPointers.FireCallback == null || AtkUnitBase.MemberFunctionPointers.FireCallbackInt == null)
            return Block("遊戲版面預覽功能尚未就緒。");
        var layout = DesignLayout.Inspect(addon);
        if (!layout.IsDesignWindow) return Block("無法辨識 Edit Plate 的設計欄位，未變更名片。");
        if (!layout.CanApply) return Block("請關閉圖鑑並切回 Edit Plate 的 Design 頁面。");
        session = new(player.ContentId, addon->Id, (nint)card, (nint)addon);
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
        if (live.NumDecorations <= ids.Length && DesignSlots.Decode(live.BasePlate, live.TopBorder,
            live.BottomBorder, ids[..live.NumDecorations], card->InvertPortraitPlacement, component ??= Component, result))
            return true;
        return Block("無法讀取目前的名片裝飾，未套用版面。");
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
