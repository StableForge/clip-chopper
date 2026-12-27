using System;
using Microsoft.UI.Xaml;

namespace ClipChopper.WinUIApp.Windowing;

internal static class WindowClosing
{
    // WinUI can keep a closed window alive through its own event handlers.
    public static void WhenClosed(this Window window, Action action)
    {
        window.Closed += OnClosed;

        void OnClosed(object sender, WindowEventArgs args)
        {
            window.Closed -= OnClosed;
            action();
        }
    }
}
