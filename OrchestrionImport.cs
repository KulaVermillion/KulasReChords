using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace KulasReChords;

/// <summary>Reads replacements and playlists from the Orchestrion plugin's settings file. Never writes to it.</summary>
public class OrchestrionImport
{
    public class Item
    {
        public int Target;
        public int ReplacementId;
        public bool Selected = true;
        public bool Conflict;       // you already replace this song with something else
        public bool UseImported = true;
    }

    public class ListItem
    {
        public string Name = "";
        public List<int> Songs = new();
        public bool Selected = true;
    }

    public string? Error;
    public string Path = "";
    public List<Item> Replacements = new();
    public List<ListItem> Playlists = new();

    public static string SettingsPath => System.IO.Path.Combine(Svc.PluginInterface.ConfigFile.DirectoryName!, "orchestrion.json");

    public static OrchestrionImport Read(Config config)
    {
        var result = new OrchestrionImport { Path = SettingsPath };
        try
        {
            if (!File.Exists(result.Path))
            {
                result.Error = "No Orchestrion settings were found on this computer.";
                return result;
            }

            var root = JObject.Parse(File.ReadAllText(result.Path));

            if (root["SongReplacements"] is JObject replacements)
            {
                foreach (var prop in replacements.Properties())
                {
                    if (prop.Name.StartsWith('$') || prop.Value is not JObject entry) continue;
                    var target = entry.Value<int?>("TargetSongId") ?? (int.TryParse(prop.Name, out var key) ? key : 0);
                    var replacement = entry.Value<int?>("ReplacementId") ?? 0;
                    if (target <= 0 || replacement == 0) continue;

                    var item = new Item { Target = target, ReplacementId = replacement };
                    if (config.Replacements.TryGetValue(target, out var mine))
                    {
                        if (mine.ReplacementId == replacement) continue; // already have exactly this one
                        item.Conflict = true;
                    }

                    result.Replacements.Add(item);
                }
            }

            if (root["Playlists"] is JObject playlists)
            {
                foreach (var prop in playlists.Properties())
                {
                    if (prop.Name.StartsWith('$') || prop.Value is not JObject entry) continue;
                    var songs = ReadIntList(entry["Songs"]);
                    if (songs.Count == 0) continue;
                    result.Playlists.Add(new ListItem { Name = entry.Value<string>("Name") ?? prop.Name, Songs = songs });
                }
            }

            // Very old Orchestrion versions kept favourites in their own list.
            var oldFavorites = ReadIntList(root["FavoriteSongs"]);
            if (oldFavorites.Count > 0 && result.Playlists.All(p => p.Name != "Favorites"))
                result.Playlists.Add(new ListItem { Name = "Favorites", Songs = oldFavorites });
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "Could not read Orchestrion settings");
            result.Error = "The Orchestrion settings file could not be read.";
        }

        return result;
    }

    private static List<int> ReadIntList(JToken? token)
    {
        if (token is JObject wrapped) token = wrapped["$values"];
        return token is JArray array ? array.Where(t => t.Type == JTokenType.Integer).Select(t => t.Value<int>()).ToList() : new List<int>();
    }

    /// <summary>Copies the selected items into the config. Returns how many replacements and playlists were added.</summary>
    public (int Replacements, int Playlists) Apply(Config config)
    {
        var added = 0;
        foreach (var item in Replacements.Where(i => i.Selected))
        {
            if (item.Conflict && !item.UseImported) continue;
            config.Replacements[item.Target] = new Replacement { Target = item.Target, ReplacementId = item.ReplacementId, Enabled = true, Imported = true };
            added++;
        }

        var lists = 0;
        foreach (var list in Playlists.Where(p => p.Selected))
        {
            if (list.Name == "Favorites")
            {
                foreach (var id in list.Songs) config.Favorites.Add(id);
            }
            else
            {
                var name = list.Name;
                var n = 2;
                while (config.Playlists.Any(p => p.Name == name)) name = $"{list.Name} ({n++})";
                config.Playlists.Add(new PlaylistData { Name = name, Songs = list.Songs.ToList() });
            }

            lists++;
        }

        config.Save();
        return (added, lists);
    }
}
