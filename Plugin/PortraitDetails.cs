using System.Globalization;
using static System.FormattableString;

namespace PlateStudio;

internal readonly record struct PortraitRow(string Label, string Text, uint? Swatch = null);

internal sealed record PortraitSection(string Title, PortraitRow[] Rows)
{
    // Format once when a collection entry is selected. Keep the native precision of Half and Single.
    public static PortraitSection[] Describe(PortraitLook look, string background, string frame,
        string accent, string action, string expression)
    {
        var p = look.Data;
        var position = p.CameraPosition;
        var target = p.CameraTarget;
        var head = p.HeadDirection;
        var eyes = p.EyeDirection;
        return
        [
            new("外觀",
            [
                new("背景", background),
                new("相框", frame),
                new("裝飾", accent)
            ]),
            new("照明",
            [
                Light("直射光", p.DirectionalLightingColorRed, p.DirectionalLightingColorGreen, p.DirectionalLightingColorBlue),
                new("直射亮度", p.DirectionalLightingBrightness.ToString(CultureInfo.InvariantCulture)),
                new("直射角度", Invariant($"水平 {p.DirectionalLightingHorizontalAngle}°    垂直 {p.DirectionalLightingVerticalAngle}°")),
                Light("環境光", p.AmbientLightingColorRed, p.AmbientLightingColorGreen, p.AmbientLightingColorBlue),
                new("環境亮度", p.AmbientLightingBrightness.ToString(CultureInfo.InvariantCulture))
            ]),
            new("動作與視線",
            [
                new("動作", action),
                new("動畫進度", p.AnimationProgress.ToString("R", CultureInfo.InvariantCulture)),
                new("表情", expression),
                new("頭部方向", Invariant($"X {head.X:R}    Y {head.Y:R}")),
                new("視線方向", Invariant($"X {eyes.X:R}    Y {eyes.Y:R}"))
            ]),
            new("鏡頭",
            [
                new("縮放", p.CameraZoom.ToString(CultureInfo.InvariantCulture)),
                new("旋轉", Invariant($"{p.ImageRotation}°")),
                new("鏡頭位置", Invariant($"X {position.X:R}    Y {position.Y:R}\nZ {position.Z:R}    W {position.W:R}")),
                new("注視點", Invariant($"X {target.X:R}    Y {target.Y:R}\nZ {target.Z:R}    W {target.W:R}"))
            ])
        ];
    }

    private static PortraitRow Light(string label, byte red, byte green, byte blue) =>
        new(label, $"RGB ({red}, {green}, {blue})", 0xff000000u | (uint)(red | green << 8 | blue << 16));

    public static string CopyText(PortraitSection[] sections) =>
        string.Join(Environment.NewLine + Environment.NewLine, sections.Select(section =>
            section.Title + Environment.NewLine + string.Join(Environment.NewLine,
                section.Rows.Select(row => $"{row.Label}　{row.Text.Replace('\n', ' ')}"))));
}
