using System;
using ClipChopper.Configuration;
using ClipChopper.Domain;
using ClipChopper.Domain.Output;
using ClipChopper.Editing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClipChopper.WinUIApp.AdvancedSave;

internal sealed class OutputNameEditor(TextBox box, Button reset, TextBlock error)
{
    private VideoFile? _source;
    private bool _trim;
    private bool _edited;
    private bool _refreshing;

    public event EventHandler? ValidityChanged;
    public bool HasError { get; private set; }

    public void Bind(AdvancedSaveDraft draft, bool trim)
    {
        _trim = trim;
        box.TextChanging += (_, _) =>
        {
            if (_refreshing)
            {
                return;
            }

            _edited = true;
            reset.Visibility = Visibility.Visible;
            try
            {
                SetName(draft, box.Text);
                Refresh(draft.Settings);
            }
            catch (ArgumentException invalid)
            {
                ShowError(invalid.Message);
            }
        };
        reset.Click += (_, _) => Reset(draft);
    }

    public void SetSource(AdvancedSaveDraft draft, VideoFile? source)
    {
        if (_source != null && string.Equals(_source.File.FullName, source?.File.FullName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _source = source;
        box.IsEnabled = source != null;
        Reset(draft);
    }

    public void SetActive(bool active)
    {
        box.IsEnabled = active && _source != null;
        reset.IsEnabled = active;
        error.Visibility = active && HasError ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Refresh(AdvancedSaveSettings settings)
    {
        // A rejected edit leaves the previous name in the draft. Keep its error on a format change.
        if (_edited && box.Text != (_trim ? settings.TrimName : settings.ShareName)?.Stem)
        {
            return;
        }

        OutputName? name = null;
        try
        {
            if (_source != null)
            {
                name = _trim ? settings.ResolveTrimName(_source.File) : settings.ResolveShareName(_source.File);
                var type = _trim ? settings.OutputExtension ?? _source.Extension : settings.ShareExtension;
                name.FileName(type, settings.Naming.Suffix);
            }
            ShowError(null);
        }
        catch (ArgumentException invalid)
        {
            ShowError(settings.Naming.ValidationError() == null ? invalid.Message : $"{invalid.Message} Check Settings > Saving.");
        }
        if (_edited)
        {
            return;
        }

        _refreshing = true;
        try
        {
            box.Text = name?.Stem ?? string.Empty;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Reset(AdvancedSaveDraft draft)
    {
        if (_edited)
        {
            _edited = false;
            reset.Visibility = Visibility.Collapsed;
            SetName(draft, null);
        }
        Refresh(draft.Settings);
    }

    private void SetName(AdvancedSaveDraft draft, string? stem)
    {
        if (_trim)
        {
            draft.SetTrimName(stem);
        }
        else
        {
            draft.SetShareName(stem);
        }
    }

    private void ShowError(string? message)
    {
        error.Text = message ?? string.Empty;
        error.Visibility = box.IsEnabled && message != null ? Visibility.Visible : Visibility.Collapsed;
        if (HasError != (message != null))
        {
            HasError = message != null;
            ValidityChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
