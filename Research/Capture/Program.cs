using System.Reflection;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateStudio;
internal unsafe struct Fixture
{
    public AgentCharaCard.Storage* Data;
    public bool Active, Visible;
    public bool IsAgentActive()=>Active;
    public bool IsAddonShown()=>Visible;
    public static Fixture* Current;
    public static bool CanExport;
    public static ExportedPortraitData Exported;
}
internal static class Program
{
    static void Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_,x) => {
            var dll = Path.Combine(Environment.GetEnvironmentVariable("DalamudDir")!,new AssemblyName(x.Name).Name+".dll");
            return File.Exists(dll) ? Assembly.LoadFrom(dll) : null;
        };
        Tests();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void Tests()
    {
        int fails = 0, succeeds = 0;
        void Reject(string test)
        {
            if(PlateCapture.TryCapture(out var look, out var d, out string err) || string.IsNullOrWhiteSpace(err) || d != null || look.Frame != 0)
                throw new InvalidOperationException(test);
            fails++;
        }
        Fixture f=default;
        AgentCharaCard.Storage s = default;
        Texture texture = default;
        Reject("agent unavailable");
        Fixture.Current = &f;
        Reject("agent inactive");
        f.Active=true;
        Reject("addon hidden");
        f.Visible=true;
        Reject("data unavailable");
        f.Data=&s;
        s.IsNotCreated=true;
        Reject("not created");
        s.IsNotCreated=false;
        Reject("texture unavailable");
        s.PortraitTexture=&texture;
        Reject("portrait not loaded");
        s.CharaView.CharaViewPortraitCharacterLoaded=true;
        Reject("zero camera");
        s.CharaView.Camera = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera*)1;
        Reject("camera export unavailable");
        Fixture.CanExport = true;
        Reject("camera export incomplete");
        Fixture.Exported.CameraPosition.Z = (Half)3;
        s.BannerBg = 99;
        if (!PlateCapture.TryCapture(out var backup, out _, out _) || backup.Data.BannerBg != 99 ||
            backup.Data.CameraPosition.Z != (Half)3) throw new InvalidOperationException("camera fallback");
        succeeds++;
        s.CharaView.Camera = null;
        Fixture.CanExport = false;
        s.PortraitData.CameraPosition.X=(Half)2.0;
        s.PortraitData.AnimationProgress=float.NaN;
        Reject("nonfinite animation");
        s.PortraitData.AnimationProgress=1f;
        s.PortraitData.CameraPosition.Y=Half.PositiveInfinity;
        Reject("nonfinite camera");
        s.PortraitData.CameraPosition.Y=(Half)3.0;
        s.PortraitData.BannerBg=15;
        s.BannerBg=16;
        s.BannerFrame=17;
        s.BannerDecoration=18;
        s.PlateDesign.BasePlate=19;
        s.PlateDesign.TopBorder=20;
        s.PlateDesign.BottomBorder=21;
        s.PlateDesign.NumDecorations=6;
        Reject("corrupt decoration length");
        if(s.PlateDesign.Decorations.Length != 5) throw new InvalidOperationException("unexpected decorations capacity");
        foreach (var (owner, editable) in new[] { (2UL, false), (1UL, true), (0UL, true), (1UL, false) })
        for(byte n=0;n<=5;n++)for(int inv=0;inv<=1;inv++)
        {
            s.ContentId=owner;
            s.CanEdit=editable;
            s.BackupPlateDesign.BasePlate=77;
            s.BackupInvertPortraitPlacement=inv==0;
            s.InvertPortraitPlacement=inv==1;
            s.PlateDesign.NumDecorations=n;
            var decors = s.PlateDesign.Decorations;
            for(int i=0;i<decors.Length;i++) decors[i]=(ushort)(200+i);
            if(!PlateCapture.TryCapture(out var result, out var style, out string err) || err!="" || style==null)
                throw new InvalidOperationException("should accept");
            decors.Clear();
            if(s.ContentId!=owner || s.CanEdit!=editable || s.BackupPlateDesign.BasePlate!=77)
                throw new InvalidOperationException("capture changed native card state");
            if(result.Data.BannerBg!=16 || result.Frame!=17 || result.Decoration!=18 || style.BasePlate!=19 || style.TopBorder!=20 || style.BottomBorder!=21 || style.InvertPortraitPlacement!=(inv==1) || style.Decorations.Length!=n || s.PortraitData.BannerBg!=15)
                throw new InvalidOperationException("snapshot mismatch");
            for(int i=0;i<n;i++) if(style.Decorations[i]!=200+i)throw new InvalidOperationException("snapshot retains native references");
            succeeds++;
        }
        Fixture.Current=null;
        Console.WriteLine($"PASS {fails} reject scenarios, {succeeds} successful snapshots, native storage unchanged");
    }
}
