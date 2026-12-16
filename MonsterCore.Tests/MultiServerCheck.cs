using System.Net;
using System.Net.Sockets;
using System.Text;
using MonsterCore.Core.Hosting;

internal static class MultiServerCheck
{
    public static async Task RunAsync(TcpProfiles profiles, TcpProfile steady, TcpProfile rotating, string greeting)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var initial = profiles.Dashboard().Totals;
        byte[] expected = Encoding.UTF8.GetBytes(greeting);
        var buffer = new byte[expected.Length];
        var payload = new byte[256];
        using var persistent = new TcpClient();
        await Connect(persistent, steady);
        var key = profiles.Clients(steady.Server.Id).Single().Key;

        for (int i = 0; i < 100; i++)
        {
            using var temporary = new TcpClient();
            await Connect(temporary, rotating);
            var restart = profiles.RestartAsync(rotating);
            await persistent.GetStream().WriteAsync(payload, token);
            await restart.WaitAsync(token);
            if (await temporary.GetStream().ReadAsync(buffer, token) != 0 ||
                profiles.Clients().Single().Key != key || profiles.Dashboard().Running != 2)
                throw new IOException($"Unexpected client or listener state at restart {i + 1}.");
        }

        while (steady.Server.Statistics.Received < payload.Length * 100) await Task.Delay(10, token);
        var stopped = await profiles.RunAllAsync(ServerAction.Stop).WaitAsync(token);
        var final = profiles.Dashboard();
        if (stopped.Count != 2 || stopped.Any(r => r.Error != null) || final.Running != 0 || final.Clients != 0 ||
            final.Totals.Accepted - initial.Accepted != 101 || final.Totals.Rejected != initial.Rejected ||
            final.Totals.Received - initial.Received != 100 * payload.Length ||
            final.Totals.Sent - initial.Sent != 101 * expected.Length)
            throw new IOException("Incorrect totals or incomplete shutdown after repeated restarts.");

        async Task Connect(TcpClient client, TcpProfile profile)
        {
            await client.ConnectAsync(IPAddress.Loopback, profile.Server.Port, token);
            await client.GetStream().ReadExactlyAsync(buffer, token);
            if (!buffer.SequenceEqual(expected)) throw new IOException("Invalid TCP greeting.");
        }
    }
}
