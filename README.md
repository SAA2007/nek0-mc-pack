# nek0 Vanilla+ SMP — Client Modpack & 1-Click Auto-Updater

Hands-free 1-click installer, auto-updater, and dynamic server-path syncer for the **nek0 Pure Vanilla+ SMP** (`Fabric 1.21.1`, Loader `0.20.1`).

## 1-Click Setup (No Manual Steps!)

1. Make sure **SKlauncher 4** is installed (and Minecraft is closed).
2. Download **[`nek0-updater.exe`](https://github.com/SAA2007/nek0-mc-pack/releases/latest/download/nek0-updater.exe)** from Releases and double-click it.
3. It automatically detects your **GPU** (RTX vs i5/i7) and **RAM** (4–8 GB + Generational ZGC), then click **Auto-Setup & Open SKlauncher**:
   - Closes SKlauncher cleanly if open.
   - Auto-creates a **`nek0 Vanilla+ SMP` (`Fabric 1.21.1` / Loader `0.20.1`)** instance (or updates your existing one).
   - Installs all mods, shaders (on RTX), FPS counter, controller support, and conflict-free keybinds.
   - Registers the pre-launch hook and reopens SKlauncher.
4. Click **Play** in SKlauncher! From now on, `nek0-updater.exe` automatically checks for mod and server-IP updates before Minecraft starts (~2 seconds when up to date).

## Two Server Paths in Multiplayer
- **`nek0 SMP — Uni Direct`**: Direct campus LAN / hostel connection (lowest ping; automatically uses `10.42.0.1:25565` when on `F-06` Wi-Fi or the Pi 5's live campus IP).
- **`nek0 SMP — Outside Uni (Proxy)`**: `mcgraw-necessary.tun.ply.gg` (Playit.gg tunnel — works from home or mobile hotspot).

## Open Source & Transparency
The entire Windows updater source code is right here in [`updater/Program.cs`](updater/Program.cs) (C# targeting .NET Framework 4.8). It never deletes your `options.txt`, extra personal mods, or other servers in `servers.dat`, and exits cleanly so you can still launch Minecraft even if offline.
