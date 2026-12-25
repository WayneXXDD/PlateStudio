using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace PlateStudio;

// Resolve row labels once per selection. IDs remain usable when the client lacks a localized name.
internal sealed class Labels(IDataManager data)
{
    public List<(string Label, string Text)> Portrait { get; } = [];
    public List<(string Label, string Text)> Plate { get; } = [];

    private static string Row(ushort id, Func<string?> name)
    {
        try
        {
            var text = name()?.Trim();
            if (!string.IsNullOrWhiteSpace(text)) return $"{text}  ·  {id}";
        }
        catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            // Some clients have no text row for the default appearance.
        }
        return $"ID {id}";
    }

    public string Summary(Entry entry, QuickMode mode)
    {
        if (mode == QuickMode.Design && entry.Style is { } card)
            return "底版  " + Row(card.BasePlate, () => data.GetExcelSheet<CharaCardBase>()
                .GetRowOrDefault(card.BasePlate)?.Name.ExtractText());
        var id = entry.Portrait.Data.BannerBg;
        return "背景  " + Row(id, () => data.GetExcelSheet<BannerBg>().GetRowOrDefault(id)?.Name.ExtractText());
    }

    public void Select(Entry? entry)
    {
        Portrait.Clear();
        Plate.Clear();
        if (entry == null) return;
        var look = entry.Portrait;
        var p = look.Data;
        Portrait.Add(("動作", Row(p.BannerTimeline, () => data.GetExcelSheet<BannerTimeline>().GetRowOrDefault(p.BannerTimeline)?.Name.ExtractText())));
        Portrait.Add(("表情", Row(p.Expression, () => data.GetExcelSheet<BannerFacial>().GetRowOrDefault(p.Expression)?.Emote.ValueNullable?.Name.ExtractText())));
        Portrait.Add(("背景", Row(p.BannerBg, () => data.GetExcelSheet<BannerBg>().GetRowOrDefault(p.BannerBg)?.Name.ExtractText())));
        Portrait.Add(("相框", Row(look.Frame, () => data.GetExcelSheet<BannerFrame>().GetRowOrDefault(look.Frame)?.Name.ExtractText())));
        Portrait.Add(("裝飾", Row(look.Decoration, () => data.GetExcelSheet<BannerDecoration>().GetRowOrDefault(look.Decoration)?.Name.ExtractText())));
        Portrait.Add(("鏡頭", $"縮放 {p.CameraZoom}    旋轉 {p.ImageRotation}°"));
        Portrait.Add(("照明", $"直射 {p.DirectionalLightingBrightness}    環境 {p.AmbientLightingBrightness}"));
        if (entry.Style is not { } card) return;
        Span<ushort> layout = stackalloc ushort[DesignSlots.Count];
        var sheet = data.GetExcelSheet<CharaCardDecoration>();
        if (!DesignSlots.Decode(card, id => sheet.GetRowOrDefault(id)?.Component ?? 0, layout))
        {
            Plate.Add(("版面", "欄位無法辨識，仍可單獨匯入肖像。"));
            return;
        }
        foreach (var slot in DesignSlots.DisplayOrder)
        {
            var id = layout[slot];
            var text = slot switch
            {
                DesignSlots.Flip => id == 1 ? "左右反轉" : "標準",
                _ when id == 0 => "無",
                0 => Row(id, () => data.GetExcelSheet<CharaCardBase>().GetRowOrDefault(id)?.Name.ExtractText()),
                1 or 2 => Row(id, () => data.GetExcelSheet<CharaCardHeader>().GetRowOrDefault(id)?.Name.ExtractText()),
                _ => Row(id, () => sheet.GetRowOrDefault(id)?.Name.ExtractText())
            };
            Plate.Add((DesignSlots.Label(slot), text));
        }
    }
}
