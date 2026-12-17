# MonsterCore 1.3.0

You can now require a client certificate for each TCP service and manage access from **Security**. Existing services keep their plain TCP settings until you enable mutual TLS and restart them.

## What's new

- **Services > Configure > Network** lets you require mutual TLS, authorize up to 64 client certificates and set IPv4 allowlists and blocklists. TLS services limit repeated failed handshakes by IP.
- **Security** shows active sessions, failed handshakes and certificate expiry warnings. Name a client, check its last connection or revoke access to disconnect its sessions on that service.
- **Settings > Logging > Log Message Contents** displays incoming UTF-8 messages. Including them in files and reports requires a separate opt-in. Both options start off.
- Recovery keeps the active session's TLS and IP rules. MonsterCore also checks for profile changes from another instance before saving or deleting.

## Install or upgrade

1. Download **MonsterCore-1.3.0-win-x64.zip** and **MonsterCore-1.3.0-win-x64.zip.sha256**. Compare the ZIP's SHA-256 hash with the checksum.
2. Close MonsterCore, back up `%LOCALAPPDATA%\MonsterCore` and extract the ZIP into a new writable folder. Restore your backup if you return to an older version.
3. Run **MonsterCore.exe** on Windows x64. The unsigned package includes the .NET runtime, test client and test scripts. Existing automatic startup settings carry over.

Clients that check the greeting should expect `MONSTERCORE/1.3.0` followed by a newline. Plain TCP has no encryption or client authentication.

## Try mutual TLS locally

Select **This PC only**, enable **Require mutual TLS** and choose **Create local test pair**. Save and restart the service. In the test client, select **Refresh**, choose the matching **Local pair** and connect to the service port. The test certificates expire after 30 days. For connections between machines, use trusted certificates and leave **Local test trust** off.
