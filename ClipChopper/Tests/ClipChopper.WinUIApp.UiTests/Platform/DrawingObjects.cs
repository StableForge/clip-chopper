using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace ClipChopper.WinUIApp.UiTests.Platform;

internal static class DrawingObjects
{
    public static long Count(int processId)
    {
        using var process = Process.GetProcessById(processId);
        var count = PInvoke.GetGuiResources(process.SafeHandle, GET_GUI_RESOURCES_FLAGS.GR_GDIOBJECTS);
        return count > 0 ? count : throw new InvalidOperationException($"No GDI objects reported for editor {processId}.");
    }
}
