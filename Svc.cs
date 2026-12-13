using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace KulasReChords;

/// <summary>Dalamud services, filled in by Dalamud when the plugin loads.</summary>
public class Svc
{
    public static void Init(IDalamudPluginInterface pi) => pi.Create<Svc>();

#pragma warning disable CS8618
    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; }
    [PluginService] public static IChatGui Chat { get; private set; }
    [PluginService] public static IClientState ClientState { get; private set; }
    [PluginService] public static ICommandManager Commands { get; private set; }
    [PluginService] public static ICondition Condition { get; private set; }
    [PluginService] public static IDataManager Data { get; private set; }
    [PluginService] public static IDtrBar DtrBar { get; private set; }
    [PluginService] public static IFramework Framework { get; private set; }
    [PluginService] public static IGameConfig GameConfig { get; private set; }
    [PluginService] public static IGameInteropProvider Hooks { get; private set; }
    [PluginService] public static IPluginLog Log { get; private set; }
    [PluginService] public static ISigScanner SigScanner { get; private set; }
#pragma warning restore CS8618
}
