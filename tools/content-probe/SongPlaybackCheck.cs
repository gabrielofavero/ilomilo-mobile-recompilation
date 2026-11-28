using System.Diagnostics;
using Microsoft.Xna.Framework.Media;
using GameMedia = Microsoft.Xna.Framework.Media.MediaPlayer;

namespace Port.Content;

internal sealed class SongPlaybackCheck
{
    private enum Phase { Seek, Pause, Resume, SeekToEnd, Loop }

    private readonly double loopStart;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Phase phase;
    private double seekPosition;
    private double pausedPosition;
    private double resumedPosition;
    private double endPosition;

    public SongPlaybackCheck(Song song)
    {
        loopStart = Math.Floor(song.Duration.TotalSeconds) - 1;
        if (loopStart < 2)
            throw new InvalidDataException("Song duration is too short for the seek and loop probe.");
        GameMedia.IsRepeating = true;
        GameMedia.Play(song, TimeSpan.FromSeconds(1));
        Song = song;
    }

    private Song Song { get; }

    public object? CheckFrame()
    {
        var position = GameMedia.PlayPosition.TotalSeconds;
        if (phase == Phase.Seek && position >= 1.12 && position < 2.5)
        {
            seekPosition = position;
            GameMedia.Pause();
            pausedPosition = GameMedia.PlayPosition.TotalSeconds;
            Advance(Phase.Pause);
        }
        else if (phase == Phase.Pause && clock.Elapsed.TotalSeconds >= 0.25)
        {
            if (GameMedia.State != MediaState.Paused || Math.Abs(position - pausedPosition) > 0.12)
                throw new InvalidDataException("The song clock did not hold while paused.");
            GameMedia.Resume();
            Advance(Phase.Resume);
        }
        else if (phase == Phase.Resume && GameMedia.State == MediaState.Playing && position > pausedPosition + 0.12)
        {
            resumedPosition = position;
            // A fresh Play call also exercises MonoGame's seek near the end of the stream.
            GameMedia.Play(Song, TimeSpan.FromSeconds(loopStart));
            Advance(Phase.SeekToEnd);
        }
        else if (phase == Phase.SeekToEnd && position >= loopStart - 0.2)
        {
            endPosition = position;
            Advance(Phase.Loop);
        }
        else if (phase == Phase.Loop && GameMedia.State == MediaState.Playing && position is > 0.05 and < 2)
        {
            return new
            {
                SeekSeconds = seekPosition, PausedSeconds = pausedPosition, ResumedSeconds = resumedPosition,
                EndSeekSeconds = endPosition, LoopedToSeconds = position
            };
        }

        if (clock.Elapsed.TotalSeconds > 5)
            throw new InvalidDataException($"Song playback stalled during {phase} at {position:F3}s ({GameMedia.State}).");
        return null;
    }

    private void Advance(Phase next)
    {
        phase = next;
        clock.Restart();
    }
}
