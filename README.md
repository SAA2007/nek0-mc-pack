# nek0 Vanilla+ SMP — Client Modpack & Auto-Updater

Hands-free modpack installer, auto-updater, and dynamic server-path syncer for the **nek0 Pure Vanilla+ SMP** (`Fabric 1.21.1`, Loader `0.20.1`).

## Quick Setup (30 Seconds)

1. In **SKlauncher 4**, create a **Fabric `1.21.1`** instance with Fabric Loader **`0.20.1`** (`>= 0.18.0` required for controller support).
2. Download **[`nek0-updater.exe`](https://github.com/SAA2007/nek0-mc-pack/releases/latest/download/nek0-updater.exe)** from Releases.
3. Close SKlauncher, double-click `nek0-updater.exe`:
   - Select your Fabric `1.21.1` instance (auto-detected).
   - Pick **Friends (i5/i7)** or **Special RTX**.
   - Click **Install / Update Modpack**.
4. Open SKlauncher and click **Play**. From now on, `nek0-updater.exe` automatically checks for mod/server-IP updates before Minecraft starts (~1 second when already up to date).

## Two Server Paths in Multiplayer
- **`nek0 SMP — Uni Direct`**: Direct campus LAN / hostel connection (lowest ping; automatically uses `10.42.0.1:25565` when on `F-06` Wi-Fi or the Pi 5's live campus IP).
- **`nek0 SMP — Outside Uni (Proxy)`**: `mcgraw-necessary.tun.ply.gg` (Playit.gg tunnel — works from home or mobile hotspot).

## Open Source & Transparency
The entire Windows updater source code is right here in [`updater/Program.cs`](updater/Program.cs) (~500 lines of C# targeting .NET Framework 4.8). It never deletes your `options.txt`, extra personal mods, or other servers in `servers.dat`, and exits cleanly so you can still launch Minecraft even if offline.
