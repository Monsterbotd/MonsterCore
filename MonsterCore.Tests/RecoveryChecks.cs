using System.Net;
using System.Net.Sockets;
using MonsterCore.Core.Hosting;
using MonsterCore.Networking.Tcp;

internal static class RecoveryChecks
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(int seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("MonsterCoreRecovery-");
        var manager = new ServiceManager([]);
        try
        {
            var log = new TestLog();
            var clock = new Clock();
            using var busy = new TcpListener(IPAddress.Loopback, 0);
            busy.Start();
            var store = new SettingsStore(Path.Combine(folder.FullName, "settings.json"));
            store.Save(new ServerSettings { Address = "127.0.0.1", Port = ((IPEndPoint)busy.LocalEndpoint).Port });
            var failAccept = false;
            var tcp = ServiceCatalog.Tcp with
            {
                Create = (id, logger) => new ServerManager(new TcpServer(logger)
                {
                    AcceptClient = (listener, token) => failAccept
                        ? ValueTask.FromException<TcpClient>(new IOException("Simulated listener failure"))
                        : listener.AcceptTcpClientAsync(token)
                }, id)
            };
            var profiles = new TcpProfiles(store, manager, (_, _) => log, new ServiceCatalog([tcp]), clock);
            var profile = profiles.Primary;
            var recovery = profile.Recovery;
            async Task Tick(int seconds)
            {
                clock.Advance(seconds);
                await profiles.CheckRecoveryAsync();
            }
            async Task FailedStart()
            {
                try { await profiles.StartAsync(profile, store.Current); }
                catch (InvalidOperationException ex) when (ex.InnerException is SocketException) { return; }
                throw new Exception("Expected occupied listener port");
            }
            await FailedStart();
            check(!recovery.Waiting && !profile.Server.IsRunning, "Recovery is opt-in for existing profiles");
            foreach (var invalid in new[] { new RecoveryPolicy(0, 5), new(11, 1), new(1, 0), new(1, 3601) })
            {
                try { profiles.SaveService(profile, store.Current with { Recovery = invalid }); }
                catch (InvalidDataException) { continue; }
                throw new Exception("Invalid recovery policy accepted");
            }
            var policy = new RecoveryPolicy(2, 4);
            profiles.SaveService(profile, store.Current with { Recovery = policy, AutoStart = true });
            profiles.SavePreferences(new ServerSettings { DebugMode = true });
            check(SettingsStore.Read(store.FilePath).Recovery == policy, "Validated recovery policy persists across preference edits");
            await profiles.RunAllAsync(ServerAction.Start, autoStartOnly: true);
            await Tick(3);
            check(recovery.Waiting && recovery.SecondsRemaining == 1 && recovery.AttemptsUsed == 0 &&
                (await profiles.RunAllAsync(ServerAction.Start)).Count == 0, "Auto-start failure waits and Start All respects the countdown");
            await Tick(1);
            check(recovery.AttemptsUsed == 1 && recovery.SecondsRemaining == 4, "Failed retry schedules the next delay");
            await Tick(4);
            await Tick(600);
            check(recovery.Exhausted && !recovery.Waiting && recovery.AttemptsUsed == 2 &&
                log.Count("Starting recovery attempt") == 2 && log.Contains("Recovery stopped"), "Retry cap stops and logs repeated bind failures");
            await FailedStart();
            await profiles.StopAsync(profile);
            await Tick(10);
            check(!recovery.Waiting && recovery.AttemptsUsed == 0 && profile.StartError == null, "Manual Stop cancels recovery");
            await FailedStart();
            var stops = await profiles.RunAllAsync(ServerAction.Stop);
            check(stops.Count == 1 && !recovery.Waiting, "Stop All includes waiting listeners");
            await FailedStart();
            profiles.CancelAllRecovery();
            await Tick(10);
            check(!recovery.Waiting && recovery.AttemptsUsed == 0, "Shutdown cancels all retry timers");
            await FailedStart();
            profiles.SaveService(profile, store.Current with { Recovery = null });
            check(!recovery.Waiting, "Disabling recovery cancels a scheduled restart");
            await Tick(10);
            check(profile.StartError == null && profiles.Dashboard().FailedStarts == 0 && !profile.Server.IsRunning,
                "Disabling a pending retry clears the service and dashboard failure");
            profiles.SaveService(profile, store.Current with { Recovery = policy });
            await FailedStart();
            var originalName = store.Current.Name;
            profiles.SaveService(profile, store.Current with { Name = "Renamed during retry" });
            var draft = profiles.Draft();
            var other = profiles.Save(draft, draft.Current with { Name = originalName });
            busy.Stop();
            await Tick(4);
            check(profile.Server.IsRunning && profile.StartError == null && log.Contains("Recovery succeeded"),
                "Releasing the port permits automatic recovery");
            check(profile.Server.ActiveSettings?.Name == store.Current.Name && !other.Server.IsRunning,
                "Recovery uses the current name after another service takes the old name");
            profiles.Remove(other);
            await Tick(299);
            check(recovery.AttemptsUsed == 1, "Short-lived successes do not reset the retry limit");
            await Tick(1);
            check(recovery.AttemptsUsed == 0, "Five healthy minutes restore the retry budget");

            var previousName = store.Current.Name;
            profiles.SaveService(profile, store.Current with { Name = "Renamed while running" });
            draft = profiles.Draft();
            other = profiles.Save(draft, draft.Current with { Name = previousName });
            await profiles.RestartAsync(profile);
            check(profile.Server.ActiveSettings?.Name == store.Current.Name && !other.Server.IsRunning,
                "Manual restart uses the renamed service even after its previous name is reused");
            profiles.Remove(other);

            async Task FailListener()
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                while (profile.Server.ListenerFailure == null) await Task.Delay(10, timeout.Token);
                await Tick(1);
            }
            await profiles.StopAsync(profile);
            failAccept = true;
            await profiles.StartAsync(profile, store.Current with { MaxClients = 7 });
            await FailListener();
            check(!profile.Server.IsRunning && recovery.Waiting, "Repeated accept failures drain the failed listener");
            await Tick(4);
            await FailListener();
            await Tick(4);
            await FailListener();
            check(recovery.Exhausted && !profile.Server.IsRunning, "Rapid listener failures cannot restart indefinitely");

            await profiles.StartAsync(profile, store.Current with { MaxClients = 7 });
            // The listener fails asynchronously. Pending changes must wait for a manual restart.
            profiles.SaveService(profile, store.Current with
            {
                Limits = new ConnectionLimits(), MaxClients = 12, Access = new AddressRules("127.0.0.1", ""),
                Security = new MutualTls(new string('A', 64), new string('B', 64))
            });
            await FailListener();
            failAccept = false;
            await Tick(4);
            check(profile.Server.ActiveSettings is { MaxClients: 7, Security: null, Access: null, Limits: null }
                && profile.PendingNetwork && profile.Store.Current.Limits != null && profile.Store.Current.Security != null,
                "Recovery retains the complete session and leaves saved network changes pending");
            profiles.SaveService(profile, store.Current with { Security = null, Access = null, Limits = null });
            using var client = new TcpClient();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, store.Current.Port, deadline.Token);
                using var reader = new StreamReader(client.GetStream());
                check((await reader.ReadLineAsync(deadline.Token))?.StartsWith("MONSTERCORE/") == true &&
                    profile.Server.ActiveSettings?.MaxClients == 7, "Recovered TCP listener accepts connections with prior session settings");
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
            {
                Console.WriteLine("SKIP  Windows denied the recovered listener connection.");
            }
            await profiles.StopAsync(profile);
            await Tick(30);
            check(!profile.Server.IsRunning && !recovery.Waiting, "Intentional shutdown stays offline");

            // Use the wizard's next port without binding a fixed port on the test machine.
            draft = profiles.Draft();
            var session = store.Current with { Address = "192.0.2.199", Port = draft.Current.Port };
            try { await profiles.StartAsync(profile, session); }
            catch (InvalidOperationException) when (recovery.Waiting) { }
            check(recovery.Waiting && profiles.Draft().Current.Port != session.Port,
                "The wizard skips a temporary port reserved by a pending retry");
            foreach (var address in new[] { session.Address, "0.0.0.0" })
            {
                try
                {
                    profiles.Save(draft, draft.Current with { Address = address });
                    throw new Exception("Overlapping recovery endpoint saved");
                }
                catch (InvalidDataException) { }
            }
            check(!File.Exists(draft.FilePath) && recovery.Waiting,
                "Pending retry blocks same-address and wildcard saves without writing a profile");
            profiles.ValidateNew(draft.Current);
            await profiles.StopAsync(profile);
            other = profiles.Save(draft, draft.Current with { Address = "0.0.0.0" });
            check(other.Store.Current.Port == session.Port, "Cancelling recovery releases the temporary port");
        }
        finally
        {
            await manager.StopAllAsync();
            folder.Delete(recursive: true);
        }
    }
}
