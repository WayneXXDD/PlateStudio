using System.Numerics;

namespace PlateStudio;

internal enum QuickMode { None, Capture, Portrait, Design }

internal readonly record struct Attachment(QuickMode Mode, ushort Window, ulong Owner, Vector2 Position, Vector2 Size)
{
    // The local viewer may omit the owner ID until the editable card is fully populated.
    // Use the resolved ID for the current click only, never in the saved entry.
    public static ulong CaptureOwner(ulong me, ulong owner, bool editable)
    {
        if (me == 0) return 0;
        if (owner == me || (owner == 0 && editable)) return me;
        return editable ? 0 : owner;
    }

    public Vector4? MenuBounds { get; init; }

    public bool SameWindow(Attachment other) =>
        Mode == other.Mode && Window == other.Window && Owner == other.Owner;

    public bool TryPosition(Vector2 bounds, Vector2 button, float gap, out Vector2 point)
    {
        point = default;
        if (Mode == QuickMode.None || Size.X <= 0 || Size.Y <= 0 ||
            !float.IsFinite(Size.X) || !float.IsFinite(Size.Y)) return false;
        var end = Position + Size;
        var max = bounds - button - new Vector2(gap);
        if (max.X < gap || max.Y < gap || end.X <= 0 || end.Y <= 0 ||
            Position.X >= bounds.X || Position.Y >= bounds.Y) return false;
        var x = Math.Clamp(end.X - button.X, gap, max.X);
        var y = Math.Clamp(Position.Y, gap, max.Y);
        ReadOnlySpan<Vector2> candidates = [new(end.X + gap, y), new(x, Position.Y - gap - button.Y),
            new(Position.X - gap - button.X, y), new(x, end.Y + gap)];
        foreach (var p in candidates)
        {
            if (p.X < gap || p.Y < gap || p.X > max.X || p.Y > max.Y) continue;
            if (MenuBounds is { } menu && p.X < menu.Z && p.X + button.X > menu.X &&
                p.Y < menu.W && p.Y + button.Y > menu.Y) continue;
            point = p;
            return true;
        }
        return false;
    }
}
