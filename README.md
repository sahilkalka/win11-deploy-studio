# Win11 Deploy Studio

A standalone, zero-dependency `.NET Framework 4.8` WPF portable utility for building customized, driver-injected, debloated Windows 11 ISOs and flashing Rufus-speed UEFI Secure Boot USB drives on Windows 10/11 x64.

---

## Key Features

### 1. Custom Windows 11 ISO Builder & Debloater
- **Flexible ISO Source & Edition Export:** Browse a local `.iso`, download directly over HTTPS (with optional SHA-256 verification), or open the official Microsoft download portal. Inspects WIM/ESD editions, highlights the edition matching your current Windows installation, and exports a clean single-edition image (`/Compress:max`).
- **Offline OEM Driver Injection:** Supports both driver `.zip` archives and extracted `.inf` folders. Injects subsystem drivers into `install.wim`, stages boot-critical storage/Wi-Fi/LAN/touchpad/Thunderbolt drivers into `boot.wim` (Index 2), excludes stale uninstall packages (e.g., `1---uninstall*`), provisions companion driver UWP `.appx` packages, and copies OEM `APP\` utilities.
- **Local App & Browser Policy Staging:** Auto-discovers installers in your apps folder (`OfficeSetup.exe` C2R config generation, Chrome Enterprise `.msi`, and custom `.exe`/`.msi` silent switches), enforces Chrome via `OEMDefaultAssociations.xml`, optionally removes Microsoft Edge setup stubs, and runs offline via `SetupComplete.cmd` + `autounattend.xml` (`FirstBoot\PostOobe`).
- **39-Item Provisioned Appx & Capability Debloater:** Searchable multi-checkbox catalog with preset profiles (`Dev Clean`, `Select All`, `Clear All`). Preserves Microsoft Store, `winget`, Terminal, and optional tools unless explicitly selected.
- **System Tweaks & OOBE Customization:** Configure custom Downloads redirect, Developer Explorer defaults (extensions & hidden files), Taskbar **End Task**, Windows Dark Mode, consumer bloat suppression, and optional MSA/TPM/BitLocker unattend overrides.
- **Built-In Validation & Task Popups:** Verifies `oscdimg.exe` UEFI/BIOS boot structure (`efisys.bin`, `bootx64.efi`, `etfsboot.com`), SHA-256 checksums, live progress/ETA logs, and themed completion/failure confirmation dialogs.

### 2. Rufus-Speed Bootable USB Flasher
- **Dual-Partition GPT UEFI + Secure Boot (Default):** Formats USB drives into a fast **1 GB+ FAT32 (`32 KB` clusters)** EFI/boot partition (100% Microsoft Secure Boot–signed bootloader + `boot.wim`) paired with an **NTFS (`64 KB` clusters)** payload partition for unsplit `install.wim` / `install.esd` — completely eliminating slow `dism /Split-Image` overhead.
- **Optional Legacy / Single FAT32 Fallback:** Toggleable single-FAT32 `.swm` split compatibility mode for legacy UEFI firmware or Legacy BIOS/MBR (`NTFS` + `bootsect /nt60`).
- **High-Throughput Pipelined Copier:** Uses asynchronous `4 MB` double-buffered sequential I/O with `FileStream.SetLength` upfront cluster pre-allocation, `SemaphoreSlim(6)` parallel small-file copying, direct handle flushing, and live `MB/s` + ETA telemetry.
- **Hardware Safety & Clean UX:** Automatically excludes internal/system disks (`BusType == USB`), confirms before formatting, validates partition/payload integrity, and offers one-click **Safe Eject USB**.

---

## Requirements

- **OS:** Windows 10 or Windows 11 (x64)
- **Privileges:** Administrator rights (for DISM offline WIM servicing and USB disk partitioning/formatting)
- **Windows ADK Deployment Tools (`oscdimg.exe`):** Required only for building bootable ISOs; includes a one-click in-app **Install ADK** installer if missing.

---

## Build from Source

No Visual Studio or extra SDK download is required — the app compiles cleanly using the built-in .NET Framework 4.8 C# compiler (`csc.exe`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build-App.ps1
```

This generates the single standalone executable `Win11DeployStudio.exe` (~315 KB) with embedded application icon (`Win11DeployStudio\app.ico`) and UAC elevation manifest (`Win11DeployStudio\app.manifest`).

## Releases

Download the pre-built portable `Win11DeployStudio.exe` directly from the **GitHub Releases** page — zero external scripts or runtime dependencies required.

---

## Project Structure

```text
Win11DeployStudio/
├── Program.cs                        # Entry point (--auto-build, --exit-on-complete support)
├── MainWindow.cs                     # Fluent WPF Dark/Light UI, expanders, header actions, dialogs
├── Models/DeployModels.cs            # ISO/USB configs, presets, 39-item DebloatCatalog
├── Services/
│   ├── IsoBuilderService.cs          # 12-step WIM/ESD servicing, drivers, debloat, oscdimg, validation
│   ├── UsbFlasherService.cs          # Fast dual-partition GPT/MBR formatting & pipelined copier
│   └── ProcessRunner.cs              # Async process runner & thread-safe DeployLogger
├── UI/
│   ├── ThemeManager.cs               # Fluent Dark/Light ResourceDictionaries & animations
│   └── FolderPickerDialog.cs         # Modern Windows Explorer IFileDialog folder picker
├── app.ico / app.manifest
Build-App.ps1                         # Zero-dependency csc.exe standalone build script
```
