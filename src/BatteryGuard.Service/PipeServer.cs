using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using BatteryGuard.Core;
using Microsoft.Extensions.Hosting;

namespace BatteryGuard.Service;

public sealed class PipeServer : BackgroundService
{
    private const int MaxClients = 4;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(5);
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly GuardEngine _engine;
    private readonly string _pipeName;
    private readonly FileLog _log;
    private readonly SemaphoreSlim _slots = new(MaxClients, MaxClients);

    public PipeServer(GuardEngine engine, string pipeName, FileLog log)
    {
        (_engine, _pipeName, _log) = (engine, pipeName, log);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool first = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _slots.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            NamedPipeServerStream? stream = null;
            bool handedOff = false;
            bool retry = false;
            try
            {
                stream = Create(requireFirst: first);
                await stream.WaitForConnectionAsync(stoppingToken);
                first = false;
                var connected = stream;
                stream = null;
                handedOff = true;
                _ = Task.Run(() => HandleAsync(connected), CancellationToken.None);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _log.Write($"Pipe {_pipeName} unavailable: {e.Message}");
                retry = true;
            }
            finally
            {
                if (!handedOff)
                {
                    stream?.Dispose();
                    _slots.Release();
                }
            }

            if (!retry) continue;
            try
            {
                await Task.Delay(RetryDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private NamedPipeServerStream Create(bool requireFirst)
    {
        PipeOptions options = PipeOptions.Asynchronous | (requireFirst ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
            options, 0, 0, CreateSecurity());
    }

    private static PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var current = WindowsIdentity.GetCurrent().User!;
        var authenticated = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        security.AddAccessRule(new PipeAccessRule(system, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (!current.Equals(system))
            security.AddAccessRule(new PipeAccessRule(current, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(authenticated, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(network, PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }

    private async Task HandleAsync(NamedPipeServerStream stream)
    {
        try
        {
            using (stream)
            {
                var (line, tooLong) = await ReadLineAsync(stream);
                if (line is null && !tooLong) return;
                string reply = tooLong
                    ? "{\"ok\":false,\"error\":\"Request too long.\"}"
                    : PipeProtocol.Handle(line!, _engine);
                byte[] bytes = Utf8.GetBytes(reply + "\n");
                using var timeout = new CancellationTokenSource(IdleTimeout);
                await stream.WriteAsync(bytes, timeout.Token);
                await stream.FlushAsync(timeout.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException
            or UnauthorizedAccessException or ObjectDisposedException)
        {
        }
        catch (Exception e)
        {
            _log.Write($"Pipe {_pipeName} error: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            _slots.Release();
        }
    }

    private static async Task<(string? Line, bool TooLong)> ReadLineAsync(NamedPipeServerStream stream)
    {
        var buffer = new byte[PipeProtocol.MaxBytes + 1];
        int count = 0;
        while (true)
        {
            int read;
            using (var timeout = new CancellationTokenSource(IdleTimeout))
            {
                try
                {
                    read = await stream.ReadAsync(buffer.AsMemory(count, buffer.Length - count), timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    return (null, false);
                }
            }
            if (read == 0) return (null, false);
            int start = count;
            count += read;
            int nl = Array.IndexOf(buffer, (byte)'\n', start, read);
            if (nl >= 0)
            {
                int length = nl;
                if (length > 0 && buffer[length - 1] == (byte)'\r') length--;
                if (length > PipeProtocol.MaxBytes) return (null, true);
                return (Encoding.UTF8.GetString(buffer, 0, length), false);
            }
            if (count > PipeProtocol.MaxBytes) return (null, true);
        }
    }
}
