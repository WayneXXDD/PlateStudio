using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace PlateStudio;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/platebook";
    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly WindowSystem windows = new("PlateStudio");
    private readonly StudioWindow studio;
    private readonly PortraitEditor editor;

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IGameGui gui,
        IAddonLifecycle lifecycle, IDataManager data, IPluginLog log, ITextureProvider textures,
        ITextureReadbackProvider readback, IPlayerState player)
    {
        this.plugin = plugin;
        this.commands = commands;
        var store = new CollectionStore(Path.Combine(plugin.ConfigDirectory.FullName, "Library"));
        editor = new PortraitEditor(gui, lifecycle);
        studio = new StudioWindow(store, editor, data, log, textures, readback, new PlateGame(gui, player, data));
        if (!commands.AddHandler(Command, new CommandInfo(OnCommand)
            { HelpMessage = "開啟名片收藏。先在遊戲中打開想收藏的冒險者名片。" }))
        {
            editor.Dispose();
            studio.Dispose();
            throw new InvalidOperationException("此指令已有插件使用，無法註冊 /platebook。");
        }
        windows.AddWindow(studio);
        plugin.UiBuilder.Draw += Draw;
        plugin.UiBuilder.OpenMainUi += Show;
        plugin.UiBuilder.OpenConfigUi += Show;
    }

    private void OnCommand(string command, string args) => studio.IsOpen = !studio.IsOpen;
    private void Show() => studio.IsOpen = true;

    private void Draw()
    {
        studio.DrawAttached();
        windows.Draw();
    }

    public void Dispose()
    {
        plugin.UiBuilder.OpenConfigUi -= Show;
        plugin.UiBuilder.OpenMainUi -= Show;
        plugin.UiBuilder.Draw -= Draw;
        commands.RemoveHandler(Command);
        windows.RemoveWindow(studio);
        editor.Dispose();
        studio.Dispose();
    }
}
