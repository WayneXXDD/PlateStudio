using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace PlateStudio;

internal sealed partial class StudioWindow
{
    private readonly PlateGame game;
    private readonly DesignEditor design;
    private Attachment attachment;
    private int sessionSerial;
    private long feedbackUntil;
    private string feedback = "";
    private bool feedbackWarning;
    private string filter = "";
    private sealed class Choice(Entry entry)
    {
        public readonly Entry Item = entry;
        public string? Summary;
        public ISharedImmediateTexture? Photo;
        public PlatePreview? Plate;
    }
    private readonly List<Choice> choices = [];
    private bool choicesReady;
    private bool pickerOpen;

    private static string Title(QuickMode mode) => mode switch
    {
        QuickMode.Capture => "擷取收藏",
        QuickMode.Portrait => "匯入肖像",
        _ => "匯入版面"
    };

    private static string Description(QuickMode mode) => mode switch
    {
        QuickMode.Capture => "同時收藏肖像和名片版面，之後可分開匯入。",
        QuickMode.Portrait => "只變更肖像，保留名片版面。請在遊戲內確認並儲存。",
        _ => "只變更名片版面，保留肖像。請在遊戲內確認並儲存。"
    };

    private bool CanUndo(QuickMode mode) => mode == QuickMode.Design ? design.CanUndo : editor.CanUndo;

    private void Import(QuickMode mode, Entry item)
    {
        string note;
        bool ok;
        if (mode == QuickMode.Portrait) ok = editor.TryApply(item.Portrait, out note);
        else if (mode == QuickMode.Design && item.Style != null) ok = design.Start(item.Style, out note);
        else return;
        if (!ok && mode == QuickMode.Design && game.UnavailableReason.Length != 0)
            log.Debug("Edit Plate preview unavailable: {Reason}", game.UnavailableReason);
        Notice(note, !ok, mode);
    }

    private void Undo(QuickMode mode)
    {
        var ok = mode == QuickMode.Design ? design.Start(null, out var note) : editor.TryUndo(out note);
        Notice(note, !ok, mode);
    }

    // Runs even when /platebook is closed. Work completes on the UI thread, not on the worker.
    public void DrawAttached()
    {
        var next = game.Find();
        var switched = !attachment.SameWindow(next);
        if (switched)
        {
            sessionSerial++;
            feedbackUntil = 0;
            ClearChoices();
            if (attachment.Mode == QuickMode.Design) design.Reset();
        }
        attachment = next;
        FinishWork();
        var now = Environment.TickCount64;
        if (design.Busy && design.Advance(now, out var alert) is { } message)
        {
            log.Debug("Edit Plate preview: {Result} {Reason}", message, game.UnavailableReason);
            Notice(message, alert, QuickMode.Design);
        }
        var mode = attachment.Mode;
        if (mode == QuickMode.None) return;
        var viewport = ImGui.GetMainViewport();
        var em = ImGui.GetTextLineHeight();
        var size = new Vector2(MathF.Ceiling(Math.Max(ImGui.CalcTextSize(Title(mode)).X, em * 4) + 1.6f * em),
            MathF.Ceiling(ImGui.GetFrameHeight() + .32f * em));
        if (!attachment.TryPosition(viewport.Size, size, Math.Max(7, .45f * em), out var offset)) return;

        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(viewport.Pos + offset);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        var visibleBar = ImGui.Begin("###PlateStudioShortcut", flags);
        ImGui.PopStyleVar(2);
        try
        {
            if (!visibleBar) return;
            ImGui.PushID(sessionSerial);
            try { DrawAction(mode, size, em, now); }
            finally { ImGui.PopID(); }
        }
        finally { ImGui.End(); }
    }

    private void DrawAction(QuickMode mode, Vector2 size, float em, long now)
    {
        var capture = mode == QuickMode.Capture;
        var busy = pending != null || design.Busy;
        var showResult = now < feedbackUntil && !busy;
        var text = busy ? "處理中…" : !showResult || feedbackWarning ? Title(mode) :
            capture ? "已收藏" : "預覽完成";
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, .34f * em);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(.72f, .61f, .4f, .96f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.095f, .115f, .14f, .97f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.16f, .32f, .34f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.08f, .25f, .28f, 1));
        ImGui.PushStyleColor(ImGuiCol.Text, showResult ? feedbackWarning ? Amber : Aqua : new Vector4(1, .93f, .78f, 1));
        ImGui.BeginDisabled(busy || (capture && showResult && !feedbackWarning));
        var clicked = ImGui.Button(text, size);
        ImGui.EndDisabled();
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(2);
        if (!pickerOpen && showResult && feedbackWarning)
        {
            ImGui.SetNextWindowPos(ImGui.GetItemRectMin() + new Vector2(0, size.Y + 4));
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(16 * em);
            ImGui.TextUnformatted(feedback);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
        else if (!pickerOpen && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(showResult ? feedback : Description(mode));

        if (clicked && !busy && attachment.SameWindow(game.Find()))
        {
            if (capture) Capture(true);
            else
            {
                filter = "";
                if (!loaded) Reload();
                pickerOpen = true;
                ImGui.OpenPopup("##library");
            }
        }
        if (capture || !pickerOpen) return;
        var extra = mode == QuickMode.Design ? 5 : 0;
        ImGui.SetNextWindowSizeConstraints(new Vector2((17 + extra) * em, 0), new Vector2((21 + extra) * em, 24 * em));
        if (!ImGui.BeginPopup("##library"))
        {
            ClearChoices();
            return;
        }
        try { DrawPicker(mode, em); }
        finally { ImGui.EndPopup(); }
    }

    private void ClearChoices()
    {
        pickerOpen = false;
        choices.Clear();
        choicesReady = false;
    }

    private void LoadChoices()
    {
        choices.Clear();
        foreach (var item in entries)
        {
            if (item.Archived || (attachment.Mode == QuickMode.Design && item.Style == null)) continue;
            choices.Add(new Choice(item));
        }
        choicesReady = true;
    }

    private void DrawPicker(QuickMode mode, float em)
    {
        ImGui.TextColored(Aqua, Title(mode));
        if (CanUndo(mode))
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("還原上一步"))
            {
                Undo(mode);
                ImGui.CloseCurrentPopup();
                return;
            }
        }
        ImGui.TextWrapped(Description(mode));
        if (pending != null) { ImGui.TextDisabled("讀取收藏中…"); return; }
        if (!loaded) { ImGui.TextWrapped(status); return; }
        if (!choicesReady) LoadChoices();
        if (choices.Count == 0) { ImGui.TextDisabled("目前沒有可匯入的收藏。"); return; }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##quickSearch", "搜尋收藏", ref filter, 384);
        ImGui.Separator();
        var matches = 0;
        var isPlate = mode == QuickMode.Design;
        var height = (isPlate ? 3.8f : 2.7f) * em;
        var thumbWidth = isPlate ? height * PlatePreview.Aspect : 2.2f * em;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var item = choice.Item;
            if (!item.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            matches++;
            ImGui.PushID(i);
            var pos = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var clicked = ImGui.Selectable("##entry", false, ImGuiSelectableFlags.None, new Vector2(width, height));
            var hovered = ImGui.IsItemHovered();
            if (ImGui.IsItemVisible())
            {
                if (choice.Summary == null)
                {
                    if (isPlate)
                    {
                        if (item.Style != null) choice.Plate = labels.Preview(item.Style);
                    }
                    else
                    {
                        var path = store.ImagePath(item.Id);
                        if (File.Exists(path)) choice.Photo = textures.GetFromFile(path);
                    }
                    choice.Summary = labels.Summary(item, mode);
                }
                var draw = ImGui.GetWindowDrawList();
                draw.PushClipRect(pos, pos + new Vector2(width, height), true);
                if (isPlate)
                {
                    if (choice.Plate == null || PaintDesign(choice.Plate, pos, thumbWidth, null) == PreviewState.Missing)
                        draw.AddText(pos + new Vector2(.6f * em, (height - em) / 2), ImGui.GetColorU32(ImGuiCol.TextDisabled), "無預覽");
                }
                else if (choice.Photo != null && choice.Photo.TryGetWrap(out var wrap, out _) && wrap.Height > 0)
                {
                    var factor = Math.Min(height / wrap.Height, thumbWidth / Math.Max(wrap.Width, 1));
                    draw.AddImage(wrap.Handle, pos, pos + new Vector2(wrap.Width * factor, wrap.Height * factor));
                }
                var origin = pos + new Vector2(thumbWidth + .35f * em, (height - 2.3f * em) * .5f);
                draw.AddText(origin, ImGui.GetColorU32(ImGuiCol.Text), item.Title);
                draw.AddText(origin + new Vector2(0, 1.2f * em), ImGui.GetColorU32(ImGuiCol.TextDisabled), choice.Summary);
                draw.PopClipRect();
            }
            if (hovered)
            {
                ImGui.BeginTooltip();
                if (isPlate)
                {
                    var previewWidth = Math.Min(22 * em, ImGui.GetMainViewport().Size.X * .85f);
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + previewWidth);
                    DrawDesignPreview(choice.Plate, em, tooltipWidth: previewWidth);
                }
                ImGui.TextUnformatted(item.Title);
                if (choice.Summary != null) ImGui.TextUnformatted(choice.Summary);
                if (isPlate) ImGui.PopTextWrapPos();
                ImGui.EndTooltip();
            }
            ImGui.PopID();
            if (!clicked) continue;
            if (attachment.SameWindow(game.Find())) Import(mode, item);
            ImGui.CloseCurrentPopup();
            return;
        }
        if (matches == 0) ImGui.TextDisabled("沒有符合的收藏。");
    }
}
