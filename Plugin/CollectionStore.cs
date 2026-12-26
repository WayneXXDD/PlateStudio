using System.Security.Cryptography;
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

// The confirmation refers to these exact files, even if another window has refreshed its list.
internal sealed record TrashItem(Entry Item, long Bytes, long ImageBytes, long ImageWriteTicks)
{
    internal string Origin { get; init; } = "";
    internal long JsonWriteTicks { get; init; }
    internal string JsonHash { get; init; } = "";
    internal string ImageHash { get; init; } = "";
}

// Only the rows shown at confirmation can be removed, even if files arrive later.
internal sealed class PurgeRequest
{
    public bool All { get; }
    public IReadOnlyList<TrashItem> Items { get; }
    public string Caption { get; }

    private PurgeRequest(TrashItem[] items, bool all)
    {
        All = all;
        Items = Array.AsReadOnly(items);
        var target = all ? $"清空資源回收桶中的 {items.Length} 筆收藏？" : $"永久刪除「{items[0].Item.Title}」？";
        Caption = $"{target}\n檔案大小　{FormatSize(items.Sum(t => t.Bytes))}";
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1048576 => $"{bytes / 1024d:0.##} KiB",
        _ => $"{bytes / 1048576d:0.00} MiB"
    };

    public static bool CanClear(List<TrashItem> trash, string search) => trash.Count > 0 && search.Length == 0;

    public static PurgeRequest? Create(List<TrashItem> trash, string search, Entry? single)
    {
        if (single == null) return CanClear(trash, search) ? new([.. trash], true) : null;
        if (!single.Title.Contains(search, StringComparison.OrdinalIgnoreCase)) return null;
        var target = trash.Find(t => ReferenceEquals(t.Item, single));
        return target != null ? new([target], false) : null;
    }
}

internal sealed class CollectionStore(string directory)
{
    private static readonly JsonSerializerOptions Json = CreateOptions();
    public string DirectoryPath { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    public string TrashPath { get; } = Path.GetFullPath(Path.Combine(directory, "..", "Trash"));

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
    public string TrashImagePath(Guid id) => Path.Combine(TrashPath, $"{id:N}.png");
    private string TrashEntryPath(Guid id) => Path.Combine(TrashPath, $"{id:N}.json");

    private static bool FileProblem(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    // A missing optional PNG is allowed. An inaccessible file, directory, or link isn't.
    private static bool Exists(string path, bool folder = false)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if ((attributes & FileAttributes.ReparsePoint) != 0 ||
            ((attributes & FileAttributes.Directory) != 0) != folder)
            throw new IOException("收藏路徑異常，已停止操作。");
        return true;
    }

    private void CheckFolders()
    {
        if (DirectoryPath.Equals(TrashPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("收藏與資源回收桶路徑重複。");
        for (var parent = Directory.GetParent(DirectoryPath); parent != null; parent = parent.Parent)
            Exists(parent.FullName, true);
        Exists(DirectoryPath, true);
        Exists(TrashPath, true);
    }

    private static Entry ReadEntry(string path, Guid id, out byte[] bytes)
    {
        if (!Exists(path)) throw new FileNotFoundException("找不到這筆收藏。", path);
        if (new FileInfo(path).Length is <= 0 or > 65536)
            throw new InvalidDataException("收藏檔案大小異常。");
        bytes = File.ReadAllBytes(path);
        var value = JsonSerializer.Deserialize<Entry>(bytes, Json);
        if (value == null || !value.IsValid() || value.Id != id)
            throw new InvalidDataException("收藏內容與檔名不符。");
        return value;
    }

    private static (List<T> Items, int Skipped) ReadFolder<T>(string folder, Func<Guid, T> read,
        Func<T, DateTimeOffset> created)
    {
        var results = new List<T>();
        var skipped = 0;
        try
        {
            if (!Exists(folder, true)) return (results, 0);
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                try
                {
                    var name = Path.GetFileName(path);
                    if (name.Length == 37 && Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out var id))
                        results.Add(read(id));
                    else skipped++;
                }
                catch (Exception ex) when (FileProblem(ex)) { skipped++; }
            }
        }
        catch (Exception ex) when (FileProblem(ex)) { skipped++; }
        results.Sort((a, b) => created(b).CompareTo(created(a)));
        return (results, skipped);
    }

    public (List<Entry> Items, int Skipped) ReadAll() =>
        ReadFolder(DirectoryPath, id => ReadEntry(EntryPath(id), id, out _), e => e.Created);

    public long StoredBytes(Entry item)
    {
        try
        {
            var path = EntryPath(item.Id);
            var image = ImagePath(item.Id);
            if (!Exists(path)) return 0;
            return new FileInfo(path).Length + (Exists(image) ? new FileInfo(image).Length : 0);
        }
        catch (Exception ex) when (FileProblem(ex)) { return 0; }
    }

    public (List<TrashItem> Items, int Skipped) ReadTrash() =>
        ReadFolder(TrashPath, id => Snapshot(id, out _), e => e.Item.Created);

    public TrashItem? ReadMoved(Guid id)
    {
        try
        {
            CheckFolders();
            return Snapshot(id, out _);
        }
        catch (Exception ex) when (FileProblem(ex)) { return null; }
    }

    private TrashItem Snapshot(Guid id, out byte[] bytes)
    {
        var path = TrashEntryPath(id);
        var item = ReadEntry(path, id, out bytes);
        var image = TrashImagePath(id);
        long length = 0, ticks = 0;
        var hash = "";
        if (Exists(image))
        {
            using var file = File.OpenRead(image);
            ValidateHeader(file);
            length = file.Length;
            ticks = File.GetLastWriteTimeUtc(image).Ticks;
            file.Position = 0;
            hash = Convert.ToHexString(SHA256.HashData(file));
        }
        return new(item, bytes.LongLength + length, length, ticks)
        {
            Origin = TrashPath, JsonWriteTicks = File.GetLastWriteTimeUtc(path).Ticks,
            JsonHash = Convert.ToHexString(SHA256.HashData(bytes)), ImageHash = hash
        };
    }

    public void Save(Entry entry, bool update)
    {
        if (!entry.IsValid()) throw new InvalidDataException("名片資料或收藏名稱無效。");
        Write(EntryPath(entry.Id), JsonSerializer.SerializeToUtf8Bytes(entry, Json), update);
    }

    public Entry Rename(Entry source, string title)
    {
        CheckSource(source);
        var changed = source with { Title = title };
        Save(changed, true);
        return changed;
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
        CheckFolders();
        CheckSource(item);
        // Reject a pair that could not be listed or restored from the bin.
        var photo = ImagePath(item.Id);
        if (Exists(photo))
        {
            using var file = File.OpenRead(photo);
            ValidateHeader(file);
        }
        Directory.CreateDirectory(TrashPath);
        MovePair(EntryPath(item.Id), TrashEntryPath(item.Id));
    }

    private static void CheckDestination(string path)
    {
        if (Exists(path) || Exists(Path.ChangeExtension(path, ".png")))
            throw new IOException("目的地已有相同識別碼的檔案，未覆寫。");
    }

    private static void MovePair(string path, string target)
    {
        CheckDestination(target);
        var image = Path.ChangeExtension(path, ".png");
        var savedImage = Path.ChangeExtension(target, ".png");
        var hasImage = Exists(image);
        // The JSON is the listing key. Move it last in both directions.
        if (hasImage) File.Move(image, savedImage);
        try { File.Move(path, target); }
        catch
        {
            if (hasImage) File.Move(savedImage, image);
            throw;
        }
    }

    private byte[] CheckTrash(TrashItem confirmed)
    {
        CheckFolders();
        var current = Snapshot(confirmed.Item.Id, out var bytes);
        // Decoration arrays compare by reference. Compare their serialized contents instead.
        if (current != (confirmed with { Item = current.Item }) || ToJson(current.Item) != ToJson(confirmed.Item))
            throw new InvalidDataException("資源回收桶內容已變更，請重讀後再試。");
        return bytes;
    }

    public void Restore(TrashItem item)
    {
        CheckTrash(item);
        Directory.CreateDirectory(DirectoryPath);
        MovePair(TrashEntryPath(item.Item.Id), EntryPath(item.Item.Id));
    }

    public (int Removed, int Failed) Purge(IReadOnlyList<TrashItem> confirmed)
    {
        var removed = 0;
        // Never enumerate files for deletion. A later addition was not part of the confirmation.
        foreach (var item in confirmed)
        {
            try
            {
                var id = item.Item.Id;
                var original = CheckTrash(item);
                CheckDestination(EntryPath(id));
                var path = TrashEntryPath(id);
                File.Delete(path);
                try
                {
                    if (item.ImageBytes > 0) File.Delete(TrashImagePath(id));
                }
                catch
                {
                    // Keep the small JSON, not the entire thumbnail, for rollback.
                    Write(path, original, false);
                    throw;
                }
                removed++;
            }
            catch (Exception ex) when (FileProblem(ex)) { /* Keep processing independent items. */ }
        }
        return (removed, confirmed.Count - removed);
    }

    private void CheckSource(Entry item)
    {
        var current = ReadEntry(EntryPath(item.Id), item.Id, out _);
        if (!item.IsValid() || ToJson(current) != ToJson(item))
            throw new InvalidDataException("收藏已變更，請重讀後再試。");
    }

    private const int MaxImageBytes = 16777216;

    public void SaveThumbnail(Guid id, byte[] png)
    {
        ValidateThumbnail(png);
        if (!File.Exists(EntryPath(id))) throw new FileNotFoundException("找不到對應的肖像。");
        Write(ImagePath(id), png, false);
    }

    private static void ValidateHeader(FileStream file)
    {
        if (file.Length is < 33 or > MaxImageBytes) throw new InvalidDataException("縮圖大小異常。");
        Span<byte> header = stackalloc byte[33];
        file.ReadExactly(header);
        ValidateThumbnail(header);
    }

    private static void ValidateThumbnail(ReadOnlySpan<byte> png)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (png.Length is < 33 or > MaxImageBytes || !png[..8].SequenceEqual(signature) ||
            !png.Slice(12, 4).SequenceEqual("IHDR"u8) ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png[16..]) is 0 or > 2048 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png[20..]) is 0 or > 2048)
            throw new InvalidDataException("縮圖格式不符。");
    }

    private static void Write(string path, byte[] data, bool update)
    {
        var parentPath = Path.GetDirectoryName(path) ?? throw new IOException("無法辨識收藏資料夾。");
        if (!Exists(parentPath, true)) Directory.CreateDirectory(parentPath);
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
