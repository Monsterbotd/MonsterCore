# MonsterCore changelog

## Unreleased

- **Check setup** on Hosting validates the selected service's saved settings against available adapters and flags pending restarts or missing client authorization.
- **Export diagnostics** saves a per-service report with live and saved settings, setup findings, and recent warnings and errors.

- Hosting shows the selected TCP listener, access warnings, active temporary blocks and security totals. Copy a running endpoint or check public IPv4 on demand and supply a separate external port.

- Connection protection limits simultaneous clients, attempts and incoming bandwidth per source IP. Oversized messages and rate violations trigger temporary blocks. Public mode requires protection and defaults to a five-minute idle timeout.
- Configure TLS handshake timeouts and compare active protection settings with saved values before restarting.

- New profiles default to loopback. Choose Local, LAN or Public in the service wizard and Network tab. Existing non-loopback profiles retain their binding under Legacy.
- LAN enforces the selected private subnet alongside custom IP rules. Public requires a specific adapter and mutual TLS with Windows trust.
- Refresh adapters, check outgoing IPv4 through ipify on demand and review firewall and router guidance.
- The development TCP greeting is now `MONSTERCORE/1.4.0` followed by a newline.

## [1.3.0](https://github.com/Monsterbotd/MonsterCore/releases/tag/1.3.0)

### Security and authentication

- Security shows active TLS and plain sessions, failed handshakes, address denials and client certificate expiry warnings by service.
- Name certificates, see last connections and revoke or restore access in Security. Revoking a certificate disconnects its sessions immediately on that service.
- Clients displays the negotiated protocol, authentication status and searchable identity.
- Settings > Logging can display incoming UTF-8 messages in Logs. File and report inclusion is a separate opt-in. Both options default to off.
- Services can require mutual TLS with up to 64 authorized client certificates. Existing profiles keep plain TCP.
- Select certificates from the current user's Windows Personal store or generate a 30-day pair for loopback tests.
- Per-service IPv4 allowlists and blocklists apply before the greeting. TLS listeners limit failed handshakes by source IP.
- Use the Security filter in Logs to review authentication and access decisions.

### Compatibility and fixes

- TCP clients that validate the greeting must accept `MONSTERCORE/1.3.0` followed by a newline.
- Stale profile saves and deletions now stop before overwriting another instance's changes.
- Recovery retains the previous session's TLS and IP rules. Message contents follow the Information logging threshold.
- The extended test repeats TLS, revocation, reconnect and logging checks and reports missing live TCP coverage with exit code 2.
- Selected rows in Security, Clients, Services and Logs now use dark teal. Status text stays readable on selection, and zero security counts use a neutral color.

## [1.2.0](https://github.com/Monsterbotd/MonsterCore/releases/tag/1.2.0)

### Changes

- Restart and recovery use the current service name while retaining session network settings. Reusing a former name no longer blocks either operation.
- While a retry is pending, MonsterCore keeps other services from using its temporary endpoint. Cancelling recovery clears the related dashboard failure.
- Optional per-service TCP recovery retries failed starts and listener failures with a configurable delay and retry limit. Services shows the countdown and allows cancellation. Logs record attempts and outcomes.
- **Services → Configure** opens General, Network and Live vs saved pages for the selected TCP service. Copy active listener values into a draft without restarting.
- Sidebar **Settings** now controls application and logging preferences. Each editor imports only its own fields from a backup.
- **Services → Add Service** guides you through choosing a service type, configuring its network settings and reviewing the draft before saving.
- A built-in service catalog creates a separate TCP listener for each existing profile.
- Services can use their own configuration types. Passing the wrong settings to a running service leaves its connections intact.
- TCP listeners send `MONSTERCORE/1.2.0` as the TCP greeting.

## [1.1.0](https://github.com/Monsterbotd/MonsterCore/releases/tag/1.1.0) — 2026-12-16

### Added

- Clients lists all live TCP connections with server names, listening ports, per-client traffic, search and an independent server filter. Disconnect Selected targets the connection shown beside the button.
- Dashboard opens with combined TCP traffic, running servers, active clients, capacity, app uptime and health warnings. Overview still shows the selected server.
- **Start All**, **Stop All** and **Restart All** on Services. Restart All applies pending changes to running servers and leaves stopped servers offline. If one operation fails, the remaining servers still get their turn.
- Filter Logs by server, severity and search text together. Export and Clear act on visible entries only. Clear leaves saved log files untouched.
- Create and manage multiple named TCP servers. Each has its own address, port, connection limit, idle timeout and startup preference.
- Select a server to inspect its clients, counters and network traffic. Shared logs identify each server by name.
- New profiles default to local-only connections. MonsterCore checks for duplicate names and overlapping addresses and ports before saving.
- The Services page shows the TCP listener's address, port, client limit, uptime, idle timeout and startup preference.
- Start, stop or restart TCP from Services. Restart applies pending network settings and asks for confirmation when clients are connected.
- The TCP greeting is now `MONSTERCORE/1.1.0`.

### Fixed

- Restarting on a different port now keeps the original server and clients connected if the new port is unavailable.
- Settings export protects the primary settings file and the folder containing additional server profiles.
- Editing a description or logging preference preserves temporary network settings. Start All reports invalid session input on Dashboard.

## [1.0.0](https://github.com/Monsterbotd/MonsterCore/releases/tag/1.0.0) — 2026-12-15

First stable release for Windows x64. The ZIP includes the .NET runtime.

### Added

- Start and stop a TCP server, choose a port and IPv4 interface, and set connection limits and idle timeouts.
- View uptime, connected clients and bytes transferred per client. Disconnect individual clients or close all connections during shutdown.
- Monitor CPU, memory and network traffic with live charts. Search logs and export diagnostics.
- Save server settings and optionally start the listener when MonsterCore opens.
- Test connections with the bundled desktop client, automated checks and a 30-minute stability test.

### Changed since the ServerHost previews

- MonsterCore imports existing ServerHost settings on first launch and preserves the original profile, including its automatic startup preference.
- The TCP greeting is now `MONSTERCORE/1.0.0` followed by a newline. Update clients that check for the old greeting.

### Fixed

- Server shutdown waits for client disconnect callbacks to finish.
- Locked log files no longer interrupt cleanup of other expired logs.
- The stability test now reports managed memory samples more reliably.

### Known limitations

The server listens on all local IPv4 interfaces by default and has no authentication or TLS. For local testing, select **Settings > Network > This PC only**. The Windows executables are unsigned.
