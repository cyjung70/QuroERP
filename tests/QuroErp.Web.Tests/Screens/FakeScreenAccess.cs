using QuroErp.Web.Common;

namespace QuroErp.Web.Tests.Screens;

/// <summary>Grants or denies write access whatever the role is, and remembers the screen paths it was asked about.</summary>
public sealed class FakeScreenAccess(bool canWrite, bool systemAdmin = false) : IScreenAccess
{
    public List<string> Asked { get; } = [];

    public Task<bool> CanWriteAsync(string screenPath)
    {
        Asked.Add(screenPath);
        return Task.FromResult(canWrite);
    }

    public Task<bool> IsSystemAdminAsync() => Task.FromResult(systemAdmin);
}
