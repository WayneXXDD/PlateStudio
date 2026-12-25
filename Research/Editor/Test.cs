using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using State = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentBannerEditorState;

namespace PlateStudio;
internal static class Runner
{
    public static void Main(string[] argv)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            var path = Path.Combine(argv[0], new System.Reflection.AssemblyName(args.Name).Name + ".dll");
            return File.Exists(path) ? System.Reflection.Assembly.LoadFrom(path) : null;
        };
        PortraitEditor.Offline();
    }
}

internal sealed unsafe partial class PortraitEditor
{
    public static void Offline()
    {
        int cases = 0;
        void Expect(bool value, string detail)
        {
            if (!value) throw new Exception(detail);
            cases++;
        }

        State state = default;
        AddonBannerEditor editor = default;
        var options = stackalloc State.DatasetEntry[3];
        var rows = stackalloc State.DatasetEntry*[3];
        for (int i = 0; i < 3; i++)
        {
            options[i] = new State.DatasetEntry { RowId = (ushort)(1+i), Row = (nint)1, ClassJobMatches = true };
            rows[i] = &options[i];
        }
        var data = new State.Dataset { UnlockedEntries = rows, UnlockedEntriesCount = 2, MaxUnlockedEntriesCount = 2,
            SortedEntries = rows, SortedEntriesCount = 3, MaxSortedEntriesCount = 3 };
        state.Backgrounds = state.Frames = state.Accents = state.Poses = state.Expressions = data;
        var list = new AtkComponentList { ListLength = 3 };
        var menu = new AtkComponentDropDownList { List = &list };
        for (int i = 0; i < 6; i++) editor.Dropdowns[i].Dropdown = &menu;
        var before = new PortraitLook(new ExportedPortraitData { BannerBg = 1, BannerTimeline = 1, AnimationProgress = 0.1f, Expression = 1 }, 1, 1);
        var after = new PortraitLook(new ExportedPortraitData { BannerBg = 2, BannerTimeline = 2, AnimationProgress = 0.3f, Expression = 3 }, 2, 2);
        Span<int> indices = stackalloc int[6];
        List<string> skipped = new();
        for (var mask = 0; mask < 32; mask++)
        {
            state.Backgrounds.UnlockedEntriesCount = (mask & 1) == 0 ? 2u : 1u;
            state.Frames.UnlockedEntriesCount = (mask & 2) == 0 ? 2u : 1u;
            state.Accents.UnlockedEntriesCount = (mask & 4) == 0 ? 2u : 1u;
            options[1].ClassJobMatches = (mask & 8) == 0;
            options[2].BannerConditionUnlockState = (byte)(mask & 16);
            indices.Fill(-1);
            skipped.Clear();
            var target = Resolve(&state, &editor, before, after, indices, skipped);
            Expect(target.Data.BannerBg == ((mask & 1) == 0 ? 2 : 1), "background");
            Expect(target.Frame == ((mask & 2) == 0 ? 2 : 1), "frame");
            Expect(target.Decoration == ((mask & 4) == 0 ? 2 : 1), "decoration");
            Expect(target.Data.BannerTimeline == ((mask & 8) == 0 ? 2 : 1), "timeline");
            Expect(target.Data.AnimationProgress == ((mask & 8) == 0 ? 0.3f : 0.1f), "animation");
            Expect(target.Data.Expression == ((mask & 16) == 0 ? 3 : 1), "expression");
            Expect(skipped.Count == int.PopCount(mask), "skip count");
            for (var j = 1; j <= 5; j++) Expect(indices[j] == (((mask >> (j-1)) & 1) != 0 ? -1 : (j==5 ? 2 : 1)), "index");
            if (mask==31) Expect(target.Equals(before), "fallback");
            if (mask==0) Expect(target.Equals(after), "normal");
        }
        indices.Fill(-1);
        data.UnlockedEntriesCount = 3;
        Expect(!Choose(&editor, 1, &data, 2, 1, indices), "bad capacity");
        data.UnlockedEntriesCount = 2;
        list.ListLength = 1;
        Expect(!Choose(&editor, 1, &data, 2, 1, indices), "menu shorter");
        list.ListLength = 3;
        rows[1] = null;
        Expect(!Choose(&editor, 1, &data, 2, 1, indices), "absent row");
        Expect(Choose(&editor, 1, &data, 1, 1, indices) && indices[1] < 0, "unchanged");
        var d = after.Data;
        Expect(!after.IsUsable(), "degenerate camera");
        d.CameraTarget.Z = (Half)1f;
        Expect((after with { Data = d }).IsUsable(), "valid camera");
        d.AnimationProgress = float.NaN;
        Expect(!(after with { Data = d }).IsUsable(), "NaN");
        d.AnimationProgress = -1;
        Expect(!(after with { Data = d }).IsUsable(), "negative");
        d.AnimationProgress = 0;
        d.CameraTarget.Y = Half.PositiveInfinity;
        Expect(!(after with { Data = d }).IsUsable(), "infinite");
        var slider = new AtkComponentSlider { MinValue = -100, MaxValue = 100 };
        editor.ImageRotation = editor.CameraZoomSlider = editor.AmbientLightingBrightnessSlider =
        editor.AmbientLightingColorRedSlider = editor.AmbientLightingColorGreenSlider = editor.AmbientLightingColorBlueSlider =
        editor.DirectionalLightingBrightnessSlider = editor.DirectionalLightingColorRedSlider = editor.DirectionalLightingColorGreenSlider =
        editor.DirectionalLightingColorBlueSlider = editor.DirectionalLightingVerticalAngleSlider = editor.DirectionalLightingHorizontalAngleSlider = &slider;
        d = after.Data;
        d.ImageRotation = 100;
        d.DirectionalLightingHorizontalAngle = -100;
        Expect(SyncSliders(&editor,d,false), "boundary");
        d.ImageRotation = 101;
        Expect(!SyncSliders(&editor,d,false), "slider upper");
        d.ImageRotation = 100;
        d.DirectionalLightingHorizontalAngle = -101;
        Expect(!SyncSliders(&editor,d,false), "slider lower");
        d.DirectionalLightingHorizontalAngle = -100;
        editor.AmbientLightingColorBlueSlider = null;
        Expect(!SyncSliders(&editor,d,false), "missing slider");
        Console.WriteLine($"Verified {cases} assertions.");
    }
}
