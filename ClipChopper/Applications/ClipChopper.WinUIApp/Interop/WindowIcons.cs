using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace ClipChopper.WinUIApp.Interop;

internal static partial class WindowIcons
{
    private const uint GetIcon = 0x007F;
    private const uint SetIcon = 0x0080;
    private const nuint SmallIcon = 0;
    private const nuint LargeIcon = 1;

    // Secondary windows borrow the editor icon for both sizes to avoid repeated file loads.
    public static void Share(Window editor, Window secondary)
    {
        var source = WindowNative.GetWindowHandle(editor);
        var target = WindowNative.GetWindowHandle(secondary);
        ShareIcon(source, target, SmallIcon);
        ShareIcon(source, target, LargeIcon);
    }

    private static void ShareIcon(nint source, nint target, nuint size)
    {
        var icon = SendMessage(source, GetIcon, size, 0);
        if (icon != 0)
        {
            SendMessage(target, SetIcon, size, icon);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
}
