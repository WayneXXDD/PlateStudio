using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace PlateStudio;

internal static partial class Program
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
        TestPortraitDetails();
        var temp = Path.GetFullPath(Path.GetTempPath());
        var root = Path.Combine(temp, "PlateStudio-" + Guid.NewGuid().ToString("N"));
        try { TestCollection(Path.Combine(root, "Library")); }
        finally
        {
            if (Directory.Exists(root) && Path.GetDirectoryName(root) == Path.TrimEndingDirectorySeparator(temp))
                Directory.Delete(root, true);
        }
        Console.WriteLine($"PASS {checks} checks, including 144 full data round trips.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TestPortraitDetails()
    {
        var data = new ExportedPortraitData
        {
            CameraPosition = new() { X = (Half)(-1.25), Y = (Half)2, Z = (Half)0.125, W = (Half)1 },
            CameraTarget = new() { X = (Half)3, Y = (Half)(-4), Z = (Half)5, W = (Half)0 },
            CameraZoom = 201, ImageRotation = -17, AnimationProgress = 13.95f,
            HeadDirection = new() { X = (Half).625, Y = (Half)(-.25) },
            EyeDirection = new() { X = (Half)(-.125), Y = (Half).5 },
            DirectionalLightingColorRed = 17, DirectionalLightingColorGreen = 49, DirectionalLightingColorBlue = 137,
            DirectionalLightingBrightness = 251, DirectionalLightingHorizontalAngle = -59, DirectionalLightingVerticalAngle = 106,
            AmbientLightingColorRed = 239, AmbientLightingColorGreen = 52, AmbientLightingColorBlue = 0, AmbientLightingBrightness = 7
        };
        var sections = PortraitSection.Describe(new(data, 12, 34), "bg", "frame", "accent", "pose", "face");
        var rows = sections.SelectMany(s => s.Rows).ToDictionary(r => r.Label);
        Require(sections.Length == 4 && rows.Count == 17, "complete portrait sections");
        Require(rows["背景"].Text == "bg" && rows["相框"].Text == "frame" && rows["裝飾"].Text == "accent", "design labels");
        Require(rows["動作"].Text == "pose" && rows["表情"].Text == "face" && rows["動畫進度"].Text == "13.95", "action labels");
        Require(rows["直射光"].Text == "RGB (17, 49, 137)" && rows["直射光"].Swatch == 0xff893111u, "directional RGB");
        Require(rows["環境光"].Text == "RGB (239, 52, 0)" && rows["環境光"].Swatch == 0xff0034efu, "ambient RGB");
        Require(rows["直射角度"].Text == "水平 -59°    垂直 106°", "directional angle order and signs");
        Require(rows["直射亮度"].Text == "251" && rows["環境亮度"].Text == "7", "light intensities");
        Require(rows["縮放"].Text == "201" && rows["旋轉"].Text == "-17°", "camera controls");
        Require(rows["鏡頭位置"].Text == "X -1.25    Y 2\nZ 0.125    W 1" && rows["注視點"].Text == "X 3    Y -4\nZ 5    W 0", "camera vectors");
        Require(rows["頭部方向"].Text == "X 0.625    Y -0.25" && rows["視線方向"].Text == "X -0.125    Y 0.5", "look vectors");
        var text = PortraitSection.CopyText(sections);
        Require(rows.Values.All(row => text.Contains(row.Label + "　" + row.Text.Replace('\n', ' '))), "all fields copied");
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
        TestItemActions(store, first, png);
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
        TestTrash(Path.Combine(root, "RecycleChecks"), first, png);
    }

    private static void TestItemActions(CollectionStore store, Entry first, byte[] png)
    {
        var library = store.DirectoryPath;
        var trash = Path.GetFullPath(Path.Combine(library, "..", "Trash"));
        var path = Path.Combine(library, $"{first.Id:N}.json");
        var before = File.ReadAllBytes(path);
        var archived = first with
        {
            Id = Guid.NewGuid(), Created = first.Created.AddDays(-1), Archived = true,
            Title = new string('A', 92) + "🐳aa",
            Style = new PlateStyle(3, 4, 5, [10, 11], true)
        };
        store.Save(archived, false);
        store.SaveThumbnail(archived.Id, png);
        var copy = store.Duplicate(archived);
        Require(copy.Id != archived.Id && copy.Created > archived.Created && !copy.Archived, "new active copy");
        Require(copy.Title == new string('A', 92) + " 副本" && copy.IsValid(), "preserve Unicode title boundary");
        Require(copy.Portrait == archived.Portrait && copy.Style is { Decorations: [10, 11] } copyStyle &&
            archived.Style is { } originalStyle && copyStyle.Decorations != originalStyle.Decorations,
            "duplicate independent settings");
        var copyPath = Path.Combine(library, $"{copy.Id:N}.json");
        Require(File.ReadAllText(copyPath) == CollectionStore.ToJson(copy), "duplicate persists");
        Require(File.ReadAllBytes(store.ImagePath(copy.Id)).SequenceEqual(png), "duplicate thumbnail");
        var previous = Path.Combine(trash, $"{copy.Id:N}.json");
        Directory.CreateDirectory(trash);
        File.WriteAllText(previous, "keep");
        Throws<IOException>(() => store.Delete(copy), "never overwrite trash");
        Require(File.ReadAllText(previous) == "keep" && File.Exists(copyPath) &&
            File.ReadAllBytes(store.ImagePath(copy.Id)).SequenceEqual(png), "failed move restores thumbnail");
        File.Delete(previous);
        store.Delete(copy);
        Require(!File.Exists(copyPath) && !File.Exists(store.ImagePath(copy.Id)), "remove both files from library");
        Require(File.ReadAllText(previous) == CollectionStore.ToJson(copy) &&
            File.ReadAllBytes(Path.ChangeExtension(previous, ".png")).SequenceEqual(png), "trash is recoverable");
        Throws<FileNotFoundException>(() => store.Duplicate(copy), "cannot duplicate deleted entry");
        Throws<FileNotFoundException>(() => store.Delete(copy), "cannot delete twice");
        Require(store.ReadAll().Items.Single(x => x.Id == archived.Id).Archived, "source stays archived");
        store.Delete(archived);
        var plain = first with { Id = Guid.NewGuid(), Title = "肖像", Style = null };
        store.Save(plain, false);
        var noImage = store.Duplicate(plain);
        Require(noImage.Style == null && noImage.Title == "肖像 副本" &&
            !File.Exists(store.ImagePath(noImage.Id)), "portrait only, no image");
        store.Delete(noImage);
        File.WriteAllBytes(store.ImagePath(plain.Id), [1, 2, 3]);
        var count = Directory.EnumerateFiles(library).Count();
        Throws<InvalidDataException>(() => store.Duplicate(plain), "corrupted thumbnail");
        Require(Directory.EnumerateFiles(library).Count() == count, "no partial duplicate");
        var renamed = store.Rename(plain, "edited");
        Throws<InvalidDataException>(() => store.Rename(plain, "stale"), "rename checks the old snapshot");
        Throws<InvalidDataException>(() => store.Delete(plain), "do not delete an externally changed entry");
        Throws<InvalidDataException>(() => store.Delete(renamed), "refuse to strand a damaged image in the bin");
        Require(store.ReadAll().Items.Any(e => e.Id == plain.Id && e.Title == "edited") &&
            File.ReadAllBytes(store.ImagePath(plain.Id)).SequenceEqual(new byte[] { 1, 2, 3 }),
            "stale title and bad thumbnail keep the original pair in Library");
        File.WriteAllBytes(store.ImagePath(plain.Id), png);
        store.Delete(renamed);
        Require(File.ReadAllBytes(path).SequenceEqual(before) &&
            File.ReadAllBytes(store.ImagePath(first.Id)).SequenceEqual(png), "unrelated files unchanged");
    }
}
