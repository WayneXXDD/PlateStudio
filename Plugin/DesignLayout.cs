using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace PlateStudio;

// CharacterCardDesignSetting.uld: #17 owns the design and secondary pages,
// #20 owns the Base Plate and Accent rows. #2 is the separate gallery.
internal readonly record struct DesignLayout(bool IsDesignWindow, bool CanApply)
{
    // EditAddonId is shared with the card menu, portrait editor and profile editor.
    // Verify the current design window independently of that lookup hint.
    public static unsafe bool CanEdit(ulong player, AgentCharaCard.Storage* card) =>
        player != 0 && card != null && card->CanEdit && !card->IsNotCreated &&
        (card->ContentId == 0 || card->ContentId == player);

    public static unsafe DesignLayout Inspect(AtkUnitBase* window)
    {
        if (window == null || window->UldManager.NodeList == null) return default;
        AtkResNode* first = null;
        AtkResNode* last = null;
        var obstructed = false;
        foreach (var ptr in window->UldManager.Nodes)
        {
            var node = ptr.Value;
            if (node == null) continue;
            switch (node->NodeId)
            {
                case 28: first = node; break;
                case 70: last = node; break;
                case 2 or 79: obstructed |= Shown(node); break;
            }
        }
        if (first == null || last == null) return default;
        var page = first->ParentNode;
        if (page == null || page->NodeId != 20 || page != last->ParentNode ||
            page->ParentNode == null || page->ParentNode->NodeId != 17) return default;
        return new(true, !obstructed && Shown(page->ParentNode) && Shown(page) && Shown(first) && Shown(last));
    }

    private static unsafe bool Shown(AtkResNode* node) =>
        (node->NodeFlags & NodeFlags.Visible) != 0 && node->Color.A != 0;
}
