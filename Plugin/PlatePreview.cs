using System.Numerics;

namespace PlateStudio;

// Positions in CharacterCard.uld are relative to the 740 x 420 base. The backing
// extends 270 units beyond either side and 150 above and below the base.
internal sealed class PlatePreview
{
    internal const int Portrait = -1;
    internal const float Aspect = 16f / 9f;
    internal readonly record struct Layer(int Slot, uint Icon, Vector2 Origin, Vector2 Size);

    private readonly List<Layer> layers = new(9);
    internal IReadOnlyList<Layer> Layers => layers;
    internal bool Incomplete { get; private set; }
    internal bool PortraitLeft { get; private init; }
    internal bool DarkInk { get; private init; }
    internal float Width { get; private init; }

    // Keep only IDs and geometry. Never resolve textures here or retain a game window.
    internal static PlatePreview? Create(ReadOnlySpan<ushort> slots, Func<int, ushort, int> lookup, bool darkInk)
    {
        if (slots.Length != DesignSlots.Count || slots[0] == 0 || slots[DesignSlots.Flip] > 1) return null;
        var left = slots[DesignSlots.Flip] != 0;
        var result = new PlatePreview
        {
            PortraitLeft = left,
            DarkInk = darkInk,
            Width = slots[3] != 0 || slots[5] != 0 ? 1280 : 992
        };
        result.Add(3, slots[3], lookup, -270, -150, 1280, 720);
        if (!result.Add(0, slots[0], lookup, 0, 0, 740, 420)) return null;
        result.Add(4, slots[4], lookup, 0, 0, 740, 420);
        result.layers.Add(new(Portrait, 0, new(left ? 32 : 452, 0), new(256, 420)));
        result.Add(6, slots[6], lookup, -110, -64, 960, 520);
        result.Add(5, slots[5], lookup, left ? -60 : 360, -150, 440, 720);
        result.Add(1, slots[1], lookup, -110, -64, 960, 128);
        result.Add(2, slots[2], lookup, -110, 328, 960, 128);
        result.Add(7, slots[7], lookup, left ? -96 : 580, 230, 256, 256);
        return result;
    }

    private bool Add(int slot, ushort id, Func<int, ushort, int> lookup, float x, float y, float w, float h)
    {
        if (id == 0) return false;
        var icon = lookup(slot, id);
        if (icon <= 0)
        {
            Incomplete = true;
            return false;
        }
        layers.Add(new(slot, (uint)icon, new(x, y), new(w, h)));
        return true;
    }
}
