using ClipChopper.Configuration;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.FFmpeg;

public sealed class FFmpegScriptTests : IDisposable
{
    private readonly FFmpegScriptFolder _folder = new();

    public FFmpegScriptTests()
    {
    }

    [Fact]
    public void FirstRunAndUpdateReplaceTheBuildAndKeepOtherFiles()
    {
        _folder.Pin("1.0", "avcodec-1.dll", "avutil-1.dll", "ffmpeg.exe", "ffplay.exe", "ffprobe.exe", "readme.txt");
        AssertSuccess(_folder.Run());
        Assert.Equal(["avcodec-1.dll", "avutil-1.dll", AppConstants.FFmpegMarkerName, "ffmpeg.exe", "ffprobe.exe"], _folder.Files);
        File.WriteAllText(Path.Combine(_folder.Destination, "notes.txt"), "Keep this file");

        _folder.Pin("2.0", "avcodec-2.dll", "ffmpeg.exe", "ffprobe.exe");
        AssertSuccess(_folder.Run());

        Assert.Equal(["avcodec-2.dll", AppConstants.FFmpegMarkerName, "ffmpeg.exe", "ffprobe.exe", "notes.txt"], _folder.Files);
        Assert.Equal("2.0", File.ReadAllText(Path.Combine(_folder.Destination, "ffmpeg.exe")));
        Assert.Equal("2.0", File.ReadAllText(_folder.MarkerPath).Trim());
    }

    [Theory]
    [InlineData(false, "my-tool.exe")]
    [InlineData(false, "ffmpeg.exe")]
    [InlineData(true, "my-tool.exe")]
    [InlineData(true, "ffplay.exe")]
    [InlineData(true, "other.dll")]
    [InlineData(true, "plugin-1.dll")]
    public void StopsBeforeItDeletesAProgramThatItDidNotInstall(bool installed, string program)
    {
        if (installed)
        {
            _folder.Pin("1.0", "avcodec-1.dll", "ffmpeg.exe", "ffprobe.exe");
            AssertSuccess(_folder.Run());
        }

        Directory.CreateDirectory(_folder.Destination);
        File.WriteAllText(Path.Combine(_folder.Destination, program), "Keep this file");
        var files = _folder.Files.ToArray();
        _folder.Pin("2.0", "avcodec-2.dll", "ffmpeg.exe", "ffprobe.exe");

        var result = _folder.Run();

        Assert.Equal(files, _folder.Files);
        Assert.Equal("Keep this file", File.ReadAllText(Path.Combine(_folder.Destination, program)));
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(program, result.Error);
    }

    [Fact]
    public void CurrentBuildSkipsDownloadAndForceStillProtectsOtherPrograms()
    {
        _folder.Pin("1.0", "avcodec-1.dll", "ffmpeg.exe", "ffprobe.exe");
        AssertSuccess(_folder.Run());
        var tool = Path.Combine(_folder.Destination, "tool.exe");
        File.WriteAllText(tool, "Keep this file");

        var current = _folder.Run();
        AssertSuccess(current);
        Assert.DoesNotContain("Downloading", current.Output);

        var forced = _folder.Run(force: true);
        Assert.NotEqual(0, forced.ExitCode);
        Assert.Contains("tool.exe", forced.Error);
        Assert.DoesNotContain("Downloading", forced.Output);
        Assert.Equal("Keep this file", File.ReadAllText(tool));
        Assert.Equal("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
    }

    [Fact]
    public void RetriesAfterALockedLibraryStopsAForcedDownload()
    {
        _folder.Pin("1.0", "avutil-1.dll", "ffmpeg.exe", "ffprobe.exe");
        AssertSuccess(_folder.Run());
        var library = Path.Combine(_folder.Destination, "avutil-1.dll");
        using (File.OpenRead(library))
        {
            var result = _folder.Run(force: true);
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("avutil-1.dll", result.Error);
            Assert.NotEqual("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
        }

        AssertSuccess(_folder.Run());
        Assert.Equal("1.0", File.ReadAllText(library));
        Assert.Equal("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
    }

    [Fact]
    public void NamesALibraryThatTheNextUpdateCannotReplace()
    {
        _folder.Pin("1.0", "avcodec-1.dll", "ffmpeg.exe", "ffprobe.exe");
        AssertSuccess(_folder.Run());
        var files = _folder.Files.ToArray();
        _folder.Pin("2.0", "avcodec-2.dll", "ffmpeg.exe", "ffprobe.exe", "newlibrary-1.dll");

        var result = _folder.Run();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("newlibrary-1.dll", result.Error);
        Assert.Equal(files, _folder.Files);
        Assert.Equal("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
    }

    [Fact]
    public void NextRunRepairsAnInterruptedOne()
    {
        _folder.Pin("1.0", "avcodec-1.dll", "ffmpeg.exe", "ffprobe.exe");
        var blocked = Directory.CreateDirectory(Path.Combine(_folder.Destination, "ffprobe.exe"));
        Assert.NotEqual(0, _folder.Run().ExitCode);
        Assert.Contains("ffmpeg.exe", _folder.Files);
        Assert.NotEqual("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
        blocked.Delete();

        AssertSuccess(_folder.Run());

        Assert.Equal(["avcodec-1.dll", AppConstants.FFmpegMarkerName, "ffmpeg.exe", "ffprobe.exe"], _folder.Files);
        Assert.Equal("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
    }

    [Fact]
    public void ReplacesABuildWhoseMarkerIsEmpty()
    {
        _folder.Pin("1.0", "avcodec-1.dll", "ffmpeg.exe", "ffprobe.exe");
        AssertSuccess(_folder.Run());
        File.WriteAllText(_folder.MarkerPath, string.Empty);

        AssertSuccess(_folder.Run());

        Assert.Equal("1.0", File.ReadAllText(_folder.MarkerPath).Trim());
    }

    private static void AssertSuccess(MediaToolResult result) => Assert.True(result.ExitCode == 0, result.Error);

    public void Dispose()
    {
        _folder.Dispose();
    }
}
