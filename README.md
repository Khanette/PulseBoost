# ⚡ PulseBoost

**Lightweight, standalone Windows game performance optimizer, RAM/CPU bottleneck solver, disk cleaner, startup manager, and floating desktop gadget.**

Built natively with **.NET 9 WPF + Win32 P/Invoke** — zero third-party dependencies, sub-500 KB single-file executable, minimal RAM footprint, and full **English / Turkish (EN ⇄ TR)** live language switching.

---

## ✨ Features

### ⚡ One-Click Turbo Boost & Real-Time Telemetry
- **Standby RAM & Working-Set Purge:** Uses native Win32 APIs (`NtSetSystemInformation` & `EmptyWorkingSet`) to flush Windows Standby List and trim idle background apps while keeping your active game untouched.
- **CPU Priority & Power Plan Switching:** Switches to **High / Ultimate Performance**, raises active game priority to `High`, throttles heavy background processes to `BelowNormal`, and restores everything cleanly in 1 click.
- **0.5 ms High-Precision System Timer:** Activates `NtSetTimerResolution` during Boost to reduce micro-stutter and improve frame-time consistency, then releases it when returning to Normal Mode.
- **Live Hardware Telemetry:** Real-time CPU %, RAM (GB), **NVIDIA GPU % / °C / VRAM** (via native `nvml.dll`, zero process spawning), Disk C: %, live Ping (`ms`), and dual sparkline charts.

### 🖥️ Floating Desktop Gadget & System Tray
- Frameless, translucent, draggable floating widget that remembers its desktop position, stays hidden from `Alt+Tab`, supports **Always on Top** pinning and adjustable opacity, and offers 1-click **⚡ Boost**, **🧠 RAM Clean**, and **🧹 Quick Junk Clean**.
- Minimizes cleanly to the **System Tray** and optionally starts with Windows via an elevated Scheduled Task (no UAC prompt at logon).

### 🧠 Smart Auto RAM Guard (ISLC Mode) & Auto Game Detection
- Automatically purges Standby RAM silently in the background whenever free memory drops below your chosen threshold (e.g., `2048 MB`).
- Detects launched games from a customizable `.exe` list, enables Turbo Boost automatically, and restores normal system settings when the game closes.
- Customizable **Process Blacklist** (with built-in protection for critical Windows system & anti-cheat processes).

### 🌐 Network Optimizer, Windows Game Tweaks & Service Pauser
- **Live Ping & Fast DNS Switcher:** Flush DNS cache and switch between **Cloudflare (`1.1.1.1`)**, **Google (`8.8.8.8`)**, **Quad9 (`9.9.9.9`)**, or **Automatic (DHCP)** in 1 click.
- **Reversible Windows Gaming Tweaks:** Windows Game Mode, Xbox Game Bar / DVR recording toggle, instant **Mouse Acceleration** disable, HAGS status/toggle, and Multimedia Network Throttling.
- **Temporary Service Pauser:** Pause selected heavy services (`SysMain`, `WSearch`, `DiagTrack`, etc.) during Boost and auto-restart them on restore.

### 🧹 Safe Disk Cleaner & 📦 Large File Hunter
- Scans and cleans `%TEMP%`, `C:\Windows\Temp`, Windows Update / Delivery Optimization cache, CrashDumps / WER reports, Browser caches (never touches passwords/cookies), Recycle Bin, and optional GPU shader cache.
- **Large File Hunter:** Scans any drive for files larger than `100 MB` – `1 GB`, lets you inspect their folder, or safely move them to the **Recycle Bin**.

### 🚀 Windows Startup Apps Manager
- Lists all Registry (`HKCU` / `HKLM` 64-bit & 32-bit) and Startup Folder entries.
- Enables/disables items using Windows' official `StartupApproved` registry mechanism — **100% synced with Windows Task Manager** without deleting entries.

---

## ⌨️ Global In-Game Hotkeys

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + Shift + B` | Run Turbo Boost |
| `Ctrl + Shift + R` | Clean RAM Only |
| `Ctrl + Shift + G` | Show / Hide Desktop Gadget |

*(Can be toggled on/off anytime in **Settings & Gadget**.)*

---

## 🛠️ Build from Source

### Requirements
- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) (with Windows Desktop workload)

### Single-File Release Build
```powershell
.\build.ps1
```
Or manually:
```powershell
dotnet publish PulseBoost.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o publish
```
Output: `publish\PulseBoost.exe`

---

## 🛡️ Transparency & Safety
- **100% Native & Open:** Zero external NuGet packages, zero background telemetry, zero closed binaries.
- **Administrator Privileges:** Requested via `app.manifest` solely for Windows Standby RAM purging, Power Plan switching, `C:\Windows\Temp` cleanup, Service pausing, and DNS/Startup management.
- **Protected System Processes:** Core Windows services, GPU drivers, and anti-cheat processes are strictly protected from being closed or blacklisted.

---

## 📄 License
Licensed under the [MIT License](LICENSE).
