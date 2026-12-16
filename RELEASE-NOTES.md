# MonsterCore 1.1.0

Run multiple TCP servers in one Windows app. Each server has its own address, port, connection limits and startup preferences.

- Use **Services** to add and configure servers. **Start All** starts stopped servers, **Stop All** stops running servers and **Restart All** restarts only the servers already running.
- Check combined traffic, capacity and health on **Dashboard**.
- Search **Clients** across servers and disconnect a selected connection.
- Filter **Logs** by server, level and text before copying or exporting.

## Install or upgrade

Download **MonsterCore-1.1.0-win-x64.zip** and its **.zip.sha256** checksum. Verify the ZIP, extract it to a writable folder and launch **MonsterCore.exe**. The .NET runtime is included. Close the previous version first. Saved settings carry over, including automatic startup.

For local testing, choose **This PC only** under Network. Added profiles use this setting by default. A fresh primary server defaults to all IPv4 interfaces on port 42000. Clients that check the greeting should expect `MONSTERCORE/1.1.0` followed by a newline.

The Windows binaries are unsigned. Use trusted networks only. This release provides plain TCP without authentication or TLS.
