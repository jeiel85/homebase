namespace LocalOpsBot.Core.Commands;

public enum AutostartState { Enabled, Disabled, NotRegistered, Unknown }

/// <summary>Whether the tray starts when the user signs in; without it, notification forwarding stops (#4).</summary>
public interface ITrayAutostartProbe
{
    AutostartState Read();
}
