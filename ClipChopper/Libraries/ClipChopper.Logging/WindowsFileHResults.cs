namespace ClipChopper.Logging;

public static class WindowsFileHResults
{
    // HRESULT_FROM_WIN32 for the file errors in WinError.h.
    private const int Win32Failure = unchecked((int)0x80070000);
    public const int SharingViolation = Win32Failure | 32;
    public const int HandleDiskFull = Win32Failure | 39;
    public const int DiskFull = Win32Failure | 112;
}
