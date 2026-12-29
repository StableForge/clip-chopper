using ClipChopper.Editing.Playback;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

public sealed class AudioTrackLabelTests
{
    public AudioTrackLabelTests()
    {
    }

    [Fact]
    public async Task FallsBackWhenTheSecondStreamHasNoMetadata()
    {
        AudioTrackMetadata[] tracks = [new("Game", null, null)];

        var clip = new ClipOpenState();
        var names = await clip.LoadAudioTracksAsync(Task.FromResult(tracks), [1, 2]);
        Assert.True(names.TryApply());
        Assert.Equal("Audio Track 2", clip.AudioTracks[1].Name);
    }

    [Fact]
    public async Task KeepsNeutralNamesWhenOneStreamHasSeveralPrograms()
    {
        // MediaInfo lists both E-AC-3 programs of the first of two player streams.
        AudioTrackMetadata[] tracks = [new("Game", null, null), new("Game", null, null), new("Mic", null, null)];

        var clip = new ClipOpenState();
        var names = await clip.LoadAudioTracksAsync(Task.FromResult(tracks), [1, 2]);
        Assert.True(names.TryApply());
        Assert.Equal(["Audio Track 1", "Audio Track 2"], clip.AudioTracks.Select(track => track.Name));
    }

    [Fact]
    public async Task PreservesNamesTitlesAndLanguages()
    {
        const string name = "Game";
        const string title = "Commentary";
        AudioTrackMetadata[] tracks =
        [
            new(name, title, "English"),
            new(" ", $"SoundHandle / {title} ", null),
            new(null, null, "French"),
        ];

        var clip = new ClipOpenState();
        var names = await clip.LoadAudioTracksAsync(Task.FromResult(tracks), [1, 2, 3]);
        Assert.True(names.TryApply());
        Assert.Equal([name, title, "Audio Track 3 (French)"], clip.AudioTracks.Select(track => track.Name));
    }

    [Fact]
    public async Task UsesTheVisibleTrackNumberAfterASkippedStream()
    {
        AudioTrackMetadata[] tracks = [new("Skipped", null, null), new(null, null, null)];

        var clip = new ClipOpenState();
        var names = await clip.LoadAudioTracksAsync(Task.FromResult(tracks), [null, 2]);
        Assert.True(names.TryApply());
        Assert.Equal("Audio Track 1", Assert.Single(clip.AudioTracks).Name);
    }
}
