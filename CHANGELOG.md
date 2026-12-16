# MonsterCore changelog

## Unreleased

No changes yet.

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
