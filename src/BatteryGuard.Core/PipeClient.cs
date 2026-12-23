using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace BatteryGuard.Core;

/// <summary>One request per connection. Returns null when the service is missing, slow, or answers garbage.</summary>
public static class PipeClient
{
    public const string DefaultPipe = "BatteryGuard";
    private static readonly UTF8Encoding Utf8 = new(false);

    public static async Task<GuardReply?> SendAsync(string json, string pipe = DefaultPipe, int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(timeoutMs);
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification);
            await client.ConnectAsync(timeout.Token);
            byte[] request = Utf8.GetBytes(json + "\n");
            await client.WriteAsync(request, timeout.Token);
            await client.FlushAsync(timeout.Token);

            var buffer = new byte[PipeProtocol.MaxBytes + 64];
            int count = 0;
            while (count < buffer.Length)
            {
                int read = await client.ReadAsync(buffer.AsMemory(count, buffer.Length - count), timeout.Token);
                if (read == 0) return null;
                count += read;
                int end = Array.IndexOf(buffer, (byte)'\n', 0, count);
                if (end < 0) continue;
                if (end > 0 && buffer[end - 1] == (byte)'\r') end--;
                return GuardReply.Parse(Utf8.GetString(buffer, 0, end));
            }
            return null;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException
            or UnauthorizedAccessException or ObjectDisposedException or ArgumentException)
        {
            return null;
        }
    }
}
