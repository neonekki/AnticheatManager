# 🛡️ Anticheat Manager

A modern Windows desktop app (WinUI 3 + .NET 8) that gives you one-click control over the BIOS, Windows security, and anticheat services that games and anticheat software care about — plus a manual fallback for hardware where automatic BIOS writes aren't possible.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6?logo=windows)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)
![WinUI](https://img.shields.io/badge/WinUI-3-00BCF2)
![License](https://img.shields.io/badge/license-MIT-green)

---

## ✨ Features

- **One-click presets** — `Normal`, `FACEIT`, `Valorant`, each with a clear summary of what it changes before applying.
- **Windows-side security toggles** (100% portable, no BIOS needed):
  - BCD hypervisor launch type (`auto` / `off`)
  - VBS + HVCI (DeviceGuard registry)
  - Live status via CIM (`Win32_DeviceGuard`)
- **Anticheat service manager** — enable/disable FACEIT AC and Riot Vanguard with JSON-backed startup restoration.
- **Tiered BIOS management** (`IBiosBackend`) with graceful fallback:
  1. OEM WMI providers (Lenovo / HP / Dell) — driverless, HVCI-safe
  2. Dynamic AMI SCEWIN export/modify/import — no static profile files
  3. Read-only hardware inspection + guided manual fallback with "Reboot to UEFI"
- **Live action log** with filtered view and per-component status cards (BIOS, Windows security, anticheats).
- **VALSEC** flagged-account security mode (configurable per Valorant preset).
- **Reboot helpers** — Reboot Now / Reboot to BIOS.

## 🏗️ Architecture

```
src/AnticheatManager/
├── Models/          # AppSettings, LogEntry, Preset, status models
├── Services/
│   ├── Bios/        # IBiosBackend + implementations
│   ├── WindowsSecurityService.cs
│   ├── AnticheatServiceManager.cs
│   └── SettingsService.cs
├── ViewModels/      # MainViewModel (CommunityToolkit.Mvvm)
└── MainWindow.xaml  # WinUI 3 UI
```

MVVM via `CommunityToolkit.Mvvm`. BIOS backends implement a common `IBiosBackend` interface so the UI never aborts Windows-side changes when firmware writes fail.

## 🚀 Getting Started

### Prerequisites

- Windows 10 19041+ / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/) (restored via NuGet)
- Visual Studio 2022 17.8+ with the **Windows application development** workload

### Build

```bash
cd src/AnticheatManager
dotnet build -c Release
```

### Publish (self-contained, unpackaged)

```bash
cd src/AnticheatManager
dotnet publish -c Release
# Output: src/AnticheatManager/bin/Release/net8.0-windows10.0.19041.0/win-x64/publish/
```

The published `AnticheatManager.exe` requires administrator rights (embedded `app.manifest`).

### BIOS tooling (optional, for AMI backend)

The AMI backend needs `SCEWIN_64.exe` + `amifldrv64.sys` + `amigendrv64.sys` (AMI Aptio tools) placed at the repository root. They are not bundled here for licensing reasons. Without them the app still works via OEM WMI backends or the read-only manual fallback.

## ⚠️ Safety Notes

- This app modifies **BIOS NVRAM, BCD, and kernel service registry keys**. Run only on machines you own.
- Always create a system restore point / BIOS backup before applying presets.
- BIOS writes may be blocked by HVCI / Secure Boot / OEM firmware locks — the app reports these separately and falls back to guided manual steps.
- Kernel drivers (`amifldrv64.sys`) may be blocked by the Windows Vulnerable Driver Blocklist when HVCI is enabled.

## 📄 License

MIT — see [LICENSE](LICENSE).

## 🙏 Acknowledgements

Built on [WinUI 3](https://github.com/microsoft/microsoft-ui-xaml), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet), and the AMI Setup Control Environment (SCEWIN) for dynamic BIOS option discovery.