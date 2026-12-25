using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Common.Math;

namespace PlateStudio;

internal sealed record Entry(int Schema, Guid Id, DateTimeOffset Created, string Title,
    PortraitLook Portrait, PlateStyle? Style, bool Archived)
{
    public const int MaxTitleLength = 96;

    public static Entry New(string title, PortraitLook portrait, PlateStyle? style)
    {
        var when = DateTimeOffset.Now;
        return new(1, Guid.NewGuid(), when, string.IsNullOrWhiteSpace(title)
            ? $"肖像 {when:yyyy-MM-dd HH:mm:ss}" : title.Trim(), portrait, style, false);
    }

    public bool IsValid() => Schema == 1 && Id != Guid.Empty && Created != default &&
        !string.IsNullOrWhiteSpace(Title) && Title.Length <= MaxTitleLength && !Title.Any(char.IsControl) &&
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

    public Entry Duplicate(Entry source)
    {
        CheckSource(source);
        const string suffix = " 副本";
        var title = source.Title;
        var limit = Entry.MaxTitleLength - suffix.Length;
        if (title.Length > limit)
        {
            // Keep an entire grapheme when truncating names with emoji or combining marks.
            var end = System.Globalization.StringInfo.ParseCombiningCharacters(title).Last(i => i <= limit);
            title = title[..end].TrimEnd();
        }
        var style = source.Style is { } plate ? plate with { Decorations = [.. plate.Decorations] } : null;
        var copy = Entry.New(title + suffix, source.Portrait, style);
        var image = new FileInfo(ImagePath(source.Id));
        if (!image.Exists)
        {
            Save(copy, false);
            return copy;
        }

        if (image.Length > MaxImageBytes) throw new InvalidDataException("縮圖過大。");
        var png = File.ReadAllBytes(image.FullName);
        ValidateThumbnail(png);
        var newImage = ImagePath(copy.Id);
        Write(newImage, png, false);
        try { Save(copy, false); }
        catch
        {
            File.Delete(newImage);
            throw;
        }
        return copy;
    }

    public void Delete(Entry item)
    {
        CheckSource(item);
        var trash = Path.GetFullPath(Path.Combine(DirectoryPath, "..", "Trash"));
        Directory.CreateDirectory(trash);
        var path = EntryPath(item.Id);
        var image = ImagePath(item.Id);
        var savedImage = Path.Combine(trash, Path.GetFileName(image));
        var hasImage = File.Exists(image);
        // Move the JSON last. The entry stays listed if either move fails.
        if (hasImage) File.Move(image, savedImage);
        try { File.Move(path, Path.Combine(trash, Path.GetFileName(path))); }
        catch
        {
            if (hasImage) File.Move(savedImage, image);
            throw;
        }
    }

    private void CheckSource(Entry item)
    {
        var path = EntryPath(item.Id);
        if (!item.IsValid() || new FileInfo(path).Length is <= 0 or > 65536 ||
            JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(path), Json) is not { } current ||
            ToJson(current) != ToJson(item))
            throw new InvalidDataException("收藏已變更，請重讀後再試。");
    }

    private const int MaxImageBytes = 16777216;

    public void SaveThumbnail(Guid id, byte[] png)
    {
        ValidateThumbnail(png);
        if (!File.Exists(EntryPath(id))) throw new FileNotFoundException("找不到對應的肖像。");
        Write(ImagePath(id), png, false);
    }

    private static void ValidateThumbnail(byte[] png)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (png.Length is < 33 or > MaxImageBytes || !png.AsSpan(0, 8).SequenceEqual(signature) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) is 0 or > 2048 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)) is 0 or > 2048)
            throw new InvalidDataException("縮圖格式不符。");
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
