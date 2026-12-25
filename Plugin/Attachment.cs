using System.Numerics;

namespace PlateStudio;

internal enum QuickMode { None, Capture, Portrait, Design }

internal readonly record struct Attachment(QuickMode Mode, ushort Window, ulong Owner, Vector2 Position, Vector2 Size,
    bool Hidden = false)
{
    public static bool OtherPlayer(ulong me, ulong owner, bool editable, uint subwindow) =>
        me != 0 && owner != 0 && owner != me && !editable && subwindow == 0;

    public bool SameWindow(Attachment other) =>
        Mode == other.Mode && Window == other.Window && Owner == other.Owner;

    public bool TryPosition(Vector2 bounds, Vector2 button, float gap, out Vector2 point)
    {
        point = default;
        if (Hidden || Mode == QuickMode.None || Size.X <= 0 || Size.Y <= 0 ||
            !float.IsFinite(Size.X) || !float.IsFinite(Size.Y)) return false;
        var end = Position + Size;
        var max = bounds - button - new Vector2(gap);
        if (max.X < gap || max.Y < gap || end.X <= 0 || end.Y <= 0 ||
            Position.X >= bounds.X || Position.Y >= bounds.Y) return false;
        var x = Math.Clamp(end.X - button.X, gap, max.X);
        var y = Math.Clamp(Position.Y, gap, max.Y);
        if (end.X + gap <= max.X) point = new(end.X + gap, y);
        else if (Position.Y - gap - button.Y >= gap) point = new(x, Position.Y - gap - button.Y);
        else if (Position.X - gap - button.X >= gap) point = new(Position.X - gap - button.X, y);
        else if (end.Y + gap <= max.Y) point = new(x, end.Y + gap);
        else return false;
        return true;
    }
}
