using ClipChopper.Editing.Playback;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

public sealed class SeekPositionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(16000)]
    public async Task ATimeoutRejectsTheReportedTimeUntilThePictureArrives(int milliseconds)
    {
        // Arrange. Replay reports zero before the first picture arrives.
        var target = TimeSpan.FromMilliseconds(milliseconds).Ticks;
        var duration = TimeSpan.FromSeconds(20).Ticks;
        var picture = new TaskCompletionSource<SeekOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var position = new SeekPosition(target, picture.Task);

        // Act.
        await Assert.ThrowsAsync<TimeoutException>(() => position.WaitAsync(TimeSpan.Zero));
        await position.WaitAsync(TimeSpan.Zero);

        // Assert. A second click must neither wait again nor use the unconfirmed time.
        Assert.Null(position.MarkTime(target, duration));
        picture.SetResult(SeekOutcome.Picture);
        await position.WaitAsync(TimeSpan.Zero);
        Assert.Equal(target, position.MarkTime(target, duration));
    }

    [Fact]
    public async Task AFailedReplayCannotMarkZeroButAStepCanMarkTheNextPicture()
    {
        // Arrange.
        var position = new SeekPosition(0, Task.FromResult(SeekOutcome.Failed));
        var duration = TimeSpan.FromSeconds(20).Ticks;
        var next = TimeSpan.FromMilliseconds(40).Ticks;

        // Act.
        await position.WaitAsync(TimeSpan.Zero);

        // Assert.
        Assert.Null(position.MarkTime(0, duration));
        Assert.Equal(next, position.MarkTime(next, duration));
    }
}
