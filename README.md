# MonsterCore 1.2.0 (development)

[Changelog](CHANGELOG.md) · [Download MonsterCore 1.1.0](https://github.com/Monsterbotd/MonsterCore/releases/tag/1.1.0)

Windows server-hosting foundation built with C#, WPF, .NET 10, the .NET Generic Host, and an asynchronous TCP listener.

The development build uses a service catalog and service-specific settings for start and restart.
TCP remains the only built-in service. Existing 1.1.0 profiles load without conversion.
The examples below use the development greeting. The stable download sends `MONSTERCORE/1.1.0`.

Formerly ServerHost. Open MonsterCore.sln or run setup.ps1 from the repository root.
The first launch imports existing ServerHost preferences, including automatic
startup. The original profile remains untouched. The TCP greeting now begins
with MONSTERCORE. Clients that validate the previous greeting need updating.

<img width="1196" height="809" alt="Screenshot 2026-12-16 002426" src="https://github.com/user-attachments/assets/4ff70684-aa28-41b9-a2e6-c22b372beccc" />

<img width="1196" height="809" alt="Screenshot 2026-12-16 002438" src="https://github.com/user-attachments/assets/5204017c-511a-4ba5-a8a1-da786a24ff88" />


## Dashboard

MonsterCore opens on **Dashboard**. Active clients and capacity reflect running
servers only. Accepted connections, rejections and bytes transferred accumulate
until the app closes, even if a server restarts or a profile is removed.
The time selector changes the chart window. CPU and memory cover the MonsterCore
process, and network traffic combines all managed TCP listeners.

Hover over **Health** for details about failed starts, pending restarts, full
listeners, settings and file logging. Choose **Manage servers** to select a
server, then **Overview** to see its own counters and session controls.

## Running multiple TCP servers

Open **Services → Add Service** and choose **TCP Server**. Give the service
a unique name, then click **Next** to set the address, port, client limit and
idle timeout. New services default to **This PC only** with automatic startup off.

Choose **Review** to check the settings. **Back** keeps your edits and **Cancel**
discards the draft. **Create** saves and selects the stopped service. Click
**Start** to run it now. Automatic startup takes effect the next time MonsterCore opens.

Selecting a row switches Overview and the Performance traffic chart to that server.
CPU and memory describe the whole application. Logs include the server name.
Use **Configure** to edit the selected TCP server, including the primary server.
The sidebar **Settings** button controls application and logging preferences.

**Start All** starts stopped servers using their Overview session settings or
saved defaults. **Restart All** restarts only running servers and applies
pending network changes. **Stop All** stops every running server. Both Stop All
and Restart All ask for confirmation when clients are connected. If an operation
fails, MonsterCore continues with the other servers and lists the failures.

**Clients** shows live connections across all servers. Filter by server or
search by server name, port, remote endpoint or client ID. Select a row to
check the endpoint and destination beside **Disconnect Selected**. This action
disconnects only that connection, regardless of the selection in Services.

On **Logs**, choose a server from **All logs** to narrow the view. This filter
is independent of the server selected under Services. Combine it with a log
level and search text. **Copy** uses the selection or all visible entries.
**Export** and **Clear** use all visible entries. Clearing the view preserves
hidden entries and files on disk.

Additional profiles live in `%LOCALAPPDATA%\MonsterCore\Services`. Stop an
additional server before removing its profile. Closing MonsterCore stops all
running listeners. Version 1.0.0 hosts only the primary server.

## Current features

- Start/stop TCP listener
- Configurable TCP port
- Configurable IPv4 binding (default all local interfaces)
- Displays a local IPv4 address
- Live connected-client count
- Connected-client list
- Per-client received/sent byte counters
- Disconnect selected client
- Server uptime
- Live UI log
- Graceful listener/client shutdown
- Generic Host dependency injection/lifetime integration

## Portable Windows release

Extract the win-x64 ZIP and launch MonsterCore.exe. The server and test client
are unsigned, self-contained single-file apps. Windows x64 is required. No
separate .NET install is needed. The server reads the same per-user settings as
a development build, including automatic startup. Avoid running two copies on
the same port. Use Run-Checks.cmd for the quick suite.

To reproduce the archive, run ./Package-Release.ps1 in PowerShell. Output goes
to artifacts/releases by default. Use -OutputDirectory to choose another
directory, or -Offline to use cached SDK and runtime packs. The script includes
SHA-256 checksums and runs the bundled quick suite before archiving.

## Extended stability test

Run Run-Extended-Test.cmd in the extracted package for a 30-minute run and a
timestamped text report in %TEMP%. For another duration, use
`dotnet run --project MonsterCore.Tests -c Release -- --soak 60` (minutes).
No running server is needed. The test binds an ephemeral loopback port.

- Twelve simulated sessions stay open while four others connect, exchange
  data and close per cycle. Counts, byte totals and shutdown are checked.
- When loopback is allowed, four TCP clients send data. One reconnects
  every ten cycles. A SKIP line identifies missing live TCP coverage.
- The runner samples its own occupied managed heap, process working set and
  handle count every 30 seconds, then tests 100 listener restarts. Managed
  bytes are heap size minus fragmentation from the same completed full GC.
  Invalid samples fail the run. Packaging requires the live TCP checks.
  These samples describe the runner, not the desktop dashboard. Inspect
  trends after warmup. A passing result alone cannot exclude a slow leak.

## Development requirements

- Windows 10/11
- .NET 10 SDK
- Visual Studio with **.NET desktop development**, or the `dotnet` CLI

Verify:

```powershell
dotnet --version
```

## First setup

Open PowerShell in the `MonsterCore` folder and run:

```powershell
./setup.ps1
```

Then start the app:

```powershell
dotnet run --project .\MonsterCore.App\MonsterCore.App.csproj
```

## Per-server monitoring

Overview shows one minute of MonsterCore process CPU, working-set RAM and TCP
payload transfer rates. Performance expands the same history to 1, 5 or 10
minutes. Hover over a graph to inspect a sample. The graphs sample about once
a second while the app is open and history stays in memory across listener
restarts. Received and sent totals belong to the current server run.
Clients lists active sessions. Logs includes search, filtering and export.

## Settings

### Services → Configure

Select a TCP service and choose **Configure**. The editor identifies the primary
server and shows whether the selected service is running. **Reset edits** restores
the saved values. **Import** reads only TCP fields from a profile or backup.
Review the address and automatic startup before saving.

- General sets the display name, description and optional listener startup
  when the app opens. It does not register MonsterCore to run at Windows login.
- Network selects all IPv4 interfaces, this PC only (127.0.0.1), or an exact
  local adapter address. If that address changes, select its new IP before
  starting. The server stays offline when a requested IP is unavailable.
- **Recovery** controls automatic retries for this service. See below for limits.
- **Live vs saved** compares the running listener with its saved defaults.
  **Copy live values to Network** fills the draft. Choose **Save** to keep them.

Saving new network defaults leaves connected clients online until restart.
Overview changes to the port, limit and idle timeout are temporary. Editing
the name or description preserves those temporary settings.

### Automatic recovery

Open **Services → Configure → Recovery** for each TCP service you want to
recover automatically. Recovery is off by default. When enabled, the default
is three retries, ten seconds apart. Choose 1–10 retries and a delay of
1–3,600 seconds before each retry, including the first.

- A failed listener start, including automatic startup, can trigger recovery.
  Invalid settings and conflicts with another saved profile need manual correction.
  A failed restart that leaves the old listener running does not trigger recovery.
- Three consecutive listener accept failures cause MonsterCore to stop and drain
  the failed listener. A normal client disconnect does not count. Recovery uses
  the last attempted session settings, including temporary limits. Clients must
  reconnect. Unrelated services continue running.
- **Services** shows the countdown. **Logs** records the failure, attempts and
  outcome. **Cancel retry**, **Stop All** and closing MonsterCore cancel pending
  retries. **Start All** skips waiting services. Changing network or recovery
  settings during a countdown cancels that retry.
- Short-lived restarts count toward the same retry limit. Five minutes of stable
  operation restore the budget. After exhaustion, fix the cause and start the
  service manually. The app checks recovery once per second while running.
  It cannot relaunch itself after the application exits.

Profiles with recovery enabled include a new JSON field. Disable recovery
and save before opening those profiles with version 1.1.0.

### Sidebar Settings

Application preferences and the primary TCP profile still share
`%LOCALAPPDATA%\MonsterCore\settings.json`. **Export backup** includes the
current preferences draft and saved primary TCP profile. Additional profiles
are separate. **Import** and **Defaults** here affect only application and
logging preferences after Save. To restore the primary TCP fields too, import
the same backup under **Services → Configure** for the primary server.

- Logging controls the minimum severity, Debug override, log folder and
  retention. Review these before saving imported settings. Older dated
  MonsterCore logs in that folder are eligible for cleanup on the next write.
- Application controls starting minimized, minimizing to the notification area
  and confirmation when closing a running server. Double-click the tray icon
  to restore. Closing the window exits the app.

The app keeps invalid JSON beside the settings file with an .invalid- suffix
and starts offline with defaults. If a file cannot be read, a warning appears.
Keep exports private if they include machine paths or network addresses.

## Limits and statistics

Before starting, choose Max clients (1 to 10,000, default 100) and Idle timeout
(0 to 86,400 seconds, default 0 disables it). Each read restarts the idle timer.
Connections over the limit are closed before the greeting. A TCP connect can
therefore succeed briefly even when the application rejects the client.
The grid and logs show the first eight hexadecimal digits of the internal GUID.

Accepted, peak, rejected, and transferred bytes cover the current run, including
disconnected clients. They remain visible after Stop until the next successful
start. Rates measure application bytes over the latest sampling interval.
CPU is the app's share of all logical processors and memory is its working set.
The local address display prefers routed Ethernet or Wi-Fi. In all-interface mode it is a best guess
on PCs with multiple adapters and does not change the listener binding.

## Automated checks

After setup, double-click Run-MonsterCore-Tests.cmd in the
solution folder or run `dotnet run --project MonsterCore.Tests` from the solution folder.
The executable test suite requires no additional test packages. It uses an
ephemeral loopback port, independent of the desktop app. It tests validation,
port reuse, handler shutdown, rejection, timeout, counters, and live TCP
connections. A SKIP means the live test could not run. Failures exit nonzero.

## Test client

Launch MonsterCore.App and choose Services, select a server and click Start. In a separate terminal run
`dotnet run --project MonsterCore.TestClient`. Connect to 127.0.0.1 on port 42000.
Choose 1 to 10 clients on loopback, or one client for another IP. The client
shows combined session totals and individual connection events. Each connection
receives MONSTERCORE/1.2.0 plus LF (18 bytes). Send to all writes UTF-8 plus LF
to every active connection. Check Received on the server after a second.
The server counts incoming data without echoing or saving it. Disconnect Selected
on the server closes one client. Disconnect on the test client closes all.
Client event history is in memory only (500 entries).

## Server diagnostics

By default daily files are in Logs beside MonsterCore.App.exe. Use Folder to open them.
By default files dated more than 14 days ago are removed on the first write of the day.
Move logs you want to keep before cleaning build output. If file logging fails,
look for a warning in the log panel. Debug adds Debug and Trace for this run.
Select an exact level or search by text or short client ID. Copy uses selected
rows or all matching rows. Clear removes visible entries from memory only.
Export writes visible events from the most recent 1,000 entries.
Review IP addresses, paths and exceptions before sharing a report.

## Basic network test

1. Start MonsterCore on port `42000`.
2. From another PowerShell window on the same PC:

```powershell
$client = [System.Net.Sockets.TcpClient]::new("127.0.0.1", 42000)
$stream = $client.GetStream()
$reader = [System.IO.StreamReader]::new($stream)
$reader.ReadLine()
```

Expected response:

```text
MONSTERCORE/1.2.0
```

Keep `$client` open and the UI should show one active connection. Close it with:

```powershell
$client.Close()
```

## Important

This first build is a local TCP host foundation. It does **not** yet configure Windows Firewall, router port mappings, authentication, TLS, or internet-facing access. Those will be added deliberately after the local host is stable.

