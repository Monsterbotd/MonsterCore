# MonsterCore 1.0.0

MonsterCore's first stable release supports local TCP hosting on Windows x64.

## Get started

Download MonsterCore-1.0.0-win-x64.zip from the release assets. Extract it to a writable folder and launch MonsterCore.exe. The package includes the .NET runtime. Existing MonsterCore settings carry over, including automatic startup.

For local testing, select **Settings > Network > This PC only** and use MonsterCore.TestClient.exe to connect to 127.0.0.1 on the configured port. The default port is 42000. The server sends MONSTERCORE/1.0.0 followed by a newline.

## Included

- TCP listener with connection limits, idle timeouts, per-client counters and graceful shutdown.
- Live CPU, RAM and traffic charts, searchable logs and diagnostic exports.
- Saved profiles, adapter selection and optional startup when the app opens.
- Standalone test client, quick checks, a 30-minute stability test and SHA-256 checksums.

## Scope

The Windows executables are unsigned. The default listener binds to all local IPv4 interfaces. Use this release on trusted networks only. Authentication and TLS are not included.
