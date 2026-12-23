using System.IO.Pipes;
using System.Text;
using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

public class PipeClientTests
{
    private static string NewPipe() => "BatteryGuard-test-" + Guid.NewGuid().ToString("N");

    private static async Task<string> ReadLineAsync(NamedPipeServerStream server)
    {
        var buffer = new byte[256];
        int total = 0;
        while (Array.IndexOf(buffer, (byte)'\n', 0, total) < 0)
        {
            int read = await server.ReadAsync(buffer.AsMemory(total));
            if (read == 0) break;
            total += read;
        }
        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    [Fact]
    public async Task Missing_pipe_returns_null_within_timeout()
    {
        string pipe = NewPipe();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        GuardReply? reply = await PipeClient.SendAsync("{\"cmd\":\"status\"}", pipe, timeoutMs: 300);
        watch.Stop();
        Assert.Null(reply);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"Took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Corrupt_reply_returns_null()
    {
        string pipe = NewPipe();
        var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0);
        var serving = Task.Run(async () =>
        {
            using (server)
            {
                await server.WaitForConnectionAsync();
                await ReadLineAsync(server);
                byte[] bad = Encoding.UTF8.GetBytes("not json\n");
                await server.WriteAsync(bad);
                await server.FlushAsync();
            }
        });

        GuardReply? reply = await PipeClient.SendAsync("{\"cmd\":\"status\"}", pipe, timeoutMs: 2000);
        await serving;
        Assert.Null(reply);
    }

    [Fact]
    public async Task Good_reply_is_parsed()
    {
        string pipe = NewPipe();
        var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0);
        var serving = Task.Run(async () =>
        {
            using (server)
            {
                await server.WaitForConnectionAsync();
                await ReadLineAsync(server);
                string reply = GuardReply.Failure("teapot").ToJson() + "\n";
                await server.WriteAsync(Encoding.UTF8.GetBytes(reply));
                await server.FlushAsync();
            }
        });

        GuardReply? reply = await PipeClient.SendAsync("{\"cmd\":\"status\"}", pipe, timeoutMs: 2000);
        await serving;
        Assert.NotNull(reply);
        Assert.False(reply!.Ok);
        Assert.Equal("teapot", reply.Error);
    }
}
