<div align="center">

<img src="assets/hero.jpg" alt="Anticheat Manager Hero Banner" width="100%" />

<br />
<br />

# ✦ AnticheatManager

### Competitive Anticheat, VBS/HVCI & BIOS Switcher for Windows

One-click control over **BIOS virtualization**, **Windows VBS / HVCI**, and **kernel anticheat services** — built in **WinUI 3** with a true OLED-black interface and safe, reversible state management.

<br />

[![Download Latest Release](https://img.shields.io/badge/Download-Latest%20Release-38BDF8?style=for-the-badge&logo=github&logoColor=09090B&labelColor=F4F4F5)](https://github.com/neonekki/AnticheatManager/releases/latest)
![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20(x64)-09090B?style=for-the-badge&logo=windows11&logoColor=38BDF8&labelColor=131318)
![.NET](https://img.shields.io/badge/.NET-8.0-09090B?style=for-the-badge&logo=dotnet&logoColor=A78BFA&labelColor=131318)
![WinUI 3](https://img.shields.io/badge/WinUI-3%20OLED-09090B?style=for-the-badge&logoColor=34D399&labelColor=131318)
![License](https://img.shields.io/badge/License-GPLv3-09090B?style=for-the-badge&logoColor=FBBF24&labelColor=131318)

<br />

[Download](#-download) · [Profiles](#-one-click-profiles) · [Features](#-core-capabilities) · [Architecture](#-architecture) · [Build](#-building-from-source) · [Safety](#-safety--limitations)

</div>

---

## 📦 Download

Grab the latest Windows x64 build from the [**Releases page**](https://github.com/neonekki/AnticheatManager/releases/latest). It needs the [.NET 8 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0).

1. Download **`AnticheatManager-win-x64.zip`** and extract it anywhere.
2. Run **`AnticheatManager.exe`** *(prompts for Administrator rights to manage kernel services and DeviceGuard settings)*.
3. *(Optional)* For AMI Aptio runtime BIOS writes, place `SCEWIN_64.exe`, `amifldrv64.sys`, and `amigendrv64.sys` into a `tools\` folder next to `AnticheatManager.exe`.

---

## ⚡ One-Click Profiles

Switch your entire machine between daily max-FPS gaming and strict competitive anticheat configurations in a single click — with a clear confirmation summary before anything is touched.

| Profile | Target Use | VBS + HVCI | BIOS (IOMMU, SVM, NX) | FACEIT AC | Riot Vanguard |
| :--- | :--- | :---: | :---: | :---: | :---: |
| **Normal** | Daily use & maximum FPS | `OFF` | `OFF` | `OFF` | `OFF` |
| **FACEIT** | Competitive CS2 | `ON` | `ON` | `ON` | `OFF` |
| **Valorant** | Riot Vanguard *(security follows `VALSEC`)* | `VALSEC` *(OFF by default)* | `VALSEC` | `OFF` | `ON` |

- Profiles never change the other anticheats. Use their switches in the Anticheats card.
- BIOS, Windows and anticheat changes run at the same time. The activity log shows how long each profile took.

> [!TIP]
> **About `VALSEC` (Valorant Security):** By default, the **Valorant** preset leaves VBS/HVCI off for maximum FPS while keeping Vanguard active. If your account is flagged and Vanguard explicitly requires virtualization security, turn on **Security on in Valorant profile** in *Settings & Data* and the Valorant preset will enable it automatically.

---

## ✨ Core Capabilities

- **Windows Security Suite (No BCD Edits)**
  - Toggles **VBS** (`EnableVirtualizationBasedSecurity`) and **HVCI / Memory Integrity** (`HypervisorEnforcedCodeIntegrity`) via the Windows registry.
  - Queries live enforcement state through CIM (`Win32_DeviceGuard`) and automatically detects when a **reboot is required** for live state to match saved settings.
  - **Boot Configuration Data (BCD) is never modified.**
- **Reversible Anticheat Service Manager**
  - Cleanly stops and disables **FACEIT AC** and **Riot Vanguard (`vgc` / `vgk`)** or restores them without uninstalling anything.
  - Snapshots original `Start` registry values to JSON before disabling so re-enabling restores your exact previous configuration.
- **Tiered BIOS / Firmware Engine (`IBiosBackend`)**
  - Dynamically inspects **IOMMU / Intel VT-d**, **SVM / Intel VT-x**, **NX / XD**, and **Secure Boot** status, adapting labels to your CPU vendor (AMD vs. Intel).
  - Never aborts Windows-side changes if firmware writes are locked or unsupported — falls back gracefully to guided manual steps and a one-click **Reboot to BIOS** helper.
- **Live Activity Log & Diagnostics**
  - Color-coded operation transcript with a **Warnings & Errors** filter, clipboard copy, and persistent `action.log` stored in `%ProgramData%\AnticheatManager`.

---

## 🏗️ Architecture

<div align="center">
  <img src="assets/architecture.jpg" alt="Layered Security Architecture: Firmware, Windows Kernel, Anticheat Services" width="82%" />
</div>

<br />

Anticheat Manager coordinates three independent layers through an MVVM architecture (`CommunityToolkit.Mvvm`). Each layer reports status and handles errors independently so a firmware lock never blocks OS-level or service-level changes.

```mermaid
flowchart LR
    A["BiosBackendResolver"] --> B{"OEM Vendor?"}
    B -- "Lenovo / HP / Dell" --> C["OemWmiBackend\n(Driverless · HVCI-Safe)"]
    C -- "Unavailable" --> D{"SCEWIN_64.exe\nPresent?"}
    B -- "Other / Custom" --> D
    D -- "AMI Aptio NVRAM Writable" --> E["DynamicScewinBackend\n(Dynamic Export / Import)"]
    D -- "Locked / Missing" --> F["ReadOnlyFallbackBackend\n(Telemetry + Manual Steps)"]
```

### Project Layout

```text
src/AnticheatManager/       # The app
├── Models/                 # Profiles, anticheat list, settings
├── Services/               # Anticheat services, Windows security
│   └── Bios/               # BIOS backends: OEM WMI, SCEWIN, read-only fallback
├── ViewModels/             # MainViewModel (CommunityToolkit.Mvvm)
├── App.xaml                # Theme
└── MainWindow.xaml         # Dashboard and activity log
tests/SelfCheck/            # BIOS script checks: dotnet run --project tests/SelfCheck
tools/                      # Optional SCEWIN files (not in the repo)
assets/                     # README images
dist/                       # Your published build (not in the repo)
```

---

## 🛠️ Building from Source

### Prerequisites

- **OS:** Windows 10 (19041+) or Windows 11 (x64)
- **SDK:** [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **IDE / Workload:** Visual Studio 2022 17.8+ with the **Windows application development** workload (or `dotnet` CLI with Windows App SDK NuGet restore)

### Build

```powershell
cd src/AnticheatManager
dotnet build -c Release
```

### Publish (Self-Contained, Unpackaged)

```powershell
dotnet publish src/AnticheatManager -c Release -o dist/AnticheatManager
# Output: dist/AnticheatManager/
```

The published `AnticheatManager.exe` embeds `app.manifest` and requests **administrator privileges** (`requireAdministrator`) to manage kernel services, DeviceGuard registry keys, and firmware interfaces.

### Optional: AMI SCEWIN Tooling

For dynamic NVRAM writes on supported AMI Aptio motherboards, place `SCEWIN_64.exe`, `amifldrv64.sys`, and `amigendrv64.sys` in the `tools\` folder at the repository root before building (excluded from the repo for licensing reasons). Without them, the app still works seamlessly via **OEM WMI** or **Read-Only + Guided Manual Fallback**.

---

## 🧩 Other Anticheats

Besides FACEIT and Vanguard, the Anticheats card lists these and can switch off any that are installed: Easy Anti-Cheat, BattlEye, EA Javelin, Ricochet, Tencent ACE, HoYoverse, NetEase, Denuvo, nProtect GameGuard, XIGNCODE3, Uncheater, Zakynthos, PunkBuster, ESEA, Esportal, EMAC, Akros, EQU8, RedKard, MY.GAMES, Nexon Game Security, AhnLab HackShield, X-Trap, SARD, 4game Frost Guard, Tencent TenProtect, KSophon, Seasun Protect, IronShield and WFSDrv.

Service names mostly follow the public [HWID-Privacy anticheat database](https://github.com/Fundryi/HWID-Privacy/blob/HEAD/app/rust/assets/anticheat-database.json) and [kac-inspector signatures](https://github.com/gmh5225/awesome-game-security/blob/HEAD/archive/saadahmedscse/kac-inspector.txt). Most are not tested on real installs. Anticheats without a service or driver (such as VAC) are not listed.

Turning one off saves each service's original startup type to `C:\ProgramData\AnticheatManager\backup_<name>.json`. To get them back:

- Click **Restore all** in the Anticheats card, or flip the switch back on, then reboot.
- Without the app: run `sc config <service> start= demand` in an admin terminal (`EasyAntiCheat_EOS`, `BEService` and so on).
- Reinstalling or repairing the game also reinstalls its anticheat.

## ⚠️ Safety & Limitations

- **System-level changes:** This tool modifies **BIOS NVRAM** (when enabled and supported), **DeviceGuard registry keys**, and **kernel service `Start` values**. Run only on machines you own.
- **Create a backup first:** Always create a Windows Restore Point and note your current BIOS configuration before applying firmware presets.
- **HVCI & driver blocklist:** Kernel flash drivers (`amifldrv64.sys`) may be blocked by the Windows Vulnerable Driver Blocklist when Memory Integrity (HVCI) is active. Disable *Auto BIOS writes* in the app or use the *Reboot to BIOS* button if your board blocks runtime NVRAM writes.
- **NX / XD:** BIOS toggles change only the BIOS. On many Intel boards, 64-bit Windows will not boot with XD off until it is turned back on in BIOS setup.
- **Group Policy:** if a DeviceGuard policy already exists under `HKLM\SOFTWARE\Policies\Microsoft\Windows\DeviceGuard`, the app updates it too, because policy values override the normal toggles.
- **Power cycle for firmware:** CPU virtualization (`SVM` / `Intel VT-x`) and `IOMMU` changes saved to NVRAM often require a **full power cycle** (shut down, then power on) rather than a warm restart.

---

<div align="center">

GNU General Public License v3.0 · See [LICENSE](LICENSE) for details.

Built with [WinUI 3](https://github.com/microsoft/microsoft-ui-xaml) & [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)

</div>
