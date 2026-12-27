using ClipChopper.Domain.Media;
using ClipChopper.Domain.Output;

namespace ClipChopper.Configuration.Binding;

internal sealed class SavingSettingsInput
{
    public string? OutputExtension { get; set; }
    public string? ShareExtension { get; set; }
    public string? OutputFolder { get; set; }
    public string? SaveHistoryEnabled { get; set; }
    public string? SaveHistoryRetryCount { get; set; }
    public string? SaveHistoryRetryDelayMs { get; set; }

    public SavingSettings Bind(HistoryRetryPolicy? defaults) => new()
    {
        OutputExtension = VideoExtension.FromSuffix(OutputExtension),
        ShareExtension = VideoExtension.FromSuffix(ShareExtension) ?? VideoExtension.Mp4,
        OutputFolder = SaveFolder.FromSetting(OutputFolder),
        SaveHistoryEnabled = bool.TryParse(SaveHistoryEnabled, out var enabled) && enabled,
        HistoryRetry = new HistoryRetryPolicy(SaveHistoryRetryCount, SaveHistoryRetryDelayMs, defaults),
    };
}
