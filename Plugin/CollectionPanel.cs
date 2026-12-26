using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace PlateStudio;

internal sealed partial class StudioWindow
{
    private Dictionary<Guid, long> librarySizes = [];
    private List<TrashItem> trash = [];
    private readonly List<(Entry Item, string Caption, string Size)> visible = [];
    private bool inTrash;
    private bool trashReady;
    private int skippedTrash;
    private string libraryTab = "我的收藏";
    private string trashTab = "資源回收桶";
    private string summary = "";
    private Entry? menuTarget;
    private string menuName = "";
    private PurgeRequest? confirmation;
    private const string PurgePopup = "永久刪除收藏";
    private const ImGuiWindowFlags DialogFlags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings;

    // A quick capture or the editor picker may have loaded only Library.
    private void EnsureTrashLoaded()
    {
        if (!loaded || trashReady || pending != null || design.Busy) return;
        pending = Task.Run<Action>(() =>
        {
            var bin = store.ReadTrash();
            return () =>
            {
                SetTrash(bin);
                Filter(current?.Id);
                if (skippedTrash > 0) Notice($"回收桶略過 {skippedTrash} 筆無法讀取的項目，原檔保留。", true);
            };
        });
    }

    private void SetTrash((List<TrashItem> Items, int Skipped) bin)
    {
        (trash, skippedTrash) = bin;
        trashReady = true;
    }

    private void MoveToTrash(Entry item)
    {
        if (inTrash || pending != null || design.Busy || !entries.Contains(item)) return;
        pending = Task.Run<Action>(() =>
        {
            store.Delete(item);
            var moved = store.ReadMoved(item.Id);
            return () =>
            {
                entries.Remove(item);
                librarySizes.Remove(item.Id);
                if (moved != null) trash.Insert(0, moved);
                else skippedTrash++;
                Filter(null);
                Notice(moved == null ? "已移至回收桶，但資料無法預覽。請檢查檔案後重讀。" : "已移至資源回收桶，可隨時還原。", moved == null);
            };
        });
    }

    private void Restore(Entry item)
    {
        if (!inTrash || pending != null || design.Busy ||
            trash.Find(t => t.Item == item) is not { } target) return;
        pending = Task.Run<Action>(() =>
        {
            store.Restore(target);
            return () =>
            {
                trash.Remove(target);
                entries.Insert(0, target.Item);
                librarySizes[item.Id] = target.Bytes;
                Filter(null);
                Notice("已還原至「我的收藏」。");
            };
        });
    }

    private void Purge(PurgeRequest request)
    {
        if (!inTrash || pending != null || design.Busy) return;
        pending = Task.Run<Action>(() =>
        {
            var (removed, failed) = store.Purge(request.Items);
            var bin = store.ReadTrash();
            return () =>
            {
                SetTrash(bin);
                Filter(null);
                var message = $"已永久刪除 {removed} 筆。";
                if (failed > 0) message += $"另有 {failed} 筆檔案已變更、被占用或衝突，請檢查後重讀。";
                if (skippedTrash > 0) message += $"回收桶仍有 {skippedTrash} 筆無法讀取。";
                Notice(message, failed > 0 || skippedTrash > 0);
            };
        });
    }

    private void Filter(Guid? preferred)
    {
        choices.Clear();
        choicesReady = false;
        visible.Clear();
        libraryTab = $"我的收藏 ({entries.Count})";
        trashTab = $"資源回收桶 ({trash.Count})";
        long total = 0;
        void Add(Entry entry, long bytes)
        {
            if (!entry.Title.Contains(search, StringComparison.OrdinalIgnoreCase)) return;
            total += bytes;
            visible.Add((entry, entry.Title.Replace("#", "＃", StringComparison.Ordinal), PurgeRequest.FormatSize(bytes)));
        }

        // The legacy Archived flag stays on disk for compatibility. All Library entries are usable.
        if (inTrash)
            foreach (var t in trash) Add(t.Item, t.Bytes);
        else
            foreach (var entry in entries) Add(entry, librarySizes.GetValueOrDefault(entry.Id));
        summary = $"{(search.Length == 0 ? "共" : "符合")} {visible.Count} 筆  {PurgeRequest.FormatSize(total)}";
        Select(visible.Find(v => v.Item.Id == preferred).Item ?? visible.FirstOrDefault().Item);
    }

    private void DrawFolder(bool bin, float width)
    {
        var selected = bin == inTrash;
        var label = bin ? trashTab : libraryTab;
        var padding = ImGui.GetStyle().FramePadding.X * 2;
        if (ImGui.CalcTextSize(label).X + padding > width) label = bin ? "資源回收桶" : "我的收藏";
        if (ImGui.CalcTextSize(label).X + padding > width) label = bin ? "回收桶" : "收藏";
        if (selected) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.07f, 0.38f, 0.39f, 1));
        if (ImGui.Button(label, new Vector2(width, 0)) && !selected)
        {
            inTrash = bin;
            search = "";
            Filter(null);
        }
        if (selected) ImGui.PopStyleColor();
    }

    private void DrawList()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var half = MathF.Floor((width - gap) / 2);
        var em = ImGui.GetTextLineHeight();
        ImGui.BeginDisabled(pending != null || design.Busy);
        DrawFolder(false, half);
        ImGui.SameLine();
        DrawFolder(true, half);
        var reload = ImGui.CalcTextSize("重讀").X + ImGui.GetStyle().FramePadding.X * 2;
        ImGui.SetNextItemWidth(Math.Max(1, width - gap - reload));
        if (ImGui.InputTextWithHint("##search", "搜尋名稱", ref search, 384)) Filter(current?.Id);
        ImGui.SameLine();
        if (ImGui.Button("重讀")) Reload();
        ImGui.Separator();

        var compact = width < 12 * em;
        var footer = (inTrash ? 3 : 2) + (compact ? 1 : 0);
        var height = Math.Max(2 * em, ImGui.GetContentRegionAvail().Y - footer * ImGui.GetFrameHeightWithSpacing() - 6);
        Entry? clicked = null;
        if (ImGui.BeginChild(inTrash ? "##trash" : "##items", new Vector2(0, height), false))
        {
            if (visible.Count == 0) ImGui.TextDisabled(search.Length > 0 ? "沒有符合的收藏" :
                inTrash ? skippedTrash > 0 ? "沒有可讀取的項目" : "資源回收桶是空的" : "尚無收藏");
            else clicked = DrawRows(compact);
        }
        ImGui.EndChild();
        ImGui.Separator();
        ImGui.BeginDisabled(current == null || pending != null);
        if (inTrash)
        {
            if (ImGui.Button("還原至收藏", new Vector2(half, 0)) && current != null) Restore(current);
            ImGui.SameLine();
            if (ImGui.Button("永久刪除…", new Vector2(half, 0)) && current != null) AskPurge(current);
        }
        else if (ImGui.Button("移至資源回收桶", new Vector2(width, 0)) && current != null) MoveToTrash(current);
        ImGui.EndDisabled();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(summary);
        if (!compact) ImGui.SameLine();
        if (ImGui.SmallButton("複製路徑"))
        {
            ImGui.SetClipboardText(inTrash ? store.TrashPath : store.DirectoryPath);
            Notice("已複製目前資料夾路徑。");
        }
        if (inTrash)
        {
            ImGui.BeginDisabled(!PurgeRequest.CanClear(trash, search) || pending != null);
            if (ImGui.Button(search.Length > 0 ? "清除搜尋後才能清空" : "清空資源回收桶…", new Vector2(width, 0)))
                AskPurge(null);
            ImGui.EndDisabled();
        }
        ImGui.EndDisabled();
        DrawEntryMenu(clicked);
        DrawConfirmation();
    }

    private Entry? DrawRows(bool compact)
    {
        Entry? clicked = null;
        if (!ImGui.BeginTable("##rows", compact ? 1 : 2, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.NoPadOuterX))
            return null;
        ImGui.TableSetupColumn("名稱", ImGuiTableColumnFlags.WidthStretch);
        if (!compact) ImGui.TableSetupColumn("容量", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("88.88 MiB").X);
        for (var i = 0; i < visible.Count; i++)
        {
            var (item, caption, size) = visible[i];
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.PushID(i);
            if (ImGui.Selectable(caption, current?.Id == item.Id, ImGuiSelectableFlags.SpanAllColumns)) Select(item);
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) clicked = item;
            else if (ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(item.Title);
                ImGui.TextDisabled(size);
                ImGui.TextDisabled(inTrash ? "右鍵還原或永久刪除" : "右鍵匯入或管理收藏");
                ImGui.EndTooltip();
            }
            ImGui.PopID();
            if (!compact)
            {
                ImGui.TableSetColumnIndex(1);
                ImGui.TextDisabled(size);
            }
        }
        ImGui.EndTable();
        return clicked;
    }

    private void DrawEntryMenu(Entry? clicked)
    {
        // Keep all popups in the same ID scope, independent of filtered row indices.
        if (pending != null || design.Busy) return;
        if (clicked != null)
        {
            if (current?.Id != clicked.Id) Select(clicked);
            menuTarget = clicked;
            ImGui.OpenPopup("##entryMenu");
        }
        if (menuTarget is not { } item) return;

        const string renamePopup = "重新命名收藏";
        if (ImGui.BeginPopup("##entryMenu"))
        {
            if (inTrash)
            {
                var restore = ImGui.MenuItem("還原至收藏");
                var purge = ImGui.MenuItem("永久刪除…");
                ImGui.EndPopup();
                if (restore) Restore(item);
                if (purge) AskPurge(item);
                return;
            }
            var editName = false;
            if (ImGui.MenuItem(Title(QuickMode.Portrait))) Import(QuickMode.Portrait, item);
            ImGui.BeginDisabled(item.Style == null);
            if (ImGui.MenuItem(Title(QuickMode.Design))) Import(QuickMode.Design, item);
            ImGui.EndDisabled();
            ImGui.Separator();
            if (ImGui.MenuItem("重新命名…"))
            {
                menuName = item.Title;
                editName = true;
            }
            if (ImGui.MenuItem("複製為新收藏")) Duplicate(item);
            if (ImGui.MenuItem("複製設定 JSON")) CopySettings(item);
            ImGui.Separator();
            if (ImGui.MenuItem("移至資源回收桶")) MoveToTrash(item);
            ImGui.EndPopup();
            if (editName) ImGui.OpenPopup(renamePopup);
        }

        var width = 20 * ImGui.GetTextLineHeight();
        if (!inTrash && ImGui.BeginPopupModal(renamePopup, DialogFlags))
        {
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth(width);
            var enter = ImGui.InputText("##newName", ref menuName, 384,
                ImGuiInputTextFlags.AutoSelectAll | ImGuiInputTextFlags.EnterReturnsTrue);
            var valid = menuName.AsSpan().Trim().Length is > 0 and <= Entry.MaxTitleLength;
            if (!valid) ImGui.TextColored(Amber, "請輸入 1 至 96 字的收藏名稱。");
            ImGui.BeginDisabled(!valid);
            if ((ImGui.Button("儲存") || enter) && valid)
            {
                var title = menuName.Trim();
                if (title != item.Title) Rename(item, title);
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("取消") || ImGui.IsKeyPressed(ImGuiKey.Escape)) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        else if (!ImGui.IsPopupOpen("##entryMenu")) menuTarget = null;
    }

    private void AskPurge(Entry? single)
    {
        if (!inTrash || pending != null || design.Busy) return;
        confirmation = PurgeRequest.Create(trash, search, single);
        if (confirmation != null) ImGui.OpenPopup(PurgePopup);
    }

    private void DrawConfirmation()
    {
        if (confirmation is not { } request) return;
        if (!ImGui.BeginPopupModal(PurgePopup, DialogFlags))
        {
            if (!ImGui.IsPopupOpen(PurgePopup)) confirmation = null;
            return;
        }
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 22 * ImGui.GetTextLineHeight());
        ImGui.TextUnformatted(request.Caption);
        ImGui.TextColored(Amber, "將永久刪除設定與縮圖，無法還原。");
        if (request.All && skippedTrash > 0) ImGui.TextUnformatted($"無法讀取的 {skippedTrash} 筆會保留。");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        var cancel = ImGui.Button("取消") || ImGui.IsKeyPressed(ImGuiKey.Escape);
        ImGui.SetItemDefaultFocus();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.56f, .14f, .15f, 1));
        var yes = ImGui.Button(request.All ? "確認清空" : "確認永久刪除");
        ImGui.PopStyleColor();
        if (yes || cancel)
        {
            if (yes && !cancel) Purge(request);
            confirmation = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }
}
