using ClipChopper.Domain;
using ClipChopper.Domain.Media;
using ClipChopper.Domain.Selection;
using ClipChopper.Editing;
using ClipChopper.Editing.Encoding;
using ClipChopper.Editing.Geometry;
using ClipChopper.Editing.Playback;
using ClipChopper.Editing.Publication;
using ClipChopper.Configuration;
using ClipChopper.Logging;
using ClipChopper.WinUIApp.AdvancedSave;
using ClipChopper.WinUIApp.Export;
using ClipChopper.WinUIApp.Interop;
using ClipChopper.WinUIApp.Settings;
using ClipChopper.WinUIApp.Startup;
using ClipChopper.WinUIApp.Updates;
using ClipChopper.WinUIApp.Windowing;
using FlyleafLib;
using FlyleafLib.MediaPlayer;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Storage;
using Windows.Graphics;
using WinRT.Interop;
using Microsoft.Windows.Storage.Pickers;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Drawing;
using Windows.ApplicationModel.DataTransfer;
using System.IO;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using System.Threading.Tasks;
using System.Threading;
using CommunityToolkit.WinUI.Controls;
using Size = Windows.Foundation.Size;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace ClipChopper.WinUIApp.Editor;

/// <summary>
/// An empty window that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class MainWindow : Window, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly AdvancedSavePreferences _preferences;
    private readonly EncoderCheck _encoders;
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private readonly SettingsFile _settingsFile;
    private AdvancedSaveWindow? _advancedSaveWindow;
    private SettingsWindow? _settingsWindow;
    private ClipExport? _previewExport;
    private ExportSession? _activeExport;
    private bool _closePending;
    private WindowSettings? _placement;
    private volatile bool _closing;
    private bool CanUpdateSaveControls => !_closing && Content.XamlRoot != null;

    public Player Player { get; set; }
    private bool CanControlPlayer => !_closing && _clip.Range != null && Player.CanPlay;
    private bool CanUseFrame => CanControlPlayer && Player.Video.IsOpened;

    public long SeekPosition
    {
        get => Player.CurTime;
        set => Seek(() => Player.CurTime = value, value);
    }

    private readonly PlayerCommands _commands;
    private Task<bool> _startMark = Task.FromResult(true);
    private Task<bool> _endMark = Task.FromResult(true);
    private string? _markNotice;
    private readonly WindowAppearance _appearance;
    private readonly UpdateSession _updates;
    SymbolIcon iconPlay = new SymbolIcon(Symbol.Play);
    SymbolIcon iconPause = new SymbolIcon(Symbol.Pause);
    private readonly ClipOpenState _clip = new();
    private CropSelection? _selectionRectangle;
    public ObservableCollection<AudioTrack> AudioTracks => _clip.AudioTracks;
    private FileInfo? SelectedFile => _clip.Source?.File;
    private FileInfo? _failedFile;
    private DirectoryInfo? _selectedFolder;
    private double savedWidth;

    private DirectoryInfo? SelectedFolder
    {
        get => _selectedFolder;
        set
        {
            _selectedFolder = value;
            if (_selectedFolder != null)
            {
                _settingsFile.TrySavePreviousPath(_selectedFolder.FullName);

                RefreshFolder();
            }
        }
    }

    private SortAttributeEnum _sortAttribute;

    private SortAttributeEnum SortAttribute
    {
        get { return _sortAttribute; }
        set
        {
            if (_sortAttribute == value) return;
            _sortAttribute = value;
            _settingsFile.TrySaveSortAttribute(value);

            RefreshFolder();
        }
    }

    public bool NameSortProperty
    {
        get { return SortAttribute == SortAttributeEnum.Name; }
        set
        {
            if (value) SortAttribute = SortAttributeEnum.Name;
        }
    }

    public bool DateSortProperty
    {
        get { return SortAttribute == SortAttributeEnum.Date; }
        set
        {
            if (value) SortAttribute = SortAttributeEnum.Date;
        }
    }

    public bool SizeSortProperty
    {
        get { return SortAttribute == SortAttributeEnum.Size; }
        set
        {
            if (value) SortAttribute = SortAttributeEnum.Size;
        }
    }

    private SortKindEnum _sortKind;

    private SortKindEnum SortKind
    {
        get { return _sortKind; }
        set
        {
            if (_sortKind == value) return;
            _sortKind = value;
            _settingsFile.TrySaveSortKind(value);

            RefreshFolder();
        }
    }

    public bool AscendingSortProperty
    {
        get { return SortKind == SortKindEnum.Ascending; }
        set
        {
            if (value) SortKind = SortKindEnum.Ascending;
        }
    }

    public bool DescendingSortProperty
    {
        get { return SortKind == SortKindEnum.Descending; }
        set
        {
            if (value) SortKind = SortKindEnum.Descending;
        }
    }

    private readonly EditorSession _editor;

    private readonly StartupSession _startup;

    internal MainWindow(StartupSession startup, SettingsFile settingsFile, AppSettings appSettings, string ffmpegFolder, UpdateSession updates)
    {
        var user = appSettings.UserSettings;
        _startup = startup;
        _settingsFile = settingsFile;
        _updates = updates;
        _editor = new EditorSession(user.Editor, settingsFile);
        _preferences = new AdvancedSavePreferences(appSettings, settingsFile);
        _sortAttribute = user.Files.SortBy;
        _sortKind = user.Files.Order;

        Config config = new Config();
        config.Playback.AutoPlay = false;
        config.Playback.UICurTime = UIRefreshType.PerUIRefreshInterval;
        config.Video.AllowProfileMismatch = true;
        Player = new Player(config);
        _commands = new PlayerCommands(Player, ShowPlayerError);
        Player.Audio.Volume = startup.Playback.StartupVolume(_editor.Settings.StartupVolume);
        Player.PropertyChanged += Player_PropertyChanged;
        Player.OpenCompleted += Player_OpenCompleted;


        this.InitializeComponent();
        FilesColumn.Width = new GridLength(user.Editor.FilesPaneWidth);
        RootGrid.SizeChanged += (_, args) =>
        {
            var available = Math.Max(0, args.NewSize.Width - GridSplitter.MinWidth);
            FilesColumn.MaxWidth = available - Math.Min(available / 2, EditorDefaults.MinimumWindowWidth);
        };
        // A window on the hidden desktop can open a clip without an activation event.
        Bindings.Initialize();
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                FolderCommands.IsOpen = false;
                _editor.Deactivate();
                UpdateSeeking();
            }
        };
        CropButton.Checked += (_, _) => _advancedSaveWindow?.ShowCrop(ReadCrop());
        CropButton.Unchecked += (_, _) => _advancedSaveWindow?.ShowCrop(null);
        DefaultTitleBar.Title = AppConstants.ProductName;
        startup.Playback.ConfigureVolume(Player, VolumeSlider);

        this.ExtendsContentIntoTitleBar = true;
        this.SetTitleBar(DefaultTitleBar);
        WindowAppearance.ConfigureTitleBar(this, DefaultTitleBar);
        _appearance = new WindowAppearance(settingsFile, user.Appearance, startup.Theme);
        _appearance.Attach(this);
        VideoSurface.Loaded += (_, _) => UpdateVideoBackground();
        VideoSurface.ActualThemeChanged += (_, _) => UpdateVideoBackground();
        RestoreWindow(appSettings.WindowSettings);
        _encoders = new EncoderCheck(ffmpegFolder, startup.EncoderCandidates);
        _updates.Changed += ShowUpdateNotice;
        Closed += (_, _) =>
        {
            _closing = true;
            // A final activation can restart the generated bindings after StartClosing.
            Bindings.StopTracking();
            _commands.Stop();
            Player.OpenCompleted -= Player_OpenCompleted;
            Player.PropertyChanged -= Player_PropertyChanged;
            _updates.Changed -= ShowUpdateNotice;
            _updates.Dispose();
            _activeExport?.Detach();
            _encoders.Dispose();
            _settingsWindow?.Close();
            _advancedSaveWindow?.Close();
        };

        AudioTracks.CollectionChanged += (_, _) => UpdateAudioTrackWidth();

        RootGrid.DataContext = this;

        KeyboardAccelerator ka1 = new KeyboardAccelerator();
        ka1.Key = (VirtualKey)EditorDefaults.PreviousFrameKey;
        SeekFrameBackwardButton.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        SeekFrameBackwardButton.KeyboardAccelerators.Add(ka1);

        KeyboardAccelerator ka2 = new KeyboardAccelerator();
        ka2.Key = (VirtualKey)EditorDefaults.NextFrameKey;
        SeekFrameForwardButton.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        SeekFrameForwardButton.KeyboardAccelerators.Add(ka2);

        if (Directory.Exists(user.Files.PreviousPath))
        {
            _selectedFolder = new DirectoryInfo(user.Files.PreviousPath);
            RefreshFolder();
        }
    }

    private void UpdateAudioTrackWidth()
    {
        if (_closing)
        {
            return;
        }

        AudioTrackSelector.Width = Double.NaN;
        double maxWidth = 0;
        TextBlock textBlock = new();
        foreach (var track in AudioTracks)
        {
            textBlock.Text = track.Name;
            textBlock.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            if (textBlock.DesiredSize.Width > maxWidth)
            {
                maxWidth = textBlock.DesiredSize.Width;
            }
        }

        AudioTrackSelector.Width = maxWidth > 0 ? maxWidth + EditorDefaults.AudioTrackPadding : Double.NaN;
    }

    private void Player_OpenCompleted(object? sender, OpenCompletedArgs e)
    {
        if (_closing || e.IsSubtitles)
        {
            return;
        }

        if (e.Success)
        {
            App.Operations.Succeeded(Operation.FileOpen);
        }
        else if (Player.WasOpenCancelled(e))
        {
            App.Operations.Cancelled(Operation.FileOpen);
            return;
        }
        else
        {
            App.Operations.Failed(Operation.FileOpen, FailureReason.Player);
        }

        var version = _clip.Version;
        var queue = DispatcherQueue;
        queue.TryEnqueue(() =>
        {
            if (_closing || version != _clip.Version || SelectedFile is not { } source ||
                !source.FullName.Equals(e.Url, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!e.Success)
            {
                // Clear the selection for a second click, but remember the file for Refresh.
                SelectFile(null);
                _failedFile = source;
                DirectoryList.SelectedItem = null;
                return;
            }

            if (!Player.CanPlay)
            {
                return;
            }

            InitializeClip();
            // Flyleaf needs a seek to draw the first picture when playback starts paused.
            if (Player.Video.IsOpened)
            {
                _commands.Seek(() => Player.Seek(0), 0);
            }
            if (Player.Audio.Streams.Count > 0)
            {
                var indices = Player.Audio.Streams.Select(stream => stream.CodecID == Flyleaf.FFmpeg.AVCodecID.None ? (int?)null : stream.StreamIndex).ToArray();
                // Start the analyzer off the UI thread so its own awaits cannot capture the dispatcher.
                var read = Task.Run(() => AudioMetadataReader.ReadAsync(source.FullName));
                var loading = _clip.LoadAudioTracksAsync(read, indices);
                _ = loading.ContinueWith(QueueTrackNames, TaskScheduler.Default);
                if (AudioTrackSelector.SelectedIndex < 0 && AudioTracks.Count > 0)
                {
                    AudioTrackSelector.SelectedIndex = 0;
                }
            }
        });

        void QueueTrackNames(Task<AudioTrackNames> loading)
        {
            if (loading.Exception is { } failure)
            {
                App.Operations.Failed(Operation.AudioMetadata, failure.GetBaseException());
                return;
            }

            if (!_closing && loading.IsCompletedSuccessfully)
            {
                var names = loading.Result;
                queue.TryEnqueue(() => ApplyTrackNames(names));
            }
        }
    }

    private void ApplyTrackNames(AudioTrackNames names)
    {
        if (_closing || !names.TryApply())
        {
            return;
        }

        UpdateAudioTrackWidth();
    }

    private void InitializeClip()
    {
        _startup.Playback.UpdateVolumeStatus(Player, VolumeSlider);
        var fragment = _clip.StartRange(Player.Duration);
        UpdateFrameControls();
        fragment.PropertyChanged += Fragment_PropertyChanged;
        _advancedSaveWindow?.SetStreams(ReadStreams(), EncodingRange.FromSelection(fragment));
        UpdateFragmentRange();
        SetCropSelection(PlacePicture().FullFrame);

        UpdateSeeking();
    }

    private void Fragment_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_clip.Range is { } fragment)
        {
            _advancedSaveWindow?.SetRange(EncodingRange.FromSelection(fragment));
        }
        UpdateFragmentRange();
    }

    private void UpdateFragmentRange()
    {
        if (_clip.Range is not { } fragment || !Player.CanPlay)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closing || _clip.Range != fragment)
            {
                return;
            }

            var width = Math.Min(FragmentRangeBackground.ActualWidth,
                (fragment.Stop - fragment.Start) * FragmentRangeBackground.ActualWidth / fragment.Duration);
            var marginValue = Math.Min(FragmentRangeBackground.ActualWidth - width,
                fragment.Start * FragmentRangeBackground.ActualWidth / fragment.Duration);
            FragmentRange.Width = width;
            var margin = FragmentRange.Margin;
            margin.Left = marginValue;
            FragmentRange.Margin = margin;
            ExportStatus.ShowSelection(fragment);
            _startup.Playback.UpdateRangeStatus(SeekSlider, fragment);
        });
    }

    private void Player_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(Player.Status):
                PlayButton.Content = Player.Status == Status.Playing ? iconPause : iconPlay;
                break;
            case nameof(Player.CurTime):
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SeekPosition)));
                break;
            case nameof(Player.CanPlay):
                UpdateFrameControls();
                break;
        }
    }

    private void UpdateFrameControls()
    {
        var enabled = CanUseFrame;
        SeekFrameBackwardButton.IsEnabled = enabled;
        SeekFrameForwardButton.IsEnabled = enabled;
        TakeSnapshotButton.IsEnabled = enabled;
    }

    private async void ShowPlayerError(Exception error)
    {
        var slow = error is TimeoutException;
        var dialog = new ContentDialog
        {
            Title = slow ? "The player needs more time" : "Playback error",
            Content = slow
                ? "Your last action was skipped. Wait for this position to load and try again, or choose another position."
                : error.Message,
            CloseButtonText = "Close",
        };
        await ShowDialogAsync(dialog);
    }

    private void RestoreWindow(WindowSettings? saved)
    {
        var window = AppWindow;
        var display = saved == null
            ? DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary)
            : DisplayArea.GetFromRect(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height), DisplayAreaFallback.Primary);
        // WorkArea already includes the display offset, which can be negative.
        var work = display.WorkArea;

        var handle = WindowNative.GetWindowHandle(this);
        int dpi = GetDpiForWindow(handle);
        window.MoveAndResize(EditorWindowBounds.Fit(saved, work, dpi));
        // Moving to a different display can change the DPI and the size Windows assigns.
        int targetDpi = GetDpiForWindow(handle);
        if (targetDpi != dpi)
        {
            window.MoveAndResize(EditorWindowBounds.Fit(saved, work, targetDpi));
        }

        var presenter = (OverlappedPresenter)window.Presenter;
        var normalBounds = ReadNormalBounds();
        _placement = normalBounds;
        if (saved?.Maximized == true)
        {
            _placement = normalBounds with { Maximized = true };
            presenter.Maximize();
        }

        window.Changed += (_, _) => RememberPlacement();
        window.Closing += async (_, args) =>
        {
            if (_closing)
            {
                return;
            }
            if (_activeExport is not { } session)
            {
                RememberPlacement();
                StartClosing();
                return;
            }

            args.Cancel = true;
            if (presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore(false);
            }
            if (session.IsChoosing || _closePending)
            {
                return;
            }
            // The previous dialog can still be closing after Finish and close.
            _closePending = true;
            await _dialogGate.WaitAsync();
            _closePending = false;
            try
            {
                if (session == _activeExport && CanUpdateSaveControls)
                {
                    // The modal overlay alone still lets UI Automation invoke editor commands.
                    EditorSurface.IsEnabled = false;
                    await session.AskBeforeClosingAsync();
                }
            }
            finally
            {
                if (CanUpdateSaveControls)
                {
                    EditorSurface.IsEnabled = true;
                }
                _dialogGate.Release();
            }
        };

        WindowSettings ReadNormalBounds()
        {
            var position = window.Position;
            var size = window.Size;
            return new WindowSettings(position.X, position.Y,
                Math.Max(size.Width, EditorDefaults.MinimumWindowWidth),
                Math.Max(size.Height, EditorDefaults.MinimumWindowHeight),
                GetDpiForWindow(handle), false);
        }

        void RememberPlacement()
        {
            if (presenter.State == OverlappedPresenterState.Restored)
            {
                normalBounds = ReadNormalBounds();
                _placement = normalBounds;
            }
            else if (presenter.State == OverlappedPresenterState.Maximized)
            {
                // A smaller display must not shrink the original bounds on the return trip.
                var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest).WorkArea;
                int currentDpi = GetDpiForWindow(handle);
                var bounds = EditorWindowBounds.Fit(normalBounds, area, currentDpi);
                _placement = new WindowSettings(bounds.X, bounds.Y, bounds.Width, bounds.Height, currentDpi, true);
            }
        }
    }

    [LibraryImport("user32.dll")]
    private static partial int GetDpiForWindow(nint window);

    private void UpdateVideoBackground()
    {
        if (!_closing && VideoSurface.Background is SolidColorBrush brush)
        {
            var color = brush.Color;
            Player.Config.Video.BackColor = System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B);
        }
    }

    private async void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        FolderPicker openPicker = new(AppWindow.Id);

        openPicker.SuggestedStartLocation = PickerLocationId.VideosLibrary;

        var folder = await openPicker.PickSingleFolderAsync();
        if (folder == null)
        {
            return;
        }

        SelectedFolder = new DirectoryInfo(folder.Path);
    }

    private async void DirectoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count < 1)
        {
            return;
        }

        if (e.AddedItems[0] is not VideoFile video)
        {
            return;
        }

        var newFile = video.File;
        newFile.Refresh();
        if (!newFile.Exists)
        {
            App.Operations.Failed(Operation.FileOpen, FailureReason.MissingFile);
            var dialog = new ContentDialog()
            {
                Title = "Error",
                Content = "Selected file does not exist",
                CloseButtonText = "Ok",
            };
            await ShowDialogAsync(dialog);
            RefreshFolder();
            return;
        }

        if (newFile.FullName.Equals(SelectedFile?.FullName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SelectFile(video);
    }

    private void SelectFile(VideoFile? source)
    {
        if (_closing)
        {
            return;
        }

        _failedFile = null;
        ExportStatus.ResetSelection(source != null);
        _previewExport = null;
        _advancedSaveWindow?.SetSource(source);
        _clip.Select(source);
        _startMark = _endMark = Task.FromResult(true);
        ReplaceMarkNotice(null);
        UpdateFrameControls();
        _selectionRectangle = null;
        SelectionRectangle.Width = 0;
        SelectionRectangle.Height = 0;
        FragmentRange.Width = 0;
        _startup.Playback.UpdateRangeStatus(SeekSlider, null);
        _commands.Select(source?.File.FullName);
    }

    /// <summary>
    /// Opens a file from the launch options and shows its folder in the list.
    /// It does not save the folder as PreviousPath.
    /// </summary>
    public void OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || VideoFile.FromFile(new FileInfo(path)) is not { } source)
        {
            App.Operations.Failed(Operation.FileOpen, FailureReason.UnsupportedFile);
            return;
        }

        SelectFile(source);
        _selectedFolder = source.File.Directory;
        RefreshFolder();
    }

    private void StartFragmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_closing && _clip.Range is { } range)
        {
            _startMark = _commands.MarkAsync(
                time =>
                {
                    range.Start = time;
                    return range.Start == time;
                },
                _startMark
            );
            _ = RefreshMarkNoticeAsync();
        }
    }

    private void EndFragmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_closing && _clip.Range is { } range)
        {
            _endMark = _commands.MarkAsync(
                time =>
                {
                    range.Stop = time;
                    return range.Stop == time;
                },
                _endMark
            );
            _ = RefreshMarkNoticeAsync();
        }
    }

    /// <summary>
    /// Waits for both marks. If one of them failed, returns the text that tells the user how to continue.
    /// </summary>
    private async Task<string?> WaitForMarksAsync()
    {
        // A failed mark stays invalid until the user replaces it or confirms the range.
        var start = _startMark;
        var end = _endMark;
        var startSet = await start;
        var endSet = await end;
        if (startSet && endSet)
        {
            return null;
        }

        var failed = startSet ? "End" : endSet ? "Start" : "Start and End";
        return $"Export cancelled. Set {failed} again or use Edit clip times.";
    }

    private async Task RefreshMarkNoticeAsync()
    {
        var start = _startMark;
        var end = _endMark;
        var notice = await WaitForMarksAsync();
        // A later mark refreshes the notice itself.
        if (!_closing && start == _startMark && end == _endMark)
        {
            ReplaceMarkNotice(notice);
        }
    }

    private void ReplaceMarkNotice(string? notice)
    {
        if (_markNotice is { } current)
        {
            ExportStatus.ReplaceNotice(current, notice);
            _advancedSaveWindow?.ReplaceStatus(current, notice);
            _markNotice = notice;
        }
    }

    private async void EditMarksButton_Click(object sender, RoutedEventArgs e)
    {
        var fragment = _clip.Range;
        await WaitForMarksAsync();
        if (!_closing && fragment != null && fragment == _clip.Range)
        {
            var dialog = new EditMarksDialog(fragment);
            dialog.Closed += (_, args) =>
            {
                if (args.Result == ContentDialogResult.Primary && fragment == _clip.Range)
                {
                    _startMark = _endMark = Task.FromResult(true);
                    ReplaceMarkNotice(null);
                }
            };
            await ShowDialogAsync(dialog);
        }
    }

    private void FragmentRangeBackground_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateFragmentRange();
    }

    private void AudioTrackSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CanControlPlayer && e.AddedItems.Count > 0 && AudioTrackSelector.SelectedValue is int index)
        {
            _commands.PlayAudioTrack(index);
        }
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (CanControlPlayer)
        {
            _commands.TogglePlayback();
        }
    }

    private void SeekBackwardButton_Click(object sender, RoutedEventArgs e) => Seek(() =>
    {
        if (Player.CurTime > 0)
        {
            Player.SeekBackward();
        }
    });

    private void SeekForwardButton_Click(object sender, RoutedEventArgs e) => Seek(Player.SeekForward);

    private void Seek(Action seek, long? position = null)
    {
        if (CanControlPlayer)
        {
            _commands.Seek(seek, position);
        }
    }

    private void SeekFrameBackwardButton_Click(object sender, RoutedEventArgs e) => StepFrames(-1);

    private void SeekFrameForwardButton_Click(object sender, RoutedEventArgs e) => StepFrames(1);

    private void StepFrames(int count)
    {
        if (CanUseFrame)
        {
            _commands.StepFrames(count);
        }
    }

    private async void TakeSnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseFrame || SelectedFile is not { } source)
        {
            return;
        }

        var version = _clip.Version;
        var savePicker = new FileSavePicker(AppWindow.Id);
        savePicker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        savePicker.SuggestedFileName = source.Name;
        savePicker.FileTypeChoices.Add("PNG image", new List<string>() { ".png" });
        savePicker.FileTypeChoices.Add("JPG image", new List<string>() { ".jpg" });
        savePicker.FileTypeChoices.Add("BMP image", new List<string>() { ".bmp" });
        var file = await savePicker.PickSaveFileAsync();
        if (file != null && version == _clip.Version && CanUseFrame)
        {
            Player.TakeSnapshotToFile(file.Path);
        }
    }


    private async Task ShowDialogAsync(ContentDialog dialog)
    {
        // A file can disappear while a save runs. WinUI allows one dialog per window.
        await _dialogGate.WaitAsync();
        try
        {
            if (!_closing && Content.XamlRoot != null)
            {
                await WindowAppearance.ShowDialogAsync(dialog, EditorSurface);
            }
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private string EncoderErrorMessage(VideoEncoder encoder, bool trimmed, ClipExport export)
    {
        var missingCropEncoder = !trimmed && export.RequiresCropEncoder && encoder == EditorDefaults.CropEncoder;
        return _encoders.Failure ?? $"The encoder {encoder.Name} is unavailable. " + (missingCropEncoder
            ? "Turn off Crop or re-check encoders in Advanced Save."
            : "In Advanced Save, choose another encoder or re-check encoders.");
    }

    private Task ShowEncoderErrorAsync(VideoEncoder encoder, bool trimmed, ClipExport export)
    {
        var message = new TextBlock
        {
            Text = EncoderErrorMessage(encoder, trimmed, export),
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(message, "EncoderError");
        var dialog = new ContentDialog
        {
            Title = trimmed ? "The trim is safe. Cannot save the share copy." : "Cannot save this clip",
            Content = message,
            CloseButtonText = "Close",
        };
        return ShowDialogAsync(dialog);
    }

    private async Task<PickedFile?> PickSaveFileAsync(VideoFile source, ClipExport export)
    {
        var picker = new FileSavePicker(AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.VideosLibrary,
            SuggestedFileName = export.SuggestedName,
        };
        foreach (var extension in export.FileTypes)
        {
            var same = export.Mode != SaveMode.ShareOnly && extension == source.Extension;
            picker.FileTypeChoices.Add(same ? "Keep as is" : $"{extension.Label} video", [extension.Suffix]);
        }

        var result = await picker.PickSaveFileAsync();
        return result == null ? null : new PickedFile(result.Path);
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e) => await SaveAsync(saveAs: false, window: null);

    private async void SaveAs_Click(object sender, RoutedEventArgs e) => await SaveAsync(saveAs: true, _advancedSaveWindow);

    private Task<ExportPreview> PreviewAsync()
    {
        if (_advancedSaveWindow == null || !SaveAction.IsEnabled || _clip.Source is not { } video || _clip.Range is not { } fragment)
        {
            throw new InvalidOperationException("Open a recording and wait for any active save to finish.");
        }

        if (_advancedSaveWindow.CheckVideo(saveAs: false) is { } error)
        {
            throw new InvalidOperationException(error);
        }

        _previewExport = new ClipExport(
            video,
            _advancedSaveWindow.Draft.Settings,
            CropButton.IsChecked == true,
            _encoders,
            App.Operations
        );
        return _previewExport.PreviewAsync(EncodingRange.FromSelection(fragment), ReadStreams(), ReadCrop());
    }

    private async Task SaveAsync(bool saveAs, AdvancedSaveWindow? window)
    {
        if (!CanUpdateSaveControls || !SaveAction.IsEnabled || _clip.Source is not { } video || _clip.Range is not { } fragment)
        {
            window?.ShowStatus("Open a recording and wait for any active save to finish.");
            return;
        }

        AdvancedSaveSettings CurrentSettings() => window?.Draft.Settings ?? _preferences.Settings;

        var settings = CurrentSettings();
        var cropping = CropButton.IsChecked == true;
        var crop = ReadCrop();

        bool IsCurrent() =>
            CanUpdateSaveControls && _clip.Source == video && _clip.Range == fragment &&
            (window == null || window == _advancedSaveWindow) && settings == CurrentSettings() &&
            cropping == (CropButton.IsChecked == true) && crop == ReadCrop();

        // The range can change while a queued mark waits for the displayed frame.
        var markError = await WaitForMarksAsync();
        if (_closing)
        {
            return;
        }
        if (markError != null || !IsCurrent())
        {
            App.Operations.Cancelled(Operation.Save);
            if (markError != null && IsCurrent())
            {
                _markNotice = markError;
                ExportStatus.ShowNotice(markError);
                window?.ShowStatus(markError);
            }
            else if (CanUpdateSaveControls)
            {
                ExportStatus.ShowResult(new ExportResult(null, null, null) { Cancelled = true }, video.Name);
            }
            return;
        }
        if (!SaveAction.IsEnabled || window?.CheckVideo(saveAs) != null)
        {
            return;
        }

        if (window != null && settings.Naming.ValidationError() is { } error)
        {
            window.ShowStatus($"{error} Check Settings > Saving.");
            return;
        }

        var pickingCompressedType = saveAs && settings.Mode == SaveMode.ShareOnly;
        if (window != null && !pickingCompressedType && settings.EncoderError is { } encoderError)
        {
            window.ShowStatus(encoderError);
            return;
        }

        var export = !saveAs && _previewExport?.Matches(video, settings, cropping) == true
            ? _previewExport
            : new ClipExport(video, settings, cropping, _encoders, App.Operations);

        SaveAction.IsEnabled = false;
        SaveAsMenuItem.IsEnabled = false;
        ExportStatus.ClearNotice();
        try
        {
            var range = EncodingRange.FromSelection(fragment);

            bool IsRangeCurrent() => IsCurrent() && range == EncodingRange.FromSelection(fragment);

            async Task<bool> CanSaveAsync()
            {
                var check = export.UnavailableEncoderAsync();
                if (!check.IsCompleted)
                {
                    ExportStatus.ShowProgress("Checking encoders…", null, string.Empty, null);
                }
                var missing = await check;
                if (CanUpdateSaveControls)
                {
                    ExportStatus.EndProgress();
                }
                if (!IsRangeCurrent())
                {
                    App.Operations.Cancelled(Operation.Save);
                    return false;
                }
                if (missing == null)
                {
                    return true;
                }

                App.Operations.Failed(Operation.Save, FailureReason.EncoderUnavailable);
                if (window == null)
                {
                    await ShowEncoderErrorAsync(missing, trimmed: false, export);
                }
                else
                {
                    window.ShowStatus(EncoderErrorMessage(missing, trimmed: false, export));
                }
                return false;
            }

            PickedFile? selection = null;
            if (saveAs)
            {
                if (!await CanSaveAsync() || !CanUpdateSaveControls)
                {
                    return;
                }

                selection = await PickSaveFileAsync(video, export);
                if (selection == null || !CanUpdateSaveControls)
                {
                    App.Operations.Cancelled(Operation.Save);
                    return;
                }
            }
            if (!await CanSaveAsync() || !CanUpdateSaveControls)
            {
                return;
            }
            // Invalid name edits keep the previous valid value in the draft.
            if (window != null && (!await window.CheckOutputsAsync(export, selection) || !IsRangeCurrent()))
            {
                App.Operations.Cancelled(Operation.Save);
                return;
            }

            _previewExport = null;
            window?.Close();
            var session = new ExportSession(ExportStatus, export, copyVideo: !settings.Video.Reencode && !cropping);
            _activeExport = session;
            var result = await session.RunAsync(range, ReadStreams(), crop, selection);
            _activeExport = null;
            if (!CanUpdateSaveControls)
            {
                return;
            }
            if (session.CloseAfterSave)
            {
                StartClosing();
                Close();
                return;
            }

            _advancedSaveWindow?.InvalidatePreview();
            if (Path.GetDirectoryName(result.TrimPath ?? result.SharePath) is { } folder)
            {
                _preferences.RecentFolders.Remember(folder);
            }
            ExportStatus.ShowResult(result, _clip.Source == video ? null : video.Name);
            if (result.UnavailableEncoder is { } encoder)
            {
                await ShowEncoderErrorAsync(encoder, result.TrimPath != null, export);
            }
            else if (result.Error is { } log)
            {
                await ShowSaveErrorAsync(export.Mode, result.TrimPath != null, log);
            }
            else if (session.CancellationError is { } cancellationError)
            {
                await ShowDialogAsync(new ContentDialog
                {
                    Title = "Error during cancellation",
                    Content = cancellationError,
                    CloseButtonText = "Close",
                });
            }
            if (CanUpdateSaveControls && result.HistoryWarning is { } warning)
            {
                var message = new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetAutomationId(message, "SaveHistoryWarning");
                await ShowDialogAsync(new ContentDialog
                {
                    Title = "Could not update save history",
                    Content = message,
                    CloseButtonText = "Close",
                });
            }
        }
        catch (Exception exception)
        {
            App.Operations.Failed(Operation.Save, exception);
            _activeExport = null;
            if (CanUpdateSaveControls)
            {
                ExportStatus.EndProgress();
                await ShowSaveErrorAsync(export.Mode, false, exception.Message);
            }
        }
        finally
        {
            // A cancelled picker can resume here while WinUI drains the dispatcher queue.
            if (CanUpdateSaveControls)
            {
                SaveAsMenuItem.IsEnabled = true;
                SaveAction.IsEnabled = true;
            }
        }
    }

    private CropRegion? ReadCrop() => CropButton.IsChecked == true && _selectionRectangle is { } area
        ? new CropRegion(area.Width, area.Height, area.X, area.Y, Player.VideoDemuxer?.VideoStream?.ColorSpace == ColorSpace.BT2020)
        : null;

    private ClipStreams ReadStreams() => new(
        Player.Video.Streams.Select(stream => stream.StreamIndex).ToArray(),
        Player.Audio.Streams.Select(stream => stream.StreamIndex).ToArray(),
        Player.Subtitles.Streams.Select(stream => stream.StreamIndex).ToArray(),
        Player.MainDemuxer.DataStreams.Select(stream =>
            new DataTrack(stream.StreamIndex, stream.CodecID == Flyleaf.FFmpeg.AVCodecID.BinData)).ToArray());

    private Task ShowSaveErrorAsync(SaveMode mode, bool trimmed, string log)
    {
        var dialog = new EncodingErrorContentDialog
        {
            ViewModel =
            {
                ErrorText = trimmed ? "The trim is safe. The share copy failed."
                    : mode == SaveMode.ShareOnly ? "Could not save the main file." : "Could not save the trim.",
                Log = log,
            },
        };
        return ShowDialogAsync(dialog);
    }

    private void StartClosing()
    {
        _closing = true;
        Bindings.StopTracking();
        SeekSlider.ClearValue(Slider.ValueProperty);
        _commands.Stop();
        if (_placement != null)
        {
            _settingsFile.TrySaveWindow(_placement);
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshFolder();
    }

    private void RefreshFolder()
    {
        if (SelectedFolder == null)
        {
            return;
        }

        VideoFile[] videos;
        try
        {
            videos = VideoFile.InFolder(SelectedFolder, SortAttribute, SortKind).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DirectoryList.ItemsSource = Array.Empty<VideoFile>();
            return;
        }

        DirectoryList.ItemsSource = videos;
        var file = SelectedFile ?? _failedFile;
        var folder = Path.TrimEndingDirectorySeparator(SelectedFolder.FullName);
        if (file == null || !string.Equals(file.DirectoryName, folder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var match = videos.FirstOrDefault(video => video.File.FullName.Equals(file.FullName, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            SelectFile(null);
        }
        DirectoryList.SelectedItem = match;
    }

    private async void Grid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        if (items == null || items.Count <= 0)
        {
            return;
        }

        switch (items[0])
        {
            case StorageFile file when !string.IsNullOrWhiteSpace(file.Path):
                var source = VideoFile.FromFile(new FileInfo(file.Path));
                if (source?.File.Directory is not { } folder)
                {
                    App.Operations.Failed(Operation.FileOpen, FailureReason.UnsupportedFile);
                    return;
                }

                SelectFile(source);
                SelectedFolder = folder;
                break;
            case StorageFolder droppedFolder:
                SelectedFolder = new DirectoryInfo(droppedFolder.Path);
                break;
        }
    }

    private void Grid_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Open";
    }


    private void AdvancedSave_Click(object sender, RoutedEventArgs e) => OpenAdvancedSave();

    private void OpenAdvancedSave()
    {
        if (_advancedSaveWindow == null)
        {
            _advancedSaveWindow = new AdvancedSaveWindow(_preferences, AudioTracks, _encoders, PreviewAsync);
            _advancedSaveWindow.SetSource(_clip.Source);
            if (_clip.Range is { } fragment)
            {
                _advancedSaveWindow.SetStreams(ReadStreams(), EncodingRange.FromSelection(fragment));
            }
            _advancedSaveWindow.SaveRequested += async window => await SaveAsync(saveAs: false, window);
            _advancedSaveWindow.ShowCrop(ReadCrop());
            _advancedSaveWindow.WhenClosed(() =>
            {
                _previewExport = null;
                _advancedSaveWindow = null;
            });
        }

        ShowSecondaryWindow(_advancedSaveWindow, EditorDefaults.AdvancedSaveWidth, EditorDefaults.AdvancedSaveHeight);
    }

    private void ShowUpdateNotice()
    {
        if (_closing)
        {
            return;
        }

        var release = _updates.Result?.Release;
        UpdateNotice.Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateNotice.Content = release == null ? string.Empty : $"Version {release.Version} available";
    }

    private void UpdateNotice_Click(object sender, RoutedEventArgs e) => OpenSettings().ShowAbout();

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private SettingsWindow OpenSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(_preferences, _editor, _appearance, _updates);
            _settingsWindow.PreferencesReset += ApplyDefaults;
            _settingsWindow.AdvancedSaveRequested += OpenAdvancedSave;
            _settingsWindow.SeekingChanged += UpdateSeeking;
            _settingsWindow.WhenClosed(() => _settingsWindow = null);
        }

        ShowSecondaryWindow(_settingsWindow, EditorDefaults.SettingsWidth, EditorDefaults.SettingsHeight);
        return _settingsWindow;
    }

    private void ApplyDefaults(UserSettings defaults)
    {
        _advancedSaveWindow?.Close();
        _previewExport = null;
        UpdateSeeking();
        if (_sortAttribute != defaults.Files.SortBy || _sortKind != defaults.Files.Order)
        {
            _sortAttribute = defaults.Files.SortBy;
            _sortKind = defaults.Files.Order;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

            // The folder may be offline. Keep the loaded clip and its marks.
            var selected = DirectoryList.SelectedItem;
            var files = VideoFile.Sort(DirectoryList.Items.Cast<VideoFile>(), _sortAttribute, _sortKind).ToArray();
            DirectoryList.SelectionChanged -= DirectoryList_SelectionChanged;
            try
            {
                DirectoryList.ItemsSource = files;
                DirectoryList.SelectedItem = selected;
            }
            finally
            {
                DirectoryList.SelectionChanged += DirectoryList_SelectionChanged;
            }
        }
    }

    private void ShowSecondaryWindow(Window window, int width, int height)
    {
        WindowIcons.Share(this, window);
        _appearance.Attach(window);
        SecondaryWindowPlacement.PlaceOnDisplay(
            window.AppWindow,
            DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest),
            RootGrid.XamlRoot.RasterizationScale,
            width,
            height
        );

        _startup.ShowWindow(window);
    }

    private async void DirectoryList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        var fileInfo = ((VideoFile)e.Items.First()).File;
        var file = await StorageFile.GetFileFromPathAsync(fileInfo.FullName);
        e.Data.SetStorageItems(new[] { file });
    }

    private async void DirectoryList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs e)
    {
        if (e.DropResult == DataPackageOperation.Move)
        {
            RefreshFolder();
        }

        if (e.DropResult == DataPackageOperation.None)
        {
            await Task.Delay(EditorDefaults.DropRefreshDelayMs);
            var draggedFile = ((VideoFile)e.Items.First()).File;
            draggedFile.Refresh();
            if (!draggedFile.Exists)
            {
                RefreshFolder();
            }
        }
    }

    private void Grid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Shift)
        {
            _editor.SetShift(true);
            UpdateSeeking();
        }
    }

    private void Grid_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Shift)
        {
            _editor.SetShift(false);
            UpdateSeeking();
        }
    }

    private void UpdateSeeking()
    {
        Player.Config.Playback.SeekAccurate = _editor.SeekPrecisely(TimeSpan.FromTicks(Player.Duration));
    }

    private void Canvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (CropButton.IsChecked != true)
        {
            return;
        }

        var position = e.GetCurrentPoint(sender as UIElement).Position;
        var start = PlacePicture().ToVideo(position.X, position.Y);
        SetCropSelection(new CropSelection(start, start));
    }

    private void Canvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!e.Pointer.IsInContact || CropButton.IsChecked != true || _selectionRectangle is not { } selection)
        {
            return;
        }

        var position = e.GetCurrentPoint(sender as UIElement).Position;
        SetCropSelection(selection with { End = PlacePicture().ToVideo(position.X, position.Y) });
    }

    private void FlyleafHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderSelectionRectangle();
    }

    private void CropButton_Click(object sender, RoutedEventArgs e)
    {
        SelectionRectangle.Visibility = CropButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetCropSelection(CropSelection selection)
    {
        _selectionRectangle = selection;
        _advancedSaveWindow?.ShowCrop(ReadCrop());
        RenderSelectionRectangle();
    }

    private void RenderSelectionRectangle()
    {
        if (_selectionRectangle is not { } selection)
        {
            return;
        }

        var area = PlacePicture().ToArea(selection);
        Canvas.SetTop(SelectionRectangle, area.Y);
        Canvas.SetLeft(SelectionRectangle, area.X);
        SelectionRectangle.Width = area.Width;
        SelectionRectangle.Height = area.Height;
    }

    private PicturePlacement PlacePicture()
    {
        var stream = Player.VideoDemuxer?.VideoStream;
        var width = stream is { Width: > 0 } ? (int)stream.Width : Player.Video.Width;
        var height = stream is { Height: > 0 } ? (int)stream.Height : Player.Video.Height;
        return new PicturePlacement(
            FlyleafHost.ActualSize.X,
            FlyleafHost.ActualSize.Y,
            width,
            height,
            Player.Video.AspectRatio.Value,
            stream?.Rotation ?? 0
        );
    }

    private void DefaultTitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        if (FilesColumn.Width.Value > 0)
        {
            savedWidth = FilesColumn.Width.Value;
            FilesColumn.Width = new GridLength(0);
            RootGrid.ColumnDefinitions[1].Width = new GridLength(0);
        } else
        {
            FilesColumn.Width = new GridLength(savedWidth);
            RootGrid.ColumnDefinitions[1].Width = GridLength.Auto;
        }
    }
}
