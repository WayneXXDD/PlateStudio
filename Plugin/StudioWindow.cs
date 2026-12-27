using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;

namespace PlateStudio;

internal sealed partial class StudioWindow : Window, IDisposable
{
    private static readonly Vector4 Aqua = new(0.46f, 0.87f, 0.84f, 1);
    private static readonly Vector4 Amber = new(1, 0.79f, 0.41f, 1);
    private readonly CollectionStore store;
    private readonly PortraitEditor editor;
    private readonly Labels labels;
    private readonly ITextureProvider textures;
    private readonly ITextureReadbackProvider readback;
    private readonly IPluginLog log;
    private readonly CancellationTokenSource stopping = new();

    private List<Entry> entries = [];
    private Entry? current;
    private ISharedImmediateTexture? image;
    private Task<Action>? pending;
    private bool loaded;
    private bool saveImage = true;
    private bool warning;
    private string status = "打開想收藏的冒險者名片，等角色顯示後再按「擷取收藏」。";
    private string search = "";
    private string draft = "";
    private string rename = "";
    private string stamp = "";

    public StudioWindow(CollectionStore store, PortraitEditor editor, IDataManager data, IPluginLog log,
        ITextureProvider textures, ITextureReadbackProvider readback, PlateGame game)
        : base("Plate Studio   /   名片收藏###PlateStudio")
    {
        this.store = store;
        this.game = game;
        design = new DesignEditor(game);
        this.editor = editor;
        this.log = log;
        this.textures = textures;
        this.readback = readback;
        labels = new Labels(data);
        Size = new(745, 556);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(610, 405), MaximumSize = new(4000, 4000) };
    }

    public override void OnOpen()
    {
        if (!loaded && pending == null) Reload();
    }

    public void Dispose()
    {
        stopping.Cancel();
        stopping.Dispose();
        image = null;
    }

    private void Notice(string text, bool alert = false, QuickMode source = QuickMode.None)
    {
        (status, warning) = (text, alert);
        if (source == QuickMode.None || attachment.Mode != source) return;
        feedback = text;
        feedbackWarning = alert;
        feedbackUntil = Environment.TickCount64 + (alert ? 4800 : 2300);
    }

    // The background side only handles managed snapshots. Apply its result on the next visible frame.
    private void FinishWork()
    {
        if (pending is not { IsCompleted: true } task) return;
        pending = null;
        try
        {
            var finish = task.GetAwaiter().GetResult();
            finish();
        }
        catch (InvalidDataException ex)
        {
            Notice($"未完成操作。{ex.Message} 請檢查檔案後按「重讀」。", true, attachment.Mode);
        }
        catch (Exception ex)
        {
            Notice("無法完成收藏操作。請檢查資料夾權限與剩餘空間，再重新讀取。", true, attachment.Mode);
            log.Error(ex, "Plate Studio collection operation failed.");
        }
    }

    private void Reload(bool includeTrash = true)
    {
        var selectedId = current?.Id;
        pending = Task.Run<Action>(() =>
        {
            var (items, skipped) = store.ReadAll();
            var sizes = items.ToDictionary(item => item.Id, store.StoredBytes);
            var bin = includeTrash ? store.ReadTrash() : (Items: new List<TrashItem>(), Skipped: 0);
            return () =>
            {
                entries = items;
                librarySizes = sizes;
                if (includeTrash) SetTrash(bin);
                skipped += bin.Skipped;
                loaded = true;
                Filter(selectedId);
                if (skipped != 0) Notice($"已略過 {skipped} 份無法讀取的收藏，原檔保留。", true);
                else Notice("打開想收藏的冒險者名片，等角色顯示後再按「擷取收藏」。");
            };
        });
    }

    private void Capture(bool quick = false)
    {
        if (pending != null || design.Busy) return;
        if (!PlateCapture.TryCapture(out var portrait, out var style, out var reason))
        {
            Notice(reason, true, QuickMode.Capture);
            return;
        }
        var item = Entry.New(quick ? "" : draft, portrait, style);
        if (!item.IsValid())
        {
            Notice("請使用不超過 96 字、沒有控制字元的名稱。", true);
            return;
        }
        // Take the texture reference on this same UI frame, before the player can close the card.
        var pixels = saveImage ? Thumbnail.CaptureAsync(readback, stopping.Token) : null;
        var firstCapture = !loaded;
        var origin = attachment;
        pending = Task.Run<Action>(async () =>
        {
            var library = firstCapture ? store.ReadAll().Items : null;
            var sizes = library?.ToDictionary(entry => entry.Id, store.StoredBytes);
            store.Save(item, false);
            var savedImage = false;
            if (pixels != null && await pixels.ConfigureAwait(false) is { } png)
            {
                try
                {
                    store.SaveThumbnail(item.Id, png);
                    savedImage = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // The independent JSON has already been committed.
                }
            }
            var bytes = store.StoredBytes(item);
            return () =>
            {
                if (library != null && sizes != null)
                {
                    entries = library;
                    librarySizes = sizes;
                }
                librarySizes[item.Id] = bytes;
                loaded = true;
                entries.Insert(0, item);
                if (!quick) draft = "";
                search = "";
                inTrash = false;
                Filter(item.Id);
                var missing = pixels != null && !savedImage;
                Notice(missing ? "已保存肖像與版面設定，這次未能保存縮圖。" : "已保存至本機收藏。",
                    missing, origin.SameWindow(attachment) ? QuickMode.Capture : QuickMode.None);
            };
        });
    }

    private void Rename(Entry source, string title)
    {
        if (inTrash || pending != null || design.Busy || !ReferenceEquals(source, current)) return;
        if (title.Length is 0 or > Entry.MaxTitleLength || title.Any(char.IsControl))
        {
            Notice("請輸入 1 至 96 字的收藏名稱。", true);
            return;
        }
        pending = Task.Run<Action>(() =>
        {
            var changed = store.Rename(source, title);
            var bytes = store.StoredBytes(changed);
            return () =>
            {
                var index = entries.FindIndex(e => e.Id == changed.Id);
                librarySizes[changed.Id] = bytes;
                entries[index] = changed;
                search = "";
                Filter(changed.Id);
                Notice("名稱已更新。");
            };
        });
    }

    private void Duplicate(Entry item)
    {
        pending = Task.Run<Action>(() =>
        {
            var copy = store.Duplicate(item);
            var bytes = store.StoredBytes(copy);
            return () =>
            {
                entries.Insert(0, copy);
                librarySizes[copy.Id] = bytes;
                search = "";
                inTrash = false;
                Filter(copy.Id);
                Notice("已建立副本，原收藏保留。");
            };
        });
    }

    private void CopySettings(Entry item)
    {
        ImGui.SetClipboardText(CollectionStore.ToJson(item));
        Notice("已複製這份收藏的設定，不含縮圖。");
    }

    private void Select(Entry? item)
    {
        menuTarget = null;
        current = item;
        rename = item?.Title ?? "";
        stamp = item?.Created.ToLocalTime().ToString("yyyy/MM/dd  HH:mm:ss") ?? "";
        labels.Select(item);
        image = null;
        if (item == null) return;
        var path = inTrash ? store.TrashImagePath(item.Id) : store.ImagePath(item.Id);
        if (File.Exists(path)) image = textures.GetFromFile(path);
    }

    public override void Draw()
    {
        EnsureTrashLoaded();
        var em = ImGui.GetTextLineHeight();
        ImGui.BeginDisabled(pending != null || design.Busy);
        ImGui.SetNextItemWidth(Math.Clamp(ImGui.GetContentRegionAvail().X - 16 * em, 5 * em, 22 * em));
        ImGui.InputTextWithHint("##name", "收藏名稱（留空用時間）", ref draft, 384);
        ImGui.SameLine();
        ImGui.Checkbox("存縮圖", ref saveImage);
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.07f, 0.38f, 0.39f, 1));
        if (ImGui.Button("擷取收藏")) Capture();
        ImGui.PopStyleColor();
        ImGui.EndDisabled();
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(warning && pending == null ? Amber : Aqua, pending == null ? status : "處理本機收藏中…");
        ImGui.PopTextWrapPos();
        ImGui.Separator();
        var width = Math.Min(18 * em, ImGui.GetContentRegionAvail().X * .40f);
        if (ImGui.BeginChild("##left", new Vector2(width, 0), true)) DrawList();
        ImGui.EndChild();
        ImGui.SameLine();
        if (ImGui.BeginChild("##right", Vector2.Zero, false)) DrawDetail(em);
        ImGui.EndChild();
    }

    private void DrawDetail(float em)
    {
        if (current is not { } item)
        {
            ImGui.Spacing();
            if (inTrash)
            {
                ImGui.TextColored(Aqua, "資源回收桶");
                ImGui.TextWrapped("選取一筆即可預覽或還原。回收桶不會自動清空。");
                return;
            }
            ImGui.TextColored(Aqua, "收藏與套用");
            ImGui.TextWrapped("1. 打開自己或別人的冒險者名片，擷取喜歡的構圖。");
            ImGui.TextWrapped("2. 開啟自己的 Edit Portrait 或 Edit Plate，按旁邊的匯入按鈕。");
            ImGui.TextWrapped("3. 肖像與版面分開預覽，確認後再用遊戲的儲存鍵。");
            ImGui.Spacing();
            ImGui.TextDisabled("縮圖只保存在你的電腦，可取消勾選。");
            return;
        }
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(item.Title);
        ImGui.PopTextWrapPos();
        ImGui.TextDisabled(stamp);
        var tab = QuickMode.None;
        if (ImGui.BeginChild("##details", new Vector2(0, -ImGui.GetFrameHeightWithSpacing() - em * 2.4f), false))
        {
            if (ImGui.BeginTabBar("##tabs"))
            {
                if (ImGui.BeginTabItem("肖像"))
                {
                    tab = QuickMode.Portrait;
                    if (ImGui.BeginChild("##portraitDetails", Vector2.Zero, false)) DrawPortrait(em);
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("名片版面"))
                {
                    tab = QuickMode.Design;
                    if (item.Style != null) DrawDesignPreview(labels.SelectedDesign, em, image);
                    DrawRows(labels.Plate, em);
                    ImGui.Spacing();
                    if (labels.Plate.Count > 0 && ImGui.SmallButton("複製版面清單"))
                    {
                        ImGui.SetClipboardText(string.Join(Environment.NewLine,
                            labels.Plate.Select(v => $"{v.Label}　{v.Text}")));
                        Notice("已複製名片版面清單。");
                    }
                    if (item.Style == null) ImGui.TextDisabled("這筆收藏沒有版面資料。");
                    ImGui.EndTabItem();
                }
                if (!inTrash && ImGui.BeginTabItem("管理"))
                {
                    ImGui.Spacing();
                    ImGui.BeginDisabled(pending != null || design.Busy);
                    ImGui.SetNextItemWidth(-1);
                    ImGui.InputTextWithHint("##rename", "收藏名稱", ref rename, 384);
                    if (ImGui.Button("重新命名")) Rename(item, rename.Trim());
                    ImGui.SameLine();
                    if (ImGui.Button("複製為新收藏")) Duplicate(item);
                    ImGui.EndDisabled();
                    ImGui.Spacing();
                    if (ImGui.Button("複製設定 JSON")) CopySettings(item);
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
        }
        ImGui.EndChild();
        ImGui.Separator();
        if (inTrash)
        {
            ImGui.TextWrapped("還原至收藏後即可匯入。回收桶不會自動清空。");
            return;
        }
        if (tab == QuickMode.None) return;
        ImGui.BeginDisabled(design.Busy || pending != null || (tab == QuickMode.Design && item.Style == null));
        if (ImGui.Button(Title(tab))) Import(tab, item);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!CanUndo(tab));
        if (ImGui.Button("還原上一步")) Undo(tab);
        ImGui.EndDisabled();
        ImGui.TextWrapped(Description(tab));
    }

    private void DrawPortrait(float em)
    {
        var sections = labels.Portrait;
        if (sections.Length == 0) return;
        var beside = image != null && ImGui.GetContentRegionAvail().X >= 23 * em &&
            ImGui.BeginTable("##portraitHeader", 2, ImGuiTableFlags.NoPadOuterX);
        if (beside)
        {
            ImGui.TableSetupColumn("縮圖", ImGuiTableColumnFlags.WidthFixed, 6.5f * em);
            ImGui.TableSetupColumn("外觀", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
        }
        DrawImage(em);
        if (beside) ImGui.TableSetColumnIndex(1);
        DrawPortraitSection(sections[0], em);
        ImGui.Spacing();
        if (ImGui.SmallButton("複製肖像清單"))
        {
            ImGui.SetClipboardText(PortraitSection.CopyText(sections));
            Notice("已複製肖像參數清單。");
        }
        if (beside) ImGui.EndTable();
        for (var i = 1; i < sections.Length; i++)
        {
            ImGui.Spacing();
            DrawPortraitSection(sections[i], em);
        }
    }

    private static void DrawPortraitSection(PortraitSection section, float em)
    {
        ImGui.TextColored(Amber, section.Title);
        ImGui.Separator();
        var compact = ImGui.GetContentRegionAvail().X < 14 * em;
        var valueX = ImGui.GetCursorPosX() + 5.2f * em;
        foreach (var row in section.Rows)
        {
            ImGui.TextColored(Aqua, row.Label);
            if (!compact)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosX(valueX);
            }
            if (row.Swatch is { } color)
            {
                var start = ImGui.GetCursorScreenPos();
                var draw = ImGui.GetWindowDrawList();
                draw.AddRectFilled(start, start + new Vector2(em), 0x99ffffff, em * .18f);
                draw.AddRectFilled(start + Vector2.One, start + new Vector2(em - 1), color, em * .13f);
                ImGui.Dummy(new Vector2(em));
                ImGui.SameLine();
            }
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(row.Text);
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();
        }
    }

    private void DrawImage(float em)
    {
        if (image == null) return;
        if (!image.TryGetWrap(out var texture, out var error))
        {
            ImGui.TextDisabled(error == null ? "載入縮圖中…" : "縮圖無法顯示，設定仍可使用。");
            return;
        }
        if (texture.Width <= 0 || texture.Height <= 0) return;
        var scale = Math.Min(em * 10 / texture.Height, ImGui.GetContentRegionAvail().X / texture.Width);
        var size = new Vector2(texture.Width, texture.Height) * scale;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (ImGui.GetContentRegionAvail().X - size.X) * .5f);
        ImGui.Image(texture.Handle, size);
    }

    private static void DrawRows(List<(string Label, string Text)> rows, float em)
    {
        foreach (var row in rows)
        {
            ImGui.TextColored(Aqua, row.Label);
            ImGui.SameLine(5.2f * em);
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(row.Text);
            ImGui.PopTextWrapPos();
        }
    }
}
