using System;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KulasReChords.Audio;
using KulasReChords.Game;
using KulasReChords.Songs;
using KulasReChords.UI;

namespace KulasReChords;

public sealed class Plugin : IDalamudPlugin
{
    public const string DisplayName = "Kula's Re-Chords";
    private const string Command = "/rechords";

    public Config Config { get; }
    public SongList Songs { get; }
    public MusicPlayer? Player { get; }

    /// <summary>Set when the music system could not be found, usually after a game patch.</summary>
    public string? MusicError { get; }

    private readonly WindowSystem windows = new("KulasReChords");
    private readonly MainWindow mainWindow;
    private readonly IDtrBarEntry? dtrEntry;
    private string? pendingChat;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        Svc.Init(pluginInterface);

        Config = Svc.PluginInterface.GetPluginConfig() as Config ?? new Config();
        Songs = new SongList();
        Songs.Load(Config.Language, Config.OnlineUpdates);

        try
        {
            Player = new MusicPlayer(Config, Songs);
            Player.AudibleChanged += OnAudibleChanged;
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "Could not hook into the game's music system");
            MusicError = "The game's music system could not be found. This usually means the game was patched and Dalamud has not caught up yet. Browsing and settings still work.";
        }

        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);

        try
        {
            dtrEntry = Svc.DtrBar.Get(DisplayName);
            dtrEntry.Shown = false;
            dtrEntry.OnClick = _ => mainWindow.Toggle();
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Could not create the server info bar entry");
        }

        Svc.Commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Kula's Re-Chords. \"/rechords stop\" goes back to the game's music.",
        });

        Svc.PluginInterface.UiBuilder.Draw += windows.Draw;
        Svc.PluginInterface.UiBuilder.OpenMainUi += OpenMain;
        Svc.PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        Svc.Framework.Update += OnFrameworkUpdate;
    }

    public void Dispose()
    {
        Svc.Framework.Update -= OnFrameworkUpdate;
        Svc.PluginInterface.UiBuilder.Draw -= windows.Draw;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= OpenMain;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        Svc.Commands.RemoveHandler(Command);
        windows.RemoveAllWindows();
        dtrEntry?.Remove();
        if (Player != null)
        {
            Player.AudibleChanged -= OnAudibleChanged;
            Player.Dispose();
        }
    }

    private void OpenMain() => mainWindow.IsOpen = true;

    private void OpenSettings()
    {
        mainWindow.IsOpen = true;
        mainWindow.ShowSettings();
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) Player?.Stop();
        else mainWindow.Toggle();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        Player?.Update();
        UpdateDtr();

        if (pendingChat != null && Svc.ClientState.IsLoggedIn)
        {
            Svc.Chat.Print(new XivChatEntry { Message = pendingChat, Type = Svc.PluginInterface.GeneralChatType });
            pendingChat = null;
        }
    }

    private void OnAudibleChanged(int songId, bool playedByPlugin)
    {
        if (Config.ShowInChat) pendingChat = $"[Re-Chords] Now playing {{{Songs.NameOf(songId)}}}.";
    }

    private void UpdateDtr()
    {
        if (dtrEntry == null) return;
        var song = Player?.AudibleSongId ?? 0;
        var show = Config.ShowInDtr && song != 0;
        if (dtrEntry.Shown != show) dtrEntry.Shown = show;
        if (!show) return;

        var text = Config.ShowIdInDtr ? $"♪ #{song} {{{Songs.NameOf(song)}}}" : $"♪ {{{Songs.NameOf(song)}}}";
        if (dtrEntry.Text?.TextValue != text) dtrEntry.Text = text;
    }
}
