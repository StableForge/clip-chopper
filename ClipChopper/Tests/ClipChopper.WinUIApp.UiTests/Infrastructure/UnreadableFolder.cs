using System.Security.AccessControl;
using System.Security.Principal;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

/// <summary>
/// A folder that exists but does not let the current user list its files.
/// </summary>
internal sealed class UnreadableFolder : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory(TestClipFixture.FolderPrefix);
    private readonly FileSystemAccessRule _rule;

    public UnreadableFolder()
    {
        using var user = WindowsIdentity.GetCurrent();
        var owner = user.User ?? throw new InvalidOperationException("The current user has no SID.");
        _rule = new FileSystemAccessRule(owner, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var access = _folder.GetAccessControl();
        access.AddAccessRule(_rule);
        _folder.SetAccessControl(access);
    }

    public string Path => _folder.FullName;

    public void Dispose()
    {
        var access = _folder.GetAccessControl();
        access.RemoveAccessRuleSpecific(_rule);
        _folder.SetAccessControl(access);
        _folder.Delete();
    }
}
