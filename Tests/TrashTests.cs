namespace PlateStudio;

internal static partial class Program
{
    private static void TestTrash(string root, Entry sample, byte[] png)
    {
        var start = checks;
        var library = Path.Combine(root, "Library");
        var bin = Path.Combine(root, "Trash");
        var store = new CollectionStore(library);
        Require(store.TrashPath == bin && store.ReadTrash().Items.Count == 0 &&
            !Directory.Exists(bin), "opening an empty bin is read-only");

        // Identical titles ensure each destructive action targets its confirmed ID.
        Entry Save(bool withImage = true, bool archived = false)
        {
            var entry = sample with { Id = Guid.NewGuid(), Title = "同名收藏 A", Archived = archived };
            store.Save(entry, false);
            if (withImage) store.SaveThumbnail(entry.Id, png);
            return entry;
        }
        string Active(Entry entry) => Path.Combine(library, $"{entry.Id:N}.json");
        string Deleted(Entry entry) => Path.Combine(bin, $"{entry.Id:N}.json");
        string Photo(Entry entry) => Path.Combine(bin, $"{entry.Id:N}.png");
        TrashItem Find(Entry entry) => store.ReadTrash().Items.Single(t => t.Item.Id == entry.Id);
        bool Intact(Entry entry) => File.ReadAllText(Deleted(entry)) == CollectionStore.ToJson(entry) &&
            File.ReadAllBytes(Photo(entry)).SequenceEqual(png);

        var keep = Save();
        var keepJson = File.ReadAllBytes(Active(keep));
        var old = Save(archived: true);
        var plain = Save(false);
        var oldBytes = new FileInfo(Active(old)).Length + png.Length;
        var plainBytes = new FileInfo(Active(plain)).Length;
        Require(store.StoredBytes(old) == oldBytes && store.StoredBytes(plain) == plainBytes,
            "active byte count includes only the matching optional thumbnail");
        store.Delete(old);
        store.Delete(plain);
        var oldSnapshot = Find(old);
        Require(store.TrashImagePath(old.Id) == Photo(old) && Intact(old), "read legacy pair in sibling Trash");
        Require(oldSnapshot.Bytes == oldBytes && oldSnapshot.ImageBytes == png.Length &&
            Find(plain).Bytes == plainBytes && !File.Exists(Photo(plain)), "exact bin totals with and without PNG");
        Require(store.ReadAll().Items.Single().Id == keep.Id && store.ReadTrash().Items.Count == 2,
            "library and bin have independent listings");
        var rows = store.ReadTrash().Items;
        var single = rows.Single(t => t.Item.Id == old.Id).Item;
        Require(PurgeRequest.Create(rows, "同名", null) == null && PurgeRequest.Create(rows, " ", null) == null &&
            PurgeRequest.Create([], "", null) == null, "no clear while searching or empty");
        Require(PurgeRequest.Create(rows, "", keep) == null && PurgeRequest.Create(rows, "其他", single) == null &&
            PurgeRequest.Create(rows, "", oldSnapshot.Item) == null, "reject foreign, invisible or stale selections");
        var one = PurgeRequest.Create(rows, "同名", single);
        Require(one is { All: false, Items.Count: 1 } && one.Items[0].Item.Id == old.Id &&
            one.Caption.Contains(old.Title) && one.Caption.Contains(PurgeRequest.FormatSize(oldBytes)),
            "single confirmation includes the selected item and its size");
        var all = PurgeRequest.Create(rows, "", null);
        rows.Clear();
        Require(all is { All: true, Items.Count: 2 } && all.Caption.Contains("2 筆") &&
            all.Caption.Contains(PurgeRequest.FormatSize(oldBytes + plainBytes)), "frozen confirmation with count and total");
        Require(store.ReadMoved(old.Id)?.Bytes == oldBytes && store.ReadMoved(keep.Id) == null,
            "refreshing a single moved item does not require scanning other thumbnails");

        // Restoration must not mix a deleted entry with another file of the same ID.
        File.WriteAllText(Active(old), "keep");
        Throws<IOException>(() => store.Restore(oldSnapshot), "restore cannot replace existing JSON");
        Require(File.ReadAllText(Active(old)) == "keep" && !File.Exists(store.ImagePath(old.Id)) &&
            Intact(old), "restore conflict leaves the original pair intact");
        File.Delete(Active(old));
        File.WriteAllBytes(store.ImagePath(plain.Id), png);
        Throws<IOException>(() => store.Restore(Find(plain)), "do not attach unrelated orphan PNG on restore");
        Require(!File.Exists(Active(plain)) && File.Exists(Deleted(plain)) &&
            File.ReadAllBytes(store.ImagePath(plain.Id)).SequenceEqual(png), "orphan remains untouched");
        File.Delete(store.ImagePath(plain.Id));
        store.Restore(Find(plain));
        store.Restore(oldSnapshot);
        Require(!File.Exists(Deleted(old)) && !File.Exists(Photo(old)) && !File.Exists(Deleted(plain)) &&
            store.ReadTrash().Items.Count == 0, "restore removes both entries from the bin");
        var restored = store.ReadAll().Items.Single(x => x.Id == old.Id);
        Require(CollectionStore.ToJson(restored with { Archived = true }) == CollectionStore.ToJson(old) &&
            File.ReadAllBytes(store.ImagePath(old.Id)).SequenceEqual(png), "legacy entry restores all design values");
        Require(File.ReadAllText(Active(plain)) == CollectionStore.ToJson(plain) &&
            !File.Exists(store.ImagePath(plain.Id)), "thumbnail-free restore");
        Require(store.Purge([oldSnapshot]) == (0, 1) && File.Exists(Active(old)) &&
            File.Exists(store.ImagePath(old.Id)), "stale trash request cannot remove restored item");

        store.Delete(restored);
        store.Delete(plain);
        Require(store.Purge([]) == (0, 0) && store.ReadTrash().Items.Count == 2, "empty selection is a no-op");
        Require(store.Purge([Find(old)]) == (1, 0) && !File.Exists(Deleted(old)) &&
            !File.Exists(Photo(old)) && File.Exists(Deleted(plain)), "permanent delete only selected pair");

        var changed = Save();
        var changedImage = Save();
        var intact = Save();
        foreach (var entry in new[] { changed, changedImage, intact }) store.Delete(entry);
        var confirmed = PurgeRequest.Create(store.ReadTrash().Items, "", null)
            ?? throw new InvalidOperationException("expected a clear confirmation");
        var late = Save();
        store.Delete(late);
        var edited = CollectionStore.ToJson(changed with { Title = "同名收藏 B" });
        File.WriteAllText(Deleted(changed), edited);
        File.SetLastWriteTimeUtc(Photo(changedImage), File.GetLastWriteTimeUtc(Photo(changedImage)).AddMinutes(2));
        Require(store.Purge(confirmed.Items) == (2, 2), "clear rechecks changed JSON and thumbnail before deleting");
        Require(!File.Exists(Deleted(plain)) && !File.Exists(Deleted(intact)) &&
            !File.Exists(Photo(intact)), "clear removes only unchanged confirmed entries");
        Require(File.ReadAllText(Deleted(changed)) == edited && File.ReadAllBytes(Photo(changed)).SequenceEqual(png) &&
            Intact(changedImage) && Intact(late), "edits and later additions survive a stale confirmation");

        if (OperatingSystem.IsWindows())
        {
            foreach (var path in new[] { Deleted(late), Photo(late) })
            {
                var item = Find(late);
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Require(store.Purge([item]) == (0, 1), "locked pair reports failure");
                Require(Intact(late), "locked pair remains recoverable");
            }
        }

        var corrupt = Path.Combine(bin, $"{Guid.NewGuid():N}.json");
        var mismatch = Path.Combine(bin, $"{Guid.NewGuid():N}.json");
        var foreign = Path.Combine(bin, "notes.txt");
        var orphan = Path.Combine(bin, $"{Guid.NewGuid():N}.png");
        var nested = Path.Combine(Directory.CreateDirectory(Path.Combine(bin, "other")).FullName, $"{keep.Id:N}.json");
        var damaged = Save();
        store.Delete(damaged);
        File.WriteAllBytes(Photo(damaged), [1, 2, 3]);
        File.WriteAllText(corrupt, "{");
        File.WriteAllBytes(mismatch, keepJson);
        File.WriteAllText(foreign, "stay");
        File.WriteAllBytes(orphan, png);
        File.WriteAllBytes(nested, keepJson);
        var remaining = store.ReadTrash();
        Require(remaining.Skipped >= 3 && remaining.Items.Count == 3, "bad PNG, bad and mismatched JSON are not eligible");
        Require(store.Purge(remaining.Items) == (3, 0) && store.ReadTrash().Items.Count == 0, "clear eligible entries");
        Require(File.ReadAllText(corrupt) == "{" && File.ReadAllBytes(mismatch).SequenceEqual(keepJson) &&
            File.ReadAllText(foreign) == "stay" && File.ReadAllBytes(orphan).SequenceEqual(png) &&
            File.ReadAllBytes(nested).SequenceEqual(keepJson), "clear never wipes unrelated files or subdirectories");
        Require(File.ReadAllText(Deleted(damaged)) == CollectionStore.ToJson(damaged) &&
            File.ReadAllBytes(Photo(damaged)).SequenceEqual(new byte[] {1, 2, 3}), "keep damaged pair for manual recovery");
        Require(File.ReadAllBytes(Active(keep)).SequenceEqual(keepJson) &&
            File.ReadAllBytes(store.ImagePath(keep.Id)).SequenceEqual(png), "unselected library entry unchanged");
        Console.WriteLine($"PASS {checks - start} recycle bin checks including conflicts, stale confirmations and skipped files.");
    }
}
