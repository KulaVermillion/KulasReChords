using System;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace KulasReChords.Game;

/// <summary>
/// Reads which song the game is playing and plays our own song on top of it.
/// The game's music system is reached through FFXIVClientStructs, the game library that ships
/// with Dalamud and is updated by the Dalamud team after each game patch, so this file holds no
/// memory signatures of its own.
/// </summary>
public sealed unsafe class BgmController : IDisposable
{
    // The game keeps a short list of music "scenes" in priority order; the first one with a song wins.
    // Byte 4 of a scene holds its flags. Setting it to this value makes the scene pick up where it left off.
    private const int SceneFlagsOffset = 4;
    private const byte ResumeFlag = 2;
    // The scene's timer switch and timer value (unnamed fields at these positions in FFXIVClientStructs).
    private const int TimerEnabledOffset = 0x12;
    private const int TimerOffset = 0x14;
    private const ushort SilentSong = 9999;

    public int OldSongId { get; private set; }
    public int CurrentSongId { get; private set; }
    public int SecondSongId { get; private set; }
    public int OldSecondSongId { get; private set; }
    public int PlayingSongId { get; private set; }
    public int PlayingScene { get; private set; }

    public delegate void SongChangedHandler(int oldSong, int currentSong, int oldSecondSong, int secondSong);
    public event SongChangedHandler? OnSongChanged;

    /// <summary>Says whether the game has a music file for a song id.</summary>
    public Func<int, bool>? SongExists;

    public BgmController()
    {
        if (BGMSystem.Instance() == null) throw new InvalidOperationException("The game's music system is not available.");
    }

    public void Dispose()
    {
    }

    private static bool TryGetScenes(out BGMSystem.Scene* scenes, out int count)
    {
        scenes = null;
        count = 0;
        var system = BGMSystem.Instance();
        if (system == null) return false;
        scenes = system->Scenes.First;
        count = (int)system->Scenes.LongCount;
        return scenes != null && count > 0;
    }

    public void Update()
    {
        ushort currentSong = 0;
        ushort secondSong = 0;

        if (TryGetScenes(out var scenes, out var count))
        {
            for (var i = 0; i < count; i++)
            {
                if (PlayingSongId != 0 && i == PlayingScene)
                {
                    // The game overwrote our song: put it back.
                    if (scenes[i].PlayingBgmId != PlayingSongId) SetSong((ushort)PlayingSongId, PlayingScene);
                    continue;
                }

                if (scenes[i].BgmId == 0) continue;
                var playing = scenes[i].PlayingBgmId;
                if (playing == 0 || playing == SilentSong) continue;

                if (currentSong == 0)
                {
                    currentSong = playing;
                }
                else
                {
                    secondSong = playing;
                    break;
                }
            }
        }

        var oldSong = 0;
        var newSong = 0;
        var oldSecond = 0;
        var newSecond = 0;
        var changed = false;

        if (CurrentSongId != currentSong)
        {
            OldSongId = CurrentSongId;
            CurrentSongId = currentSong;
            oldSong = OldSongId;
            newSong = CurrentSongId;
            changed = true;
        }

        if (SecondSongId != secondSong)
        {
            OldSecondSongId = SecondSongId;
            SecondSongId = secondSong;
            oldSecond = OldSecondSongId;
            newSecond = SecondSongId;
            changed = true;
        }

        if (changed) OnSongChanged?.Invoke(oldSong, newSong, oldSecond, newSecond);
    }

    /// <summary>Plays a song on the given scene (0 is the highest priority). Song 0 hands the scene back to the game.</summary>
    public void SetSong(ushort songId, int priority = 0)
    {
        if (!TryGetScenes(out var scenes, out var count)) return;
        if (priority < 0 || priority >= count) return;
        if (songId != 0 && SongExists != null && !SongExists(songId)) return;

        var scene = &scenes[priority];
        scene->BgmId = songId;
        scene->PlayingBgmId = songId;
        scene->PreviousBgmId = songId;

        if (songId == 0 && priority == 0) *((byte*)scene + SceneFlagsOffset) = ResumeFlag;

        // The scene's own timer: off, so the game does not swap our song out part-way through.
        *((byte*)scene + TimerEnabledOffset) = 0;
        *(float*)((byte*)scene + TimerOffset) = 0;

        PlayingSongId = songId;
        PlayingScene = priority;
    }
}
