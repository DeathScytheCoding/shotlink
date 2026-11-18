using Shotlink.Core.VideoPreview;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Transport enable/disable matrix for the UI-agnostic transport enable logic (<see cref="TransportEnableState"/>).
/// These tests pin the required enable flags across every playback situation, including the Mute control:
///
///   - No media loaded:         Play / Pause / Stop / Mute all disabled.
///   - Loaded at start (not playing, position 0): Play + Mute enabled; Pause + Stop disabled.
///   - Playing:                 Pause + Stop + Mute enabled; Play disabled.
///   - Paused (position > 0):   Play + Stop + Mute enabled; Pause disabled.
///
/// The logic lives in <see cref="TransportEnableState"/> (Core, UI-agnostic) so it can be tested on the plain
/// net10.0 test surface without a native LibVLC/Avalonia host.
/// </summary>
public class VideoPlayerViewModelEnableTests
{
    [Fact]
    public void NoMediaLoaded_NoControlsEnabled()
    {
        var state = new TransportEnableState(hasMedia: false, isPlaying: false, isStopped: true, position: 0f);

        Assert.False(state.CanPlay);
        Assert.False(state.CanPause);
        Assert.False(state.CanStop);
        Assert.False(state.CanMute);
    }

    [Fact]
    public void LoadedAtStart_PlayAndMuteEnabled_Only()
    {
        // Media loaded, not playing, at the very beginning — the user's "stopped" view.
        var state = new TransportEnableState(hasMedia: true, isPlaying: false, isStopped: false, position: 0f);

        Assert.True(state.CanPlay);
        Assert.False(state.CanPause);
        Assert.False(state.CanStop);
        Assert.True(state.CanMute);
    }

    [Fact]
    public void Playing_PauseStopMuteEnabled_PlayDisabled()
    {
        var state = new TransportEnableState(hasMedia: true, isPlaying: true, isStopped: false, position: 0.1f);

        Assert.False(state.CanPlay);
        Assert.True(state.CanPause);
        Assert.True(state.CanStop);
        Assert.True(state.CanMute);
    }

    [Fact]
    public void Paused_WithPosition_PlayStopMuteEnabled_PauseDisabled()
    {
        var state = new TransportEnableState(hasMedia: true, isPlaying: false, isStopped: false, position: 0.42f);

        Assert.True(state.CanPlay);
        Assert.False(state.CanPause);
        Assert.True(state.CanStop);
        Assert.True(state.CanMute);
    }

    [Fact]
    public void PlayBegins_DisablesPlay_EnablesPauseStop()
    {
        // Start stopped at position 0: Play + Mute enabled, Pause / Stop disabled.
        var state = new TransportEnableState(hasMedia: true, isPlaying: false, isStopped: true, position: 0f);

        Assert.True(state.CanPlay);
        Assert.False(state.CanPause);
        Assert.False(state.CanStop);
        Assert.True(state.CanMute);

        state.SetPlaying(true);

        Assert.False(state.CanPlay);
        Assert.True(state.CanPause);
        Assert.True(state.CanStop);
        Assert.True(state.CanMute);
        Assert.False(state.IsStopped);
    }

    [Fact]
    public void PauseAfterPlaying_DisablesPause_EnablesPlayStop()
    {
        var state = new TransportEnableState(hasMedia: true, isPlaying: true, isStopped: false, position: 0.3f);

        Assert.False(state.CanPlay);
        Assert.True(state.CanPause);
        Assert.True(state.CanStop);

        state.SetPlaying(false); // paused

        Assert.True(state.CanPlay);
        Assert.False(state.CanPause);
        Assert.True(state.CanStop);
    }

    [Fact]
    public void EndReached_DisablesPlay_PauseStop_AndMuteStillAvailable()
    {
        var state = new TransportEnableState(hasMedia: true, isPlaying: true, isStopped: false, position: 0.9f);
        state.SetStopped(true); // end-of-media halts playback and resets position to 0

        Assert.True(state.CanPlay);   // resume
        Assert.False(state.CanPause);
        Assert.False(state.CanStop);
        Assert.True(state.CanMute);   // Mute stays enabled once media is loaded
    }

    [Fact]
    public void PositionChange_ReevaluatesStop()
    {
        var state = new TransportEnableState(hasMedia: true, isPlaying: false, isStopped: false, position: 0f);
        Assert.False(state.CanStop);

        state.SetPosition(0.3f);
        Assert.True(state.CanStop);
    }

    [Fact]
    public void Stopped_ByTransport_PlayEnabled_OnlyPlayAndMute()
    {
        // Mirrors the coordinator's Stop(): a playing clip is halted and the scrubber reset to 0.
        // The STOPPED state must behave like "loaded at start": Play + Mute enabled, Pause + Stop
        // disabled, so the user can resume after stopping.
        var state = new TransportEnableState(hasMedia: true, isPlaying: true, isStopped: false, position: 0.5f);
        state.SetStopped(true);

        Assert.True(state.CanPlay);   // the only transport control that must work after Stop
        Assert.False(state.CanPause);
        Assert.False(state.CanStop);
        Assert.True(state.CanMute);
        Assert.False(state.IsPlaying);
        Assert.True(state.IsStopped);
    }

    [Fact]
    public void Stopped_Directly_PlayEnabled_OnlyPlayAndMute()
    {
        // Constructing a stopped state directly (media loaded, not playing, position 0).
        var state = new TransportEnableState(hasMedia: true, isPlaying: false, isStopped: true, position: 0f);

        Assert.True(state.CanPlay);
        Assert.False(state.CanPause);
        Assert.False(state.CanStop);
        Assert.True(state.CanMute);
    }
}
