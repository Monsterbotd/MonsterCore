# MonsterCore 1.2.0

MonsterCore can now retry failed TCP services automatically while the app is open. Each service has its own retry settings.

## What's new

- **Services → Add Service** guides you through naming a TCP server, choosing network settings and reviewing the configuration.
- **Services → Configure** separates TCP settings from shared application and logging preferences. **Live vs saved** shows which settings will change on restart.
- **Configure → Recovery** enables automatic retries. The default is three retries, ten seconds apart. Five minutes of stable operation reset the retry count. Cancel a retry from Services or choose Stop All.
- Restart and recovery now handle renamed services correctly. Pending retries reserve temporary endpoints within MonsterCore. Cancelling a retry clears its failure indicator.

## Install or upgrade

1. Download **MonsterCore-1.2.0-win-x64.zip** and **MonsterCore-1.2.0-win-x64.zip.sha256** from Assets. Verify the ZIP using SHA-256.
2. Close the old app, back up your profiles and extract the ZIP to a writable folder.
3. Launch **MonsterCore.exe**. The Windows x64 package includes the .NET runtime, test client and test scripts.

Existing 1.1.0 profiles and automatic startup settings carry over. Recovery is off by default. Disable recovery and save before reopening a profile in 1.1.0. Clients that check the TCP greeting should expect `MONSTERCORE/1.2.0` followed by a newline.

The binaries are unsigned. Use trusted networks only. TCP traffic has no authentication or TLS. For local testing, choose **Services → Configure → Network → This PC only**.
