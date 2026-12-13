using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using KulasReChords.Audio;
using KulasReChords.Songs;

namespace KulasReChords.UI;

/// <summary>
/// The one window of the plugin. Same layout on every machine: every control is a large button
/// that works with a tap or a click, and lists can be dragged with a finger.
/// </summary>
public sealed class MainWindow : Window
{
    private enum Tab { Library, Replacements, Playlists, Settings }
    private enum Screen { Tabs, SongMenu, Picker, Import, ImportDone }
    private enum View { All, Favorites, Replaced, NotReplaced, History }

    // The sets of song kinds offered on the Replacements tab, after "My replacements".
    private static readonly string[] GuideSetNames = { "Dungeons and bosses", "Towns and zones", "Mounts", "Other content" };
    private static readonly Category[][] GuideSets =
    {
        new[] { Category.Boss, Category.Dungeon, Category.Trial, Category.Raid, Category.Battle },
        new[] { Category.Town, Category.Field },
        new[] { Category.Mount },
        new[] { Category.DeepDungeon, Category.Exploration, Category.PvP, Category.GoldSaucer },
    };

    private static readonly string[] TypeNames = { "All", "Dungeon", "Boss", "Trial", "Raid", "Battle", "Town", "Field", "Mount", "Deep Dungeon", "Exploration", "PvP", "Gold Saucer", "Other" };
    private static readonly Category?[] TypeValues = { null, Category.Dungeon, Category.Boss, Category.Trial, Category.Raid, Category.Battle, Category.Town, Category.Field, Category.Mount, Category.DeepDungeon, Category.Exploration, Category.PvP, Category.GoldSaucer, Category.Other };

    /// <summary>Section title for a kind of song. The first five keep their old wording so folded sections stay folded.</summary>
    private static string KindTitle(Category c) => c switch
    {
        Category.Boss => "Boss themes",
        Category.Dungeon => "Dungeons",
        Category.Trial => "Trials",
        Category.Raid => "Raids",
        Category.Battle => "Battle themes",
        Category.Town => "Towns, inns and housing",
        Category.Field => "Open zones",
        Category.Mount => "Mounts",
        Category.DeepDungeon => "Deep dungeons",
        Category.Exploration => "Exploration zones",
        Category.PvP => "PvP",
        Category.GoldSaucer => "Gold Saucer",
        _ => "Other",
    };

    private static string KindName(Category c) => TypeNames[Math.Max(0, Array.IndexOf(TypeValues, c))];

    private readonly Plugin plugin;
    private Config C => plugin.Config;
    private SongList S => plugin.Songs;
    private MusicPlayer? M => plugin.Player;

    private Palette pal = Theme.Get("Dark");
    private (int Colors, int Vars) pushed;
    private bool dragged;

    private Tab tab = Tab.Library;
    private Screen screen = Screen.Tabs;

    // Library
    private string search = "";
    private View view = View.All;
    private int findSong;
    private int openFilter = -1;
    private List<string> libraryGroups = new();

    // Page buttons beside long lists
    private string? navList;
    private int navAction;
    private int expFilter = -1;
    private int typeFilter;

    // Song menu and picker
    private int menuSong;
    private int pickFor;
    private string pickSearch = "";
    private int pickFilter;
    private int previewSong;
    private string previewKey = ""; // which button started the song being tried, so only that one shows Stop
    private bool pickingTarget; // the picker is choosing which song to replace, not what to replace it with

    // Replacements
    private int guideSet; // 0 = my replacements, otherwise GuideSets[guideSet - 1]
    private int guideExp;

    // Playlists
    private int playlistIndex;
    private string newPlaylistName = "";
    private bool ddFromPlaylist;

    // Import
    private OrchestrionImport? import;
    private string importSummary = "";
    private Dictionary<int, Replacement>? undoReplacements;
    private List<PlaylistData>? undoPlaylists;
    private HashSet<int>? undoFavorites;

    public MainWindow(Plugin plugin)
        : base($"{Plugin.DisplayName}###KulasReChords")
    {
        this.plugin = plugin;
        Size = new Vector2(1000, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(640, 420), MaximumSize = new Vector2(4000, 4000) };
    }

    public void ShowSettings()
    {
        screen = Screen.Tabs;
        tab = Tab.Settings;
    }

    public override void PreDraw()
    {
        pal = Theme.Get(C.Theme);
        pushed = Theme.Push(pal, C.Size);
        var song = M?.AudibleSongId ?? 0;
        WindowName = song != 0 ? $"{Plugin.DisplayName} - {{{S.NameOf(song)}}}###KulasReChords" : $"{Plugin.DisplayName}###KulasReChords";
    }

    public override void PostDraw() => Theme.Pop(pushed);

    // ---------- sizes and small helpers ----------

    private static float U => ImGui.GetFontSize();
    private static float BH => U * 2.3f;
    private static float Gap => ImGui.GetStyle().ItemSpacing.X;

    /// <summary>A button that ignores the release at the end of a finger drag.</summary>
    private bool Btn(string label, Vector2 size, FontAwesomeIcon icon = FontAwesomeIcon.None)
    {
        if (icon == FontAwesomeIcon.None) return ImGui.Button(label, size) && !dragged;

        // Button with an icon: draw an empty button, then the icon and the words on top of it.
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Button("##" + label, size) && !dragged;
        var color = ImGui.GetColorU32(ImGuiCol.Text);
        var draw = ImGui.GetWindowDrawList();
        var gap = U * 0.45f;
        var glyph = icon.ToIconString();

        ImGui.PushFont(UiBuilder.IconFont);
        var iconSize = ImGui.CalcTextSize(glyph);
        ImGui.PopFont();

        var text = label.Split("##")[0];
        if (text.Length > 0) text = Fit(text, size.X - iconSize.X - gap - (U * 0.6f));
        var textSize = text.Length > 0 ? ImGui.CalcTextSize(text) : Vector2.Zero;
        var total = iconSize.X + (text.Length > 0 ? gap + textSize.X : 0);
        var x = pos.X + ((size.X - total) / 2);

        ImGui.PushFont(UiBuilder.IconFont);
        draw.AddText(new Vector2(x, pos.Y + ((size.Y - iconSize.Y) / 2)), color, glyph);
        ImGui.PopFont();
        if (text.Length > 0) draw.AddText(new Vector2(x + iconSize.X + gap, pos.Y + ((size.Y - textSize.Y) / 2)), color, text);
        return clicked;
    }

    private bool Btn(string label, FontAwesomeIcon icon = FontAwesomeIcon.None)
        => Btn(label, new Vector2(AutoWidth(label, icon != FontAwesomeIcon.None), BH), icon);

    private static float AutoWidth(string label, bool hasIcon)
        => ImGui.CalcTextSize(label.Split("##")[0]).X + (U * (hasIcon ? 3.1f : 1.6f));

    private bool Chip(string label, bool on, float width, float height, FontAwesomeIcon icon = FontAwesomeIcon.None)
    {
        if (on)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, pal.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, pal.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, pal.Accent);
            ImGui.PushStyleColor(ImGuiCol.Text, pal.OnAccent);
        }

        var clicked = Btn(label, new Vector2(width, height), icon);
        if (on) ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A row of choice buttons that wraps onto more lines when it runs out of width.</summary>
    private void ChipRow(string id, IReadOnlyList<string> labels, int selected, Action<int> onPick)
    {
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < labels.Count; i++)
        {
            var w = ImGui.CalcTextSize(labels[i]).X + U * 1.6f;
            if (i > 0 && ImGui.GetItemRectMax().X + Gap + w <= right) ImGui.SameLine();
            if (Chip($"{labels[i]}##{id}{i}", i == selected, w, BH)) onPick(i);
        }
    }

    private bool Check(string label, ref bool value)
    {
        if (!ImGui.Checkbox(label, ref value)) return false;
        C.Save();
        return true;
    }

    private static string Fit(string text, float maxWidth)
    {
        if (maxWidth <= 0 || ImGui.CalcTextSize(text).X <= maxWidth) return text;
        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid] + "...").X <= maxWidth) lo = mid;
            else hi = mid - 1;
        }

        return text[..lo] + "...";
    }

    /// <summary>Lets a list be scrolled by dragging it, which a touch screen needs.</summary>
    private void TouchScroll()
    {
        if (!ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) return;
        if (!ImGui.IsMouseDragging(ImGuiMouseButton.Left, U * 0.4f)) return;
        var io = ImGui.GetIO();
        if (io.MousePos.X >= ImGui.GetWindowPos().X + ImGui.GetWindowSize().X - ImGui.GetStyle().ScrollbarSize) return; // on the scrollbar
        ImGui.SetScrollY(ImGui.GetScrollY() - io.MouseDelta.Y);
        dragged = true;
    }

    private void BeginList(string id) => BeginList(id, new Vector2(0, 0));

    private void BeginList(string id, Vector2 size)
    {
        ImGui.BeginChild(id, size, false, ImGuiWindowFlags.NoMove);
        TouchScroll();
    }

    /// <summary>
    /// A scrolling list that only draws the rows on screen, so 1,300 songs stay fast.
    /// Long lists get Top, Page up, Page down and Bottom buttons on the right, for touch screens.
    /// </summary>
    private void VirtualList(string id, int count, float rowHeight, Action<int, Vector2, float> drawRow, int scrollToIndex = -1)
    {
        var avail = ImGui.GetContentRegionAvail();
        var nav = count * rowHeight > avail.Y * 1.5f;
        var navWidth = U * 2.8f;

        BeginList(id, new Vector2(nav ? avail.X - navWidth - Gap : 0, 0));
        var page = Math.Max(rowHeight, ImGui.GetWindowHeight() - rowHeight);
        if (navList == id)
        {
            var y = ImGui.GetScrollY();
            ImGui.SetScrollY(navAction switch
            {
                0 => 0f,
                1 => Math.Max(0f, y - page),
                2 => y + page,
                _ => count * rowHeight,
            });
            navList = null;
        }

        if (scrollToIndex >= 0) ImGui.SetScrollY(Math.Max(0f, (scrollToIndex * rowHeight) - (page / 2)));

        var origin = ImGui.GetCursorPos();
        var width = ImGui.GetContentRegionAvail().X;
        var first = Math.Max(0, (int)(ImGui.GetScrollY() / rowHeight) - 1);
        var last = Math.Min(count, first + (int)(ImGui.GetWindowHeight() / rowHeight) + 3);
        for (var i = first; i < last; i++)
        {
            ImGui.PushID(i);
            drawRow(i, new Vector2(origin.X, origin.Y + (i * rowHeight)), width);
            ImGui.PopID();
        }

        ImGui.SetCursorPos(new Vector2(origin.X, origin.Y + (count * rowHeight)));
        ImGui.Dummy(new Vector2(1, 1));
        ImGui.EndChild();
        if (!nav) return;

        ImGui.SameLine();
        ImGui.BeginChild(id + "-nav", new Vector2(navWidth, 0), false, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar);
        var icons = new[] { FontAwesomeIcon.AngleDoubleUp, FontAwesomeIcon.AngleUp, FontAwesomeIcon.AngleDown, FontAwesomeIcon.AngleDoubleDown };
        for (var i = 0; i < icons.Length; i++)
        {
            if (!Btn($"##nav{i}", new Vector2(navWidth, BH), icons[i])) continue;
            navList = id;
            navAction = i;
        }

        ImGui.EndChild();
    }

    /// <summary>A full-width coloured bar that folds the section under it open or shut. Returns true when open.</summary>
    private bool GroupHeader(string key, string title)
    {
        var open = !C.CollapsedGroups.Contains(key);
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();

        ImGui.PushStyleColor(ImGuiCol.Button, pal.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, pal.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, pal.Accent);
        var clicked = Btn($"##group{key}", new Vector2(width, BH));
        ImGui.PopStyleColor(3);

        // Arrow: points down when open, right when shut.
        var color = ImGui.GetColorU32(pal.OnAccent);
        var center = new Vector2(pos.X + (U * 1.1f), pos.Y + (BH / 2));
        var r = U * 0.38f;
        var draw = ImGui.GetWindowDrawList();
        if (open) draw.AddTriangleFilled(center + new Vector2(-r, -r * 0.6f), center + new Vector2(r, -r * 0.6f), center + new Vector2(0, r * 0.9f), color);
        else draw.AddTriangleFilled(center + new Vector2(-r * 0.6f, -r), center + new Vector2(-r * 0.6f, r), center + new Vector2(r * 0.9f, 0), color);
        draw.AddText(new Vector2(pos.X + (U * 2.2f), pos.Y + ((BH - ImGui.GetTextLineHeight()) / 2)), color, Fit(title, width - (U * 3)));

        if (clicked)
        {
            if (open) C.CollapsedGroups.Add(key);
            else C.CollapsedGroups.Remove(key);
            C.Save();
            open = !open;
        }

        return open;
    }

    /// <summary>"5.3" as a number for ordering; songs with no known patch go last.</summary>
    private static double PatchNumber(string patch)
        => double.TryParse(patch, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : double.MaxValue;

    private void Heading(string text) => ImGui.TextColored(pal.AccentText, text);

    private void SetRule(int target, int replacement)
    {
        C.Replacements[target] = new Replacement { Target = target, ReplacementId = replacement, Enabled = true };
        C.Save();
        M?.RefreshReplacements();
    }

    private void RemoveRule(int target)
    {
        C.Replacements.Remove(target);
        C.Save();
        M?.RefreshReplacements();
    }

    // ---------- main draw ----------

    public override void Draw()
    {
        ImGui.SetWindowFontScale(Theme.FontScale(C.Size));
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseReleased(ImGuiMouseButton.Left)) dragged = false;

        if (plugin.MusicError != null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, pal.Danger);
            ImGui.TextWrapped(plugin.MusicError);
            ImGui.PopStyleColor();
        }

        var footer = BH + (ImGui.GetStyle().ItemSpacing.Y * 2) + 2;
        ImGui.BeginChild("body", new Vector2(0, -footer), false, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar);
        switch (screen)
        {
            case Screen.SongMenu: DrawSongMenu(); break;
            case Screen.Picker: DrawPicker(); break;
            case Screen.Import: DrawImport(); break;
            case Screen.ImportDone: DrawImportDone(); break;
            default: DrawTabs(); break;
        }

        ImGui.EndChild();
        DrawFooter();
    }

    private void DrawTabs()
    {
        var names = new[] { "Library", "Replacements", "Playlists", "Settings" };
        var icons = new[] { FontAwesomeIcon.Music, FontAwesomeIcon.ExchangeAlt, FontAwesomeIcon.ListUl, FontAwesomeIcon.Cog };
        var w = (ImGui.GetContentRegionAvail().X - (Gap * 3)) / 4;
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            if (Chip(names[i] + "##tab", (int)tab == i, w, BH, icons[i])) tab = (Tab)i;
        }

        ImGui.Separator();
        switch (tab)
        {
            case Tab.Library: DrawLibrary(); break;
            case Tab.Replacements: DrawReplacements(); break;
            case Tab.Playlists: DrawPlaylists(); break;
            case Tab.Settings: DrawSettings(); break;
        }
    }

    private void DrawFooter()
    {
        ImGui.Separator();
        if (Btn("Previous", FontAwesomeIcon.StepBackward)) M?.Previous();
        ImGui.SameLine();
        if (Btn("Next", FontAwesomeIcon.StepForward)) M?.Next();
        ImGui.SameLine();

        var own = M != null && M.PlayingSongId != 0;
        var backLabel = "Back to game music";
        var backWidth = AutoWidth(backLabel, true);
        var song = M?.AudibleSongId ?? 0;
        var text = song == 0 ? "No music is playing" : (own ? "Now playing: " : "Game music: ") + S.NameOf(song);
        if (M != null && M.DeepDungeonActive) text += " (Deep Dungeon Mode)";

        var rowY = ImGui.GetCursorPosY();
        ImGui.AlignTextToFramePadding();
        var textWidth = ImGui.GetContentRegionAvail().X - (own ? backWidth + Gap : 0);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((BH - ImGui.GetFrameHeight()) / 2));
        ImGui.TextUnformatted(Fit(text, textWidth));

        if (!own) return;
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - backWidth);
        ImGui.SetCursorPosY(rowY);
        if (Btn(backLabel, new Vector2(backWidth, BH), FontAwesomeIcon.Undo)) M!.Stop();
    }

    // ---------- Library ----------

    private void DrawLibrary()
    {
        var viewNames = new[] { "All songs", "Favorites", "Replaced", "Not replaced", "History" };
        var sortNames = new[] { "Sort by number", "Sort A to Z", "Newest first" };
        var expLabels = new List<string> { "All expansions" };
        for (var ex = 0; ex <= S.MaxExpansion; ex++) expLabels.Add(SongList.ExpansionName(ex));
        if (expFilter > S.MaxExpansion) expFilter = -1;

        // Top row: search, find the current song, show or hide the filters, fold sections.
        ImGui.SetNextItemWidth(U * 13);
        ImGui.InputTextWithHint("##search", "Search songs or places", ref search, 100);
        if (search.Length > 0)
        {
            ImGui.SameLine();
            if (Btn("Clear##search", FontAwesomeIcon.Times)) search = "";
        }

        ImGui.SameLine();
        if (Btn("Find current song", FontAwesomeIcon.Crosshairs))
        {
            var current = M?.AudibleSongId ?? 0;
            if (current != 0 && S.TryGet(current, out var playing))
            {
                // Clear every filter and open the song's section so it is certain to be in the list.
                search = "";
                view = View.All;
                expFilter = -1;
                typeFilter = 0;
                C.CollapsedGroups.Remove($"lib-exp-{playing.Expansion}");
                C.Save();
                findSong = current;
            }
        }

        if (libraryGroups.Count > 0)
        {
            var anyOpen = libraryGroups.Any(k => !C.CollapsedGroups.Contains(k));
            ImGui.SameLine();
            if (Btn(anyOpen ? "Fold all" : "Open all", anyOpen ? FontAwesomeIcon.CompressAlt : FontAwesomeIcon.ExpandAlt))
            {
                foreach (var key in libraryGroups)
                {
                    if (anyOpen) C.CollapsedGroups.Add(key);
                    else C.CollapsedGroups.Remove(key);
                }

                C.Save();
            }
        }

        // One row of filter buttons, each showing its current choice. Tapping one opens its choices underneath.
        var typeLabels = TypeNames.Select((n, i) => i == 0 ? "All types" : n).ToList();
        if (view == View.History && openFilter == 3) openFilter = -1;
        var filterLabels = new List<string> { viewNames[(int)view], expLabels[expFilter + 1], typeLabels[typeFilter] };
        var filterChanged = new List<bool> { view != View.All, expFilter >= 0, typeFilter != 0 };
        if (view != View.History)
        {
            filterLabels.Add(sortNames[C.LibrarySort]);
            filterChanged.Add(false);
        }

        var rightEdge = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < filterLabels.Count; i++)
        {
            var w = AutoWidth(filterLabels[i], true);
            if (i > 0 && ImGui.GetItemRectMax().X + Gap + w <= rightEdge) ImGui.SameLine();
            var isOpen = openFilter == i;
            if (Chip($"{filterLabels[i]}##filter{i}", isOpen || filterChanged[i], w, BH, isOpen ? FontAwesomeIcon.CaretUp : FontAwesomeIcon.CaretDown))
                openFilter = isOpen ? -1 : i;
        }

        switch (openFilter)
        {
            case 0:
                ChipRow("view", viewNames, (int)view, i => { view = (View)i; openFilter = -1; });
                break;
            case 1:
                ChipRow("exp", expLabels, expFilter + 1, i => { expFilter = i - 1; openFilter = -1; });
                break;
            case 2:
                ChipRow("type", typeLabels, typeFilter, i => { typeFilter = i; openFilter = -1; });
                break;
            case 3:
                ChipRow("sort", sortNames, C.LibrarySort, i =>
                {
                    C.LibrarySort = i;
                    C.Save();
                    openFilter = -1;
                });
                break;
        }

        if (openFilter >= 0) ImGui.Separator();

        // Work out which songs to show.
        var q = search.Trim().ToLowerInvariant();
        var type = TypeValues[typeFilter];
        bool Matches(Song s)
        {
            if (q.Length > 0 && !s.SearchText.Contains(q)) return false;
            if (expFilter >= 0 && s.Expansion != expFilter) return false;
            return !type.HasValue || s.Category == type.Value;
        }

        var items = new List<(Song? Song, string? Note, string? Key, string? Title)>();
        var groupKeys = new List<string>();
        var total = 0;

        if (view == View.History)
        {
            if (M != null)
            {
                foreach (var (id, when) in M.History)
                {
                    if (S.TryGet(id, out var s) && Matches(s)) items.Add((s, Ago(when), null, null));
                }
            }

            total = items.Count;
        }
        else
        {
            IEnumerable<Song> filtered = S.All.Where(s => Matches(s) && view switch
            {
                View.Favorites => C.Favorites.Contains(s.Id),
                View.Replaced => C.Replacements.ContainsKey(s.Id),
                View.NotReplaced => !C.Replacements.ContainsKey(s.Id),
                _ => true,
            });
            var sorted = (C.LibrarySort switch
            {
                1 => filtered.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
                2 => filtered.OrderByDescending(s => s.Id),
                _ => filtered,
            }).ToList();
            total = sorted.Count;

            // Fold the list into sections by whichever of expansion or type is still set to "All".
            if (expFilter < 0)
            {
                var groups = sorted.GroupBy(s => s.Expansion);
                groups = C.LibrarySort == 2 ? groups.OrderByDescending(g => g.Key) : groups.OrderBy(g => g.Key);
                foreach (var g in groups) AddGroup($"lib-exp-{g.Key}", SongList.ExpansionName(g.Key), g.ToList());
            }
            else
            {
                // One expansion is chosen: fold its songs into sections by the patch that added them.
                var groups = sorted.GroupBy(s => s.Patch);
                groups = C.LibrarySort == 2 ? groups.OrderByDescending(g => PatchNumber(g.Key)) : groups.OrderBy(g => PatchNumber(g.Key));
                foreach (var g in groups) AddGroup($"lib-patch-{g.Key}", g.Key.Length > 0 ? $"Patch {g.Key}" : "Unknown patch", g.ToList());
            }
        }

        void AddGroup(string key, string name, List<Song> songs)
        {
            groupKeys.Add(key);
            items.Add((null, null, key, $"{name} ({songs.Count})"));
            if (C.CollapsedGroups.Contains(key)) return;
            foreach (var s in songs) items.Add((s, null, null, null));
        }

        libraryGroups = groupKeys;

        if (total == 0)
        {
            ImGui.TextDisabled(S.All.Count == 0 ? "The song list is still loading. " + S.Status : "No songs match.");
            findSong = 0;
            return;
        }

        var scrollTo = -1;
        if (findSong != 0)
        {
            scrollTo = items.FindIndex(i => i.Song != null && i.Song.Id == findSong);
            findSong = 0;
        }

        var rowHeight = U * 3.1f;
        VirtualList("songs", items.Count, rowHeight, (i, pos, width) =>
        {
            var item = items[i];
            if (item.Song != null)
            {
                LibraryRow(item.Song, item.Note, pos, width, rowHeight);
                return;
            }

            ImGui.SetCursorPos(new Vector2(pos.X, pos.Y + ((rowHeight - BH) / 2)));
            GroupHeader(item.Key!, item.Title!);
        }, scrollTo);
    }

    private static string Ago(DateTime when)
    {
        var span = DateTime.Now - when;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m ago";
        return span.TotalDays < 1 ? $"{(int)span.TotalHours}h ago" : $"{(int)span.TotalDays}d ago";
    }

    private void LibraryRow(Song s, string? note, Vector2 pos, float width, float rowHeight)
    {
        var h = rowHeight - (U * 0.4f);
        var top = pos.Y + (U * 0.2f);
        var playWidth = U * 2.8f;
        var moreWidth = U * 5.2f;
        var favWidth = U * 2.8f;
        var line = ImGui.GetTextLineHeight();

        ImGui.SetCursorPos(new Vector2(pos.X, top));
        if (Btn("##play", new Vector2(playWidth, h), FontAwesomeIcon.Play)) M?.Play(s.Id);

        var textX = pos.X + playWidth + Gap;
        var textWidth = width - playWidth - moreWidth - favWidth - (Gap * 4);
        var playing = M != null && M.AudibleSongId == s.Id;
        ImGui.SetCursorPos(new Vector2(textX, pos.Y + (rowHeight / 2) - line));
        ImGui.TextColored(playing ? pal.AccentText : pal.Text, Fit(s.Name, textWidth));

        var hasRule = C.Replacements.TryGetValue(s.Id, out var rule);
        var sub = $"#{s.Id}";
        if (hasRule) sub += $" · Replaced by {S.NameOf(rule!.ReplacementId)}";
        if (note != null) sub += $" · {note}";
        if (s.Locations.Length > 0) sub += $" · {s.Locations}";
        ImGui.SetCursorPos(new Vector2(textX, pos.Y + (rowHeight / 2)));
        ImGui.TextColored(hasRule ? pal.AccentText : pal.Muted, Fit(sub, textWidth));

        ImGui.SetCursorPos(new Vector2(pos.X + width - moreWidth - favWidth - Gap, top));
        var fav = C.Favorites.Contains(s.Id);
        if (Chip("##fav", fav, favWidth, h, FontAwesomeIcon.Heart))
        {
            if (fav) C.Favorites.Remove(s.Id);
            else C.Favorites.Add(s.Id);
            C.Save();
        }

        ImGui.SetCursorPos(new Vector2(pos.X + width - moreWidth, top));
        if (Btn("More", new Vector2(moreWidth, h), FontAwesomeIcon.EllipsisH))
        {
            menuSong = s.Id;
            screen = Screen.SongMenu;
        }
    }

    // ---------- Song menu ----------

    private void DrawSongMenu()
    {
        if (!S.TryGet(menuSong, out var s))
        {
            screen = Screen.Tabs;
            return;
        }

        Heading(s.Name);
        ImGui.TextDisabled($"#{s.Id} · {SongList.ExpansionName(s.Expansion)}" + (s.Patch.Length > 0 ? $" · Patch {s.Patch}" : "") + (s.Locations.Length > 0 ? $" · {s.Locations}" : ""));
        if (s.Comments.Length > 0) ImGui.TextWrapped(s.Comments);
        ImGui.Separator();

        BeginList("menu");
        var full = new Vector2(ImGui.GetContentRegionAvail().X, BH);

        if (Btn("Replace this song with another", full, FontAwesomeIcon.ExchangeAlt)) OpenPicker(s.Id);
        if (C.Replacements.ContainsKey(s.Id) && Btn("Stop replacing this song", full, FontAwesomeIcon.Times)) RemoveRule(s.Id);
        if (Btn("Play now", full, FontAwesomeIcon.Play))
        {
            M?.Play(s.Id);
            screen = Screen.Tabs;
        }

        var fav = C.Favorites.Contains(s.Id);
        if (Btn(fav ? "Remove from favorites" : "Add to favorites", full, FontAwesomeIcon.Heart))
        {
            if (fav) C.Favorites.Remove(s.Id);
            else C.Favorites.Add(s.Id);
            C.Save();
        }

        for (var i = 0; i < C.Playlists.Count; i++)
        {
            var list = C.Playlists[i];
            var has = list.Songs.Contains(s.Id);
            if (Btn((has ? "Remove from playlist: " : "Add to playlist: ") + list.Name + $"##pl{i}", full, has ? FontAwesomeIcon.Minus : FontAwesomeIcon.Plus))
            {
                if (has) list.Songs.Remove(s.Id);
                else list.Songs.Add(s.Id);
                C.Save();
            }
        }

        if (C.Playlists.Count == 0) ImGui.TextDisabled("Make a playlist on the Playlists tab to add songs to it.");
        ImGui.Separator();
        if (Btn("Back", full, FontAwesomeIcon.ArrowLeft)) screen = Screen.Tabs;
        ImGui.EndChild();
    }

    // ---------- Replacement picker ----------

    /// <summary>Stops a song being tried out in the picker and goes back to the game's music.</summary>
    private void EndPreview()
    {
        if (previewSong != 0 && M != null && M.PlayingSongId == previewSong) M.Stop();
        previewSong = 0;
        previewKey = "";
    }

    public override void OnClose() => EndPreview();

    /// <summary>Opens the song list to choose which song to replace; the replacement is chosen next.</summary>
    private void OpenTargetPicker()
    {
        previewSong = 0;
        pickingTarget = true;
        pickFor = 0;
        pickSearch = "";
        pickFilter = 0;
        screen = Screen.Picker;
    }

    /// <summary>A Play button that turns into Stop while its song is the one being tried out.</summary>
    private void PlayChip(string key, string label, int songId, float width, float height)
    {
        var can = M != null && songId > 0 && S.TryGet(songId, out var song) && song.FileExists;
        var playing = can && previewKey == key && previewSong == songId && M!.PlayingSongId == songId;
        ImGui.BeginDisabled(!can);
        if (Chip($"{(playing ? "Stop" : label)}##{key}", playing, width, height, playing ? FontAwesomeIcon.Stop : FontAwesomeIcon.Play) && can)
        {
            if (playing)
            {
                EndPreview();
            }
            else
            {
                M!.Play(songId);
                previewSong = songId;
                previewKey = key;
            }
        }

        ImGui.EndDisabled();
    }

    private void OpenPicker(int target)
    {
        previewSong = 0;
        pickingTarget = false;
        pickFor = target;
        pickSearch = "";
        pickFilter = S.TryGet(target, out var s) && s.Category == Category.Boss ? 2 : 0;
        screen = Screen.Picker;
    }

    private void DrawPicker()
    {
        if (pickingTarget)
        {
            Heading("Which song do you want to replace?");
            ImGui.TextDisabled("Press Try to hear a song first. Tap the song's name to pick it, then choose what plays instead.");
        }
        else
        {
            PlayChip("pick-orig", "Try", pickFor, U * 5.4f, BH);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            Heading($"Replacing: {S.NameOf(pickFor)}");
            ImGui.TextDisabled("Press Try to hear a song first. Tap the song's name to choose it.");
        }

        ImGui.SetNextItemWidth(U * 16);
        ImGui.InputTextWithHint("##picksearch", "Search songs or places", ref pickSearch, 100);
        ImGui.SameLine();
        if (Btn("Cancel", FontAwesomeIcon.Times))
        {
            EndPreview();
            screen = Screen.Tabs;
        }

        if (!pickingTarget)
        {
            ImGui.SameLine();
            if (Btn("Keep the previous music instead"))
            {
                EndPreview();
                SetRule(pickFor, Replacement.NoChange);
                screen = Screen.Tabs;
            }
        }

        var filters = new[] { "All", "Favorites", "Boss", "Dungeon", "Trial", "Raid", "Battle", "Town", "Field", "Mount" };
        var filterTypes = new Category?[] { null, null, Category.Boss, Category.Dungeon, Category.Trial, Category.Raid, Category.Battle, Category.Town, Category.Field, Category.Mount };
        ChipRow("pick", filters, pickFilter, i => pickFilter = i);

        var q = pickSearch.Trim().ToLowerInvariant();
        var rows = new List<Song>();
        foreach (var s in S.All)
        {
            if (s.Id == pickFor || !s.FileExists) continue;
            if (q.Length > 0 && !s.SearchText.Contains(q)) continue;
            if (pickFilter == 1 && !C.Favorites.Contains(s.Id)) continue;
            if (pickFilter > 1 && s.Category != filterTypes[pickFilter]) continue;
            rows.Add(s);
        }

        if (rows.Count == 0)
        {
            ImGui.TextDisabled("No songs match.");
            return;
        }

        var rowHeight = BH + ImGui.GetStyle().ItemSpacing.Y;
        VirtualList("picklist", rows.Count, rowHeight, (i, pos, width) =>
        {
            var s = rows[i];
            var tryWidth = U * 5.4f;
            ImGui.SetCursorPos(pos);
            PlayChip($"pick-{s.Id}", "Try", s.Id, tryWidth, BH);

            var nameWidth = width - tryWidth - Gap;
            ImGui.SetCursorPos(new Vector2(pos.X + tryWidth + Gap, pos.Y));
            var already = pickingTarget && C.Replacements.TryGetValue(s.Id, out var existing) ? $"   ->   {S.NameOf(existing.ReplacementId)}" : "";
            var label = Fit($"{s.Name}{already}   ·   #{s.Id} {SongList.ExpansionName(s.Expansion)}" + (s.Locations.Length > 0 ? $" · {s.Locations}" : ""), nameWidth - (U * 2));
            ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(0f, 0.5f));
            var clicked = Btn(label, new Vector2(nameWidth, BH));
            ImGui.PopStyleVar();
            if (!clicked) return;
            EndPreview();
            if (pickingTarget)
            {
                OpenPicker(s.Id);
                return;
            }

            SetRule(pickFor, s.Id);
            tab = Tab.Replacements;
            screen = Screen.Tabs;
        });
    }

    // ---------- Replacements ----------

    /// <summary>Continues the current row of buttons, or starts a new row when the next button would not fit.</summary>
    private static void NextInRow(float width)
    {
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X < width) ImGui.NewLine();
    }

    private void DrawReplacements()
    {
        if (Check("All replacements on", ref C.MasterEnabled)) M?.RefreshReplacements();

        NextInRow(AutoWidth("New replacement", true));
        if (Btn("New replacement", FontAwesomeIcon.Plus)) OpenTargetPicker();

        // The song the game itself is playing right now, even while a replacement or your own song covers it.
        var current = M?.GameSongId ?? 0;
        const string replaceCurrent = "Replace the game's current song";
        NextInRow(AutoWidth(replaceCurrent, true));
        ImGui.BeginDisabled(current <= 1);
        if (Btn(replaceCurrent, FontAwesomeIcon.Music)) OpenPicker(current);
        ImGui.EndDisabled();

        NextInRow(AutoWidth("Import from Orchestrion", true));
        if (Btn("Import from Orchestrion", FontAwesomeIcon.FileImport)) StartImport();

        // Say plainly which song that button means: the game's own song, not one you are listening to on top of it.
        var heard = M?.AudibleSongId ?? 0;
        if (current <= 1) ImGui.TextDisabled("The game has no song playing right now.");
        else if (heard > 1 && heard != current) ImGui.TextDisabled(Fit($"The game's song here is {S.NameOf(current)}. You are hearing {S.NameOf(heard)} over it.", ImGui.GetContentRegionAvail().X));
        else ImGui.TextDisabled(Fit($"The game's song here is {S.NameOf(current)}.", ImGui.GetContentRegionAvail().X));

        var views = new List<string> { "My replacements" };
        views.AddRange(GuideSetNames);
        ChipRow("repview", views, guideSet, i => guideSet = i);
        if (guideSet > 0)
        {
            // How the sections are split: by kind of song, or by the patch that added it.
            ImGui.SameLine(0, Gap * 3);
            if (ImGui.GetContentRegionAvail().X < AutoWidth("By type", false) + AutoWidth("By patch", false) + Gap) ImGui.NewLine();
            if (Chip("By type##guidegroup", !C.GuideByPatch, AutoWidth("By type", false), BH) && C.GuideByPatch)
            {
                C.GuideByPatch = false;
                C.Save();
            }

            ImGui.SameLine();
            if (Chip("By patch##guidegroup", C.GuideByPatch, AutoWidth("By patch", false), BH) && !C.GuideByPatch)
            {
                C.GuideByPatch = true;
                C.Save();
            }
        }

        if (guideSet > 0) DrawGuide();
        else DrawRuleList();
    }

    private void DrawRuleList()
    {
        if (C.Replacements.Count == 0)
        {
            ImGui.TextWrapped("No replacements yet. Press New replacement to pick any song, use Replace the game's current song while you are in the area, or browse the sets above.");
            return;
        }

        var rules = C.Replacements.Values.OrderBy(r => r.Target).ToList();
        var rowHeight = U * 3.1f;
        VirtualList("rules", rules.Count, rowHeight, (i, pos, width) =>
        {
            var r = rules[i];
            var h = rowHeight - (U * 0.4f);
            var top = pos.Y + (U * 0.2f);
            var changeWidth = U * 6.2f;
            var deleteWidth = U * 5.8f;
            var onWidth = U * 3.6f;
            var line = ImGui.GetTextLineHeight();
            var playWidth = U * 4.9f;
            var textLeft = pos.X + (playWidth * 2) + (Gap * 2);
            var textWidth = width - (playWidth * 2) - changeWidth - deleteWidth - onWidth - (Gap * 6);

            // Listen to the song being replaced ("Old") or the one that plays instead ("New").
            ImGui.SetCursorPos(new Vector2(pos.X, top));
            PlayChip($"rule-{r.Target}-old", "Old", r.Target, playWidth, h);
            ImGui.SetCursorPos(new Vector2(pos.X + playWidth + Gap, top));
            PlayChip($"rule-{r.Target}-new", "New", r.ReplacementId, playWidth, h);

            ImGui.SetCursorPos(new Vector2(textLeft, pos.Y + (rowHeight / 2) - line));
            ImGui.TextColored(r.Enabled && C.MasterEnabled ? pal.Text : pal.Muted, Fit($"{S.NameOf(r.Target)}  ->  {S.NameOf(r.ReplacementId)}", textWidth));
            var sub = $"#{r.Target}" + (r.Imported ? " · Imported" : "") + (S.TryGet(r.Target, out var target) && target.Locations.Length > 0 ? $" · {target.Locations}" : "");
            ImGui.SetCursorPos(new Vector2(textLeft, pos.Y + (rowHeight / 2)));
            ImGui.TextColored(pal.Muted, Fit(sub, textWidth));

            ImGui.SetCursorPos(new Vector2(pos.X + width - changeWidth - deleteWidth - onWidth - (Gap * 2), top + ((h - ImGui.GetFrameHeight()) / 2)));
            if (Check("On", ref r.Enabled)) M?.RefreshReplacements();

            ImGui.SetCursorPos(new Vector2(pos.X + width - changeWidth - deleteWidth - Gap, top));
            if (Btn("Change", new Vector2(changeWidth, h), FontAwesomeIcon.Pen)) OpenPicker(r.Target);

            ImGui.SetCursorPos(new Vector2(pos.X + width - deleteWidth, top));
            if (Btn("Delete", new Vector2(deleteWidth, h), FontAwesomeIcon.Trash)) RemoveRule(r.Target);
        });
    }

    private void DrawGuide()
    {
        var labels = new List<string>();
        for (var ex = 0; ex <= S.MaxExpansion; ex++) labels.Add(SongList.ExpansionName(ex));
        if (guideExp > S.MaxExpansion) guideExp = 0;
        ChipRow("guideexp", labels, guideExp, i => guideExp = i);

        BeginList("guide");
        var width = ImGui.GetContentRegionAvail().X;
        var rowHeight = U * 3.1f;
        var any = false;

        var kinds = GuideSets[Math.Clamp(guideSet - 1, 0, GuideSets.Length - 1)];
        var groups = new List<(string Key, string Name, List<Song> Songs)>();
        if (C.GuideByPatch)
        {
            var songs = S.All.Where(s => s.Expansion == guideExp && Array.IndexOf(kinds, s.Category) >= 0);
            foreach (var g in songs.GroupBy(s => s.Patch).OrderBy(g => PatchNumber(g.Key)))
            {
                groups.Add(($"guide-patch-{g.Key}", g.Key.Length > 0 ? $"Patch {g.Key}" : "Unknown patch",
                    g.OrderBy(s => Array.IndexOf(kinds, s.Category)).ThenBy(s => s.Id).ToList()));
            }
        }
        else
        {
            foreach (var kind in kinds)
                groups.Add((KindTitle(kind), KindTitle(kind), S.All.Where(s => s.Expansion == guideExp && s.Category == kind).ToList()));
        }

        foreach (var (groupKey, groupName, list) in groups)
        {
            if (list.Count == 0) continue;
            any = true;
            var replaced = list.Count(x => C.Replacements.ContainsKey(x.Id));
            var title = $"{groupName} ({list.Count})" + (replaced > 0 ? $" · {replaced} replaced" : "");
            if (!GroupHeader(groupKey, title)) continue;

            foreach (var s in list)
            {
                ImGui.PushID(s.Id);
                var pos = ImGui.GetCursorPos();
                var h = rowHeight - (U * 0.4f);
                var top = pos.Y + (U * 0.2f);
                var hasRule = C.Replacements.TryGetValue(s.Id, out var rule);
                var kind = C.GuideByPatch ? $"{KindName(s.Category)} · " : "";
                var chooseWidth = U * 8.6f;
                var clearWidth = U * 5.4f;
                var line = ImGui.GetTextLineHeight();
                var playWidth = U * 4.9f;
                var playCount = hasRule ? 2 : 1;
                var textLeft = pos.X + (playWidth * playCount) + (Gap * playCount);
                var textWidth = width - (playWidth * playCount) - chooseWidth - clearWidth - (Gap * (3 + playCount));

                // Listen to this song, and to its replacement when it has one.
                ImGui.SetCursorPos(new Vector2(pos.X, top));
                PlayChip($"guide-{s.Id}-old", hasRule ? "Old" : "Play", s.Id, playWidth, h);
                if (hasRule)
                {
                    ImGui.SetCursorPos(new Vector2(pos.X + playWidth + Gap, top));
                    PlayChip($"guide-{s.Id}-new", "New", rule!.ReplacementId, playWidth, h);
                }

                ImGui.SetCursorPos(new Vector2(textLeft, pos.Y + (rowHeight / 2) - line));
                ImGui.TextUnformatted(Fit(s.Locations.Length > 0 ? s.Locations : s.Name, textWidth));
                ImGui.SetCursorPos(new Vector2(textLeft, pos.Y + (rowHeight / 2)));
                ImGui.TextColored(hasRule ? pal.AccentText : pal.Muted, Fit(kind + (hasRule ? $"{s.Name}  ->  {S.NameOf(rule!.ReplacementId)}" : $"{s.Name} · not replaced"), textWidth));

                if (hasRule)
                {
                    ImGui.SetCursorPos(new Vector2(pos.X + width - chooseWidth - clearWidth - Gap, top));
                    if (Btn("Clear", new Vector2(clearWidth, h), FontAwesomeIcon.Times)) RemoveRule(s.Id);
                }

                ImGui.SetCursorPos(new Vector2(pos.X + width - chooseWidth, top));
                if (Chip(hasRule ? "Change" : "Choose song", !hasRule, chooseWidth, h, hasRule ? FontAwesomeIcon.Pen : FontAwesomeIcon.Search)) OpenPicker(s.Id);

                ImGui.SetCursorPos(new Vector2(pos.X, pos.Y + rowHeight));
                ImGui.Dummy(new Vector2(1, 1));
                ImGui.PopID();
            }
        }

        if (!any) ImGui.TextDisabled("No songs of these kinds were recognised for this expansion. Try another expansion above.");
        ImGui.EndChild();
    }

    // ---------- Import ----------

    private void StartImport()
    {
        import = OrchestrionImport.Read(C);
        screen = Screen.Import;
    }

    private void DrawImport()
    {
        if (import == null)
        {
            screen = Screen.Tabs;
            return;
        }

        Heading("Import from Orchestrion");
        if (import.Error != null)
        {
            ImGui.TextWrapped(import.Error);
            ImGui.TextDisabled(import.Path);
            if (Btn("Back", FontAwesomeIcon.ArrowLeft)) screen = Screen.Tabs;
            return;
        }

        ImGui.TextDisabled("Nothing in Orchestrion is changed or removed.");
        if (import.Replacements.Count == 0 && import.Playlists.Count == 0)
        {
            ImGui.TextWrapped("Everything in your Orchestrion settings is already here.");
            if (Btn("Back", FontAwesomeIcon.ArrowLeft)) screen = Screen.Tabs;
            return;
        }

        var selected = import.Replacements.Count(i => i.Selected && (!i.Conflict || i.UseImported));
        if (Btn("Cancel", FontAwesomeIcon.Times)) screen = Screen.Tabs;
        ImGui.SameLine();
        if (Chip($"Import {selected} replacements##go", true, ImGui.CalcTextSize($"Import {selected} replacements").X + (U * 1.6f), BH)) ApplyImport();
        ImGui.Separator();

        BeginList("import");
        if (import.Replacements.Count > 0) Heading($"Replacements ({import.Replacements.Count})");
        for (var i = 0; i < import.Replacements.Count; i++)
        {
            var item = import.Replacements[i];
            ImGui.PushID(i);
            ImGui.Checkbox($"{S.NameOf(item.Target)}  ->  {S.NameOf(item.ReplacementId)}", ref item.Selected);
            if (item.Conflict && item.Selected)
            {
                ImGui.Indent(U * 2);
                var mine = C.Replacements.TryGetValue(item.Target, out var existing) ? S.NameOf(existing.ReplacementId) : "something else";
                ImGui.TextColored(pal.AccentText, $"You already replace this with {mine}.");
                if (Chip("Keep mine", !item.UseImported, U * 7, BH)) item.UseImported = false;
                ImGui.SameLine();
                if (Chip("Use imported", item.UseImported, U * 8, BH)) item.UseImported = true;
                ImGui.Unindent(U * 2);
            }

            ImGui.PopID();
        }

        if (import.Playlists.Count > 0) Heading("Playlists and favorites");
        for (var i = 0; i < import.Playlists.Count; i++)
        {
            var list = import.Playlists[i];
            ImGui.PushID(1000 + i);
            ImGui.Checkbox($"{list.Name} ({list.Songs.Count} songs)", ref list.Selected);
            ImGui.PopID();
        }

        ImGui.EndChild();
    }

    private void ApplyImport()
    {
        if (import == null) return;
        undoReplacements = C.Replacements.ToDictionary(k => k.Key, v => new Replacement { Target = v.Value.Target, ReplacementId = v.Value.ReplacementId, Enabled = v.Value.Enabled, Imported = v.Value.Imported });
        undoPlaylists = C.Playlists.Select(p => new PlaylistData { Name = p.Name, Songs = p.Songs.ToList(), Shuffle = p.Shuffle, Repeat = p.Repeat }).ToList();
        undoFavorites = new HashSet<int>(C.Favorites);

        var (replacements, lists) = import.Apply(C);
        importSummary = $"Added {replacements} replacements and {lists} playlists.";
        M?.RefreshReplacements();
        screen = Screen.ImportDone;
    }

    private void DrawImportDone()
    {
        Heading("Import finished");
        ImGui.TextWrapped(importSummary);
        ImGui.TextWrapped("Imported replacements are switched on. Turn the Orchestrion plugin off in the Dalamud plugin installer so the two plugins do not both change the music.");

        if (Btn("Undo import", FontAwesomeIcon.Undo) && undoReplacements != null && undoPlaylists != null && undoFavorites != null)
        {
            C.Replacements = undoReplacements;
            C.Playlists = undoPlaylists;
            C.Favorites = undoFavorites;
            C.Save();
            M?.RefreshReplacements();
            screen = Screen.Tabs;
        }

        ImGui.SameLine();
        if (Chip("Done##import", true, U * 6, BH))
        {
            tab = Tab.Replacements;
            guideSet = 0;
            screen = Screen.Tabs;
        }
    }

    // ---------- Playlists ----------

    private void DrawPlaylists()
    {
        var leftWidth = Math.Min(U * 16, ImGui.GetContentRegionAvail().X * 0.4f);
        BeginList("pl-left", new Vector2(leftWidth, 0));
        var full = new Vector2(ImGui.GetContentRegionAvail().X, BH);

        for (var i = 0; i < C.Playlists.Count; i++)
        {
            var label = Fit($"{C.Playlists[i].Name} ({C.Playlists[i].Songs.Count})", full.X - U);
            if (Chip($"{label}##pl{i}", i == playlistIndex, full.X, BH)) playlistIndex = i;
        }

        ImGui.Separator();
        ImGui.SetNextItemWidth(full.X);
        ImGui.InputTextWithHint("##newpl", "New playlist name", ref newPlaylistName, 40);
        if (Btn("Add playlist", full, FontAwesomeIcon.Plus) && newPlaylistName.Trim().Length > 0)
        {
            C.Playlists.Add(new PlaylistData { Name = newPlaylistName.Trim() });
            playlistIndex = C.Playlists.Count - 1;
            newPlaylistName = "";
            C.Save();
        }

        ImGui.Separator();
        Heading("Deep Dungeon Mode");
        ImGui.TextWrapped("Plays a random song every time the game changes the music.");
        var hasList = playlistIndex < C.Playlists.Count;
        if (Chip("All songs##dd", !ddFromPlaylist || !hasList, full.X, BH)) ddFromPlaylist = false;
        if (hasList && Chip("This playlist##dd", ddFromPlaylist, full.X, BH)) ddFromPlaylist = true;
        var active = M != null && M.DeepDungeonActive;
        if (Chip(active ? "Stop Deep Dungeon Mode" : "Start Deep Dungeon Mode", !active, full.X, BH, active ? FontAwesomeIcon.Stop : FontAwesomeIcon.Random) && M != null)
        {
            if (active) M.StopDeepDungeon();
            else M.StartDeepDungeon(ddFromPlaylist && hasList ? C.Playlists[playlistIndex] : null);
        }

        ImGui.EndChild();
        ImGui.SameLine();

        ImGui.BeginChild("pl-right", new Vector2(0, 0), false, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar);
        if (playlistIndex >= C.Playlists.Count)
        {
            ImGui.TextWrapped("Make a playlist on the left, then add songs to it from the Library (press More on a song).");
            ImGui.EndChild();
            return;
        }

        var current = C.Playlists[playlistIndex];
        Heading(current.Name);
        if (Chip("Play all", true, U * 7.4f, BH, FontAwesomeIcon.Play)) M?.PlayPlaylist(current);
        ImGui.SameLine();
        Check("Shuffle", ref current.Shuffle);
        ImGui.SameLine();
        Check("Repeat", ref current.Repeat);
        ImGui.SameLine();
        if (Btn("Delete playlist", FontAwesomeIcon.Trash))
        {
            C.Playlists.RemoveAt(playlistIndex);
            playlistIndex = Math.Max(0, playlistIndex - 1);
            C.Save();
            ImGui.EndChild();
            return;
        }

        if (current.Songs.Count == 0)
        {
            ImGui.TextDisabled("This playlist is empty. Add songs from the Library (press More on a song).");
            ImGui.EndChild();
            return;
        }

        var rowHeight = BH + ImGui.GetStyle().ItemSpacing.Y;
        var move = (From: -1, To: -1);
        var remove = -1;
        VirtualList("tracks", current.Songs.Count, rowHeight, (i, pos, width) =>
        {
            var id = current.Songs[i];
            var small = U * 2.8f;
            var removeWidth = U * 6.4f;
            var textWidth = width - (small * 3) - removeWidth - (Gap * 5);

            ImGui.SetCursorPos(pos);
            if (Btn("##play", new Vector2(small, BH), FontAwesomeIcon.Play)) M?.PlayPlaylist(current, i);
            ImGui.SetCursorPos(new Vector2(pos.X + small + Gap, pos.Y + ((BH - ImGui.GetTextLineHeight()) / 2)));
            ImGui.TextUnformatted(Fit($"{i + 1}. {S.NameOf(id)}", textWidth));

            ImGui.SetCursorPos(new Vector2(pos.X + width - removeWidth - (small * 2) - (Gap * 2), pos.Y));
            if (Btn("##up", new Vector2(small, BH), FontAwesomeIcon.ArrowUp) && i > 0) move = (i, i - 1);
            ImGui.SetCursorPos(new Vector2(pos.X + width - removeWidth - small - Gap, pos.Y));
            if (Btn("##down", new Vector2(small, BH), FontAwesomeIcon.ArrowDown) && i < current.Songs.Count - 1) move = (i, i + 1);
            ImGui.SetCursorPos(new Vector2(pos.X + width - removeWidth, pos.Y));
            if (Btn("Remove", new Vector2(removeWidth, BH), FontAwesomeIcon.Times)) remove = i;
        });

        if (move.From >= 0)
        {
            (current.Songs[move.From], current.Songs[move.To]) = (current.Songs[move.To], current.Songs[move.From]);
            C.Save();
        }

        if (remove >= 0)
        {
            current.Songs.RemoveAt(remove);
            C.Save();
        }

        ImGui.EndChild();
    }

    // ---------- Settings ----------

    private void DrawSettings()
    {
        BeginList("settings");

        Heading("Theme");
        var themes = new List<string> { "Match the game" };
        themes.AddRange(Theme.Names);
        var themeIndex = C.Theme == "Match" ? 0 : Array.IndexOf(Theme.Names, C.Theme) + 1;
        ChipRow("theme", themes, themeIndex, i =>
        {
            C.Theme = i == 0 ? "Match" : Theme.Names[i - 1];
            C.Save();
        });
        if (C.Theme == "Match")
        {
            var n = Theme.GameThemeNumber();
            ImGui.TextDisabled(n.HasValue
                ? $"The game reports theme number {n.Value}, shown here as {Theme.Resolve("Match")}. If that is the wrong theme, pick one above."
                : "The game's theme setting could not be read, so Dark is used.");
        }

        Heading("Button and text size");
        ChipRow("size", new[] { "Compact", "Normal", "Large" }, C.Size, i =>
        {
            C.Size = i;
            C.Save();
        });
        ImGui.TextDisabled("Large suits a thumb on the Steam Deck. Compact suits a mouse.");

        Heading("Showing the current song");
        Check("Show the current song in the top-right info bar", ref C.ShowInDtr);
        Check("Show the song number in the info bar too", ref C.ShowIdInDtr);
        Check("Post the song name in chat when the music changes", ref C.ShowInChat);

        Heading("Playback");
        Check("Stop the song you started when a cutscene begins", ref C.StopOnCutscene);
        Check("Turn replacements off during cutscenes", ref C.NoReplacementsInCutscene);

        Heading("Song title language");
        var codes = new[] { "en", "ja", "de", "fr", "zh" };
        ChipRow("lang", new[] { "English", "Japanese", "German", "French", "Chinese" }, Math.Max(0, Array.IndexOf(codes, C.Language)), i =>
        {
            C.Language = codes[i];
            C.Save();
            S.Load(C.Language, C.OnlineUpdates);
        });

        Heading("Online updates");
        if (Check("Download newer song titles and patch numbers", ref C.OnlineUpdates)) S.Load(C.Language, C.OnlineUpdates);
        ImGui.TextDisabled("Off: nothing is downloaded and the song list bundled with the plugin is used.");
        ImGui.TextDisabled("On: at startup, titles come from a community song sheet and patch numbers from a community patch list.");
        ImGui.TextDisabled("Languages other than English and grouping by patch need this on at least once.");

        Heading("Your data");
        if (Btn("Import from Orchestrion", FontAwesomeIcon.FileImport)) StartImport();
        ImGui.TextDisabled($"{S.All.Count} songs · {C.Replacements.Count} replacements · {C.Playlists.Count} playlists · {C.Favorites.Count} favorites");
        ImGui.TextDisabled(S.Status);

        Heading("About");
        ImGui.TextWrapped("Kula's Re-Chords is installed, updated and switched on or off in the Dalamud plugin installer. Type /rechords in chat to open this window, or /rechords stop to go back to the game's music.");
        ImGui.TextDisabled("Song titles are from the community song sheet started for the Orchestrion plugin.");
        ImGui.EndChild();
    }
}
