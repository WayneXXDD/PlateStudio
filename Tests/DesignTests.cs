using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace PlateStudio;

internal static class DesignTests
{
    private static int count;
    private static void Check(bool pass, string what)
    {
        count++;
        if (!pass) throw new InvalidOperationException(what);
    }

    private sealed class Client : IDesignHost
    {
        public string UnavailableReason => Closed ? "模擬頁面未就緒" : "";
        public DesignSession Session = new(17, 28, 39, 41);
        public readonly ushort[] State = [2, 1, 1, 11, 1, 27, 38, 41, 0];
        public int Blocked;
        public int Calls;
        public bool Hold, Closed, Reject;
        public byte Component(ushort id) => id switch
        {
            172 or 11 => 1, 5 or 1 => 2, 27 => 3, 706 or 38 => 4, 353 or 41 => 5, _ => 0
        };
        public bool Available(int slot, ushort id) => (Blocked & (1 << slot)) == 0;
        public bool Read(Span<ushort> result, out DesignSession session)
        {
            State.CopyTo(result);
            session = Session;
            return !Closed;
        }
        public bool Preview(DesignSession expected, int slot, ushort value)
        {
            Check(!Closed && expected == Session && Available(slot, value), "attempt outside editor or unavailable part");
            Check(State[slot] != value, "duplicate callback");
            Calls++;
            if (Reject) return false;
            if (!Hold) State[slot] = value;
            return true;
        }
    }

    private static unsafe void CheckDesignWindow()
    {
        AgentCharaCard.Storage card = default;
        card.CanEdit = true;
        card.ContentId = 17;
        foreach (uint hint in new uint[] { 0, 28, 99, 0x1001C })
        {
            card.EditAddonId = hint;
            Check(DesignLayout.CanEdit(17, &card), "shared edit ID does not determine ownership");
            Check(!DesignLayout.CanEdit(18, &card), "other player's card");
        }
        Check(!DesignLayout.CanEdit(0, &card) && !DesignLayout.CanEdit(17, null), "missing identity");
        card.IsNotCreated = true;
        Check(!DesignLayout.CanEdit(17, &card), "uninitialized card");
        card.IsNotCreated = false;
        card.CanEdit = false;
        Check(!DesignLayout.CanEdit(17, &card), "read-only card");
        AtkUnitBase window = default;
        Check(DesignLayout.Inspect(&window) == default, "empty window");
        var nodes = stackalloc AtkResNode[6];
        var list = stackalloc AtkResNode*[6];
        ReadOnlySpan<uint> ids = [2, 17, 20, 28, 70, 79];
        for (int i = 0; i < ids.Length; i++)
        {
            nodes[i] = default;
            nodes[i].NodeId = ids[i];
            nodes[i].NodeFlags = NodeFlags.Visible;
            nodes[i].Color.A = 255;
            list[i] = &nodes[i];
        }
        nodes[0].NodeFlags = nodes[5].NodeFlags = 0;
        nodes[2].ParentNode = nodes[5].ParentNode = &nodes[1];
        nodes[3].ParentNode = nodes[4].ParentNode = &nodes[2];
        window.UldManager.NodeList = list;
        window.UldManager.NodeListCount = 6;
        Check(DesignLayout.Inspect(&window) == new DesignLayout(true, true), "Edit Plate controls");
        for (int i = 0; i < ids.Length; i++)
        {
            nodes[i].NodeFlags ^= NodeFlags.Visible;
            Check(DesignLayout.Inspect(&window) == new DesignLayout(true, false), "page transition keeps shortcut only");
            nodes[i].NodeFlags ^= NodeFlags.Visible;
        }
        nodes[5].NodeFlags = NodeFlags.Visible;
        nodes[5].Color.A = 0;
        Check(DesignLayout.Inspect(&window).CanApply, "fully faded sibling page");
        nodes[4].ParentNode = &nodes[1];
        Check(!DesignLayout.Inspect(&window).IsDesignWindow, "unrelated menu with reused IDs");
        list[4] = null;
        Check(!DesignLayout.Inspect(&window).IsDesignWindow, "incomplete controls");
    }

    private static bool Finish(DesignEditor editor, Client client)
    {
        for (int tick = 0; tick < 15; tick++)
        {
            int old = client.Calls;
            var note = editor.Advance(tick * 16, out bool warning);
            Check(client.Calls - old <= 1, "more than one choice per frame");
            if (note != null)
            {
                Check(!editor.Busy, "continued after result");
                return warning;
            }
        }
        throw new InvalidOperationException("did not finish");
    }

    private static void CheckPreviews()
    {
        static int Icon(int slot, ushort id) => 1000 * (slot + 1) + id;
        int[] order = [3, 0, 4, PlatePreview.Portrait, 6, 5, 1, 2, 7];
        for (var mask = 0; mask < 256; mask++)
        {
            ushort[] slots = [3, 0, 0, 0, 0, 0, 0, 0, (ushort)(mask >> 7)];
            for (var i = 1; i < 8; i++)
                if ((mask & (1 << (i - 1))) != 0) slots[i] = (ushort)(i + 2);
            var saved = slots.ToArray();
            var plate = PlatePreview.Create(slots, Icon, true) ?? throw new Exception("preview missing");
            var left = slots[8] == 1;
            Check(plate.PortraitLeft == left && !plate.Incomplete && plate.DarkInk, "orientation and ink");
            Check(plate.Layers.Select(l => l.Slot).SequenceEqual(order.Where(s => s < 0 || slots[s] > 0)), "layer order");
            foreach (var l in plate.Layers)
            {
                if (l.Slot < 0)
                    Check(l.Icon == 0 && l.Origin == new Vector2(left ? 32 : 452,0) && l.Size == new Vector2(256,420), "portrait");
                else Check(l.Icon == Icon(l.Slot,slots[l.Slot]), "sheet mapping");
                if (l.Slot == 5) Check(l.Origin.X == (left ? -60 : 360), "portrait frame alignment");
                if (l.Slot == 7) Check(l.Origin.X == (left ? -96 : 580), "accent alignment");
                var canvas = new Vector2(plate.Width,plate.Width / PlatePreview.Aspect);
                var first = l.Origin + canvas / 2 - new Vector2(370,210);
                Check(first.X >= 0 && first.Y >= 0 && first.X + l.Size.X <= canvas.X &&
                    first.Y + l.Size.Y <= canvas.Y,"uncropped layer");
            }
            Check(slots.SequenceEqual(saved), "preview does not alter saved fields");
        }
        ushort[] full = [151,86,16,466,1,467,679,257,0];
        Check(PlatePreview.Create(full, (_, _) => 0, false) == null, "missing base");
        var partial = PlatePreview.Create(full,(s,i) => s is 2 or 4 ? 0 : Icon(s,i),false);
        Check(partial is { Incomplete:true } && partial.Layers.All(l => l.Slot is not (2 or 4)), "missing optional layer");
        Check(PlatePreview.Create([],Icon,false) == null && PlatePreview.Create(new ushort[9],Icon,false) == null, "invalid design");
    }

    public static void Run()
    {
        CheckPreviews();
        CheckDesignWindow();
        var style = new PlateStyle(133, 92, 0, [5, 172, 706, 353], true);
        var unavailable = new Client { Closed = true };
        Check(!new DesignEditor(unavailable).Start(style, out var reason) &&
            reason == unavailable.UnavailableReason && unavailable.Calls == 0, "specific import error, no callback");
        ushort[] target = [133, 92, 0, 172, 5, 0, 706, 353, 1];
        var values = new ushort[DesignSlots.Count];
        var catalogue = new Client();
        Check(DesignSlots.Decode(style, catalogue.Component, values) && values.SequenceEqual(target), "eight controls plus invert");
        Check(DesignSlots.Decode(style with { Decorations = [706, 353, 0, 172, 5] }, catalogue.Component, values)
            && values.SequenceEqual(target), "sparse shuffled decorations");
        Check(DesignSlots.Decode(new(2, 0, 0, [11, 1], true), catalogue.Component, values) &&
            values.SequenceEqual(new ushort[] {2,0,0,11,1,0,0,0,1}), "sparse v1 style");
        Check(!DesignSlots.Decode(style with { Decorations = [172, 11] }, catalogue.Component, values), "duplicate component");
        Check(!DesignSlots.Decode(style with { Decorations = [ushort.MaxValue] }, catalogue.Component, values), "unknown component");
        Check(!DesignSlots.Decode(style with { BasePlate = 0 }, catalogue.Component, values), "invalid base");
        for (int mask = 0; mask < 256; mask++)
        {
            var client = new Client { Blocked = mask };
            var original = (ushort[])client.State.Clone();
            var editor = new DesignEditor(client);
            Check(editor.Start(style, out _) && !editor.Start(style, out _), "start once");
            Check(Finish(editor, client) == (mask != 0), "locked feedback");
            for (int i = 0; i < target.Length; i++)
                Check(client.State[i] == ((mask & (1 << i)) == 0 ? target[i] : original[i]), "preserve locked part");
            Check(client.Calls == 9 - int.PopCount(mask), "only changed parts");
            Check(editor.CanUndo && !editor.Start(style, out _), "identical preview does not replace undo");
            Check(editor.Start(null, out _), "undo");
            Check(!Finish(editor, client) && client.State.SequenceEqual(original) && !editor.CanUndo, "exact restoration");
        }

        foreach (var mode in new[] { "decline", "delay", "timeout", "manual", "switch", "close", "hide", "same", "reused" })
        {
            var client = new Client { Hold = true, Reject = mode == "decline" };
            var editor = new DesignEditor(client);
            Check(editor.Start(style, out _), "prepare change");
            var result = editor.Advance(0, out var alert);
            Check(client.Calls == 1, "first apply");
            if (mode == "decline") { Check(alert && result != null, "rejected"); continue; }
            Check(result == null && !alert && editor.Busy, "waiting");
            Check(editor.Advance(500, out _) == null && client.Calls == 1, "latency no repeated requests");
            if (mode == "delay")
            {
                client.Hold = false;
                client.State[0] = target[0];
                Check(!Finish(editor, client) && client.State.SequenceEqual(target) && client.Calls == 9, "latency resolves");
                continue;
            }
            if (mode == "manual") client.State[4] = 3;
            if (mode == "switch") client.Session = client.Session with { Player = 18 };
            if (mode == "same") client.Session = client.Session with { Storage = 40 };
            if (mode == "reused") client.Session = client.Session with { Editor = 42 };
            if (mode == "hide") client.Closed = true;
            if (mode == "close") editor.Reset();
            result = editor.Advance(601, out alert);
            Check(!editor.Busy && client.Calls == 1, "interruption stops further choices");
            if (mode == "close") Check(result == null && !editor.CanUndo, "reset");
            else Check(result != null && alert, "interrupt notification");
            if (mode is "switch" or "same" or "reused") Check(!editor.CanUndo, "undo limited to originating editor");
            if (mode == "hide") Check(editor.CanUndo, "dialog preserves undo");
            Check(editor.Advance(700, out _) == null, "one-shot completion");
        }
        Check(Attachment.CaptureOwner(1, 2, false) == 2 && Attachment.CaptureOwner(1, 2, true) == 0,
            "other player and inconsistent flags");
        Check(Attachment.CaptureOwner(1, 1, true) == 1 && Attachment.CaptureOwner(1, 1, false) == 1 &&
            Attachment.CaptureOwner(1, 0, true) == 1, "own card with and without content ID");
        Check(Attachment.CaptureOwner(1, 0, false) == 0 && Attachment.CaptureOwner(0, 1, true) == 0 &&
            Attachment.CaptureOwner(0, 0, true) == 0, "unidentified card");
        var example = new Attachment(QuickMode.Capture, 3, 5, new(287,195), new(1110,630));
        Check(example.TryPosition(new(1570,876), new(112,34), 8, out var p) && p == new Vector2(1405,195), "right above corner");
        Check(!example.SameWindow(example with { Owner = 7 }), "distinct card");
        var own = example with { Position = new(310, 150), Size = new(1184,672), MenuBounds = new(1497,153,1808,407) };
        Check(own.TryPosition(new(2061,896),new(112,34),8,out var above) && above == new Vector2(1382,108),
            "personal plate menu does not obstruct shortcut");
        Check(own.SameWindow(own with { MenuBounds = null }), "menu closing does not change owner");
        Check(!own.SameWindow(own with { Mode = QuickMode.Design }), "switch to editor cancels capture click");
        var design = new Attachment(QuickMode.Design, 3, 5, new(1295,106), new(610,894));
        Check(design.TryPosition(new(2368,1196), new(112,34), 8, out var editButton) &&
              editButton == new Vector2(1913,106), "Edit Plate shortcut outside right edge");
        Check(!default(Attachment).TryPosition(new(1570,876), new(112,34), 8, out _), "no editor");
        Check(!example.TryPosition(new(95,70), new(112,34), 8, out _), "no space");
        foreach(var scale in new[]{.8f,1f,1.5f,2f})
        foreach(var size in new Vector2[]{new(740,420),new(716,610),new(412,610)})
        foreach(var bounds in new Vector2[]{new(1280,720),new(1920,1080),new(3840,2160)})
        for(int i=-1;i<=11;i++)
        for(int j=-1;j<=11;j++)
        {
            var origin=(bounds-size*scale)*new Vector2(i,j)/10;
            var box=example with { Position=origin, Size=size*scale };
            var button=new Vector2(110,32)*scale;
            if(!box.TryPosition(bounds, button, 8, out var pos)) continue;
            var end=pos+button;
            Check(pos.X>=0 && pos.Y>=0 && end.X<=bounds.X && end.Y<=bounds.Y,"viewport bound");
            Check(end.X<=origin.X || end.Y<=origin.Y || pos.X>=origin.X+box.Size.X || pos.Y>=origin.Y+box.Size.Y,
                "button overlaps card");
        }
        Console.WriteLine($"PASS {count} design and shortcut checks, 256 availability masks, interruption, undo, placement.");
    }
}
