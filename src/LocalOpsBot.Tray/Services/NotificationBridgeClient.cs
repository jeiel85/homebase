using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using LocalOpsBot.Core.Notifications;

namespace LocalOpsBot.Tray.Services;

public sealed class NotificationBridgeClient : INotificationBridgeClient, IDisposable
{
    private NamedPipeClientStream? _pipe;
    private const string PipeName = "Homebase.NotificationPipe";
    private const int MaxRetries = 5;
    private const int RetryDelayMs = 1000;
    private const int ConnectTimeoutMs = 3000;
    private static volatile bool _denied;

    /// <summary>
    /// The Agent does not admit this Windows user's notifications: a standard account no one registered as the PC's
    /// Homebase user (M-107). Forwarding then looks on but sends nothing, so the settings and the dashboard say so.
    /// </summary>
    public static bool Denied => _denied;

    public async Task SendAsync(ToastNotificationEvent notification, CancellationToken ct)
    {
        if (_pipe == null || !_pipe.IsConnected)
        {
            await ConnectAsync(ct);
        }

        if (_pipe == null || !_pipe.IsConnected)
            return;

        try
        {
            var message = new ToastNotificationPipeMessage(
                SchemaVersion: 1,
                Type: "toast_notification",
                EventId: notification.EventId,
                SourceApp: notification.SourceApp,
                Title: notification.Title,
                Body: notification.Body,
                CreatedAt: notification.CreatedAt,
                Sensitivity: notification.Sensitivity);

            var json = JsonSerializer.Serialize(message);
            var bytes = Encoding.UTF8.GetBytes(json);
            var lengthBytes = BitConverter.GetBytes(bytes.Length);

            await _pipe.WriteAsync(lengthBytes, ct);
            await _pipe.WriteAsync(bytes, ct);
            await _pipe.FlushAsync(ct);
        }
        catch
        {
            _pipe?.Dispose();
            _pipe = null;
        }
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        for (var i = 0; i < MaxRetries; i++)
        {
            try
            {
                // Only the Agent's own pipe, not one another program made under the same name (#78).
                _pipe = await AgentPipe.ConnectAsync(PipeName, PipeDirection.Out, ConnectTimeoutMs, ct);
                _denied = false;
                return;
            }
            catch (AgentPipe.DeniedException)
            {
                // Trying again right away can't help; the next notification tries once more.
                if (!_denied) TrayLog.Warn("pipe", "The Agent does not admit this Windows user's notifications; nothing is forwarded.");
                _denied = true;
                return;
            }
            catch
            {
                _pipe?.Dispose();
                _pipe = null;
                await Task.Delay(RetryDelayMs, ct);
            }
        }
    }

    public void Dispose()
    {
        _pipe?.Dispose();
    }
}
