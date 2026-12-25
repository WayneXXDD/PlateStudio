namespace PlateStudio;

// The native choices are numbered independently of display order. A saved decoration array
// is sparse: its positions never identify the fields. Resolve each nonzero ID by Component.
internal static class DesignSlots
{
    public const int Count = 9, Flip = 8;
    public static ReadOnlySpan<int> DisplayOrder => [0, 4, 3, 1, 2, 5, 6, 7, Flip];
    public static string Label(int slot) => slot switch
    {
        0 => "底版", 1 => "上邊框", 2 => "下邊框", 3 => "襯底", 4 => "圖樣",
        5 => "肖像外框", 6 => "名片外框", 7 => "裝飾", Flip => "肖像位置",
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public static bool Decode(ushort plate, byte top, byte bottom, ReadOnlySpan<ushort> decorations,
        bool flipped, Func<ushort, byte> component, Span<ushort> values)
    {
        if (plate == 0 || decorations.Length > 5 || values.Length != Count) return false;
        values.Clear();
        values[0] = plate;
        values[1] = top;
        values[2] = bottom;
        values[Flip] = flipped ? (ushort)1 : (ushort)0;
        foreach (var id in decorations)
        {
            if (id == 0) continue;
            var kind = component(id);
            if (kind is < 1 or > 5 || values[kind + 2] != 0) return false;
            values[kind + 2] = id;
        }
        return true;
    }

    public static bool Decode(PlateStyle style, Func<ushort, byte> component, Span<ushort> values) =>
        Decode(style.BasePlate, style.TopBorder, style.BottomBorder, style.Decorations,
            style.InvertPortraitPlacement, component, values);
}

internal readonly record struct DesignSession(ulong Player, ushort Window, nint Storage, nint Editor);

internal interface IDesignHost
{
    string UnavailableReason => "";
    byte Component(ushort id);
    bool Available(int slot, ushort id);
    bool Read(Span<ushort> result, out DesignSession session);
    bool Preview(DesignSession expected, int slot, ushort value);
}

// Never send Save. Advance only after the actual preview reports the exact ID we requested.
// The UI can be closed, switched or edited by hand between any two callbacks.
internal sealed class DesignEditor(IDesignHost host)
{
    private sealed record Backup(DesignSession Session, ushort[] Original);
    private sealed class Edit(DesignSession session, ushort[] before, ushort[] goal, bool undo, string kept)
    {
        public readonly DesignSession Session = session;
        public readonly ushort[] Current = before;
        public readonly ushort[] Goal = goal;
        public readonly bool Undo = undo;
        public readonly string Kept = kept;
        public int Waiting = -1;
        public long Until;
    }

    private Backup? backup;
    private Edit? work;
    public bool Busy => work != null;
    public bool CanUndo => !Busy && backup != null;
    public void Reset() { work = null; backup = null; }

    public bool Start(PlateStyle? style, out string note)
    {
        note = "請開啟自己的 Edit Plate，關閉選單或確認視窗後再試。";
        var before = new ushort[DesignSlots.Count];
        if (Busy) return false;
        if (!host.Read(before, out var session))
        {
            if (host.UnavailableReason.Length > 0) note = host.UnavailableReason;
            return false;
        }
        if (backup?.Session != session) backup = null;
        var restoring = style == null;
        var goal = new ushort[DesignSlots.Count];
        if (style != null)
        {
            if (!DesignSlots.Decode(style, host.Component, goal))
            {
                note = "收藏中的版面資料不完整或無法辨識，未更動預覽。";
                return false;
            }
        }
        else if (backup != null) backup.Original.CopyTo(goal, 0);
        else
        {
            note = "這次編輯沒有可還原的版面。";
            return false;
        }

        var kept = new List<string>();
        foreach (var slot in DesignSlots.DisplayOrder)
        {
            if (slot == DesignSlots.Flip || goal[slot] == before[slot] || host.Available(slot, goal[slot])) continue;
            if (restoring)
            {
                note = $"目前無法還原{DesignSlots.Label(slot)}，未更動預覽。";
                return false;
            }
            goal[slot] = before[slot];
            kept.Add(DesignSlots.Label(slot));
        }
        var message = kept.Count == 0 ? "" : $" 未解鎖或不可用，保留原值的項目有{string.Join("、", kept)}。";
        if (before.AsSpan().SequenceEqual(goal))
        {
            note = "可用的版面設定已相同。" + message;
            return false;
        }
        if (!restoring) backup = new Backup(session, (ushort[])before.Clone());
        work = new Edit(session, before, goal, restoring, message);
        note = restoring ? "正在還原版面…" : "正在匯入名片版面…";
        return true;
    }

    // Returns a message once on completion or interruption.
    public string? Advance(long now, out bool warning)
    {
        warning = false;
        if (work is not { } edit) return null;
        Span<ushort> actual = stackalloc ushort[DesignSlots.Count];
        var readable = host.Read(actual, out var session);
        if (!readable || session != edit.Session)
        {
            work = null;
            if (readable) backup = null;
            warning = true;
            return "編輯器狀態已變更，已停止匯入，未儲存。";
        }

        if (edit.Waiting >= 0 && actual[edit.Waiting] == edit.Goal[edit.Waiting])
        {
            edit.Current[edit.Waiting] = actual[edit.Waiting];
            edit.Waiting = -1;
        }
        if (!actual.SequenceEqual(edit.Current))
        {
            work = null;
            warning = true;
            return "版面出現其他變更，已停止匯入。請檢查預覽或取消編輯。";
        }
        if (edit.Waiting >= 0)
        {
            if (now < edit.Until) return null;
            work = null;
            warning = true;
            return $"{DesignSlots.Label(edit.Waiting)}未套用，已停止。請檢查預覽或取消編輯。";
        }

        foreach (var slot in DesignSlots.DisplayOrder)
        {
            if (actual[slot] == edit.Goal[slot]) continue;
            if (!host.Preview(session, slot, edit.Goal[slot]))
            {
                work = null;
                warning = true;
                return "無法繼續匯入，請檢查預覽或取消編輯。";
            }
            edit.Waiting = slot;
            edit.Until = now + 600;
            return null;
        }
        work = null;
        if (edit.Undo) backup = null;
        warning = edit.Kept.Length != 0;
        return edit.Undo ? "已還原匯入前的名片版面。" : "已匯入版面，請在遊戲內確認後儲存。" + edit.Kept;
    }
}
