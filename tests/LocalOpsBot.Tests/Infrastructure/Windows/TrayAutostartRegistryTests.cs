using LocalOpsBot.Core.Commands;
using LocalOpsBot.Infrastructure.Windows;
using Microsoft.Win32;
using Xunit;

namespace LocalOpsBot.Tests.Infrastructure.Windows;

public sealed class TrayAutostartRegistryTests : IDisposable
{
    // A throwaway key stands in for a user's registry root.
    private readonly string _path = @"Software\HomebaseTests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;

    public TrayAutostartRegistryTests() => _root = Registry.CurrentUser.CreateSubKey(_path);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
    }

    [Theory]
    [InlineData(null, AutostartState.Enabled)]
    [InlineData((byte)0x02, AutostartState.Enabled)]
    [InlineData((byte)0x03, AutostartState.Disabled)]
    [InlineData((byte)0x07, AutostartState.Disabled)]
    public void Reads_the_startup_apps_switch(byte? flag, AutostartState expected)
    {
        using (var run = _root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            run.SetValue(TrayAutostartRegistry.ValueName, "x");
        if (flag is { } f)
            using (var approved = _root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"))
                approved.SetValue(TrayAutostartRegistry.ValueName, new byte[] { f, 0, 0, 0 });
        Assert.Equal(expected, TrayAutostartRegistry.Read(_root));
    }

    [Fact]
    public void No_run_entry_is_not_registered() => Assert.Equal(AutostartState.NotRegistered, TrayAutostartRegistry.Read(_root));

    [Fact]
    public void An_unknown_or_signed_out_user_is_unknown()
    {
        Assert.Equal(AutostartState.Unknown, new UserTrayAutostartProbe(() => "").Read());
        Assert.Equal(AutostartState.Unknown, new UserTrayAutostartProbe(() => "S-1-5-21-0-0-0-1").Read());
    }
}
