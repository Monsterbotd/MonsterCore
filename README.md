# MonsterCore 1.4.0-dev

[Changelog](CHANGELOG.md) · [Download the latest release](https://github.com/Monsterbotd/MonsterCore/releases/latest)

Windows server-hosting foundation built with C#, WPF, .NET 10, the .NET Generic Host, and an asynchronous TCP listener.

TCP is the only built-in service. This development build adds hosting modes
to the service wizard and Network tab. The latest stable release is 1.3.0.

Before upgrading, close MonsterCore and back up `%LOCALAPPDATA%\MonsterCore`.
Restore that backup if you roll back. Older versions may reject newer fields.
Clients that check the greeting must expect `MONSTERCORE/1.4.0` followed by a newline.

Open MonsterCore.sln or run setup.ps1 from the repository root.
The first launch imports existing ServerHost preferences, including automatic
startup. The original profile remains untouched.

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

## Hosting dashboard

Use the same service dropdown on **Overview** and **Hosting**. Switching pages keeps the selected service.
**Configure** opens its saved settings from either page. The listener card uses
the live address and TCP port while running. Stopped services show saved settings.
A pending change appears separately until restart. Copying requires an active
listener on an available, specific address.

Select **Check setup** to validate the selected service's saved settings against
the adapters available on this PC. The results flag adapter and LAN subnet
issues, pending network changes, and Public profiles with no authorized client
certificates. Verify reachability separately with a client on the intended network.

Select **Export diagnostics** to save a text report for the selected service.
It includes live and saved network settings, saved setup findings, and up to 25
recent warnings and errors from that service. The report can contain IP addresses
and paths from the logs.

**Blocked IPs** counts active temporary blocks from connection protection.
**Rejected** counts rejected connections since app launch, including failed TLS
handshakes. The TLS card shows those failures separately. Open **Security logs**
to review decisions for the selected service.

**Check public IPv4** uses the same optional ipify lookup as Network configuration.
The dashboard clears results after five minutes, when switching services or when
leaving the page. For Public hosting, enter an external port only if your router
maps a different port. **Copy public address** copies an unverified candidate.
It never changes the listener, firewall or forwarding rules. A successful lookup
cannot confirm inbound access. No external reachability probe runs.

## Network configuration

Open **Services > Configure > Network** or add a TCP service. Restart a running
service after saving network changes. **Live vs saved** compares the modes.

| Hosting mode | Listening address | Access |
| --- | --- | --- |
| Local | 127.0.0.1 | This PC only. Local test certificates are available here. |
| LAN | A private IPv4 adapter | Only private source addresses in the selected subnet, subject to your allow and block lists. |
| Public | A specific adapter on this PC | Requires Windows-trusted mutual TLS and authorized client certificates. |

**Refresh adapters** updates the choices. A missing adapter address stops startup.
LAN recalculates the subnet at each start. VPNs, proxies and routers that rewrite
source addresses can affect which peers appear local. Use mutual TLS to verify identity.

Existing non-loopback profiles display **Legacy** and keep their original binding
and access rules until you change modes. Legacy profiles may listen on all interfaces.
Review them before enabling automatic startup. Back up profiles before editing them
because 1.3.0 cannot load the new Hosting field.

**Check public IPv4** sends an HTTPS request to api.ipify.org only when clicked.
The result identifies the outbound connection and may belong to a VPN or shared
gateway. It does not establish inbound reachability or change the listener.
The firewall and router guidance is informational. Keep this development build
on trusted networks while testing. MonsterCore makes no firewall or router changes.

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
level and search text. **Copy** uses the selection or all visible entries
except live-only messages. **Export** skips live-only messages. **Clear**
removes all visible entries. Clearing the view preserves
hidden entries and files on disk.

Additional profiles live in `%LOCALAPPDATA%\MonsterCore\Services`. Stop an
additional server before removing its profile. Closing MonsterCore stops all
running listeners. Version 1.0.0 hosts only the primary server.

## Current features

- Start/stop TCP listener
- Configurable TCP port
- Configurable IPv4 binding (new profiles default to loopback)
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

For a development checkout, build Release and open
`MonsterCore.Tests/bin/Release/net10.0/Run-Extended-Test.cmd`.
The build copies the script next to the test executable.

Run Run-Extended-Test.cmd in the extracted package for a 30-minute run and a
timestamped text report in %TEMP%. For another duration, use
`dotnet run --project MonsterCore.Tests -c Release -- --soak 60` (minutes).
No running server is needed. The test binds an ephemeral loopback port.

- Twelve simulated sessions stay open while four others connect, exchange
  data and close per cycle. Counts, byte totals and shutdown are checked.
- When loopback is allowed, four TCP clients send data. One reconnects
  every ten cycles. If Windows blocks loopback, the runner continues the other
  checks, prints INCOMPLETE and returns exit code 2.
- Every 30 seconds, a separate in-memory TLS check authenticates test clients,
  sends an encrypted message, revokes and restores access, and reconnects.
  It checks logging levels, exports and live-only privacy using temporary files.
  Look for both the TLS rounds and live TCP bytes in the final PASS lines.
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

### Security dashboard and client identities

Open **Security** to see live authenticated and plain TCP sessions. Pick one
service or view all services. TLS failures and IP or rate-limit denials count
events since launch for the listed services, including earlier runs. Hover
over the denial count for the breakdown. **Security logs** opens matching
events in Logs.

Select a configured certificate, enter a display name and choose **Save name**.
A blank name uses the first 12 digits of the fingerprint. Names apply to one
service. Always check the full SHA-256 fingerprint before changing access.
The **Clients** page shows the name, negotiated transport and authentication
status. Search by name or fingerprint, or select **Manage identity** to open
that certificate in Security. Plain TCP connections have no verified identity.

**Revoke access** disconnects all matching sessions on this service and
blocks new ones immediately. **Restore access** allows new connections
subject to the configured TLS and address checks. No restart is required for
these actions. Removing a certificate from Network deletes its identity and
revocation history. Adding it again grants access. New pins on a running
service require a restart.

The dashboard records the last successful authentication time and client
certificate expiry after a connection. It warns when an observed certificate
has expired or expires within seven days. Timestamps are saved with the
service profile about every 15 seconds and at normal shutdown. Backups can
include names, fingerprints and connection history. Keep them private.

### IP access and security events

In **Services > Configure > Network**, leave **Allow only** empty to accept
any source that is not blocked, or enter exact IPv4 addresses and networks
such as `192.168.1.0/24`. Separate entries with commas. **Block** always
takes priority. Both lists apply to plain TCP and mutual TLS. If you test
locally with an allowlist, include `127.0.0.1`. Save and restart to apply changes.

Under **Logs**, select **Security** to see the transport mode, authenticated
clients, failed handshakes, address denials and throttling. Successful handshakes
log the first 12 hex digits of the client's certificate fingerprint. The existing
log level, retention and server filters apply. Use Information level to see successes.

Each service allows five failed TLS handshakes per source IP in a rolling
60-second window by default. Choose 1 to 100. Later connections from that IP
are denied until a failure ages out. Clients sharing an IP share this budget.
Existing sessions stay connected. Restarting clears the history. If all 4,096
source slots are occupied by recent failures, new sources can be temporarily
denied. This limit does not apply to plain TCP.

### Test mutual TLS on this PC

1. Open a test service in **Services > Configure > Network**. Enable **Require
   mutual TLS**, select **Create local test pair** and review the confirmation.
2. MonsterCore creates two 30-day self-signed certificates with private keys
   in **Current User > Personal** and fills the draft. No trusted roots are added.
   Keep **Local test trust** selected and the address set to **This PC only**.
   Save and start or restart. Note the server fingerprint prefix.
3. Open the test client, choose **Refresh**, then select the **Local pair**
   with the matching server prefix. Enter the service port and connect.
   Check for the 1.4.0 greeting and the authentication event in **Logs**.

Local test trust uses only the selected certificates on 127.0.0.1. There is no
issuer revocation check for these self-signed test certificates. Replace the
pair before it expires. Creating a pair updates the Windows Personal store
immediately, even if you cancel the draft. Once unused, remove the matching
MonsterCore local certificates in `certmgr.msc` under Personal > Certificates.

### Mutual TLS with Windows trust

Existing services and new drafts use plain TCP until you enable mutual TLS.
Plain TCP provides no authentication or encryption. Use loopback for local testing.

1. Obtain separate server and client certificates from a trusted issuer. Use
   server authentication and client authentication certificates respectively.
   The server certificate must cover the DNS name or IP the client verifies.
   Each endpoint needs its own certificate and private key in the running
   Windows user's Personal store. Both machines must trust the relevant issuer
   and be able to check revocation. A fingerprint alone does not establish trust.
2. Get the SHA-256 fingerprint of each public certificate from a trusted source.
   For a DER-encoded .cer file, use `Get-FileHash -Algorithm SHA256 .\certificate.cer`.
   Use the 64 hex digits without separators. Keep private keys on their own machines.
3. Choose **Services → Configure → Network → Require mutual TLS**.
   Select the server certificate or enter its fingerprint. Add 1 to 64 client
   fingerprints, one per line. Use **Add** for locally installed certificates.
   Use **Security > Revoke access** to block a client. Keep **Local test trust** off. Save and
   restart the service. Check **Live vs saved** for the active transport.
   An existing plain listener stays plain until restarted.
4. In the test client, enter the IP and port, select **Mutual TLS**, enter the
   client fingerprint and the server name on its certificate. Leave the name
   empty to verify the IP. Connect and check for the encrypted greeting.

Pending handshakes reserve a client slot until authentication or timeout (default 10 seconds). Only authenticated
clients enter the connected list. Failed handshakes count as rejections and
receive no greeting. There is no fallback to plain TCP. Update fingerprints
and restart the service when replacing certificates. Profiles store fingerprints
only for certificate identity. Older versions cannot load profiles with mutual TLS or IP rules enabled.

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
  the complete last attempted session, including temporary limits, TLS and IP
  rules. Pending network edits wait for a manual restart. The current service
  name and certificate revocations still apply. Clients must reconnect.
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

If another instance changed a profile, a stale save or deletion is rejected.
Reopen MonsterCore to reload the newer file. Running instances do not automatically
share live access decisions. Use one instance to manage a given profile.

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

## Connection protection

Open **Services > Configure > Network > Connection protection**. Public mode
always enforces limits, including for an older Public profile without saved limits.
Other modes can opt in. Saving changes takes effect on the next start or restart.
**Live vs saved** shows the current and upcoming values.

| Setting | Default | Effect |
| --- | ---: | --- |
| Attempts per minute | 30 | Counts connection attempts over a rolling minute after IP and TLS failure checks. |
| Clients per IP | 5 | Includes pending TLS handshakes. Excess connections are refused before the greeting. |
| Receive rate | 1,024 KiB/s | Shared across sessions from one IP, with a one-second burst allowance. |
| Message size | 64 KiB | Counts incoming bytes before each LF, including any CR, even across reads with logging off. |
| Temporary block | 60 seconds | Applies to excess attempts, receive rate or message size. |
| TLS timeout | 10 seconds | Ends a stalled handshake and releases its slot. |

Protection uses the source IP visible to each service. Clients sharing a router
or proxy may share a budget. The receive limit applies to incoming application
data after TLS processing. It disconnects clients over budget. A stream without
line feeds counts as one message. The separate 2,048-byte log display limit still applies.

During a temporary block, new attempts are rejected and existing sessions from
that address close on their next incoming data. Retrying during a block does
not extend it. Earlier attempts still count until they age out of the one-minute
window. The listener keeps at most 4,096 source records and refuses new sources
when full until inactive entries expire. Restarting clears this temporary history.
See **Logs > Security** for events and **Security** for totals.

## Limits and statistics

Before starting, choose Max clients (1 to 10,000, default 100) and Idle timeout
(0 to 86,400 seconds). Zero uses 300 seconds in Public mode and disables the timeout otherwise. Each read restarts the idle timer.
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
receives MONSTERCORE/1.4.0 plus LF (18 bytes). Send to all writes UTF-8 plus LF
to every active connection. Check Received on the server after a second.
The server counts incoming bytes without echoing them. Message logging is off by default. Disconnect Selected
on the server closes one client. Disconnect on the test client closes all.
Client event history is in memory only (500 entries).

## Log Message Contents

In **Settings > Logging**, enable **Log Message Contents** and save. This
applies to all services and connected clients immediately. In **Logs**, turn
off **Security** and choose **All levels** or **Information**. Send a new
message from the test client and look for `[Received] [client ID]`.
Received messages use Information level. Higher minimum levels suppress them
unless Debug overrides the level. Debug alone never enables message logging.

Live-only messages stay out of daily files, reports and bulk clipboard copies.
You can explicitly select and copy them. Switching capture off clears live-only
entries. **Include message contents in log files and exports** applies only to
new messages. Previously saved files remain on disk. TLS messages appear as
decrypted text, so avoid capturing credentials or other private information.

The server reads nonempty UTF-8 lines ending in LF or CRLF, plus any final
text when the peer closes cleanly. It escapes control characters and replaces
invalid UTF-8, null-containing lines and lines over 2,048 bytes with notices.
Changing modes discards an unfinished line. Importing a backup leaves message
capture off until explicitly enabled.

## Server diagnostics

By default daily files are in Logs beside MonsterCore.App.exe. Use Folder to open them.
By default files dated more than 14 days ago are removed on the first write of the day.
Move logs you want to keep before cleaning build output. If file logging fails,
look for a warning in the log panel. Debug adds Debug and Trace for this run.
Select an exact level or search by text or short client ID. Copy uses selected
rows or all matching rows except live-only messages. Clear removes visible entries from memory only.
Export writes visible events from the most recent 1,000 entries, excluding live-only messages.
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
MONSTERCORE/1.4.0
```

Keep `$client` open and the UI should show one active connection. Close it with:

```powershell
$client.Close()
```

## Important

MonsterCore does not configure Windows Firewall or router port mappings. Keep development listeners on trusted networks. Mutual TLS authenticates TCP clients and does not add a password to the desktop app.

