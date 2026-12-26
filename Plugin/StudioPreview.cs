using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace PlateStudio;

internal sealed partial class StudioWindow
{
    private enum PreviewState { Ready, Loading, Partial, Missing }

    private void DrawDesignPreview(PlatePreview? plate, float em, ISharedImmediateTexture? portrait = null,
        float? tooltipWidth = null)
    {
        if (plate == null)
        {
            ImGui.TextDisabled("缺少版面素材，無法預覽。");
            return;
        }
        var available = tooltipWidth ?? ImGui.GetContentRegionAvail().X;
        var width = Math.Min(available, 22 * em);
        if (width <= 0) return;
        var pos = ImGui.GetCursorScreenPos() + new Vector2((available - width) * .5f, 0);
        ImGui.Dummy(new Vector2(width, width / PlatePreview.Aspect));
        if (!ImGui.IsItemVisible()) return;
        var state = PaintDesign(plate, pos, width, portrait);
        if (state == PreviewState.Missing) ImGui.TextDisabled("底版無法顯示。");
        else if (state == PreviewState.Partial) ImGui.TextDisabled("部分素材無法顯示。");
        ImGui.Spacing();
    }

    // Only visible items request standard-resolution shared game textures. No second PNG,
    // framebuffer capture, native preview writes or retained texture handles.
    private PreviewState PaintDesign(PlatePreview plate, Vector2 pos, float width, ISharedImmediateTexture? portrait)
    {
        var draw = ImGui.GetWindowDrawList();
        var size = new Vector2(width, width / PlatePreview.Aspect);
        var scale = width / plate.Width;
        var origin = pos + size * .5f - new Vector2(370, 210) * scale;
        var state = plate.Incomplete ? PreviewState.Partial : PreviewState.Ready;
        draw.AddRectFilled(pos, pos + size, 0xf01c1611, width * .025f);
        draw.PushClipRect(pos, pos + size, true);
        try
        {
            for (var i = 0; i < plate.Layers.Count; i++)
            {
                var layer = plate.Layers[i];
                var a = origin + layer.Origin * scale;
                var b = a + layer.Size * scale;
                if (layer.Slot != PlatePreview.Portrait)
                {
                    var part = PaintIcon(layer.Icon, a, b);
                    if (part == PreviewState.Partial && layer.Slot == 0) return PreviewState.Missing;
                    if (part > state) state = part;
                    continue;
                }
                if (portrait != null && portrait.TryGetWrap(out var photo, out _))
                {
                    draw.AddImage(photo.Handle, a, b);
                    if (labels.PortraitFrame != 0) PaintIcon(labels.PortraitFrame, a, b);
                    if (labels.PortraitAccent != 0) PaintIcon(labels.PortraitAccent, a, b);
                }
                else
                {
                    // Edit Plate retains the player's own portrait. Use a neutral slot.
                    draw.AddRectFilled(a, b, 0x9037322b);
                    draw.AddCircleFilled(a + new Vector2(128, 166) * scale, 46 * scale, 0x85ffffff);
                    draw.AddRectFilled(a + new Vector2(44, 225) * scale, a + new Vector2(212, 310) * scale,
                        0x85ffffff, 40 * scale);
                }
                // Muted samples give a sense of layout without displaying personal details.
                var ink = plate.DarkInk ? 0x65322618u : 0x88ffffffu;
                var start = origin + new Vector2(plate.PortraitLeft ? 310 : 20, 80) * scale;
                draw.AddRectFilled(start, start + new Vector2(172, 20) * scale, ink, 4 * scale);
                draw.AddRectFilled(start + new Vector2(0, 48) * scale, start + new Vector2(274, 60) * scale, ink, 4 * scale);
                draw.AddRectFilled(start + new Vector2(0, 82) * scale, start + new Vector2(220, 94) * scale, ink, 4 * scale);
            }
        }
        finally { draw.PopClipRect(); }
        return state;
    }

    private PreviewState PaintIcon(uint icon, Vector2 a, Vector2 b)
    {
        if (!textures.TryGetFromGameIcon(new GameIconLookup(icon, hiRes: false), out var shared))
            return PreviewState.Partial;
        if (!shared.TryGetWrap(out var texture, out var error))
            return error == null ? PreviewState.Loading : PreviewState.Partial;
        ImGui.GetWindowDrawList().AddImage(texture.Handle, a, b);
        return PreviewState.Ready;
    }
}
