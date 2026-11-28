using AVFoundation;
using Foundation;
using Microsoft.Xna.Framework.Media;
using Port.Host;
using UIKit;
using GameMediaPlayer = Microsoft.Xna.Framework.Media.MediaPlayer;

namespace Port.IosGame;

internal sealed class IosMusic : IDisposable
{
    private readonly OriginalGameSession session;
    private readonly NSObject observer;
    private Song? pausedSong;
    private float volume;
    private bool active;
    private bool interrupted;
    private bool suspended = true;
    private bool disposed;

    public IosMusic(OriginalGameSession session)
    {
        this.session = session;
        session.SetMusicSuspended(true);
        observer = AVAudioSession.Notifications.ObserveInterruption((_, args) =>
        {
            var began = args.InterruptionType == AVAudioSessionInterruptionType.Began;
            var canResume = !began && (args.Option & AVAudioSessionInterruptionOptions.ShouldResume) != 0;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (disposed)
                    return;
                interrupted = began;
                session.Record(began ? "Audio interruption began." : $"Audio interruption ended, resume={canResume}.");
                if (!began && !canResume)
                    pausedSong = null;
                Apply();
            });
        });
    }

    public void SetActive(bool value)
    {
        active = value;
        Apply();
    }

    private void Apply()
    {
        var shouldSuspend = !active || interrupted;
        if (suspended == shouldSuspend)
            return;
        suspended = shouldSuspend;
        if (suspended)
        {
            session.SetMusicSuspended(true);
            if (GameMediaPlayer.State == MediaState.Playing)
            {
                pausedSong = GameMediaPlayer.Queue.ActiveSong;
                volume = GameMediaPlayer.Volume;
                GameMediaPlayer.Pause();
            }
        }
        else
        {
            if (pausedSong is not null && ReferenceEquals(pausedSong, GameMediaPlayer.Queue.ActiveSong) &&
                GameMediaPlayer.State == MediaState.Paused)
            {
                GameMediaPlayer.Volume = volume;
                GameMediaPlayer.Resume();
                session.Record("Resumed the interrupted song.");
            }
            pausedSong = null;
            session.SetMusicSuspended(false);
        }
    }

    public void Dispose()
    {
        disposed = true;
        NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        observer.Dispose();
    }
}
