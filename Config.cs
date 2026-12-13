using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace KulasReChords;

public class Replacement
{
    /// <summary>Replacement id meaning "leave the music as it was" (same meaning as in Orchestrion).</summary>
    public const int NoChange = -1;

    public int Target;
    public int ReplacementId;
    public bool Enabled = true;
    public bool Imported;
}

public class PlaylistData
{
    public string Name = "";
    public List<int> Songs = new();
    public bool Shuffle;
    public bool Repeat = true;
}

[Serializable]
public class Config : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool ShowInDtr = true;
    public bool ShowIdInDtr;
    public bool ShowInChat = true;
    public bool StopOnCutscene;
    public bool NoReplacementsInCutscene;
    /// <summary>When on, song titles and patch numbers are refreshed from community sources at startup. Off means no downloads at all.</summary>
    public bool OnlineUpdates;

    /// <summary>"Match" follows the game's theme setting; otherwise a theme name from Theme.Names.</summary>
    public string Theme = "Match";

    /// <summary>0 compact, 1 normal, 2 large.</summary>
    public int Size = 1;

    public string Language = "en";

    public bool MasterEnabled = true;
    public Dictionary<int, Replacement> Replacements = new();
    public List<PlaylistData> Playlists = new();
    public HashSet<int> Favorites = new();

    /// <summary>Names of the list sections the user has folded shut.</summary>
    public HashSet<string> CollapsedGroups = new();

    /// <summary>Library order: 0 by song number, 1 by name, 2 newest first.</summary>
    public int LibrarySort;

    /// <summary>Dungeons and bosses: sections by patch instead of by type.</summary>
    public bool GuideByPatch;

    public void Save() => Svc.PluginInterface.SavePluginConfig(this);
}
