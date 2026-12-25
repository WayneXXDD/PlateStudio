using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateStudio;

internal static unsafe class PlateCapture
{
    // The agent owns this pointer. Only use it on the current UI callback, never across frames.
    internal static bool TryGetStorage(out AgentCharaCard.Storage* storage, out string error)
    {
        storage = null;
        var agent = AgentCharaCard.Instance();
        if (agent == null || !agent->IsAgentActive() || !agent->IsAddonShown())
        {
            error = "請先打開要擷取的冒險者名片。";
            return false;
        }

        var source = agent->Data;
        if (source != null && source->IsNotCreated)
        {
            error = "這張名片尚未建立。";
            return false;
        }

        if (source == null || source->PortraitTexture == null ||
            !(source->CharaView.CharaViewPortraitCharacterLoaded || source->CharaView.CharacterLoaded))
        {
            error = "請等名片上的角色與肖像完整顯示後再擷取。";
            return false;
        }

        storage = source;
        error = string.Empty;
        return true;
    }

    public static bool TryCapture(out PortraitLook look, out PlateStyle? design, out string error)
    {
        look = default;
        design = null;
        if (!TryGetStorage(out var source, out error))
            return false;

        // Copy only the preset and visual IDs. No player identity, appearance, or gear is retained.
        var data = source->PortraitData;
        data.BannerBg = source->BannerBg;
        var snapshot = new PortraitLook(data, source->BannerFrame, source->BannerDecoration);
        // Some views may only have a usable camera in the rendered CharaView.
        // Never call a native export before both the character and camera are ready.
        if (!snapshot.IsUsable() && source->CharaView.Camera != null &&
            CharaViewPortrait.MemberFunctionPointers.ExportPortraitData != null)
        {
            ExportedPortraitData visible = default;
            source->CharaView.ExportPortraitData(&visible);
            visible.BannerBg = source->BannerBg;
            snapshot = snapshot with { Data = visible };
        }
        if (!snapshot.IsUsable())
        {
            error = "這張名片的肖像資料不完整，請重新開啟名片再試一次。";
            return false;
        }

        ref var plate = ref source->PlateDesign;
        var ids = plate.Decorations;
        if (plate.NumDecorations > ids.Length)
        {
            error = "名片裝飾數量異常，請重新開啟名片再試一次。";
            return false;
        }

        design = new PlateStyle(plate.BasePlate, plate.TopBorder, plate.BottomBorder,
            ids[..plate.NumDecorations].ToArray(), source->InvertPortraitPlacement);
        look = snapshot;
        return true;
    }
}
