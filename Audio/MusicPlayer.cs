// The replacement rules in HandleSongChanged and Stop behave the same way as the Orchestrion plugin's,
// so that replacements imported from it keep working as before.
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using KulasReChords.Game;
using KulasReChords.Songs;

namespace KulasReChords.Audio;

public sealed class MusicPlayer : IDisposable
{
    private readonly Config config;
    private readonly SongList songs;
    private readonly BgmController controller;
    private readonly Random random = new();

    private bool isReplacement;
    private bool ddActive;
    private PlaylistData? ddPlaylist;
    private PlaylistData? playlist;
    private int playlistIndex;
    private DateTime songStarted;
    private int lastAudible;
    private bool wasInCutscene;

    public readonly List<(int Id, DateTime When)> History = new();

    /// <summary>Raised when the song you can hear changes. The flag is true when this plugin is playing it.</summary>
    public event Action<int, bool>? AudibleChanged;

    public int PlayingSongId => controller.PlayingSongId;
    public int GameSongId => controller.CurrentSongId;
    public int AudibleSongId => controller.PlayingSongId != 0 ? controller.PlayingSongId : controller.CurrentSongId;
    public bool IsPlayingOwnSong => controller.PlayingSongId != 0 && !isReplacement;
    public bool DeepDungeonActive => ddActive;
    public PlaylistData? ActivePlaylist => playlist;

    public MusicPlayer(Config config, SongList songs)
    {
        this.config = config;
        this.songs = songs;
        controller = new BgmController
        {
            SongExists = id => !songs.TryGet(id, out var s) || s.FileExists,
        };
        controller.OnSongChanged += HandleSongChanged;
    }

    public void Dispose()
    {
        controller.OnSongChanged -= HandleSongChanged;
        if (controller.PlayingSongId != 0) controller.SetSong(0);
        controller.Dispose();
    }

    private static bool InCutscene => Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent];

    private bool TryGetReplacement(int songId, out Replacement rule)
    {
        rule = null!;
        if (!config.MasterEnabled) return false;
        if (config.NoReplacementsInCutscene && InCutscene) return false;
        return config.Replacements.TryGetValue(songId, out rule!) && rule.Enabled;
    }

    public void Update()
    {
        controller.Update();

        var inCutscene = InCutscene;
        if (inCutscene != wasInCutscene)
        {
            wasInCutscene = inCutscene;
            if (inCutscene && config.StopOnCutscene && IsPlayingOwnSong) Stop();
            else if (config.NoReplacementsInCutscene) RefreshReplacements();
        }

        // Move to the next playlist song when the current one has played through.
        if (playlist != null && controller.PlayingSongId != 0 && songs.TryGet(controller.PlayingSongId, out var s)
            && songs.DurationOf(s) > TimeSpan.Zero && DateTime.UtcNow - songStarted >= s.Duration)
        {
            Next();
        }

        NotifyIfAudibleChanged();
    }

    private void NotifyIfAudibleChanged()
    {
        var audible = AudibleSongId;
        if (audible == lastAudible) return;
        lastAudible = audible;
        if (audible == 0) return;

        History.Insert(0, (audible, DateTime.Now));
        if (History.Count > 100) History.RemoveAt(History.Count - 1);
        AudibleChanged?.Invoke(audible, controller.PlayingSongId != 0);
    }

    private void HandleSongChanged(int oldSong, int newSong, int oldSecondSong, int newSecondSong)
    {
        var currentChanged = oldSong != newSong;
        var secondChanged = oldSecondSong != newSecondSong;

        if (controller.PlayingSongId != 0 && ddActive)
        {
            PlayRandom(ddPlaylist);
            return;
        }

        if (controller.PlayingSongId != 0 && !isReplacement) return; // you started this song yourself
        if (secondChanged && !currentChanged && !isReplacement) return;

        var current = controller.CurrentSongId;
        if (!TryGetReplacement(current, out var rule))
        {
            if (controller.PlayingSongId != 0 && isReplacement) StopOwnSong();
            return;
        }

        var toPlay = 0;
        if (rule.ReplacementId == Replacement.NoChange)
        {
            if (secondChanged)
            {
                toPlay = controller.SecondSongId;
                if (TryGetReplacement(toPlay, out var secondRule)) toPlay = secondRule.ReplacementId;
                if (toPlay == Replacement.NoChange) return;
            }

            if (controller.PlayingSongId == 0) toPlay = controller.OldSongId; // keep what was playing before
        }
        else
        {
            toPlay = rule.ReplacementId;
        }

        if (toPlay > 0) PlayInternal(toPlay, replacement: true);
    }

    /// <summary>Call after replacements are added, removed or switched on or off.</summary>
    public void RefreshReplacements()
    {
        if (controller.PlayingSongId != 0 && !isReplacement) return;

        if (TryGetReplacement(controller.CurrentSongId, out var rule))
        {
            var toPlay = rule.ReplacementId == Replacement.NoChange ? 0 : rule.ReplacementId;
            if (toPlay > 0 && toPlay != controller.PlayingSongId) PlayInternal(toPlay, replacement: true);
            else if (toPlay == 0 && controller.PlayingSongId != 0) StopOwnSong();
        }
        else if (controller.PlayingSongId != 0)
        {
            StopOwnSong();
        }
    }

    private void PlayInternal(int songId, bool replacement)
    {
        controller.SetSong((ushort)songId);
        isReplacement = replacement;
        songStarted = DateTime.UtcNow;
    }

    private void StopOwnSong()
    {
        controller.SetSong(0);
        isReplacement = false;
    }

    /// <summary>Plays one song, started by the user.</summary>
    public void Play(int songId)
    {
        playlist = null;
        PlayInternal(songId, replacement: false);
    }

    /// <summary>Stops the user's song, playlist or Deep Dungeon Mode and goes back to the game's music (with replacements).</summary>
    public void Stop()
    {
        playlist = null;
        ddActive = false;
        ddPlaylist = null;
        if (controller.PlayingSongId == 0) return;

        if (TryGetReplacement(controller.CurrentSongId, out var rule) && rule.ReplacementId != Replacement.NoChange)
            PlayInternal(rule.ReplacementId, replacement: true);
        else
            StopOwnSong();
    }

    public void PlayPlaylist(PlaylistData list, int index = 0)
    {
        if (list.Songs.Count == 0) return;
        playlist = list;
        playlistIndex = Math.Clamp(index, 0, list.Songs.Count - 1);
        PlayInternal(list.Songs[playlistIndex], replacement: false);
    }

    public void Next() => Step(1);

    public void Previous() => Step(-1);

    private void Step(int direction)
    {
        if (playlist != null && playlist.Songs.Count > 0)
        {
            if (playlist.Shuffle && playlist.Songs.Count > 1)
            {
                int next;
                do next = random.Next(playlist.Songs.Count); while (next == playlistIndex);
                playlistIndex = next;
            }
            else
            {
                var next = playlistIndex + direction;
                if (next >= playlist.Songs.Count || next < 0)
                {
                    if (!playlist.Repeat) { Stop(); return; }
                    next = (next + playlist.Songs.Count) % playlist.Songs.Count;
                }

                playlistIndex = next;
            }

            PlayInternal(playlist.Songs[playlistIndex], replacement: false);
            return;
        }

        // No playlist: step through the whole library in number order.
        var all = songs.All;
        if (all.Count == 0) return;
        var audible = AudibleSongId;
        var i = 0;
        for (var k = 0; k < all.Count; k++)
        {
            if (all[k].Id == audible) { i = k; break; }
        }

        for (var tries = 0; tries < all.Count; tries++)
        {
            i = (i + direction + all.Count) % all.Count;
            if (all[i].FileExists) { Play(all[i].Id); return; }
        }
    }

    public void PlayRandom(PlaylistData? from)
    {
        var pool = from != null ? from.Songs : songs.All.Where(s => s.FileExists).Select(s => s.Id).ToList();
        if (pool.Count == 0) return;
        PlayInternal(pool[random.Next(pool.Count)], replacement: false);
    }

    public void StartDeepDungeon(PlaylistData? from)
    {
        playlist = null;
        ddActive = true;
        ddPlaylist = from;
        PlayRandom(from);
    }

    public void StopDeepDungeon() => Stop();
}
