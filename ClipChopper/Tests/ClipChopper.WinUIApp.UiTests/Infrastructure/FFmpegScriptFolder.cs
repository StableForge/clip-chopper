using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using ClipChopper.Configuration;
using ClipChopper.WinUIApp.UiTests.Driver;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

/// <summary>
/// Runs a copy of the FFmpeg download script against a local archive.
/// </summary>
internal sealed class FFmpegScriptFolder : IDisposable
{
    private const string ScriptName = "Get-FFmpeg.ps1";
    private const string BuildPattern = "ffmpeg-{0}-test";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory(AppConstants.ProductName + "-Script-");

    public FFmpegScriptFolder()
    {
        var source = Path.Combine(TestPaths.TestProjectDir, "..", "..", "Scripts", ScriptName);
        _root.CreateSubdirectory("Scripts");
        File.Copy(source, ScriptPath);
        File.WriteAllText(LauncherPath, """
            param($Archive, $Script, $Destination, [switch] $Force)
            $ErrorActionPreference = 'Stop'
            function Invoke-WebRequest($Uri, $OutFile, [switch] $UseBasicParsing) { Copy-Item -LiteralPath $Archive -Destination $OutFile }
            & $Script -Destination $Destination -Force:$Force
            """);
    }

    private string ScriptPath => Path.Combine(_root.FullName, "Scripts", ScriptName);
    private string LauncherPath => Path.Combine(_root.FullName, "Launch.ps1");
    private string ArchivePath => Path.Combine(_root.FullName, "release.zip");

    public string Destination => Path.Combine(_root.FullName, "FFmpeg");
    public string MarkerPath => Path.Combine(Destination, AppConstants.FFmpegMarkerName);
    public IEnumerable<string> Files => Directory.EnumerateFiles(Destination).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal);

    /// <summary>
    /// Pins a release whose files contain the version as text.
    /// </summary>
    public void Pin(string version, params string[] files)
    {
        File.Delete(ArchivePath);
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Create))
        {
            foreach (var file in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{string.Format(BuildPattern, version)}/bin/{file}").Open());
                writer.Write(version);
            }
        }

        File.WriteAllText(Path.Combine(_root.FullName, "Directory.Build.props"), $"""
            <Project>
              <PropertyGroup>
                <FFmpegRepository>example/ffmpeg</FFmpegRepository>
                <FFmpegBuildPattern>{BuildPattern}</FFmpegBuildPattern>
                <FFmpegVersion>{version}</FFmpegVersion>
                <FFmpegSha256>{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ArchivePath)))}</FFmpegSha256>
                <FFmpegMarkerName>{AppConstants.FFmpegMarkerName}</FFmpegMarkerName>
              </PropertyGroup>
            </Project>
            """);
    }

    public MediaToolResult Run(bool force = false)
    {
        // The project build starts the script with Windows PowerShell too.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"));
        string[] arguments =
        [
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", LauncherPath,
            "-Archive", ArchivePath, "-Script", ScriptPath, "-Destination", Destination,
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (force)
        {
            start.ArgumentList.Add("-Force");
        }

        return MediaTool.Run(start, ScriptName, Timeout);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root.FullName))
        {
            _root.Delete(recursive: true);
        }
    }
}
