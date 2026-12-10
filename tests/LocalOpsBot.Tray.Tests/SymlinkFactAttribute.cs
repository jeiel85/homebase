using System.IO;
using Xunit;

namespace LocalOpsBot.Tray.Tests;

/// <summary>
/// A test that needs to create a symbolic link (#166). Windows allows that only with developer mode on or as an
/// administrator; elsewhere the test is reported as skipped, with the reason, instead of failing for the machine.
/// </summary>
public sealed class SymlinkFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> CanLink = new(Probe);

    public SymlinkFactAttribute()
    {
        if (!CanLink.Value)
            Skip = "This Windows can't create symbolic links (turn on developer mode or run as administrator).";
    }

    private static bool Probe()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hb-link-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var target = Path.Combine(dir, "target");
            File.WriteAllText(target, "");
            File.CreateSymbolicLink(Path.Combine(dir, "link"), target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
