using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;

namespace KulasReChords.Songs;

public enum Category
{
    Other,
    Dungeon,
    Boss,
    Trial,
    Raid,
    Battle,
    Town,
    Field,
    Mount,
    PvP,
    DeepDungeon,
    Exploration,
    GoldSaucer,
}

public class Song
{
    public int Id;
    public string Name = "";
    public string AltName = "";
    public string Locations = "";
    public string Comments = "";
    public TimeSpan Duration;
    public string FilePath = "";
    public bool FileExists;
    public bool DisableRestart;
    public byte SpecialMode;
    public int Expansion; // 0 = A Realm Reborn, 1 = Heavensward, ...
    public Category Category;
    public string SearchText = "";

    /// <summary>The patch that added the song, shortened to one decimal ("5.3"). Empty when unknown.</summary>
    public string Patch = "";
}

/// <summary>
/// The song list. Every song, its file, where it plays and its kind come from the game's own data.
/// The game does not store a title for its background tracks, so titles and lengths come from a copy
/// bundled with the plugin; songs missing from that copy are named after their music file.
/// Nothing is downloaded unless online updates are switched on in Settings.
/// </summary>
public class SongList
{
    // Community-maintained song title sheet. Only contacted when online updates are on.
    private const string SheetUrl = "https://docs.google.com/spreadsheets/d/1s-xJjxqp6pwS7oewNy1aOQnr3gaJbewvIBbyYchZ6No/gviz/tq?tqx=out:csv&sheet={0}";

    // Which patch added each song, from the xivapi/ffxiv-datamining-patches project on GitHub.
    private const string PatchDataUrl = "https://raw.githubusercontent.com/xivapi/ffxiv-datamining-patches/master/patchdata/BGM.json";
    private const string PatchListUrl = "https://raw.githubusercontent.com/xivapi/ffxiv-datamining-patches/master/patchlist.json";

    public static readonly string[] ExpansionNames = { "A Realm Reborn", "Heavensward", "Stormblood", "Shadowbringers", "Endwalker", "Dawntrail" };

    private Dictionary<int, Song> songs = new();
    public IReadOnlyList<Song> All { get; private set; } = Array.Empty<Song>();
    public int MaxExpansion { get; private set; }
    public string Status { get; private set; } = "";

    public static string ExpansionName(int ex) => ex >= 0 && ex < ExpansionNames.Length ? ExpansionNames[ex] : $"Expansion {ex}";

    public bool TryGet(int id, out Song song) => songs.TryGetValue(id, out song!);

    public string NameOf(int id)
    {
        if (id == Replacement.NoChange) return "Do not change the music";
        return songs.TryGetValue(id, out var s) ? s.Name : $"Song #{id}";
    }

    /// <summary>Loads the saved or bundled copy now. With online updates on, also refreshes it in the background.</summary>
    public void Load(string language, bool online)
    {
        try
        {
            Build(ReadLocal("metadata"), ReadLocal(language) ?? ReadLocal("en"), ReadLocal("patches"));
            Status = online ? "Song list loaded from the saved copy." : "Song list loaded. Online updates are off, so nothing was downloaded.";
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "Could not build the song list");
            Status = "Could not build the song list.";
        }

        if (!online) return;

        Task.Run(async () =>
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var meta = await http.GetStringAsync(string.Format(SheetUrl, "metadata"));
                var lang = await http.GetStringAsync(string.Format(SheetUrl, language));

                // Patch numbers are a nice-to-have: if they cannot be fetched, keep the saved ones.
                string? patches = null;
                try
                {
                    patches = PatchesToCsv(await http.GetStringAsync(PatchDataUrl), await http.GetStringAsync(PatchListUrl));
                }
                catch (Exception e)
                {
                    Svc.Log.Warning(e, "Could not refresh the patch numbers; using the saved copy");
                }

                if (ParseCsv(meta).Count < 100 || ParseCsv(lang).Count < 100) throw new InvalidDataException("The online song list looks incomplete.");
                await Svc.Framework.RunOnFrameworkThread(() =>
                {
                    Build(meta, lang, patches ?? ReadLocal("patches"));
                    Status = "Song list is up to date.";
                });
                File.WriteAllText(CachePath("metadata"), meta);
                File.WriteAllText(CachePath(language), lang);
                if (patches != null) File.WriteAllText(CachePath("patches"), patches);
            }
            catch (Exception e)
            {
                Svc.Log.Warning(e, "Could not refresh the song list; using the saved copy");
                Status = "Could not reach the online song list. Using the saved copy.";
            }
        });
    }

    private static string CachePath(string code) => Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), $"xiv_bgm_{code}.csv");

    private static string? ReadLocal(string code)
    {
        var cached = CachePath(code);
        if (File.Exists(cached)) return File.ReadAllText(cached);
        var bundled = Path.Combine(Svc.PluginInterface.AssemblyLocation.DirectoryName!, "Data", $"xiv_bgm_{code}.csv");
        return File.Exists(bundled) ? File.ReadAllText(bundled) : null;
    }

    /// <summary>Turns the two downloaded patch files into the same "ID,Patch" table as the bundled copy.</summary>
    private static string PatchesToCsv(string bgmJson, string patchListJson)
    {
        var versions = new Dictionary<int, string>();
        foreach (var patch in JArray.Parse(patchListJson))
        {
            var id = patch.Value<int?>("ID");
            var version = patch.Value<string>("Version");
            if (id.HasValue && !string.IsNullOrEmpty(version)) versions[id.Value] = version;
        }

        var sb = new StringBuilder("ID,Patch\n");
        var count = 0;
        foreach (var prop in JObject.Parse(bgmJson).Properties())
        {
            if (!int.TryParse(prop.Name, out var songId) || prop.Value.Type != JTokenType.Integer) continue;
            if (!versions.TryGetValue(prop.Value.Value<int>(), out var version)) continue;
            sb.Append(songId).Append(',').Append(version).Append('\n');
            count++;
        }

        if (count < 1000) throw new InvalidDataException("The online patch list looks incomplete.");
        return sb.ToString();
    }

    /// <summary>"5.35" becomes "5.3", so hotfix patches fold into the patch they belong to.</summary>
    private static string ShortPatch(string version)
    {
        var parts = version.Trim().Split('.');
        if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0 || !parts[0].All(char.IsDigit) || !char.IsDigit(parts[1][0])) return "";
        return $"{parts[0]}.{parts[1][0]}";
    }

    private void Build(string? metadataCsv, string? langCsv, string? patchesCsv)
    {
        var patchOf = new Dictionary<int, string>();
        if (patchesCsv != null)
        {
            foreach (var row in ParseCsv(patchesCsv).Skip(1))
            {
                if (row.Count >= 2 && int.TryParse(row[0], out var id)) patchOf[id] = ShortPatch(row[1]);
            }
        }

        var titles = new Dictionary<int, List<string>>();
        if (langCsv != null)
        {
            foreach (var row in ParseCsv(langCsv).Skip(1))
            {
                if (row.Count >= 2 && int.TryParse(row[0], out var id)) titles[id] = row;
            }
        }

        var durations = new Dictionary<int, double>();
        if (metadataCsv != null)
        {
            foreach (var row in ParseCsv(metadataCsv).Skip(1))
            {
                if (row.Count >= 2 && int.TryParse(row[0], out var id) && double.TryParse(row[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var secs))
                    durations[id] = secs;
            }
        }

        var places = ReadPlaces();
        var result = new Dictionary<int, Song>();
        var maxEx = ExpansionNames.Length - 1;

        // The game's own music table decides which songs exist.
        foreach (var bgm in Svc.Data.GetExcelSheet<BGM>())
        {
            var id = (int)bgm.RowId;
            if (id <= 1) continue;
            var path = bgm.File.ExtractText();
            if (path.Length == 0) continue;
            var exists = Svc.Data.FileExists(path);

            var song = new Song
            {
                Id = id,
                Duration = durations.TryGetValue(id, out var d) ? TimeSpan.FromSeconds(d) : TimeSpan.Zero,
                FilePath = path,
                FileExists = exists,
                DisableRestart = bgm.DisableRestart,
                SpecialMode = bgm.SpecialMode,
            };

            if (titles.TryGetValue(id, out var row))
            {
                song.Name = row[1].Trim();
                if (song.Name.Length == 0 || song.Name == "Null BGM" || song.Name == "test") continue;
                song.AltName = row.Count > 2 ? row[2] : "";
                song.Locations = row.Count > 4 ? row[4] : "";
                song.Comments = row.Count > 5 ? row[5] : "";
            }
            else
            {
                // No title on record (a song newer than the bundled list): name it after its music file.
                if (!exists) continue;
                song.Name = NameFromPath(path);
            }

            song.Expansion = ExpansionFromPath(path);
            if (patchOf.TryGetValue(id, out var patch) && patch.Length > 0)
            {
                // The patch that added a song says which expansion it belongs to better than its file folder does.
                song.Patch = patch;
                var major = int.Parse(patch.Split('.')[0]);
                if (major >= 2) song.Expansion = major - 2;
            }

            song.Category = Classify(song);
            if (places.TryGetValue(id, out var place))
            {
                // The game's own data is more reliable than free text, except for boss themes.
                // Mounts often borrow a song from somewhere else, so "mount" only fills in when nothing else is known.
                var fromGame = place.Category;
                if (fromGame == Category.Mount && song.Category != Category.Other) fromGame = null;
                if (fromGame.HasValue && song.Category != Category.Boss) song.Category = fromGame.Value;
                if (song.Locations.Length == 0) song.Locations = string.Join(", ", place.Names.Take(4));
            }

            song.SearchText = $"{song.Name} {song.AltName} {song.Locations} {song.Comments} #{id} {(song.Patch.Length > 0 ? "patch " + song.Patch : "")}".ToLowerInvariant();
            if (song.Expansion > maxEx) maxEx = song.Expansion;
            result[id] = song;
        }

        songs = result;
        All = result.Values.OrderBy(s => s.Id).ToList();
        MaxExpansion = maxEx;
    }

    /// <summary>"music/ex5/BGM_EX5_Dan_D03.scd" becomes "EX5 Dan D03".</summary>
    private static string NameFromPath(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.StartsWith("BGM_", StringComparison.OrdinalIgnoreCase)) name = name[4..];
        return name.Replace('_', ' ').Trim();
    }

    private sealed class Place
    {
        public Category? Category;
        public readonly List<string> Names = new();
    }

    /// <summary>
    /// Reads from the game where each song plays: zones and duties, instanced battles, mounts and FATEs.
    /// </summary>
    private static Dictionary<int, Place> ReadPlaces()
    {
        var result = new Dictionary<int, Place>();

        void Add(uint songId, string name, Category? category)
        {
            if (songId <= 1 || name.Length == 0) return;
            if (!result.TryGetValue((int)songId, out var place)) result[(int)songId] = place = new Place();
            name = char.ToUpperInvariant(name[0]) + name[1..];
            if (!place.Names.Contains(name)) place.Names.Add(name);
            // When a song plays in several kinds of place, the most specific kind wins.
            if (category.HasValue && (place.Category == null || Rank(category.Value) > Rank(place.Category.Value))) place.Category = category;
        }

        // Duties beat zones, zones beat mounts, and the generic "battle" label comes last.
        static int Rank(Category c) => c switch
        {
            Category.Battle => 0,
            Category.Mount => 1,
            Category.Town or Category.Field => 2,
            _ => 3,
        };

        // Row numbers in the game's ContentType table.
        static Category? DutyCategory(uint contentType) => contentType switch
        {
            2 or 30 => Category.Dungeon,          // dungeons, variant and criterion dungeons
            4 => Category.Trial,
            5 or 28 or 37 => Category.Raid,       // raids, ultimate raids, chaotic alliance raids
            6 => Category.PvP,
            19 => Category.GoldSaucer,
            21 => Category.DeepDungeon,
            26 or 29 or 38 => Category.Exploration, // Eureka, Bozja, Occult Crescent
            _ => null,
        };

        // Row numbers in the game's TerritoryIntendedUse table.
        static Category? ZoneCategory(uint intendedUse) => intendedUse switch
        {
            0 or 2 or 13 or 14 => Category.Town,  // cities, inns, housing wards and houses
            1 => Category.Field,
            23 => Category.GoldSaucer,
            31 => Category.DeepDungeon,
            _ => null,
        };

        try
        {
            var switches = Svc.Data.GetSubrowExcelSheet<BGMSwitch>();

            // A zone points at a single song, a day/night/battle set, or a set that changes with story progress.
            void AddReference(Lumina.Excel.RowRef reference, string name, Category? category, int depth = 0)
            {
                if (reference.RowId == 0 || depth > 3) return;
                if (reference.TryGetValue<BGM>(out var bgm)) Add(bgm.RowId, name, category);
                else if (reference.TryGetValue<BGMSituation>(out var situation))
                {
                    Add(situation.DaytimeID.RowId, name, category);
                    Add(situation.NightID.RowId, name, category);
                    Add(situation.DaybreakID.RowId, name, category);
                    Add(situation.TwilightID.RowId, name, category);
                    // Battle music in a town or open zone is a battle theme, not a zone theme.
                    Add(situation.BattleID.RowId, name, category == null || Rank(category.Value) <= 2 ? Category.Battle : category);
                }
                else if (switches.TryGetRow(reference.RowId, out var steps))
                {
                    foreach (var step in steps) AddReference(step.BGM, name, category, depth + 1);
                }
            }

            // Duties first, so a duty's name leads the list of places for its songs.
            // (A zone only links back to one of its duties, so the duty list is the complete source.)
            foreach (var duty in Svc.Data.GetExcelSheet<ContentFinderCondition>())
            {
                var name = duty.Name.ExtractText();
                var zone = duty.TerritoryType.ValueNullable;
                if (name.Length == 0 || zone == null || zone.Value.BGM.RowId == 0) continue;
                AddReference(zone.Value.BGM, name, DutyCategory(duty.ContentType.RowId));
            }

            foreach (var territory in Svc.Data.GetExcelSheet<TerritoryType>())
            {
                if (territory.BGM.RowId == 0) continue;
                var duty = territory.ContentFinderCondition.ValueNullable;
                var dutyName = duty?.Name.ExtractText() ?? "";
                var name = dutyName.Length > 0 ? dutyName : territory.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
                AddReference(territory.BGM, name, dutyName.Length > 0 ? DutyCategory(duty!.Value.ContentType.RowId) : ZoneCategory(territory.TerritoryIntendedUse.RowId));
            }

            foreach (var instance in Svc.Data.GetExcelSheet<InstanceContent>())
            {
                var duty = instance.ContentFinderCondition.ValueNullable;
                var name = duty?.Name.ExtractText() ?? "";
                if (name.Length == 0) continue;
                Add(instance.BGM.RowId, name, DutyCategory(duty!.Value.ContentType.RowId));
                Add(instance.WinBGM.RowId, name + " (victory)", null);
            }

            foreach (var mount in Svc.Data.GetExcelSheet<Mount>())
            {
                var name = mount.Singular.ExtractText();
                if (name.Length > 0) Add(mount.RideBGM.RowId, "Mount: " + name, Category.Mount);
            }

            foreach (var fate in Svc.Data.GetExcelSheet<Fate>())
            {
                var name = fate.Name.ExtractText();
                if (name.Length > 0) Add(fate.Music.RowId, "FATE: " + name, Category.Battle);
            }
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Could not read where songs play from the game");
        }

        return result;
    }

    private readonly HashSet<int> durationTried = new();

    /// <summary>
    /// The song's length. When the bundled list has none, it is worked out once from the game's music file.
    /// </summary>
    public TimeSpan DurationOf(Song song)
    {
        if (song.Duration > TimeSpan.Zero || !song.FileExists || !durationTried.Add(song.Id)) return song.Duration;
        try
        {
            var file = Svc.Data.GetFile(song.FilePath);
            if (file != null) song.Duration = TimeSpan.FromSeconds(ScdSeconds(file.Data));
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, $"Could not read the length of song {song.Id}");
        }

        return song.Duration;
    }

    /// <summary>
    /// Reads a song's length from the game's sound file. Exact when the audio's last page can be read;
    /// otherwise estimated from the file size (the game's music averages about 10 KB a second per channel).
    /// Returns 0 when the file is not understood.
    /// </summary>
    public static double ScdSeconds(byte[] data)
    {
        const int OggVorbis = 6;
        const double BytesPerSecondPerChannel = 10250;

        if (data.Length < 0x60 || Encoding.ASCII.GetString(data, 0, 8) != "SEDBSSCF") return 0;
        int tables = BitConverter.ToUInt16(data, 0x0E);
        if (tables + 0x10 > data.Length || BitConverter.ToUInt16(data, tables + 0x04) == 0) return 0;
        var meta = BitConverter.ToInt32(data, BitConverter.ToInt32(data, tables + 0x0C));
        if (meta < 0 || meta + 0x10 > data.Length) return 0;

        var streamSize = BitConverter.ToInt32(data, meta);
        var channels = BitConverter.ToInt32(data, meta + 0x04);
        var sampleRate = BitConverter.ToInt32(data, meta + 0x08);
        var codec = BitConverter.ToInt32(data, meta + 0x0C);
        if (streamSize <= 0 || channels <= 0 || sampleRate <= 0 || codec != OggVorbis) return 0;

        // The last audio page says how many samples the song has.
        for (var i = data.Length - 27; i >= meta && i >= 0; i--)
        {
            if (data[i] != 'O' || data[i + 1] != 'g' || data[i + 2] != 'g' || data[i + 3] != 'S' || data[i + 4] != 0) continue;
            var samples = BitConverter.ToInt64(data, i + 6);
            if (samples > 0) return samples / (double)sampleRate;
        }

        return streamSize / (BytesPerSecondPerChannel * channels);
    }

    /// <summary>Music files live in "music/ffxiv/" for the base game and "music/exN/" for expansion N.</summary>
    private static int ExpansionFromPath(string path)
    {
        var p = path.ToLowerInvariant();
        var i = p.IndexOf("music/ex", StringComparison.Ordinal);
        if (i < 0) return 0;
        var digits = new string(p.Skip(i + 8).TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : 0;
    }

    /// <summary>Guesses the kind of song from the free-text location in the community sheet.</summary>
    private static Category Classify(Song s)
    {
        var t = (s.Locations + " " + s.Comments).ToLowerInvariant();
        bool Has(params string[] words) => words.Any(t.Contains);

        // The game's tables do not list music for these, so the location text is the only clue.
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"\bmounts?\b(?! rokkon)")) return Category.Mount;
        if (Has("palace of the dead", "heaven-on-high", "eureka orthos", "pilgrim's traverse", "deep dungeon")) return Category.DeepDungeon;
        if (Has("pvp", "frontline", "crystalline conflict", "rival wings", "wolves' den", "the feast")) return Category.PvP;
        if (Has("gold saucer", "triple triad", "chocobo rac", "mahjong", "verminion", "blunderville")) return Category.GoldSaucer;
        if (Has("eureka", "bozja", "zadnor", "occult crescent", "delubrum")) return Category.Exploration;

        if (Has("boss")) return Category.Boss;
        if (Has("trial", "extreme", "(ex)", "unreal", "primal")) return Category.Trial;
        if (Has("raid", "savage", "alliance", "ultimate")) return Category.Raid;
        if (Has("dungeon", "(hard)", "guildhest")) return Category.Dungeon;
        if (Has("battle", "combat", "fate", "hunt")) return Category.Battle;
        if (Has("(day)", "(night)", "city", "town", "housing", "inn ")) return Category.Town;
        return Category.Other;
    }

    /// <summary>Small CSV reader that handles quoted fields, doubled quotes and commas inside quotes.</summary>
    public static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n')
            {
                row.Add(field.ToString()); field.Clear();
                rows.Add(row); row = new List<string>();
            }
            else if (c != '\r') field.Append(c);
        }

        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }
}
