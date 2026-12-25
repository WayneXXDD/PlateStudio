using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateStudio;

internal readonly record struct PortraitLook(ExportedPortraitData Data, ushort Frame, ushort Decoration)
{
    public bool IsUsable() =>
        Data.AnimationProgress is >= 0 and <= 3600 &&
        (Data.CameraPosition.X != Data.CameraTarget.X ||
         Data.CameraPosition.Y != Data.CameraTarget.Y ||
         Data.CameraPosition.Z != Data.CameraTarget.Z) &&
        Half.IsFinite(Data.CameraPosition.X) && Half.IsFinite(Data.CameraPosition.Y) &&
        Half.IsFinite(Data.CameraPosition.Z) && Half.IsFinite(Data.CameraPosition.W) &&
        Half.IsFinite(Data.CameraTarget.X) && Half.IsFinite(Data.CameraTarget.Y) &&
        Half.IsFinite(Data.CameraTarget.Z) && Half.IsFinite(Data.CameraTarget.W) &&
        Half.IsFinite(Data.HeadDirection.X) && Half.IsFinite(Data.HeadDirection.Y) &&
        Half.IsFinite(Data.EyeDirection.X) && Half.IsFinite(Data.EyeDirection.Y);
}
internal sealed record PlateStyle(ushort BasePlate, byte TopBorder, byte BottomBorder, ushort[] Decorations, bool InvertPortraitPlacement);
