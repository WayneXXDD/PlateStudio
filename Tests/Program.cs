using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateStudio;

internal static class Program
{
    private static int checks;
    private static void Require(bool valid, string description)
    {
        checks++;
        if (!valid) throw new Exception("Failed: " + description);
    }
    private static void Throws<T>(Action f, string test) where T : Exception
    {
        try { f(); }
        catch (T) { checks++; return; }
        throw new Exception("Expected " + typeof(T).Name + ": " + test);
    }
    public static void Main(string[] args)
    {
        var sdk = Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving += (ctx, asm) =>
        {
            var path = Path.Combine(sdk, asm.Name + ".dll");
            return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
        };
        TestRelease(Path.GetFullPath(args[1]));
        DesignTests.Run();
        var temp = Path.GetFullPath(Path.GetTempPath());
        var root = Path.Combine(temp, "PlateStudio-" + Guid.NewGuid().ToString("N"));
        try { TestCollection(root); }
        finally
        {
            if (Directory.Exists(root) && Path.GetFullPath(root).StartsWith(temp, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var file in Directory.EnumerateFiles(root)) File.Delete(file);
                Directory.Delete(root, false);
            }
        }
        Console.WriteLine($"PASS {checks} checks, including 144 full data round trips.");
    }

    private static void TestRelease(string dir)
    {
        var dll = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "PlateStudio.dll"));
        var host = Assembly.Load("Dalamud");
        var manifest = host.GetType("Dalamud.Plugin.Internal.Types.Manifest.LocalPluginManifest", true)!;
        var parsed = manifest.GetMethod("Load", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
            [typeof(FileInfo)])!.Invoke(null, [new FileInfo(Path.Combine(dir, "PlateStudio.json"))]);
        Require(parsed != null, "local manifest");
        object? Property(string name) => manifest.GetProperty(name)!.GetValue(parsed);
        Require(Property("InternalName")?.ToString() == dll.GetName().Name, "internal name");
        Require(Property("AssemblyVersion")?.ToString() == dll.GetName().Version?.ToString(), "assembly version");
        Require(Property("DalamudApiLevel")?.ToString() == "15", "API");
        var types = dll.GetTypes();
        var plugin = types.Single(t => t.GetInterface("Dalamud.Plugin.IDalamudPlugin") != null);
        Require(plugin.IsPublic && plugin.GetConstructors().Length == 1, "entry point");
        Require(plugin.GetConstructors().Single().GetParameters().All(p => p.ParameterType.Assembly == host), "native services");
        var references = dll.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Require(!references.Any(n => n.Contains("Hasel", StringComparison.OrdinalIgnoreCase)), "no Hasel dependency");
        Console.WriteLine($"Manifest & plugin types OK: {dll.GetName().Name} {dll.GetName().Version}, {string.Join(", ", references)}");
        Host.Check(plugin);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TestCollection(string root)
    {
        var store = new CollectionStore(root);
        Require(store.ReadAll().Items.Count == 0 && !Directory.Exists(root), "no eager writes");
        var saved = new Dictionary<Guid, Entry>();
        for (int i = 0; i < 144; i++)
        {
            var p = new ExportedPortraitData {
                CameraPosition = new() { X=(Half)(i*.23), Y=(Half)(-i*.31), Z=(Half)1.5, W=(Half)1 },
                CameraTarget = new() { X=(Half)(i*-.27), Y=(Half)(i*.0071), Z=(Half).125, W=(Half)1 },
                HeadDirection = new() { X=(Half).15, Y=(Half)(-.39) },
                EyeDirection = new() { X=(Half)(-.17), Y=(Half).79 },
                ImageRotation=(short)(85-i), CameraZoom=(byte)(i%100), BannerTimeline=(ushort)(400+i),
                AnimationProgress=i*0.0175f, Expression=(byte)(i+1),
                DirectionalLightingColorRed=11, DirectionalLightingColorGreen=22, DirectionalLightingColorBlue=33,
                DirectionalLightingBrightness=48, DirectionalLightingHorizontalAngle=(short)(i-132),
                DirectionalLightingVerticalAngle=(short)(77-i),
                AmbientLightingColorRed=180, AmbientLightingColorGreen=220, AmbientLightingColorBlue=255,
                AmbientLightingBrightness=91, BannerBg=(ushort)(600+i)
            };
            var plate = new PlateStyle((ushort)(700+i), 8, 9, Enumerable.Range(40, i%6).Select(x=>(ushort)x).ToArray(), i%12>=6);
            var entry = Entry.New(i == 0 ? "" : "../測試 ## 保存 かわいい 100% 🐳", new(p, 150, 993), plate)
                with { Created = DateTimeOffset.Now.AddDays(-i) };
            store.Save(entry, false);
            saved.Add(entry.Id, entry);
        }
        var (collection, bad) = new CollectionStore(root).ReadAll();
        Require(collection.Count == saved.Count && bad == 0, $"load all {collection.Count}/{bad}");
        Require(collection.SequenceEqual(collection.OrderByDescending(x => x.Created)), "sorted");
        foreach (var b in collection)
        {
            var a = saved[b.Id];
            Require(a.Portrait == b.Portrait, "exact scalar values");
            Require(CollectionStore.ToJson(a) == CollectionStore.ToJson(b), "full JSON");
            Require(a.Style!.Decorations.SequenceEqual(b.Style!.Decorations), "decorations");
            Require(a.Title == b.Title && a.Archived == b.Archived && a.Created == b.Created, "metadata");
        }
        var first = collection[0];
        var path = Path.Combine(root, $"{first.Id:N}.json");
        var encoded = File.ReadAllText(path);
        var json = JsonNode.Parse(encoded)!.AsObject();
        Require(json["Portrait"]!["Data"]!.AsObject().Count == 20, "expected fields");
        Require(!encoded.Contains("ContentId") && !encoded.Contains("World") && !encoded.Contains("Gear"), "no player metadata");
        Require(collection[0].Title.StartsWith("肖像 "), "default name");
        Throws<IOException>(() => store.Save(first with { Title="wrong" }, false), "no overwrite");
        Require(File.ReadAllText(path)==encoded, "original unchanged");
        Throws<IOException>(() => store.Save(first with { Id=Guid.NewGuid() }, true), "missing update");
        Throws<InvalidDataException>(() => store.Save(first with { Title="bad\nname" }, true), "control in name");
        Throws<InvalidDataException>(() => store.Save(first with { Title=new string('A',97) }, true), "long name");
        Throws<InvalidDataException>(() => store.Save(first with { Style=new(1,0,0,new ushort[6],false) }, true), "too many decorations");
        var f = first.Portrait.Data;
        f.CameraPosition.X = Half.PositiveInfinity;
        Throws<InvalidDataException>(() => store.Save(first with { Portrait=new(f,1,1) }, true), "bad camera");
        f.CameraPosition.X = (Half)1;
        f.AnimationProgress = float.NaN;
        Throws<InvalidDataException>(() => store.Save(first with { Portrait=new(f,1,1) }, true), "bad progress");
        var renamed = first with { Title="夜の海", Archived=true };
        store.Save(renamed, true);
        Require(store.ReadAll().Items[0] is { Title:"夜の海", Archived:true }, "rename and archive");
        store.Save(first, true);
        Require(!store.ReadAll().Items[0].Archived, "restore from archive");
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        Throws<InvalidDataException>(()=>store.SaveThumbnail(first.Id, [1,2,3]), "invalid PNG");
        Throws<FileNotFoundException>(()=>store.SaveThumbnail(Guid.NewGuid(),png), "orphan PNG");
        store.SaveThumbnail(first.Id,png);
        Require(File.ReadAllBytes(store.ImagePath(first.Id)).SequenceEqual(png), "preserve thumbnail");
        Throws<IOException>(()=>store.SaveThumbnail(first.Id,png), "no overwrite PNG");
        json["Portrait"]!["Data"]!.AsObject().Remove("Expression");
        foreach (var input in new[] { "{}", "null", "{", "", new string('x', 66000), json.ToJsonString(),
            encoded.Replace("CameraZoom","Unknown"), encoded.Replace(first.Id.ToString(), Guid.NewGuid().ToString()),
            encoded.Replace("\"Schema\": 1","\"Schema\": 42"), encoded.Replace("\"Archived\": false","\"Archived\": null") })
        {
            File.WriteAllText(path, input);
            var loaded = store.ReadAll();
            Require(loaded.Items.Count == saved.Count - 1 && loaded.Skipped == 1, "isolate damaged entry");
            Require(File.ReadAllText(path) == input, "do not change invalid files");
        }
        File.WriteAllText(path, encoded);
        Require(!Directory.EnumerateFiles(root,"*.tmp").Any(), "atomic write cleanup");
        Require(store.ReadAll().Items.Count == 144, "directory complete");
    }
}
