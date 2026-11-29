using Android.Media;
using Microsoft.Xna.Framework.Media;
using Port.Host;
using MediaPlayer = Microsoft.Xna.Framework.Media.MediaPlayer;

namespace Port.AndroidPlayer;

internal sealed class AndroidMusic : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
{
    private readonly OriginalGameSession session;
    private readonly AudioManager audio;
    private readonly AudioFocusRequestClass? request;
    private Song? pausedSong;
    private bool active;
    private bool hasFocus;
    private bool suspended = true;

    public AndroidMusic(MainActivity activity, OriginalGameSession session)
    {
        this.session = session;
        audio = (AudioManager)activity.GetSystemService(Android.Content.Context.AudioService)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var attributes = new AudioAttributes.Builder()!
                .SetUsage(AudioUsageKind.Game)!
                .SetContentType(AudioContentType.Music)!
                .Build()!;
            request = new AudioFocusRequestClass.Builder(AudioFocus.Gain)!
                .SetAudioAttributes(attributes)!
                .SetOnAudioFocusChangeListener(this)!
                .SetAcceptsDelayedFocusGain(true)!
                .SetWillPauseWhenDucked(true)!
                .Build();
        }
        session.SetMusicSuspended(true);
        MediaPlayer.MediaStateChanged += OnMediaStateChanged;
    }

    public void SetActive(bool value)
    {
        if (active == value)
            return;
        active = value;
        if (active)
            hasFocus = RequestFocus() == AudioFocusRequest.Granted;
        else
        {
            hasFocus = false;
            AbandonFocus();
        }
        Apply();
    }

    public void OnAudioFocusChange(AudioFocus change)
    {
        if (!active)
            return;
        hasFocus = change == AudioFocus.Gain;
        session.Record($"Android audio focus {change}.");
        Apply();
    }

    private void Apply()
    {
        var shouldSuspend = !active || !hasFocus;
        if (shouldSuspend == suspended)
            return;
        suspended = shouldSuspend;
        if (suspended)
        {
            session.SetMusicSuspended(true);
            PauseSong();
            return;
        }

        if (pausedSong is not null && ReferenceEquals(pausedSong, MediaPlayer.Queue.ActiveSong) &&
            MediaPlayer.State == MediaState.Paused)
        {
            MediaPlayer.Resume();
            session.Record("Resumed the interrupted song.");
        }
        pausedSong = null;
        session.SetMusicSuspended(false);
    }

    private void OnMediaStateChanged(object? sender, EventArgs args)
    {
        if (suspended)
            PauseSong();
    }

    private void PauseSong()
    {
        if (MediaPlayer.State != MediaState.Playing)
            return;
        pausedSong = MediaPlayer.Queue.ActiveSong;
        MediaPlayer.Pause();
    }

#pragma warning disable CA1422, CS0618 // API 24–25 use the legacy audio-focus calls.
    private AudioFocusRequest RequestFocus() =>
        OperatingSystem.IsAndroidVersionAtLeast(26) && request is not null
            ? audio.RequestAudioFocus(request)
            : audio.RequestAudioFocus(this, Android.Media.Stream.Music, AudioFocus.Gain);

    private void AbandonFocus()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && request is not null)
            audio.AbandonAudioFocusRequest(request);
        else
            audio.AbandonAudioFocus(this);
    }
#pragma warning restore CA1422, CS0618

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            MediaPlayer.MediaStateChanged -= OnMediaStateChanged;
            SetActive(false);
            request?.Dispose();
        }
        base.Dispose(disposing);
    }
}
