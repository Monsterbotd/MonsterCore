<p align="center">
  <img width="300" height="300" alt="MonsterCore_Icon_all" src="https://github.com/user-attachments/assets/3bd43361-b49e-47ed-9368-2bf9ee4d895b" />
</p>

<h1 align="center">MonsterCore</h1>
<p align="center">Self-hosted server management made simple.</p>
<p align="center"><strong>1.4.0-dev</strong> · Windows x64 · C# / WPF / .NET 10</p>
<p align="center"><a href="https://github.com/Monsterbotd/MonsterCore/releases/latest">Download stable release</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="https://github.com/Monsterbotd/MonsterCore/issues">Report an issue</a></p>

MonsterCore is a Windows desktop application for hosting, monitoring, and managing multiple TCP servers from a centralized dashboard.

<img width="899" alt="MonsterCore 1.4 redesigned interface" src="https://github.com/user-attachments/assets/5b865a50-e20d-4d75-8e34-4b358b6d74af" />

## What's new in 1.4

- Redesigned graphite interface and animated mascot
- Local, LAN, and Public hosting modes
- Dedicated Hosting dashboard with setup checks and diagnostic exports
- Connection protection with configurable rate limits and temporary IP blocks
- Optional public IPv4 lookup and firewall/router guidance

## Features

- Multi-server management with start, stop, restart, and automatic recovery
- Live performance metrics, client management, and traffic statistics
- Mutual TLS authentication, certificate management, and IP access rules
- Searchable logs, configurable logging, and built-in test client

## Getting started

Download the [latest stable release](https://github.com/Monsterbotd/MonsterCore/releases/latest), extract the Windows x64 ZIP, and launch `MonsterCore.exe`. No separate .NET installation is required for the portable release.

To build 1.4 from source, install the .NET 10 SDK on Windows and run:

```powershell
./setup.ps1
dotnet run --project MonsterCore.App
```

## Hosting notes

Version 1.4 is in development; 1.3.0 is the current stable release. Public mode requires trusted mutual TLS and authorized client certificates. Firewall and router configuration must be handled separately; public IP lookup does not verify inbound reachability. Test on trusted networks and back up `%LOCALAPPDATA%\MonsterCore` before upgrading.

[Detailed configuration and testing guide](https://github.com/Monsterbotd/MonsterCore/blob/485919b619833215820f85ee7e7a70a45ad03a02/README.md)
