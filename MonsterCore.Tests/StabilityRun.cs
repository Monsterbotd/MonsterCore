using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using MonsterCore.Networking.Tcp;

internal static class StabilityRun
{
    internal static long SampleManagedBytes()
    {
        // Only the diagnostic runner forces collections. Both counters must
        // describe the same completed GC, even with socket callbacks running.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        var snapshot = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        if (snapshot.Index == 0)
            throw new InvalidDataException("Missing full GC snapshot");
        return OccupiedBytes(snapshot.HeapSizeBytes, snapshot.FragmentedBytes);
    }

    internal static long OccupiedBytes(long heap, long fragmented)
    {
        if (fragmented < 0 || fragmented > heap)
            throw new InvalidDataException($"Invalid GC snapshot: heap={heap}, fragmented={fragmented}");
        return heap - fragmented;
    }

    public static async Task RunAsync(int minutes)
    {
        if (minutes is < 1 or > 1440) throw new ArgumentOutOfRangeException(nameof(minutes));
        Console.WriteLine($"MonsterCore {typeof(TcpServer).Assembly.GetName().Version!.ToString(3)} | managed = occupied managed heap after a full collection");
        var logger = NullLogger<TcpServer>.Instance;
        var greeting = Encoding.UTF8.GetBytes($"MONSTERCORE/{typeof(TcpServer).Assembly.GetName().Version!.ToString(3)}\n");
        using var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        await using var server = new TcpServer(logger) { BindAddress = IPAddress.Loopback };
        await server.StartAsync(port, 8, 0);

        var peers = new List<TcpClient>();
        var pool = new ClientPool(logger, 16, TimeSpan.Zero);
        var timer = Stopwatch.StartNew();
        var duration = TimeSpan.FromMinutes(minutes);
        using var process = Process.GetCurrentProcess();
        int cycle = 0, securityRounds = 0;
        var welcome = Encoding.UTF8.GetString(greeting);
        static void Require(bool passed, string check)
        {
            if (!passed) throw new InvalidDataException($"Extended check failed: {check}");
        }
        long expectedBytes = 0;
        var payload = new byte[256];
        var nextReport = TimeSpan.Zero;

        void Report(string phase)
        {
            var heap = SampleManagedBytes();
            process.Refresh();
            Console.WriteLine($"{phase} {timer.Elapsed:hh\\:mm\\:ss} cycles={cycle} managed={heap / 1048576d:F2} MiB working={process.WorkingSet64 / 1048576d:F1} MiB handles={process.HandleCount} simulated={pool.Count} TCP={server.ConnectionCount} securityRounds={securityRounds}");
        }

        async Task<TcpClient> ConnectAsync()
        {
            var client = new TcpClient();
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
                var buffer = new byte[greeting.Length];
                await client.GetStream().ReadExactlyAsync(buffer, timeout.Token);
                if (!buffer.SequenceEqual(greeting)) throw new IOException("Unexpected greeting");
                return client;
            }
            catch { client.Dispose(); throw; }
        }

        try
        {
            try { peers.Add(await ConnectAsync()); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
            {
                Console.WriteLine("SKIP  Windows denied loopback. Continuing in-memory TLS, logging, simulated sessions and listener restarts.");
            }
            if (peers.Count > 0)
                while (peers.Count < 4) peers.Add(await ConnectAsync());

            for (int i = 0; i < 12; i++) pool.Admit(new TestStream(), "persistent");
            await WaitForAsync(() => pool.Statistics.Received == 12 * 57);
            while (timer.Elapsed < duration)
            {
                for (int i = 0; i < 4; i++) pool.Admit(new TestStream(true), "transient");
                cycle++;
                await WaitForAsync(() => pool.Count == 12);
                long total = 12L + cycle * 4L;
                var stats = pool.Statistics;
                if (stats.Total != total || stats.Rejected != 0 || stats.Received != total * 57 || stats.Sent != total * greeting.Length)
                    throw new IOException($"Simulated session accounting failed at cycle {cycle}");

                if (peers.Count > 0)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    foreach (var peer in peers) await peer.GetStream().WriteAsync(payload, timeout.Token);
                    expectedBytes += peers.Count * payload.Length;
                    await WaitForAsync(() => server.Statistics.Received == expectedBytes && server.ConnectionCount == 4);
                    if (cycle % 10 == 0)
                    {
                        peers[3].Dispose();
                        await WaitForAsync(() => server.ConnectionCount == 3);
                        peers[3] = await ConnectAsync();
                    }
                }
                if (timer.Elapsed >= nextReport)
                {
                    // Isolated TLS streams use temporary certificates, never the user's certificate store.
                    await TlsChecks.RunAsync(new TestLog(), welcome, Require);
                    await MessageChecks.RunAsync(Require);
                    securityRounds++;
                    Report("SAMPLE");
                    nextReport += TimeSpan.FromSeconds(30);
                }
                await Task.Delay(250);
            }
        }
        finally
        {
            foreach (var peer in peers) peer.Dispose();
            await pool.DrainAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await server.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }

        if (pool.Count != 0 || server.ConnectionCount != 0) throw new IOException("Sessions remain after shutdown");
        for (int i = 0; i < 100; i++)
        {
            await server.StartAsync(port);
            await server.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        Report("FINAL");
        Console.WriteLine($"PASS  {pool.Statistics.Total} simulated sessions, 100 listener restarts and clean drain.");
        Require(securityRounds > 0, "No TLS rounds ran");
        Console.WriteLine($"PASS  {securityRounds} in-memory TLS rounds: authentication, revocation, reconnect, message logging and privacy.");
        if (expectedBytes == 0) Environment.ExitCode = 2;
        Console.WriteLine(expectedBytes > 0 ? $"PASS  {expectedBytes} live TCP bytes" : "INCOMPLETE  Live TCP test skipped.");
        Console.WriteLine("Review memory and handle samples for growth. A short run cannot rule out long-term leaks.");
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!ready()) await Task.Delay(10, timeout.Token);
    }
}
