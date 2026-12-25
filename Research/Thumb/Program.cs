using System.Reflection;
using System.Runtime.Loader;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
namespace PlateStudio;

class Program
{
    static Task Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (ctx, asm) =>
        {
            var path = Path.Combine(args[0], asm.Name + ".dll");
            return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
        };
        return Test.Run();
    }
}
internal static unsafe class PlateCapture
{
    public static AgentCharaCard.Storage* Open;
    internal static bool TryGetStorage(out AgentCharaCard.Storage* storage, out string error)
    {
        storage = Open;
        error = "";
        return storage != null;
    }
}
internal sealed class TestWrap : IDalamudTextureWrap
{
    internal static int Created, Disposed;
    internal static IDalamudTextureWrap Retain(IDalamudTextureWrap v)
    {
        Test.Assert(v.Width == 160 && v.Height == 128);
        Created++;
        return new TestWrap();
    }
    public int Width => 160;
    public int Height => 128;
    public ImTextureID Handle => default;
    public void Dispose() { Disposed++; }
}
public sealed class ImageCodec : IBitmapCodecInfo
{
    public string Name => "PNG";
    public Guid ContainerGuid => new Guid("698befb5-2145-41d4-be3c-396277175d2f");
    public IReadOnlyCollection<string> Extensions => [".png"];
    public IReadOnlyCollection<string> MimeTypes => ["IMAGE/PNG"];
}
public class Source : DispatchProxy
{
    public string Mode = "";
    public int Saves;
    public TaskCompletionSource Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Correct;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == "GetSupportedImageEncoderInfos")
        {
            if (Mode == "encoder-throws") throw new IOException();
            return Mode == "no-encoder" ? Array.Empty<IBitmapCodecInfo>() : new IBitmapCodecInfo[] { new ImageCodec() };
        }
        if (method?.Name != "SaveToStreamAsync" || args is null) throw new Unexpected();
        Saves++;
        Correct = args[0] is TestWrap && args[1] is Guid id && id == new ImageCodec().ContainerGuid && args[4] is true && args[5] is true;
        var stream = args[2] as Stream ?? throw new Unexpected();
        if (Mode == "save-throws") throw new IOException();
        if (Mode == "save-fault") return Task.FromException(new IOException());
        if (Mode == "save-empty") return Task.CompletedTask;
        stream.Write(Mode == "save-bad" ? new byte[60] : Test.png);
        return Pending.Task;
    }
    sealed class Unexpected : Exception { }
}
static class Test
{
    public static byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    public static void Assert(bool value) { if (!value) throw new InvalidOperationException(); }
    static unsafe Task<byte[]?> Start(string mode, ITextureReadbackProvider source, CancellationToken token)
    {
        Texture t = default; t.ActualWidth = 160; t.ActualHeight = 128;
        t.D3D11Texture2D = &t;
        t.D3D11ShaderResourceView = &t;
        AgentCharaCard.Storage card = default;
        card.PortraitTexture = &t;
        PlateCapture.Open = &card;
        if (mode == "closed") PlateCapture.Open = null;
        if (mode == "no-texture") card.PortraitTexture = null;
        if (mode == "no-d3d") t.D3D11Texture2D = null;
        if (mode == "no-view") t.D3D11ShaderResourceView = null;
        if (mode == "small") t.ActualWidth = 1;
        if (mode == "oversized") t.ActualHeight = 2049;
        var task = Thumbnail.CaptureAsync(source, token);
        PlateCapture.Open = null;
        t = default; card = default;
        return task;
    }
    public static async Task Run()
    {
        string[] modes = ["canceled", "closed", "no-texture", "no-d3d", "no-view", "small", "oversized", "encoder-throws", "no-encoder", "save-throws", "save-fault", "save-empty", "save-bad", "delayed-cancel", "task-canceled", "success"];
        for (int round = 0; round < 3; round++) foreach (var mode in modes)
            {
                TestWrap.Created = TestWrap.Disposed = 0;
                var source = DispatchProxy.Create<ITextureReadbackProvider, Source>();
                var fake = (Source)source;
                fake.Mode = mode;
                using var cancel = new CancellationTokenSource();
                if (mode == "canceled") cancel.Cancel();
                var task = Start(mode, source, cancel.Token);
                if (mode is "save-bad" or "delayed-cancel" or "task-canceled" or "success")
                {
                    Assert(!task.IsCompleted && TestWrap.Created == 1 && TestWrap.Disposed == 0);
                    if (mode == "delayed-cancel") cancel.Cancel();
                    if (mode == "task-canceled") fake.Pending.SetCanceled(); else fake.Pending.SetResult();
                }
                var bytes = await task;
                Assert(mode == "success" ? bytes != null && bytes.SequenceEqual(png) : bytes == null);
                Assert(TestWrap.Created == TestWrap.Disposed);
                Assert(TestWrap.Created == (Array.IndexOf(modes, mode) < 7 ? 0 : 1));
                Assert(fake.Saves == (Array.IndexOf(modes, mode) < 9 ? 0 : 1));
                Assert(fake.Saves == 0 || fake.Correct);
                if (round == 0) Console.WriteLine("PASS " + mode);
            }
        Console.WriteLine("PASS 3 x " + modes.Length + " cases");
    }
}
