using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Common.Math;

namespace PlateStudio;

internal sealed record Entry(int Schema, Guid Id, DateTimeOffset Created, string Title,
    PortraitLook Portrait, PlateStyle? Style, bool Archived)
{
    public static Entry New(string title, PortraitLook portrait, PlateStyle? style)
    {
        var when = DateTimeOffset.Now;
        return new(1, Guid.NewGuid(), when, string.IsNullOrWhiteSpace(title)
            ? $"肖像 {when:yyyy-MM-dd HH:mm:ss}" : title.Trim(), portrait, style, false);
    }

    public bool IsValid() => Schema == 1 && Id != Guid.Empty && Created != default &&
        !string.IsNullOrWhiteSpace(Title) && Title.Length <= 96 && !Title.Any(char.IsControl) &&
        Portrait.IsUsable() && (Style is null || Style.Decorations is { Length: <= 5 });
}

internal sealed class CollectionStore(string directory)
{
    private static readonly JsonSerializerOptions Json = CreateOptions();
    public string DirectoryPath { get; } = Path.GetFullPath(directory);

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(ExportedPortraitData) || info.Type == typeof(HalfVector4) ||
                info.Type == typeof(HalfVector2))
                foreach (var field in info.Properties) field.IsRequired = true;
        });
        return new()
        {
            IncludeFields = true,
            WriteIndented = true,
            TypeInfoResolver = resolver,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 10,
        };
    }

    public static string ToJson(Entry entry) => JsonSerializer.Serialize(entry, Json);
    public string ImagePath(Guid id) => Path.Combine(DirectoryPath, $"{id:N}.png");
    private string EntryPath(Guid id) => Path.Combine(DirectoryPath, $"{id:N}.json");

    public (List<Entry> Items, int Skipped) ReadAll()
    {
        var results = new List<Entry>();
        var skipped = 0;
        if (!Directory.Exists(DirectoryPath)) return (results, 0);
        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "*.json"))
        {
            try
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var fileId) ||
                    new FileInfo(path).Length is <= 0 or > 65536)
                {
                    skipped++;
                    continue;
                }
                var value = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(path), Json);
                if (value == null || !value.IsValid() || value.Id != fileId) skipped++;
                else results.Add(value);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                skipped++;
            }
        }
        results.Sort((a, b) => b.Created.CompareTo(a.Created));
        return (results, skipped);
    }

    public void Save(Entry entry, bool update)
    {
        if (!entry.IsValid()) throw new InvalidDataException("名片資料或收藏名稱無效。");
        Write(EntryPath(entry.Id), JsonSerializer.SerializeToUtf8Bytes(entry, Json), update);
    }

    public void SaveThumbnail(Guid id, byte[] png)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (png.Length is < 33 or > 16777216 || !png.AsSpan(0, 8).SequenceEqual(signature) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) is 0 or > 2048 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)) is 0 or > 2048)
            throw new InvalidDataException("縮圖格式不符。");
        if (!File.Exists(EntryPath(id))) throw new FileNotFoundException("找不到對應的肖像。");
        Write(ImagePath(id), png, false);
    }

    private void Write(string path, byte[] data, bool update)
    {
        Directory.CreateDirectory(DirectoryPath);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(true);
            }
            if (update) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
