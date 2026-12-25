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
        Plate.Add(("底版", Row(card.BasePlate, () => data.GetExcelSheet<CharaCardBase>().GetRowOrDefault(card.BasePlate)?.Name.ExtractText())));
        Plate.Add(("上邊框", Row(card.TopBorder, () => data.GetExcelSheet<CharaCardHeader>().GetRowOrDefault(card.TopBorder)?.Name.ExtractText())));
        Plate.Add(("下邊框", Row(card.BottomBorder, () => data.GetExcelSheet<CharaCardHeader>().GetRowOrDefault(card.BottomBorder)?.Name.ExtractText())));
        Plate.Add(("肖像配置", card.InvertPortraitPlacement ? "左右反轉" : "標準"));
        foreach (var id in card.Decorations)
            Plate.Add(($"裝飾 {Plate.Count - 3}", Row(id, () => data.GetExcelSheet<CharaCardDecoration>().GetRowOrDefault(id)?.Name.ExtractText())));
    }
}
