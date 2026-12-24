# PC Steward — Windows 11 & Windows 10 (22H2) System Optimization Technical Reference

**Document Owner:** Agent 1 — System Optimization Researcher  
**Target Stack:** C# / .NET 8 / WinUI 3 (Windows App SDK)  
**Target OS:** Windows 11 (22H2, 23H2, 24H2, 25H2 — Build `>= 22000`) with assessed compatibility for Windows 10 22H2 (Build `19045`, noting October 14, 2025 consumer End of Support / ESU status)  
**Design Invariants:** Official Microsoft APIs only; zero Ring-0 kernel drivers; zero tampering with Windows Defender, Windows Firewall, SmartScreen, or Windows Update; zero hardware serial number collection; every mutation is logged, reversible, and honestly measured.

---

## Table of Contents

- [0. Executive Architecture Notes & Empirical Host Verification](#0-executive-architecture-notes--empirical-host-verification)
- [1. CPU and Memory Optimization](#1-cpu-and-memory-optimization)
- [2. Storage Management & SSD/NTFS Health](#2-storage-management--ssdntfs-health)
- [3. Startup Programs & Scheduled Tasks](#3-startup-programs--scheduled-tasks)
- [4. Background Processes & Windows Background App Permissions](#4-background-processes--windows-background-app-permissions)
- [5. Windows Services: Conservative Allowlist vs. Strict Blocklist](#5-windows-services-conservative-allowlist-vs-strict-blocklist)
- [6. Power Plans, Modern Standby (S0ix), & Processor Power Management](#6-power-plans-modern-standby-s0ix--processor-power-management)
- [7. Battery Health Diagnostics](#7-battery-health-diagnostics)
- [8. Thermal Throttling Diagnostics (Zero Ring-0 Drivers)](#8-thermal-throttling-diagnostics-zero-ring-0-drivers)
- [9. GPU and Display Configuration](#9-gpu-and-display-configuration)
- [10. Network Performance Diagnostics](#10-network-performance-diagnostics)
- [11. Windows Privacy Settings (Documented & Non-Breaking)](#11-windows-privacy-settings-documented--non-breaking)
- [12. Privacy-Preserving Hardware Diagnostics](#12-privacy-preserving-hardware-diagnostics)
- [13. Windows Driver Discovery, Verification, Installation, & Rollback](#13-windows-driver-discovery-verification-installation--rollback)
- [14. PC Steward Optimization Catalog (`OPT-001` – `OPT-016`)](#14-pc-steward-optimization-catalog-opt-001--opt-016)
- [15. Rejected Placebo Tweaks & Unsafe Practices](#15-rejected-placebo-tweaks--unsafe-practices)

---

## 0. Executive Architecture Notes & Empirical Host Verification

All APIs, WMI/CIM namespaces, registry layouts, and elevation boundaries in this document were verified against Microsoft Learn documentation and cross-checked with read-only probes on a live hybrid-GPU Modern Standby laptop (Windows 10 Pro 22H2 Build `19045.7943`, AMD Ryzen 7 7445HS + Radeon 740M iGPU + NVIDIA RTX 4050 6 GB dGPU, 16 GB DDR5-5600 single-channel SODIMM, NVMe SSD, 144 Hz panel, S0 Low Power Idle) running as a **Standard User (`IsAdmin = False`)**.

### Critical Windows 11 vs. Windows 10 22H2 Engineering Differences

| Area | Windows 10 22H2 (Build 19045) | Windows 11 (Build 22000–26100+) | Implementation Impact for PC Steward |
|---|---|---|---|
| **OS Version Detection** | `ProductName` says `Windows 10 ...`, `CurrentBuild = 19045` | `ProductName` in Registry **still says `Windows 10 ...`** for app-compat; `CurrentBuild >= 22000` | **Never** parse `ProductName` to detect Windows 11. Use `CurrentBuild >= 22000` (from `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion` or `RtlGetVersion`). |
| **WMI CLI (`wmic.exe`)** | Present (deprecated) | **Completely removed** in Windows 11 24H2 (not even an optional FoD) | **Never** shell out to `wmic.exe`. Use `Microsoft.Management.Infrastructure` (CIM) or `System.Management` in .NET 8. |
| **Background Apps UI** | Global toggle in Settings backed by `BackgroundAccessApplications\GlobalUserDisabled` | Global toggle removed from Settings UI; moved to per-app *Power optimized / Always / Never*; `GlobalUserDisabled` & policy `LetAppsRunInBackground` still honored | Prefer per-app control on Windows 11; surface global toggle clearly as a policy/legacy override with explicit warning. |
| **Power Modes** | Battery flyout slider + Control Panel plans | Settings *Power mode* (`Best power efficiency`, `Balanced`, `Best performance`) backed by Power Overlay Schemes; legacy plans hidden on S0ix systems | Detect S0ix via `powercfg /a` or `CallNtPowerInformation`; use Overlay GUIDs on S0ix laptops rather than creating legacy schemes. |
| **Windowed Game Opts & VRR** | No `SwapEffectUpgradeEnable`; limited VRR toggle | `DirectXUserGlobalSettings` supports `SwapEffectUpgradeEnable=1` (Win 11 22H2+) and `VRROptimizeEnable=1` | Gate `OPT-012` strictly to `CurrentBuild >= 22621`. |
| **Start Menu Ads / Iris** | `ContentDeliveryManager` (`SystemPaneSuggestionsEnabled`, `SubscribedContent-*`) | Adds `Explorer\Advanced\Start_IrisRecommendations` (23H2/24H2+) and `Start_AccountNotifications` | Apply version-aware key list cleanly without writing orphaned Win 11 keys on Win 10. |
| **Efficiency Mode (EcoQoS)** | `SetProcessInformation(ProcessPowerThrottling)` supported (1709+), no Task Manager UI badge | Full Task Manager Efficiency Mode + hybrid P-core/E-core scheduling via `PROCESS_POWER_THROTTLING_EXECUTION_SPEED` | Document EcoQoS accurately for background throttling; never apply to foreground/audio/system processes. |
| **HAGS (`HwSchMode`)** | Supported on 2004+ (WDDM 2.7+), **default Off** | **Default On** on supported WDDM 2.7+ hardware | Read current state first; treat as opt-in/diagnostic rather than forced mutation. |
| **OS Support Lifecycle** | Consumer EoS October 14, 2025 (ESU available) | Actively serviced (23H2 / 24H2 / 25H2) | Display non-alarmist lifecycle notice on Win 10 22H2; keep all Win 10 code paths verified and safe. |

### Empirically Verified Standard User vs. Administrator Elevation Matrix

Running probes as a non-elevated Standard User exposed exact privilege boundaries that PC Steward must handle gracefully (showing partial diagnostics without UAC prompts and elevating only when needed):

| API / CIM Class / Tool | Standard User Result | Admin Needed? | Verified Finding / Edge Case |
|---|---|---|---|
| `Win32_OperatingSystem`, `Win32_ComputerSystem`, `Win32_Processor`, `Win32_PhysicalMemory`, `Win32_PhysicalMemoryArray`, `Win32_BaseBoard`, `Win32_SystemEnclosure` | **Succeeded** | No | Full hardware inventory works without UAC. |
| `Win32_VideoController` | **Succeeded** | No | **`AdapterRAM` is `uint32` and caps at ~4 GB** (`4293918720` on 6 GB RTX 4050). dGPU resolution/Hz are `null` on Optimus laptops. Use DXGI for 64-bit VRAM. |
| `MSFT_PhysicalDisk`, `MSFT_Volume` (`root\Microsoft\Windows\Storage`) | **Succeeded** | No | MediaType (`SSD`/`HDD`), BusType (`NVMe`/`SATA`), HealthStatus, free space work without UAC. |
| `MSFT_StorageReliabilityCounter` (`Get-StorageReliabilityCounter`) | **Failed (`MI RESULT 2`, PermissionDenied)** | **Yes** | NVMe SMART wear %, drive temp, and media error counts require Administrator elevation. |
| `ROOT\Microsoft\Windows\MMAgent:PS_MMAgent` (`Get-MMAgent`) | **Failed (`Win32 Error 5`, Access Denied)** | **Yes** | Querying or toggling Memory Compression requires Administrator elevation. |
| `root\wmi:MSAcpi_ThermalZoneTemperature` | **Failed (`HRESULT 0x80041003`, Access Denied)** | **Yes** | Requires Admin AND ACPI `_TMP` firmware exposure. |
| `Win32_PerfFormattedData_Counters_ThermalZoneInformation` | **Succeeded** | No | Exposed `\_TZ.TZ01` (20.05 °C), `\_TZ.THRM` (67.05 °C), and `ThrottleReasons = 0` without UAC! |
| `Win32_PerfFormattedData_Counters_ProcessorInformation` | **Succeeded** | No | Exposed `PercentProcessorPerformance` (148%), `PercentofMaximumFrequency` (100%), `ProcessorFrequency` (3201 MHz) without UAC. |
| `root\wmi:BatteryFullChargedCapacity`, `BatteryCycleCount`, `BatteryStatus` | **Succeeded** | No | Returned `63987` mWh, `54` cycles, charging telemetry without UAC. |
| `root\wmi:BatteryStaticData` | **Failed (`HRESULT 0x80041001`, Generic Failure)** | Varies by OEM | Failed on HP Victus ACPI driver; `Win32_Battery.DesignCapacity` was also `null`. |
| `powercfg /batteryreport /xml /output <path>` | **Succeeded (`exit=0`)** | No | Reliably returned `DesignCapacity=63987`, `FullChargeCapacity=63987`, `CycleCount=54` even when `BatteryStaticData` failed! |
| `user32.dll` `EnumDisplaySettingsExW` | **Succeeded** | No | Returned exact current mode (`1920x1080@144Hz`) and supported native Hz list (`60, 144`). |
| `shell32.dll` `SHQueryRecycleBinW` | **Succeeded (`S_OK`)** | No | **Critical x64 struct alignment gotcha:** `SHQUERYRBINFO` must use default packing (`cbSize = 24`) on x64 (`Pack = 4` fails with `0x80070057 E_INVALIDARG`). |
| `fsutil behavior query DisableDeleteNotify` | **Succeeded** | No | Output says `NTFS DisableDeleteNotify = 0 (Disabled)` — integer `0` means **TRIM is ENABLED**. |
| `WinRT NetworkInformation.GetInternetConnectionProfile()` | **Succeeded** | No | Returned `CostType = Unrestricted`, `OverDataLimit = False`, `Roaming = False`. |
| `Win32_PnPSignedDriver` & `pnputil /enum-drivers` | **Succeeded (`exit=0`)** | No | Verified 229 signed drivers, **140 dated `2006-06-21`** (Microsoft inbox timestamp convention). |
| `Microsoft.Update.Session` (WUA COM `CreateUpdateSearcher`) | **Succeeded (`ResultCode=2`)** | No (Search) / **Yes (Install)** | Offline & online driver search work without UAC; installation requires Admin. |

---

## 1. CPU and Memory Optimization

### 1.1 How Windows Memory Management Actually Works
Windows uses a demand-paged virtual memory manager that intentionally keeps recently accessed file data and clean process pages in the **Standby List** (shown as "Cached" in Task Manager). Free RAM is *unused* RAM; Standby RAM is immediately repurposable in microseconds when an application requests memory, while providing massive read-cache speedups when data is reused.

**Honest Memory Pressure Metrics (Standard User APIs):**
- **`GlobalMemoryStatusEx` (`kernel32.dll`)**: `ullTotalPhys`, `ullAvailPhys`, `ullTotalPageFile` (commit limit), `ullAvailPageFile`.
- **Performance Counters**:
  - `\Memory\Available MBytes` (Free + Zero + Standby — the true measure of available RAM).
  - `\Memory\Committed Bytes` vs. `\Memory\Commit Limit` (Commit ratio `> 85%` indicates genuine virtual memory pressure).
  - `\Memory\Pages Input/sec` (sustained hard page faults read from disk; spikes indicate RAM exhaustion).
- **Per-Process True Footprint**: Use `\Process(*)\Working Set - Private` (or `GetProcessMemoryInfo` -> `PROCESS_MEMORY_COUNTERS_EX.PrivateUsage`), not total `WorkingSet64`, because shared DLLs are double-counted across processes.

### 1.2 Memory Compression (`MMAgent`)
Introduced in Windows 10 and enabled by default on Windows 10/11, Windows Memory Compression compresses modified pages in RAM (inside the kernel-managed `System` / `MemCompression` store) rather than writing them out to `pagefile.sys`. Decompressing a 4 KB page from RAM takes microseconds, compared to milliseconds for even NVMe page-in I/O—and reduces SSD write wear.

- **Inspection API (Admin required):** `ROOT\Microsoft\Windows\MMAgent:PS_MMAgent` (`Get-MMAgent` -> `MemoryCompression` boolean).
- **Mutation API (Admin required):** `Enable-MMAgent -MemoryCompression` / `Disable-MMAgent -MemoryCompression` (or CIM method `Enable`/`Disable` on `PS_MMAgent`).
- **PC Steward Policy:** Never disable Memory Compression. Only offer to **re-enable** it (`OPT-010`) if a third-party tweak script previously disabled it.

### 1.3 Real Working-Set Reduction (Startup & Background Footprint)
The only genuine way to reduce baseline RAM and CPU overhead is to prevent unnecessary resident applications (chat clients, game launchers, updater trays, Electron/Chromium apps consuming 150–600 MB each) from starting at sign-in (`OPT-006`, `OPT-007`) and restricting unneeded UWP background tasks (`OPT-008`).

### 1.4 Background App Throttling & EcoQoS (Efficiency Mode)
Windows 10 (1709+) and Windows 11 expose **Power Throttling (EcoQoS)** via `SetProcessInformation`:
- **API:** `SetProcessInformation(hProcess, ProcessPowerThrottling, &state, sizeof(state))` with `PROCESS_POWER_THROTTLING_STATE` (`Version = 1`, `ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED (0x1)`, `StateMask = 0x1`).
- **Behavior:** On Windows 11 with hybrid CPUs (Intel 12th+ gen P/E cores, AMD Zen 4/4c), EcoQoS steers eligible background threads onto efficiency cores and lowers target P-states, cutting power draw and thermal output without starving foreground responsiveness.
- **Safety Constraint:** Microsoft explicitly warns against forcing EcoQoS on foreground apps, audio/video streams, games, or critical system services. PC Steward uses EcoQoS **for its own background scan/telemetry worker threads** and documents Efficiency Mode diagnostically, rather than blindly throttling arbitrary third-party processes (which can cause audio crackling or lock-priority inversions).

### 1.5 Explicit Rejections
PC Steward explicitly rejects **`EmptyWorkingSet` / `SetProcessWorkingSetSize(-1, -1)` RAM cleaners**, **Standby List purgers** (`NtSetSystemInformation` class `SystemMemoryListInformation`), and legacy/placebo registry switches (`LargeSystemCache`, `IoPageLockLimit`, `DisablePagingExecutive`, `ClearPageFileAtShutdown`). See [Section 15](#15-rejected-placebo-tweaks--unsafe-practices).

---

## 2. Storage Management & SSD/NTFS Health

### 2.1 Safe vs. Forbidden Cleanup Locations

| Target Path / Mechanism | Safe to Clean? | Elevation | Safety Rules & Guardrails |
|---|---|---|---|
| `%TEMP%` (`%LOCALAPPDATA%\Temp`) | **Yes** | Standard User | Skip files currently open/locked (`IOException` / `ERROR_SHARING_VIOLATION`) AND skip files modified within the **last 24 hours** (protects active installers, browser updates, and self-extractors). |
| `C:\Windows\Temp` | **Yes** | Administrator | Same 24-hour age threshold and locked-file skip rule. |
| `%LOCALAPPDATA%\CrashDumps` & `C:\Windows\Minidump` | **Yes (Opt-in)** | User / Admin | Safe stale `.dmp` files; keep separate opt-in checkbox in case user is actively troubleshooting a BSOD. |
| Delivery Optimization Cache (`C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache`) | **Yes** | Administrator | **Do not** manually `rm` while `DoSvc` is active. Use official `Delete-DeliveryOptimizationCache -Force` cmdlet (or `IDeliveryOptimization` / Storage Sense API). |
| Windows Update Download Cache (`C:\Windows\SoftwareDistribution\Download`) | **Conditional** | Administrator | **Only** when no reboot is pending (`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired` does not exist). Stop `wuauserv` + `BITS`, delete contents of `Download\` **only** (never `DataStore`!), and immediately restart both services in a `finally` block. |
| Recycle Bin (`$Recycle.Bin`) | **Opt-In Only** | Standard User | Query size/item count via `SHQueryRecycleBinW` (x64 `cbSize = 24`). **Never** empty automatically without explicit user confirmation; call `SHEmptyRecycleBinW` with `SHERB_NOCONFIRMATION` only after PC Steward's own confirmation dialog. |
| DirectX / GPU Shader Caches (`%LOCALAPPDATA%\D3DSCache`, `NVIDIA\DXCache`, `AMD\DxCache`) | **Informational / Opt-In** | Standard User | Deleting shader caches causes **temporary game stutter** while shaders recompile. Exclude from default cleanup; offer only as an advanced troubleshooting action with explicit warning. |
| `Documents`, `Desktop`, `Pictures`, `Videos`, `Music`, `Downloads`, browser cookies/logins/history, game saves, `%APPDATA%` app configs | **NEVER** | N/A | Hard-forbidden in code. PC Steward never touches personal user data. |

### 2.2 Storage Sense Automation
Windows' native Storage Sense keeps temporary files bounded continuously without third-party background daemons.
- **Registry Path:** `HKCU\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy` (all `REG_DWORD`):
  - `01` — Master toggle (`1` = Enabled, `0` = Disabled)
  - `04` — Delete temporary files apps aren't using (`1` = Enabled)
  - `08` — Delete files in Recycle Bin if they have been there for over N days (`0` = Off by default in PC Steward; `1` = Only if user opts in)
  - `256` — Recycle Bin age threshold in days (`1`, `14`, `30`, `60`)
  - `32` — Delete files in **Downloads** folder (`0` = **ALWAYS KEEP `0` / NEVER ENABLE**, as Downloads holds personal user files!)
  - `2048` — Run frequency (`0` = During low free disk space / Windows decides, `1` = Daily, `7` = Weekly, `30` = Monthly)
- **Enterprise Policy Check:** Before modifying `HKCU`, check if `HKLM\SOFTWARE\Policies\Microsoft\Windows\StorageSense\AllowStorageSenseGlobal` exists (managed by IT/MDM); if policy-managed, display read-only status.

### 2.3 SSD TRIM & Drive Optimization Status
- **Global TRIM Check:**
  - Registry: `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\NtfsDisableDeleteNotify` (`REG_DWORD`). **Verified:** Key is **absent by default**; absent OR `0` means **TRIM is ENABLED**. Value `1` means TRIM is disabled.
  - CLI verification: `fsutil behavior query DisableDeleteNotify` (Standard User). Output reads `NTFS DisableDeleteNotify = 0 (Disabled)` — parse the integer `0`, **never** the word `(Disabled)`!
- **Media-Aware Optimization:**
  - Query `MSFT_PhysicalDisk.MediaType` (`3` = HDD, `4` = SSD, `5` = SCM) via `root\Microsoft\Windows\Storage`.
  - **On SSDs:** Run `Optimize-Volume -DriveLetter C -ReTrim` (Admin) and verify `\Microsoft\Windows\Defrag\ScheduledDefrag` is `Ready`. **Never** pass `-Defrag` to an SSD (causes unnecessary NAND write amplification).
  - **On HDDs:** Only suggest standard defragmentation if `Optimize-Volume -DriveLetter X -Analyze` reports `> 10%` fragmentation.
- **NTFS Health Check (Read-Only):**
  - `MSFT_Volume.HealthStatus` (`Healthy` / `Warning` / `Unhealthy`)
  - `fsutil dirty query C:` (checks NTFS dirty bit; requires Admin)
  - `Repair-Volume -DriveLetter C -Scan` (or `chkdsk C: /scan`, Admin, non-destructive online scan).

---

## 3. Startup Programs & Scheduled Tasks

Disabling startup items by deleting registry values or `.lnk` shortcuts is destructive and breaks uninstallers/re-enabling. PC Steward uses the **exact reversible state mechanisms built into Windows Task Manager and Settings**.

### 3.1 Win32 `Run` Keys & `StartupApproved` Binary Flags
- **Enumerated Startup Locations:**
  - `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`
  - `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`
  - `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run`
  - User Startup Folder: `Environment.GetFolderPath(SpecialFolder.Startup)` (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup`)
  - All-Users Startup Folder: `Environment.GetFolderPath(SpecialFolder.CommonStartup)` (`%ProgramData%\Microsoft\Windows\Start Menu\Programs\Startup`)
- **Task Manager Approval Keys (`REG_BINARY`, 12 bytes):**
  - `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run`
  - `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder`
  - `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run`
  - `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32` (maps to `WOW6432Node\...\Run`)
  - `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder`
- **Verified 12-Byte Binary Layout** (confirmed on live host):
  - **Byte 0:** State flag — even value (`0x02`, `0x04`, `0x06`) = **Enabled**; odd value (`0x03`, `0x05`) = **Disabled**.
  - **Bytes 1–3:** Reserved / padding (`0x00, 0x00, 0x00`).
  - **Bytes 4–11:** Little-endian 64-bit Windows `FILETIME` (`DateTime.UtcNow.ToFileTimeUtc()`) when **Disabled**; all zeros (`00 00 00 00 00 00 00 00`) when **Enabled**.
  - Example (verified from host): `OneDrive = 03 00 00 00 94 C2 87 69 5F 10 DD 01` (Disabled); `MicroSIP = 02 00 00 00 00 00 00 00 00 00 00 00` (Enabled).

### 3.2 Packaged (MSIX / UWP) `StartupTask` Entries
Modern Store and packaged Win32 apps (e.g., WhatsApp, Phone Link, Claude, Office Hub) register `<desktop:StartupTask>` rather than `Run` keys.
- **Registry Location (verified on host):**  
  `HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\<PackageFamilyName>\<TaskId>`
- **Value:** `State` (`REG_DWORD`) matching `Windows.ApplicationModel.StartupTaskState`:
  - `0` = `Disabled`
  - `1` = `DisabledByUser` (equivalent to disabling in Task Manager / Settings)
  - `2` = `Enabled`
  - `3` = `DisabledByPolicy` (do not override!)
  - `4` = `EnabledByPolicy` (do not override!)

### 3.3 Scheduled Tasks with `LogonTrigger`
Many OEM utilities and browser updaters bypass `Run` keys by registering Task Scheduler logon tasks (empirically observed on host: `OmenOverlay`, `Opera GX scheduled Autoupdate`, `Printer Health Monitor Logon`).
- **API:** Task Scheduler 2.0 COM (`Schedule.Service` / `ITaskService`) or CIM (`ROOT\Microsoft\Windows\TaskScheduler:MSFT_ScheduledTask`).
- **Filtering:** Inspect triggers for `TASK_TRIGGER_LOGON` (`MSFT_TaskLogonTrigger`). **Strictly exclude** tasks under `\Microsoft\Windows\*` and `\Microsoft\Windows Defender\*`.
- **Safe Mutation:** Toggle `IRegisteredTask.Enabled = false` (or `Disable-ScheduledTask` / `Enable-ScheduledTask`). **Never** delete task XML definitions.

### 3.4 Protected Startup Blocklist
PC Steward must **never** suggest disabling security or core audio/input helpers found in `HKLM\...\Run`:
- `SecurityHealth` (`SecurityHealthSystray.exe` — Windows Security status icon)
- `WindowsDefender`, `MSASCuiL`
- Warning label (never auto-selected) on OEM audio/touchpad/GPU helpers (`RtkAudUService`, `SynTPEnh`, `igfxTray`, `RadeonSoftware`, `NvBackend`).

---

## 4. Background Processes & Windows Background App Permissions

### 4.1 Packaged (UWP/MSIX) Background Execution
- **Windows 10 22H2:**
  - Global toggle: `HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\GlobalUserDisabled` (`REG_DWORD`: `0` = Allowed, `1` = Disabled).
  - Per-app subkeys: `HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\<PackageFamilyName>` (`Disabled = 1`, `DisabledByUser = 1`).
- **Windows 11 (22H2–25H2):**
  - Microsoft removed the global UI switch in favor of per-app *Background apps permissions* (*Always*, *Power optimized*, *Never*) managed under `HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\<PFN>` and Power/Battery settings.
  - Windows 11 still respects `GlobalUserDisabled = 1` and Group Policy `HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy\LetAppsRunInBackground` (`0` = User control, `1` = Force Allow, `2` = Force Deny).
- **PC Steward Policy:** Prefer **per-app restriction** (`OPT-008`) over a global kill switch. Globally forcing `LetAppsRunInBackground = 2` breaks Alarms & Clock, Microsoft Store auto-updates, Phone Link notifications, and Weather/Calendar sync.

### 4.2 Resident Win32 / Chromium / Electron Apps
Unlike UWP apps, standard Win32/Electron apps (Discord, Steam, Microsoft Teams, Slack, Opera GX, Spotify, EA Desktop, Edge `--win-session-start`) ignore `BackgroundAccessApplications`.
- **Honest Diagnostics:** PC Steward samples real resource usage over a 3–5 second window using:
  - CPU delta: `GetProcessTimes` / `Process.TotalProcessorTime` normalized by `Environment.ProcessorCount`
  - Private RAM: `GetProcessMemoryInfo` (`PROCESS_MEMORY_COUNTERS_EX.PrivateUsage`)
  - Disk I/O throughput: `GetProcessIoCounters` (`ReadTransferCount` + `WriteTransferCount`)
- **Actionable Guidance:** Instead of killing processes (which risks unsaved data loss or immediate respawn by a watchdog), PC Steward highlights top background offenders and links directly to disabling their startup trigger (`OPT-006`/`OPT-007`) or closing gracefully via `CloseMainWindow()`.

---

## 5. Windows Services: Conservative Allowlist vs. Strict Blocklist

Blanket "service tweakers" are the #1 cause of broken Windows Update, broken networking, missing Bluetooth/audio, and unbootable systems. Modern Windows 10/11 already configures dozens of optional services as **`Manual (Trigger Start)`**—meaning they consume **0% CPU and 0 MB RAM** until actually needed. Disabling a stopped `Manual` service yields **zero performance benefit** while creating hard-to-diagnose breakage.

### 5.1 STRICT IMMUTABLE BLOCKLIST (Never Touch)
PC Steward enforces a hardcoded, unit-tested blocklist in code. Any attempt to stop, pause, or change `StartType` on these services must throw an `InvalidOperationException`:

| Category | Protected Service Names (`ServiceName`) |
|---|---|
| **Security, Defender, Firewall, Crypto** | `WinDefend`, `WdNisSvc`, `WdNisDrv`, `WdFilter`, `Sense`, `SecurityHealthService`, `wscsvc`, `mpssvc`, `BFE`, `SamSs`, `VaultSvc`, `KeyIso`, `CryptSvc`, `SgrmBroker`, `AppIDSvc`, `IKEEXT`, `PolicyAgent`, `WebThreatDefSvc`, `WebThreatDefUsersvc` |
| **Windows Update & Servicing** | `wuauserv`, `UsoSvc`, `WaaSMedicSvc`, `TrustedInstaller`, `BITS`, `DoSvc`, `msiserver`, `AppXSvc`, `ClipSVC`, `InstallService`, `LicenseManager` |
| **Core Kernel, RPC, Logging, Identity** | `RpcSs`, `RpcEptMapper`, `DcomLaunch`, `LSM`, `EventLog`, `EventSystem`, `PlugPlay`, `Power`, `ProfSvc`, `Schedule`, `Winmgmt`, `SystemEventsBroker`, `BrokerInfrastructure`, `CoreMessagingRegistrar`, `StateRepository`, `UserManager`, `gpsvc`, `SENS`, `ShellHWDetection`, `Themes`, `FontCache`, `TimeBrokerSvc`, `W32Time` |
| **Networking & Connectivity** | `Dhcp`, `Dnscache`, `NlaSvc`, `nsi`, `netprofm`, `LanmanWorkstation`, `LanmanServer`, `WlanSvc`, `Wcmsvc`, `WinHttpAutoProxySvc`, `iphlpsvc`, `lmhosts`, `bthserv`, `BTAGService` |
| **Storage, Audio, Display, Input** | `StorSvc`, `vds`, `VSS`, `defragsvc`, `AudioSrv`, `AudioEndpointBuilder`, `DispBrokerDesktopSvc`, `hidserv`, `TabletInputService`, `TextInputManagementService` |

*Note:* Services such as `WinDefend`, `SecurityHealthService`, `SgrmBroker`, and `WaaSMedicSvc` run as **Protected Process Light (PPL)** and actively reject modification even by Administrators; PC Steward never attempts to bypass PPL.

### 5.2 Conservative Optional Service Allowlist (User-Confirmed Only)
Only these specific non-core services may be offered in `OPT-016`, strictly with per-service explanation, impact caveat, and original `StartType` backup:

| Service Name | Display Name | Default State | Safe Action | Caveat / When to Keep |
|---|---|---|---|---|
| `RemoteRegistry` | Remote Registry | Disabled (Consumer) | Ensure `Disabled` | Hardening check only; only needed in domain enterprise remote-admin setups. |
| `Fax` | Fax | Manual (Stopped) | Set `Disabled` if unused | Keep if user uses a physical dial-up fax modem. |
| `MapsBroker` | Downloaded Maps Manager | Automatic (Delayed) | Set `Manual` (not Disabled) | Verified running/Automatic on stock Windows; setting `Manual` avoids background startup while preserving on-demand Windows Maps. |
| `RetailDemo` | Retail Demo Service | Manual (Stopped) | Set `Disabled` | Only for retail store kiosk display units. |
| `Spooler` | Print Spooler | Automatic (Running) | Optional `Manual` **only** if no printers | **Warning:** Disabling breaks **Microsoft Print to PDF** and all local/network printing! Off by default in UI. |

*Explicitly Excluded from Allowlist:*
- **`WSearch` (Windows Search):** Disabling degrades Start Menu, Settings, Outlook, and File Explorer search dramatically; Windows Search already backs off during active CPU/disk load.
- **`SysMain` (Superfetch):** See [Section 15](#15-rejected-placebo-tweaks--unsafe-practices); hurts HDD responsiveness and modern Windows adapts it automatically for SSDs.
- **`XblAuthManager`, `XblGameSave`, `XboxNetApiSvc`, `XboxGipSvc`:** Already `Manual` (zero idle cost); disabling breaks Game Pass, Xbox App, Minecraft, and Microsoft Store games.
- **`DiagTrack`:** Do not disable via service hacks; configure diagnostic data cleanly via `AllowTelemetry = 1` (`OPT-015`).

---

## 6. Power Plans, Modern Standby (S0ix), & Processor Power Management

### 6.1 Detecting Legacy S3 vs. Modern Standby (S0ix)
- **Detection:**
  - CLI: `powercfg /a` (Standard User) — check for `Standby (S0 Low Power Idle)`.
  - Native Win32: `CallNtPowerInformation(SystemPowerCapabilities, ...)` -> `SYSTEM_POWER_CAPABILITIES.AoAc == TRUE`.
- **Behavioral Difference:** On Modern Standby (S0ix) laptops (including almost all Windows 11 laptops and the live host machine tested), Windows intentionally hides legacy `High performance` and `Power saver` schemes, operating on the single **`Balanced`** (`381b4222-f694-41f0-9685-ff5bb260df2e`) base container layered with **Power Mode Overlays**.

### 6.2 Power Schemes & Overlay GUIDs
- **Base Power Scheme GUIDs (`powrprof.dll` `PowerGetActiveScheme` / `PowerSetActiveScheme`):**
  - Balanced: `381b4222-f694-41f0-9685-ff5bb260df2e`
  - High Performance: `8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c`
  - Power Saver: `a1841308-3541-4fab-bc81-f71556f20b4a`
- **Modern Power Mode Overlay GUIDs:**
  - Best Power Efficiency: `961cc777-2547-4f9d-8174-7d86181b8a7a`
  - Balanced (Recommended): `00000000-0000-0000-0000-000000000000`
  - Best Performance: `ded574b5-45a0-4f42-8737-46345c09c238`
- **Persistence Registry Path (verified on live host):**  
  `HKLM\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes`  
  Values: `ActivePowerScheme`, `ActiveOverlayAcPowerScheme`, `ActiveOverlayDcPowerScheme` (`REG_SZ`).
- **API Caveat:** `PowerGetEffectiveOverlayScheme` and `PowerSetActiveOverlayScheme` are exported by `powrprof.dll` (and powercfg has **no** `/getactiveoverlayscheme` switch—verified via `Invalid Parameters`), though they are not formally documented in Win32 headers. PC Steward should wrap P/Invoke calls defensively with error handling and fall back to reading the registry values + managing standard `PowerReadACValueIndex` / `PowerWriteDCValueIndex` settings.

### 6.3 Processor Power Management & Why 100% Minimum State Hurts Laptops
- **Subgroup GUID (`SUB_PROCESSOR`):** `54533251-82be-4824-96c1-47b60b740d00`
  - Minimum Processor State (`PROCTHROTTLEMIN`): `893dee8e-2bef-41e0-89c6-b55d0929964c`
  - Maximum Processor State (`PROCTHROTTLEMAX`): `bc5038f7-23e0-4960-96da-33abaf5935ec`
  - Energy Performance Preference (`PERFEPP`): `36687f9e-e3a5-4dbf-b1dc-15eb381c50ef` (0 = max perf, 100 = max efficiency; governs Intel HWP / AMD CPPC2 hardware autonomous P-state scaling!)
- **Live Host Finding:** The test laptop was actively running `High performance` with `PROCTHROTTLEMIN = 0x64` (**100%**) on AC.
- **Why 100% Min State is Counterproductive:**
  - Modern CPUs (Intel HWP / AMD CPPC2) ramp from idle C-states/low P-states to peak Turbo in **< 1 millisecond**.
  - Pinning `PROCTHROTTLEMIN = 100%` prevents P-state downclocking during idle, increasing idle package wattage, heat soak, and fan noise—and on power-limited laptops, wastes thermal/TDP headroom that would otherwise let 1–2 active cores sustain higher Turbo Boost clocks! On DC (battery), it drastically reduces battery runtime.
- **Recommended Safe Policy (`OPT-009`):**
  - Laptops (both AC & DC): `Balanced` base scheme (`PROCTHROTTLEMIN = 5%` AC & DC, `PROCTHROTTLEMAX = 100%`), with Overlay Mode selectable (`Balanced` or `Best Power Efficiency` on DC; `Balanced` or `Best Performance` on AC).
  - Desktops: `Balanced` (recommended default—modern CPPC/HWP delivers identical peak performance with lower idle power) with optional user choice for `Best Performance` overlay.
- **Unsafe Hack Rejected:** Never set `CsEnabled = 0` or `PlatformAoAcOverride = 0` to "disable Modern Standby"—on S0ix-only UEFI laptops without S3 ACPI tables, this breaks sleep/resume or triggers BSODs.

---

## 7. Battery Health Diagnostics

### 7.1 Graceful Desktop Detection
Before querying battery APIs:
1. Check `Win32_Battery` instance count (`0` on desktops without a USB-connected UPS) AND `GetSystemPowerStatus` (`BatteryFlag == 128` means "No system battery").
2. Cross-reference `Win32_ComputerSystem.PCSystemType` (`2` = Mobile) and `Win32_SystemEnclosure.ChassisTypes` (`{8, 9, 10, 11, 14, 30, 31, 32}` = Portable/Laptop/Notebook/SubNotebook/Tablet/Convertible/Detachable).
3. On desktops without batteries, hide battery health recommendations and cleanly display *"Desktop system — no internal battery detected"*.

### 7.2 Resilient Multi-Tier Capacity & Cycle Retrieval
Empirical testing on the HP Victus host proved that **`Win32_Battery.DesignCapacity` is frequently `null`** and **`root\wmi:BatteryStaticData` can fail with `HRESULT 0x80041001`** even when `BatteryFullChargedCapacity` and `BatteryCycleCount` succeed!

PC Steward must implement a **3-tier fallback reader** (all Standard User, zero elevation):
1. **Tier 1 (Native Win32 IOCTL — fastest & most reliable):** Enumerate `GUID_DEVCLASS_BATTERY` (`{72631E54-78A4-11D0-BCF7-00AA00B7B32A}`) via `SetupDiGetClassDevs` + `CreateFile`, then call `DeviceIoControl` with `IOCTL_BATTERY_QUERY_TAG` and `IOCTL_BATTERY_QUERY_INFORMATION` (`BatteryInformation` -> `DesignedCapacity`, `FullChargedCapacity`, `CycleCount`, `Chemistry`).
2. **Tier 2 (WMI `root\wmi`):** Query `BatteryStaticData`, `BatteryFullChargedCapacity`, `BatteryCycleCount`, and `BatteryStatus` (`PowerOnline`, `Charging`, `Discharging`, `ChargeRate`, `DischargeRate`, `RemainingCapacity`, `Voltage`).
3. **Tier 3 (`powercfg /batteryreport` XML fallback — verified working on live host):** Run `powercfg /batteryreport /xml /output <tempPath>` (`exit=0` as Standard User), parse `/BatteryReport/Batteries/Battery` (`DesignCapacity`, `FullChargeCapacity`, `CycleCount`, `Manufacturer`, `Chemistry`), and immediately delete `<tempPath>`.

### 7.3 Honest Wear Calculation & Guidance
```text
HealthPercent = Clamp((FullChargedCapacity / DesignCapacity) * 100.0, 0.0, 100.0)
WearPercent   = Max(0.0, (1.0 - (FullChargedCapacity / DesignCapacity)) * 100.0)
```
- Handle edge cases cleanly: if `FullChargedCapacity > DesignCapacity` (common on factory-new cells with slight over-provisioning), display `100% Health (0% Wear)` alongside raw mWh values. If `CycleCount == 0` on an aged battery, note *"Cycle count not reported by battery firmware."*
- **Health Classification:** `0–10%` wear = Healthy; `10–20%` = Normal Aging; `20–40%` = Degraded Capacity; `> 40%` = Replacement Recommended.
- **Charge Thresholds (80% cap):** Battery charge limiters require proprietary OEM Embedded Controller (EC) ACPI methods. PC Steward does not poke undocumented EC registers; instead, it identifies the manufacturer (`Win32_ComputerSystem.Manufacturer`) and guides the user to the official OEM utility (HP BIOS Battery Care, Lenovo Vantage, ASUS MyASUS, Dell Power Manager, Acer Care Center).

---

## 8. Thermal Throttling Diagnostics (Zero Ring-0 Drivers)

### 8.1 Security Policy: No Ring-0 Hardware Drivers
Many hardware monitors bundle signed vulnerable kernel drivers (`WinRing0x64.sys`, `InpOutx64.sys`, `RTCore64.sys`) that expose arbitrary physical memory and MSR read/write to user-mode processes (CVE-2020-14979, CVE-2019-16098). They are flagged by Microsoft's **Vulnerable Driver Blocklist**, blocked under **Memory Integrity (HVCI)**, and constitute a severe local privilege-escalation surface. **PC Steward unconditionally forbids kernel drivers.**

### 8.2 Safe Standard-User & Official Thermal/Throttling Signals
1. **ACPI Thermal Zone Performance Counter (Standard User — verified on host!):**
   - CIM Class: `Win32_PerfFormattedData_Counters_ThermalZoneInformation` (`root\cimv2`)
   - Properties: `Name`, `HighPrecisionTemperature` (tenths of Kelvin: `°C = (raw / 10.0) - 273.15`), `ThrottleReasons` (bitmask: `0` = None, non-zero = active thermal/power/passive throttling).
   - Live host verified output: `\_TZ.TZ01 = 20.05 °C`, `\_TZ.THRM = 67.05 °C`, `ThrottleReasons = 0`.
2. **ACPI WMI Thermal Zone (Administrator fallback):**
   - `root\wmi:MSAcpi_ThermalZoneTemperature` (`CurrentTemperature`, `PassiveTripPoint`, `CriticalTripPoint`, tenths of Kelvin). Fails with `0x80041003` when non-elevated.
3. **CPU Frequency Throttling Inference (Standard User — works on EVERY Windows PC):**
   - `\Processor Information(_Total)\% Processor Utility` (actual CPU load)
   - `\Processor Information(_Total)\% Processor Performance` (can exceed 100% during Turbo Boost; verified `134.97%`–`148%` on host)
   - `\Processor Information(_Total)\% of Maximum Frequency` (caps at 100%)
   - **Throttling Heuristic:** If sustained CPU utilization (`% Processor Utility`) is `>= 80%` for `>= 10 seconds` while `% of Maximum Frequency` drops below `85%` (on AC power, with `PROCTHROTTLEMAX == 100%`), flag **Likely Thermal or Power-Limit Throttling** even when ACPI temperature sensors are absent!
4. **Optional Official Vendor User-Mode GPU Libraries (Zero Custom Drivers):**
   - Only if already installed by the user's signed display driver: dynamically `LoadLibrary` NVIDIA `nvml.dll` (`nvmlDeviceGetTemperature`, `nvmlDeviceGetCurrentClocksThrottleReasons`), AMD ADLX / `atiadlxx.dll`, or Intel IGCL. Gracefully degrade if absent.
5. **NVMe/SSD Temperature (Admin):** `MSFT_StorageReliabilityCounter.Temperature` (°C) and `TemperatureMax`.

### 8.3 Honest Sensor Absence Reporting
Many desktop motherboards either omit ACPI `_TZ` entirely or hardcode a static placeholder (e.g., `27.8 °C` = `3010` tenths-Kelvin). If sensors are missing or unchanging across load deltas, PC Steward explicitly states: *"Direct CPU die temperature is not exposed by firmware through standard Windows APIs (PC Steward does not install unsafe kernel drivers). Frequency throttling monitoring remains active."*

---

## 9. GPU and Display Configuration

### 9.1 Accurate Multi-GPU & Refresh Rate Enumeration
- **64-Bit VRAM & Adapter Discovery:** Use **DXGI** (`CreateDXGIFactory1` -> `IDXGIFactory1::EnumAdapters1` -> `DXGI_ADAPTER_DESC1`) via Vortice/Silk.NET/CsWin32 P/Invoke to read `DedicatedVideoMemory` (`nuint`, accurate for > 4 GB GPUs), `VendorId`, `DeviceId`, and `AdapterLuid`. Do **not** rely on `Win32_VideoController.AdapterRAM` (verified capped at 4 GB on 6 GB RTX 4050). Filter out software adapters (`DXGI_ADAPTER_FLAG_SOFTWARE` — Microsoft Basic Render Driver).
- **Current vs. Maximum Native Refresh Rate:**
  - Use `EnumDisplayDevicesW` (`DISPLAY_DEVICE_ACTIVE`) + `EnumDisplaySettingsExW(deviceName, ENUM_CURRENT_SETTINGS (-1), ref curMode, 0)`.
  - Iterate `iModeNum = 0, 1, 2...` filtering for `dmPelsWidth == curMode.dmPelsWidth && dmPelsHeight == curMode.dmPelsHeight && dmBitsPerPel == curMode.dmBitsPerPel` to find the maximum supported refresh rate at the current resolution (verified on host: `Current: 1920x1080@144Hz | Available: 60, 144`).
  - Use `QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS)` + `DisplayConfigGetDeviceInfo(DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME)` to retrieve friendly monitor names (`monitorFriendlyDeviceName`).
- **Safe Refresh Rate Switching (`OPT-011`):** Call `ChangeDisplaySettingsExW` with `CDS_UPDATEREGISTRY`, preceded by `CDS_TEST` validation, and enforce an **automatic 15-second rollback timer** reverting to the prior `DEVMODE` unless the user explicitly clicks "Keep changes" (protects against out-of-range cables/monitors).

### 9.2 Hardware-Accelerated GPU Scheduling (HAGS)
- **Registry:** `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode` (`REG_DWORD`: `1` = Disabled, `2` = Enabled; requires reboot).
- **Requirements:** Windows 10 2004+ or Windows 11, plus a GPU driver supporting **WDDM 2.7+** (verify via DXGI / `D3DKMTQueryAdapterInfo(KMTQAITYPE_WDDM_2_7_CAPS)` or driver model check).
- **Honest Assessment:** Moves GPU command queue scheduling from CPU thread to a dedicated GPU hardware processor. Benefits are minor (1–3% latency/CPU overhead reduction in CPU-bound scenarios) and required for NVIDIA DLSS 3 Frame Generation; however, some OBS/VR/older-driver workloads experience microstutter with HAGS enabled. Therefore, PC Steward classifies `OPT-013` as **Medium Risk / Opt-In** and never blindly forces it.

### 9.3 Windowed Game Optimizations & VRR (Windows 11)
- **Registry:** `HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings` (`REG_SZ`, semicolon-delimited key-value string such as `VRROptimizeEnable=1;AutoHDREnable=0;SwapEffectUpgradeEnable=1;`).
- **Keys:**
  - `SwapEffectUpgradeEnable=1` (Windows 11 22H2+): Upgrades legacy DirectX 10/11 windowed/borderless games from BitBlt presentation to Flip Model, measurably reducing presentation latency by 1–2 frames and enabling Auto HDR / VRR.
  - `VRROptimizeEnable=1` (Windows 11): Enables Variable Refresh Rate optimizations for windowed games on G-SYNC / FreeSync / Adaptive-Sync panels.
- **Implementation Rule:** Always parse the existing semicolon-delimited string into a dictionary, update only the targeted key(s), and serialize back—**never** overwrite unrelated keys like `AutoHDREnable`.

### 9.4 Hybrid Graphics (Optimus / AMD Switchable) Awareness
On laptops where DXGI enumerates both an integrated GPU (AMD/Intel) and a discrete GPU (NVIDIA/AMD):
- Explain clearly which GPU drives the internal panel vs. offload rendering.
- Expose read-only awareness of per-app preferences under `HKCU\Software\Microsoft\DirectX\UserGpuPreferences` (`<ExePath> = "GpuPreference=2;"` for High Performance, `1` for Power Saving, `0` for Let Windows Decide).

---

## 10. Network Performance Diagnostics

### 10.1 Actionable Network Diagnostics (Standard User)
1. **Metered Connection Awareness:**
   - API: WinRT `Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost()` (verified working on host!).
   - Inspect `NetworkCostType` (`Fixed` or `Variable` = metered), `OverDataLimit`, `Roaming`. PC Steward respects metered networks by pausing optional driver update checks and warning before large downloads.
2. **Wi-Fi Link Quality & Band Diagnostics:**
   - API: Native Wi-Fi (`wlanapi.dll` `WlanOpenHandle` / `WlanEnumInterfaces` / `WlanQueryInterface(wlan_intf_opcode_current_connection)`) or fallback `netsh wlan show interfaces`.
   - Report Signal Quality (%), PHY standard (`802.11n/ac/ax/be`), Channel / Band (2.4 GHz vs. 5/6 GHz), TX/RX PHY rate (Mbps). Actionable diagnostic: alert user if signal `< 50%` or stuck on congested 2.4 GHz when hardware supports 5/6 GHz.
3. **DNS Latency Inspection:**
   - Read configured resolvers via `NetworkInterface.GetAllNetworkInterfaces()` -> `GetIPProperties().DnsAddresses`.
   - Measure UDP resolution RTT (median of 3 queries, local timing only) for the active resolver to detect slow ISP DNS (`> 60 ms`). Present as an **informational diagnostic**—do **not** silently overwrite DNS servers (can break corporate split-horizon DNS, VPNs, Pi-hole, or captive portals).
4. **Delivery Optimization P2P Bandwidth Control (`OPT-014`):**
   - Registry Policy: `HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DODownloadMode` (`REG_DWORD`):
     - `0` = HTTP only, no P2P
     - `1` = LAN P2P only (default on most editions)
     - `3` = Internet P2P (uploads Windows Update chunks to external internet peers—can saturate asymmetric home upload bandwidth!)
   - Read current mode via `Get-DODownloadMode` or policy registry. If set to `3` (Internet), switching to `1` (LAN) or `0` (HTTP only) genuinely eliminates unsolicited WAN upload saturation without impeding Windows Update.

### 10.2 Rejected Network Tweaks
PC Steward refuses to apply Nagle disabling (`TcpAckFrequency`, `TCPNoDelay`), `NetworkThrottlingIndex`, `SystemResponsiveness`, `DefaultTTL`, or disabling TCP Receive Window Auto-Tuning (`netsh int tcp set global autotuninglevel=disabled`). See [Section 15](#15-rejected-placebo-tweaks--unsafe-practices).

---

## 11. Windows Privacy Settings (Documented & Non-Breaking)

Every privacy setting supported by PC Steward maps directly to a documented Windows Settings toggle or official Group Policy/CSP setting and **never interferes with Windows Update, Microsoft Defender, SmartScreen, or Microsoft Store**.

| Setting | Exact Registry Path & Value | Type | Default | Privacy Value | Win 10 vs Win 11 Notes | Elevation |
|---|---|---|---|---|---|---|
| **Advertising ID** | `HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo` -> `Enabled` | `REG_DWORD` | `1` | `0` | Identical on Win 10 & 11. | Standard User |
| **Tailored Experiences** | `HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy` -> `TailoredExperiencesWithDiagnosticDataEnabled` | `REG_DWORD` | `1` | `0` | Identical on Win 10 & 11. | Standard User |
| **Feedback Frequency** | `HKCU\Software\Microsoft\Siuf\Rules` -> `NumberOfSIUFInPeriod`, `PeriodInNanoSeconds` | `REG_DWORD` / `QWORD` | Absent (Auto) | `0` / `0` | Identical on Win 10 & 11; delete values to restore "Automatically". | Standard User |
| **Start & Shell Tips / Suggestions** | `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager` -> `SubscribedContent-338388Enabled`, `SubscribedContent-338389Enabled`, `SubscribedContent-338393Enabled`, `SubscribedContent-353694Enabled`, `SubscribedContent-353696Enabled`, `SoftLandingEnabled`, `SystemPaneSuggestionsEnabled`, `RotatingLockScreenOverlayEnabled` | `REG_DWORD` | `1` | `0` | Supported on Win 10 22H2 & Win 11. | Standard User |
| **Win 11 Start Recommendations (Iris)** | `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced` -> `Start_IrisRecommendations` | `REG_DWORD` | `1` (or absent) | `0` | **Windows 11 only** (23H2/24H2+); suppresses Start Recommended tips/app promos. | Standard User |
| **File Explorer Sync Provider Ads** | `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced` -> `ShowSyncProviderNotifications` | `REG_DWORD` | `1` | `0` | Identical on Win 10 & 11 (removes OneDrive promo banners in Explorer). | Standard User |
| **Activity History Cloud Upload** | `HKLM\SOFTWARE\Policies\Microsoft\Windows\System` -> `EnableActivityFeed`, `PublishUserActivities`, `UploadUserActivities` | `REG_DWORD` | Absent (`1`) | `0` | Supported Win 10 & 11 (Pro/Enterprise/Edu policy; timeline removed in Win 11, history collection still exists). | Administrator |
| **Diagnostic Data Level (Required Only)** | `HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection` -> `AllowTelemetry` | `REG_DWORD` | Absent / `3` | `1` | **Honesty Note:** On **Home & Pro**, `0` is silently clamped to `1` (Required) by Windows; only Enterprise/Edu honor `0`. **Warn Windows Insider users** (Insider requires `3`). | Administrator |

---

## 12. Privacy-Preserving Hardware Diagnostics

### 12.1 Read-Only Hardware Inventory Query Map
All queries execute natively in .NET 8 via `Microsoft.Management.Infrastructure` (CIM) or Win32/DXGI P/Invoke (**zero `wmic.exe` usage** for Windows 11 24H2+ compatibility):

| Subsystem | Authoritative API / CIM Class | Properties Collected | Known Pitfalls & Mitigations |
|---|---|---|---|
| **OS & Build** | `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion` + `Win32_OperatingSystem` | `CurrentBuild`, `UBR`, `DisplayVersion`, `EditionID`, `OSArchitecture`, `LastBootUpTime` | Detect Windows 11 via `int.Parse(CurrentBuild) >= 22000`, never `ProductName`. |
| **Form Factor** | `Win32_ComputerSystem`, `Win32_SystemEnclosure`, `Win32_Battery` | `Manufacturer`, `Model`, `PCSystemType` (`1`=Desktop, `2`=Mobile), `ChassisTypes` | Combine `PCSystemType == 2` + chassis codes + battery presence for robust laptop detection. |
| **CPU** | `Win32_Processor` | `Name`, `NumberOfCores`, `NumberOfLogicalProcessors`, `MaxClockSpeed`, `L2CacheSize`, `L3CacheSize` | `CurrentClockSpeed` in WMI is often stale/base clock; use `Processor Information` perf counters for live frequency. |
| **Memory** | `Win32_PhysicalMemory`, `Win32_PhysicalMemoryArray`, `Win32_ComputerSystem` | `Capacity`, `ConfiguredClockSpeed`, `SMBIOSMemoryType` (`26`=DDR4, `34`=DDR5), `FormFactor` (`8`=DIMM, `12`=SODIMM), `DeviceLocator`, `BankLabel`, `MemoryDevices` (total slots), `TotalPhysicalMemory` (usable) | Legacy `MemoryType` returns `0` for DDR4/DDR5—always use `SMBIOSMemoryType`. Compare installed sum vs. `TotalPhysicalMemory` to explain iGPU hardware-reserved RAM; compare populated sticks vs. `MemoryDevices` to flag single-channel operation. |
| **GPU** | DXGI `IDXGIAdapter1` + `Win32_VideoController` | `Description`, `VendorId`, `DeviceId`, `DedicatedVideoMemory` (64-bit), `DriverVersion`, `DriverDate`, `PNPDeviceID` | Never use `Win32_VideoController.AdapterRAM` (32-bit overflow at 4 GB). |
| **Motherboard & BIOS** | `Win32_BaseBoard`, `Win32_BIOS` | `Manufacturer`, `Product`, `SMBIOSBIOSVersion`, `ReleaseDate` | Informational only (helps user locate official OEM support portal). |
| **Storage & NVMe SMART** | `root\Microsoft\Windows\Storage`: `MSFT_PhysicalDisk`, `MSFT_StorageReliabilityCounter` (Admin), `MSFT_Volume` | `FriendlyName`, `MediaType`, `BusType`, `HealthStatus`, `Size`, `Wear`, `Temperature`, `ReadErrorsUncorrected`, `WriteErrorsTotal`, `PowerOnHours`, `SizeRemaining` | `MSFT_StorageReliabilityCounter` requires Administrator elevation; degrade gracefully as Standard User by showing `HealthStatus` + volume capacity only. |
| **Network** | `NetworkInterface`, `WlanQueryInterface`, `NetworkInformation` | Interface type, link speed, Wi-Fi PHY/band/signal %, metered status | Never persist MAC address or Wi-Fi SSID/BSSID in diagnostic exports. |
| **Displays** | `EnumDisplayDevicesW`, `EnumDisplaySettingsExW`, `QueryDisplayConfig` | Friendly name, resolution, current Hz, max native Hz, scaling | Verified working for hybrid GPU systems where `Win32_VideoController` returns nulls for dGPU. |

### 12.2 Strict Hardware Identifier Privacy Exclusion
PC Steward **never queries, stores, logs, or exports** unique tracking identifiers:
- Excluded properties: `Win32_BIOS.SerialNumber`, `Win32_BaseBoard.SerialNumber`, `Win32_PhysicalMemory.SerialNumber`, `Win32_DiskDrive.SerialNumber`, `Win32_ComputerSystemProduct.UUID`, `HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid`, MAC addresses, Wi-Fi SSID/BSSID, and Windows User SIDs.
- All diagnostic exports are purely local, user-initiated JSON/Markdown reports scrubbed of identifiers; PC Steward sends **zero telemetry**.

---

## 13. Windows Driver Discovery, Verification, Installation, & Rollback

### 13.1 Inventory & Hardware ID Matching
- **Primary Enumeration (Standard User):**
  - `Win32_PnPSignedDriver`: `DeviceName`, `DeviceClass`, `HardwareID` (e.g., `PCI\VEN_10DE&DEV_28A1&SUBSYS_8DD0103C&REV_A1`), `CompatID`, `DriverVersion` (`major.minor.build.revision`), `DriverDate`, `InfName`, `Manufacturer`, `IsSigned`, `Signer`.
  - `pnputil /enum-drivers`: Enumerates third-party Driver Store packages (`Published Name: oemXX.inf`, `Original Name`, `Provider Name`, `Driver Version`, `Signer Name`). Verified `exit=0` as Standard User.
- **Why Driver Date Alone Is a False-Positive Trap (The `2006-06-21` Convention):**
  - As documented by Microsoft engineer Raymond Chen (*The Old New Thing*), Microsoft intentionally backdates **all Windows inbox drivers** to **June 21, 2006** (Windows Vista RTM) so that in PnP driver ranking (`HardwareID Match -> DriverDate -> DriverVersion`), any OEM/vendor driver automatically outranks generic Microsoft inbox drivers even after Windows updates bump OS build numbers.
  - **Empirical Proof on Host:** Out of `229` active `Win32_PnPSignedDriver` entries, **`140` (61%) are dated `2006-06-21`** (e.g., `machine.inf` `10.0.19041.3636`, `printqueue.inf`).
  - **Engineering Rule:** PC Steward **never** flags a driver as "outdated" solely because of `DriverDate`. Update availability is determined **exclusively** by authoritative Hardware ID + version comparison via Windows Update Agent or official vendor guidance.

### 13.2 Authoritative Discovery Channels
1. **Primary Safe Update Source — Windows Update Agent (WUA) COM API:**
   - Instantiates `Microsoft.Update.Session` -> `CreateUpdateSearcher()` -> `Search("IsInstalled=0 and Type='Driver' and IsHidden=0")`.
   - Verified on host: COM creation and offline query succeeded as Standard User (`ResultCode = 2` / `orcSucceeded`).
   - Exposes exact `IWindowsDriverUpdate` fields: `DriverClass`, `DriverHardwareID`, `DriverManufacturer`, `DriverModel`, `DriverVerDate`, `Title`, `MaxDownloadSize`, `RebootRequired`.
   - **Why WUA First:** Drivers distributed through Windows Update / Microsoft Update Catalog are WHQL-tested, hardware-ID matched (including OEM `SUBSYS` targeting), and cryptographically signed by Microsoft.
2. **Official Vendor & OEM Portal Guidance (No Shady Mirrors):**
   - PC Steward parses `PCI\VEN_xxxx` and `Win32_ComputerSystem.Manufacturer` + `Model` to provide **direct official vendor download links** (never scraping third-party driver packs!):
     - **Silicon Vendors:** NVIDIA (`nvidia.com/drivers`), AMD (`amd.com/support`), Intel (`intel.com/content/www/us/en/download-center/home.html`)
     - **OEM Laptop/Desktop Portals (Critical for `SUBSYS`-tuned drivers):** Dell (`dell.com/support`), HP (`support.hp.com`), Lenovo (`pcsupport.lenovo.com`), ASUS (`asus.com/support`), Acer (`acer.com/support`), MSI (`msi.com/support`), Microsoft Surface (`support.microsoft.com/surface`).
   - On laptops (`PCSystemType == 2`), explicitly warn users that OEM chipset/audio/iGPU drivers contain custom power/thermal/audio DSP presets and should be preferred over generic silicon packages unless resolving a specific issue.

### 13.3 Mandatory Cryptographic Signature Verification
Before PC Steward ever stages or installs any local user-supplied `.inf`/`.sys`/`.exe` driver package:
1. **Embedded Signature Check:** Call `WinVerifyTrust` (`wintrust.dll`) with `WINTRUST_ACTION_GENERIC_VERIFY_V2` (`WTD_CHOICE_FILE`, `WTD_REVOCATION_CHECK_CHAIN`).
2. **Catalog Signature Check (for `.inf`/`.sys` Driver Packages):**
   - Open file handle -> `CryptCATAdminAcquireContext2` (`SHA256`) -> `CryptCATAdminCalcHashFromFileHandle2` -> `CryptCATAdminEnumCatalogsFromHash` -> `WinVerifyTrust` with `WINTRUST_CATALOG_INFO` (`WTD_CHOICE_CATALOG`).
   - Verified on host: `C:\Windows\System32\drivers\stornvme.sys` verified as `Status = Valid, IsOSBinary = True`.
3. **Hard Gate:** Refuse installation if signature status is anything other than `ERROR_SUCCESS` (`0`) or if signer is untrusted/revoked/self-signed.

### 13.4 Backup, Installation, & Verified Rollback Workflow
1. **Pre-Install Backup (Admin):**
   - Create a Windows System Restore Point via `SRSetRestorePointW` (if System Protection is enabled on `C:`).
   - Export the currently installed third-party driver package from Driver Store:  
     `pnputil /export-driver <oemXX.inf> "<BackupRoot>\<Timestamp>_<DeviceSlug>"`
   - Persist manifest JSON recording `DeviceInstanceId`, `InfName`, `OriginalInfName`, `DriverVersion`, and backup path.
2. **Installation (Admin):**
   - For WUA drivers: `IUpdateDownloader.Download()` -> `IUpdateInstaller.Install()`.
   - For verified local `.inf` packages: `pnputil /add-driver "<path.inf>" /install` (one `.inf` per invocation for unambiguous return codes).
   - **Official PnPUtil Exit Codes:**
     - `0` (`ERROR_SUCCESS`): Installed successfully.
     - `3010` (`ERROR_SUCCESS_REBOOT_REQUIRED`): Installed; prompt user to reboot.
     - `259` (`ERROR_NO_MORE_ITEMS`): No matching device or a newer/better driver is already installed.
3. **Rollback Path (Admin):**
   - Primary: `DiRollbackDriver` (`newdev.dll`) on the device's `SP_DEVINFO_DATA` (exact programmatic equivalent of Device Manager's *Roll Back Driver*).
   - Fallback (from PC Steward's exported backup): `pnputil /add-driver "<BackupPath>\<orig.inf>" /install` and optionally remove the faulty package via `pnputil /delete-driver <bad_oemXX.inf> /uninstall`.

### 13.5 Hard Rule: Never Force BIOS / UEFI / Firmware Updates
PC Steward **never** downloads, flashes, or triggers BIOS, UEFI, Embedded Controller (EC), or NVMe firmware updates. Interrupted firmware flashes can permanently brick hardware, and BIOS updates frequently invalidate TPM PCR7 measurements, locking BitLocker users out without their 48-digit recovery key. PC Steward only displays current BIOS version/date and links to the OEM support page with a BitLocker warning.

---

## 14. PC Steward Optimization Catalog (`OPT-001` – `OPT-016`)

Every optimization below is strictly scoped, testable, backed by official Windows mechanisms, and paired with a deterministic rollback record stored in PC Steward's local undo journal.

---

### `OPT-001` — Safe Temporary & Crash Dump Cleanup
- **What it changes:** Deletes stale files (`LastWriteTimeUtc < UtcNow - 24h`, unlocked only) in `%TEMP%` (`%LOCALAPPDATA%\Temp`), `C:\Windows\Temp` (when elevated), and optionally `%LOCALAPPDATA%\CrashDumps`.
- **Why it might help:** Reclaims gigabytes of abandoned installer leftovers, build artifacts, and temp files; prevents low-disk-space degradation on smaller SSDs (SSDs lose sustained write performance when `< 10–15%` free space remains).
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** Any storage device; highest impact when system volume free space is `< 20%`.
- **Expected realistic benefit:** Reclaims typically `200 MB – 15 GB` of wasted disk space; no direct CPU/FPS increase unless disk was nearly full.
- **Risk classification & elevation:** **Low Risk** | **Standard User** (`%TEMP%`, `CrashDumps`) / **Administrator** (adds `C:\Windows\Temp`).
- **Risks and side effects:** Minimal with the 24-hour age floor and sharing-violation skip; deleting `CrashDumps` removes past crash diagnostics (kept as an explicit opt-in checkbox).
- **Exact reversal / undo mechanism:** File deletion is non-reversible; mitigated by dry-run preview list (exact paths, sizes, counts), 24-hour age guard, and hard exclusion of all personal user folders.
- **How to measure before-and-after impact honestly:** Record `DriveInfo("C").AvailableFreeSpace` and exact summed byte count of actually deleted files before vs. after.

---

### `OPT-002` — Delivery Optimization Cache Cleanup
- **What it changes:** Invokes the official Delivery Optimization cleanup routine (`Delete-DeliveryOptimizationCache -Force` via PowerShell/CIM or Storage Cleanup COM handler) targeting `C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache`.
- **Why it might help:** Clears cached Windows Update and Microsoft Store peer-sharing payloads that can linger at several gigabytes after updates complete.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** Any PC with NTFS system drive.
- **Expected realistic benefit:** Reclaims `100 MB – 10 GB` when large cumulative updates or Store/Game Pass packages were recently cached.
- **Risk classification & elevation:** **Low Risk** | **Administrator**.
- **Risks and side effects:** Other LAN PCs cannot fetch previously cached update chunks from this machine until re-downloaded from Microsoft CDN; active paused downloads may restart cleanly.
- **Exact reversal / undo mechanism:** Cache is transient and automatically regenerated by Windows Update / Store as needed; dry-run reports exact reclaimable bytes via `Get-DeliveryOptimizationStatus` / cache folder scan beforehand.
- **How to measure before-and-after impact honestly:** Compare `FileSizeInCache` sum + `AvailableFreeSpace` before and after execution.

---

### `OPT-003` — Windows Update Download Cache Cleanup
- **What it changes:** Verifies `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired` does **not** exist; cleanly stops `wuauserv` and `BITS`, removes contents of `C:\Windows\SoftwareDistribution\Download\*` only (never `DataStore`), and immediately restarts `BITS` and `wuauserv` in a `finally` block.
- **Why it might help:** Removes leftover or partially stalled update installer payloads and resolves certain stuck download states while keeping update history (`DataStore`) intact.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** Any PC; only surfaced when `SoftwareDistribution\Download` exceeds `250 MB` and no pending reboot exists.
- **Expected realistic benefit:** Reclaims `250 MB – 6 GB` of stale update payloads.
- **Risk classification & elevation:** **Medium Risk** | **Administrator**.
- **Risks and side effects:** Next Windows Update check will re-download any in-progress (not yet installed) update payload; if run during an active update download, it interrupts that download cleanly (PC Steward checks `IUpdateSession` / active download state first and blocks execution if a reboot is pending).
- **Exact reversal / undo mechanism:** Services `wuauserv` and `BITS` are restored to their prior running states unconditionally; Windows Update automatically re-creates `Download\` entries on next check.
- **How to measure before-and-after impact honestly:** Measure `SoftwareDistribution\Download` byte size before (`> 250 MB`) vs. after (`~0 MB`) and confirm `wuauserv` + `BITS` return to prior `ServiceControllerStatus`.

---

### `OPT-004` — Configure Windows Storage Sense (Safe Defaults)
- **What it changes:** Writes `REG_DWORD` values under `HKCU\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy`: `01 = 1` (Enable), `04 = 1` (Temp files cleanup), `2048 = 7` (Weekly, or `0` = Low Disk Space per user choice), while explicitly verifying `32 = 0` (Downloads **never** auto-deleted) and leaving `08` (Recycle Bin auto-purge) untouched unless user opts in.
- **Why it might help:** Automates ongoing temporary file hygiene using Windows' native low-priority maintenance engine instead of requiring a resident third-party cleaner daemon.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2. Skipped (read-only) if enterprise policy `HKLM\SOFTWARE\Policies\Microsoft\Windows\StorageSense\AllowStorageSenseGlobal` is present.
- **Hardware requirements:** Any storage device.
- **Expected realistic benefit:** Prevents multi-gigabyte temporary file drift over months with zero idle background overhead from PC Steward.
- **Risk classification & elevation:** **Low Risk** | **Standard User**.
- **Risks and side effects:** None for personal files when `32 = 0` and `08 = 0`; temp files older than Windows' internal Storage Sense thresholds are purged automatically on schedule.
- **Exact reversal / undo mechanism:** Snapshot every existing value (or mark `<Absent>`) under `StoragePolicy` prior to write; undo restores exact original DWORD values or deletes keys that did not exist.
- **How to measure before-and-after impact honestly:** Verify registry state and confirm Storage Sense toggle reflects Enabled in Windows Settings (`ms-settings:storagesense`); track reclaimed bytes over subsequent maintenance cycles.

---

### `OPT-005` — Verify & Re-Enable SSD TRIM + Run SSD ReTrim
- **What it changes:** Checks `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\NtfsDisableDeleteNotify`; if `1`, sets it to `0` (`fsutil behavior set DisableDeleteNotify 0`). Verifies `\Microsoft\Windows\Defrag\ScheduledDefrag` is enabled (`Ready`). Optionally executes `Optimize-Volume -DriveLetter <SSDLetter> -ReTrim` on volumes backed by `MSFT_PhysicalDisk.MediaType == 4` (SSD).
- **Why it might help:** Restores TRIM/unmap signaling if broken by cloning tools or tweaks, allowing the SSD controller's garbage collection to keep free NAND blocks ready and sustain write speeds/endurance.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** **SSD / NVMe only** (`MediaType == 4`). Strictly disabled/hidden for HDD-only (`MediaType == 3`) drives.
- **Expected realistic benefit:** Prevents severe write-speed degradation and write amplification if TRIM was accidentally disabled; routine ReTrim finishes in seconds with modest maintenance benefit if weekly maintenance was skipped.
- **Risk classification & elevation:** **Low Risk** | **Administrator**.
- **Risks and side effects:** Once trimmed, previously deleted file blocks on an SSD cannot be forensically recovered by undelete tools; negligible temporary I/O activity during ReTrim.
- **Exact reversal / undo mechanism:** Record prior `NtfsDisableDeleteNotify` value and `ScheduledDefrag` state; restore exact prior values on undo (note: already-sent TRIM hints to SSD firmware cannot be "un-trimmed").
- **How to measure before-and-after impact honestly:** Confirm `fsutil behavior query DisableDeleteNotify` returns `= 0`, `ScheduledDefrag` is `Ready`, and log `Optimize-Volume -ReTrim` completion status + duration.

---

### `OPT-006` — Disable Non-Essential Startup Applications (Task Manager–Compatible)
- **What it changes:**
  - For Win32 `Run` / `StartupFolder` entries: writes the official 12-byte `REG_BINARY` value `03 00 00 00 <8-byte UTC FILETIME>` under the corresponding `HKCU` or `HKLM` `...\Explorer\StartupApproved\{Run|Run32|StartupFolder}` key.
  - For Packaged (MSIX/UWP) startup tasks: writes `State = 1` (`DisabledByUser`) under `HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\<PFN>\<TaskId>`.
  - **Never** deletes `Run` registry entries or `.lnk` shortcuts; **blocks** disabling `SecurityHealth` and security agents.
- **Why it might help:** Directly cuts post-logon CPU contention, disk I/O spikes, boot-to-desktop readiness time, and baseline idle RAM usage (often 150–600 MB per Electron/launcher app).
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** All PCs; greatest impact on systems with `<= 16 GB` RAM, laptops on battery, or HDD boot drives.
- **Expected realistic benefit:** Typical savings of **300 MB – 2.5 GB idle RAM**, **5–25 seconds faster logon-to-idle readiness**, and reduced background wakeups on battery.
- **Risk classification & elevation:** **Low Risk** | **Standard User** (`HKCU` & Packaged apps) / **Administrator** (`HKLM` & `CommonStartup`).
- **Risks and side effects:** Disabled apps (e.g., Discord, Steam, OneDrive, VPN clients) will no longer auto-start until launched manually; background sync or tray notifications from those apps won't run until opened.
- **Exact reversal / undo mechanism:** Snapshot exact original 12-byte `StartupApproved` bytes (or `<Absent>`) and `StartupTask\State` DWORD. Undo restores exact bytes (`02 00 00 00 00 00 00 00 00 00 00 00` for enabled, or original value) and syncs seamlessly with Windows Task Manager.
- **How to measure before-and-after impact honestly:** Compare enabled startup item count, post-boot idle `\Memory\Available MBytes` (measured 60s after desktop sign-in), and Windows Event Log `Microsoft-Windows-Diagnostics-Performance/Operational` Event ID `100` (BootDuration) across reboots.

---

### `OPT-007` — Disable Non-Essential Third-Party Logon Scheduled Tasks
- **What it changes:** Uses Task Scheduler 2.0 COM (`ITaskService` -> `IRegisteredTask.Enabled = false`) to disable user-selected third-party scheduled tasks containing a `TASK_TRIGGER_LOGON` (`MSFT_TaskLogonTrigger`), strictly excluding all `\Microsoft\Windows\*` and security-vendor tasks.
- **Why it might help:** Catches persistent OEM overlays, browser auto-updaters, and helper daemons that auto-launch at sign-in outside standard `Run` keys.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** All PCs.
- **Expected realistic benefit:** Eliminates 1–5 redundant background processes at sign-in (`50–400 MB` RAM and fewer periodic wakeups).
- **Risk classification & elevation:** **Low Risk** | **Standard User** (user-owned tasks) / **Administrator** (machine-wide tasks).
- **Risks and side effects:** Disabling an app's updater task means the user must update that third-party app manually when opened; PC Steward clearly labels updater tasks so users keep security-sensitive browser updaters enabled if desired.
- **Exact reversal / undo mechanism:** Task definition is never deleted; undo sets `IRegisteredTask.Enabled = true` (restoring prior state recorded in the undo journal).
- **How to measure before-and-after impact honestly:** Compare count of active third-party `LogonTrigger` tasks and post-sign-in running process count / idle RAM.

---

### `OPT-008` — Restrict Unneeded UWP / Packaged Background App Execution
- **What it changes:** Sets `Disabled = 1` and `DisabledByUser = 1` (`REG_DWORD`) under `HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\<PackageFamilyName>` for user-selected non-essential Store/UWP apps (excluding Windows Security, Store, Alarms/Clock, Settings, Input Experience, and Phone Link unless explicitly selected).
- **Why it might help:** Prevents unused preinstalled Store apps from waking the CPU in background slots, consuming memory, or triggering Modern Standby network wakeups on laptops.
- **Supported Windows versions:** Windows 11 (all builds — aligns with per-app *Never* setting) and Windows 10 22H2.
- **Hardware requirements:** All PCs; most meaningful for Modern Standby laptops on battery.
- **Expected realistic benefit:** Modest reduction in idle background wakeups and standby battery drain; saves `50–250 MB` RAM if multiple heavy UWP apps were active.
- **Risk classification & elevation:** **Low Risk** | **Standard User**.
- **Risks and side effects:** Restricted UWP apps will not refresh live content, sync data, or push background notifications until opened.
- **Exact reversal / undo mechanism:** Restore prior `Disabled` and `DisabledByUser` DWORD values (typically `0`) or remove keys if absent originally.
- **How to measure before-and-after impact honestly:** Compare count of active suspended/background UWP hosts (`ApplicationFrameHost` / package processes) and `powercfg /sleepstudy` standby drain rate on laptops.

---

### `OPT-009` — Align Power Plan & Power Mode Overlay for Hardware Form Factor
- **What it changes:**
  - Uses `powrprof.dll` (`PowerSetActiveScheme`, `PowerWriteACValueIndex`, `PowerWriteDCValueIndex`) and Power Mode Overlay persistence (`HKLM\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\ActiveOverlayAcPowerScheme` / `ActiveOverlayDcPowerScheme` + `PowerSetActiveOverlayScheme` when supported).
  - On laptops/Modern Standby systems stuck on `High performance` or with `PROCTHROTTLEMIN > 20%`: switches base scheme to `Balanced` (`381b4222-f694-41f0-9685-ff5bb260df2e`), sets `PROCTHROTTLEMIN = 5%` (AC & DC) and `PROCTHROTTLEMAX = 100%`, and aligns Overlay Mode (`Balanced` `00000000-...` on AC, `Best Power Efficiency` `961cc777-...` or `Balanced` on DC).
- **Why it might help:** Restores hardware P-state downclocking (Intel HWP / AMD CPPC2) at idle—fixing unnecessary idle heat, loud laptop fans, wasted battery life, and thermal headroom starvation—without sacrificing peak Turbo performance under load.
- **Supported Windows versions:** Windows 11 (Overlay + Balanced base) and Windows 10 22H2 (Balanced base + slider overlay).
- **Hardware requirements:** Highest impact on **laptops** (`PCSystemType == 2`) and **Modern Standby (S0ix)** systems; also beneficial on desktops pinned to `High performance` at 100% min CPU.
- **Expected realistic benefit:** Measurable **5–15 °C lower idle temperatures**, quieter idle fans, and **10–30% longer light-use battery life** on laptops that were stuck at 100% min CPU; zero loss in peak benchmark throughput.
- **Risk classification & elevation:** **Low Risk** | **Standard User** (active scheme switch) / **Administrator** (AC/DC subgroup index & HKLM overlay writes).
- **Risks and side effects:** Rare audio production interfaces (ASIO) sensitive to C-state/P-state transitions may prefer `Best Performance` overlay on AC; users can pick AC/DC preferences explicitly.
- **Exact reversal / undo mechanism:** Record prior `ActivePowerScheme` GUID, `ActiveOverlayAcPowerScheme`, `ActiveOverlayDcPowerScheme`, and AC/DC `PROCTHROTTLEMIN`/`PROCTHROTTLEMAX` indices; undo restores exact GUIDs and indices via `powrprof.dll`.
- **How to measure before-and-after impact honestly:** Sample 30-second idle median of `\Processor Information(_Total)\% of Maximum Frequency`, ACPI thermal zone temperature (`Win32_PerfFormattedData_Counters_ThermalZoneInformation`), and `BatteryStatus.DischargeRate` (mW) on DC before vs. after.

---

### `OPT-010` — Verify & Re-Enable Windows Memory Compression
- **What it changes:** Queries `ROOT\Microsoft\Windows\MMAgent:PS_MMAgent.MemoryCompression`; **only if `False`**, invokes `Enable-MMAgent -MemoryCompression` (or CIM `Enable` method).
- **Why it might help:** Restores in-RAM page compression if previously turned off by an aggressive tweak script, substantially reducing slow disk paging and SSD write wear under memory pressure.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** All PCs (especially valuable on `8–16 GB` RAM machines).
- **Expected realistic benefit:** Reduces hard page faults (`Pages Input/sec`) and pagefile writes when RAM utilization exceeds ~75%, with negligible modern CPU overhead (`< 1%`).
- **Risk classification & elevation:** **Low Risk** | **Administrator**.
- **Risks and side effects:** Tiny CPU usage during high-memory-pressure compression bursts; strictly beneficial on virtually all consumer workloads.
- **Exact reversal / undo mechanism:** If originally `False`, undo runs `Disable-MMAgent -MemoryCompression` (takes effect on next boot/session).
- **How to measure before-and-after impact honestly:** Verify `Get-MMAgent` reports `MemoryCompression = True` and inspect compressed memory store in Task Manager / `\Memory\Pages Input/sec` under load.

---

### `OPT-011` — Set Display to Native Maximum Refresh Rate
- **What it changes:** Detects active displays via `EnumDisplayDevicesW` + `EnumDisplaySettingsExW` whose current `dmDisplayFrequency` is lower than the maximum supported frequency at the same native resolution (e.g., 144 Hz panel running at 60 Hz). Applies the higher `DEVMODE` via `ChangeDisplaySettingsExW(..., CDS_UPDATEREGISTRY)` after `CDS_TEST` pre-validation.
- **Why it might help:** Many high-refresh-rate monitors and laptops ship or reset to 60 Hz after driver updates/cable swaps, leaving half to three-quarters of display smoothness unused.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** **Multi-Hz display** (`MaxRefreshRate > CurrentRefreshRate` at native resolution, e.g., 120/144/165/240 Hz). Hidden on 60 Hz-only panels.
- **Expected realistic benefit:** Immediately halves desktop/window/cursor motion latency (16.7 ms -> 6.9 ms at 144 Hz) and visibly smoother scrolling and gaming motion clarity (honestly noting: does **not** raise GPU render FPS; raises display scanout rate).
- **Risk classification & elevation:** **Low Risk** | **Standard User**.
- **Risks and side effects:** Higher refresh rates increase laptop battery consumption by ~5–15% on DC (mention Windows 11 Dynamic Refresh Rate / 60 Hz on battery option); damaged/low-bandwidth HDMI/DP cables may blank out—mitigated by a **mandatory 15-second auto-revert confirmation dialog**.
- **Exact reversal / undo mechanism:** Automatic 15-second revert if unconfirmed; permanent undo stores original `DEVMODE` (`dmPelsWidth`, `dmPelsHeight`, `dmDisplayFrequency`, `dmBitsPerPel`) and restores it via `ChangeDisplaySettingsExW`.
- **How to measure before-and-after impact honestly:** Re-query `EnumDisplaySettingsExW(..., ENUM_CURRENT_SETTINGS)` confirming `dmDisplayFrequency` matches target Hz (e.g., `60 Hz -> 144 Hz`).

---

### `OPT-012` — Enable Windows 11 Windowed Game Optimizations & VRR
- **What it changes:** Non-destructively parses `HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings` (`REG_SZ`), sets `SwapEffectUpgradeEnable=1` and (on VRR-capable displays) `VRROptimizeEnable=1`, preserving all other existing semicolon-delimited keys (e.g., `AutoHDREnable`).
- **Why it might help:** Upgrades legacy DirectX 10/11 borderless-windowed games from BitBlt to Flip Model presentation, eliminating compositor copy overhead, cutting display latency by 1–2 frames, and allowing Variable Refresh Rate in windowed mode.
- **Supported Windows versions:** **Windows 11 22H2+ (Build `>= 22621`) ONLY.** Hidden on Windows 10 22H2.
- **Hardware requirements:** DirectX 10/11+ GPU; VRR sub-option requires an Adaptive-Sync / G-SYNC / FreeSync display.
- **Expected realistic benefit:** Measurable reduction in borderless-windowed input latency (typically 8–20 ms at 60–120 FPS) and tear-free frame pacing with VRR; not a raw FPS multiplier.
- **Risk classification & elevation:** **Low Risk** | **Standard User**.
- **Risks and side effects:** Rare older DirectX 10/11 titles or third-party overlays may flicker in Flip Model (Windows allows per-game opt-out in *Settings > System > Display > Graphics*).
- **Exact reversal / undo mechanism:** Snapshot exact original `DirectXUserGlobalSettings` string (or `<Absent>`) and restore verbatim on undo.
- **How to measure before-and-after impact honestly:** Confirm registry value and Windows Settings UI (*Default graphics settings*) reflection; real latency impact measurable via PresentMon (`msUntilDisplayed` / Flip model `Composed: Flip` vs `Hardware: Independent Flip`).

---

### `OPT-013` — Opt-In Hardware-Accelerated GPU Scheduling (HAGS)
- **What it changes:** Writes `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode` (`REG_DWORD`: `2` = Enabled, `1` = Disabled). Requires system restart.
- **Why it might help:** Offloads high-frequency GPU scheduling queues from CPU to the GPU hardware scheduler; required prerequisite for NVIDIA DLSS 3 Frame Generation.
- **Supported Windows versions:** Windows 11 (usually already `2` on supported GPUs) and Windows 10 22H2 (default off).
- **Hardware requirements:** GPU & driver supporting **WDDM 2.7+** (NVIDIA GTX 10-series / RTX 20/30/40/50, AMD RX 5000/6000/7000/9000, Intel Arc). Hidden if WDDM `< 2.7`.
- **Expected realistic benefit:** Slight CPU overhead reduction in CPU-limited scenes (`0–3%` typical) and unlocks DLSS Frame Generation; **explicitly not a guaranteed FPS boost**.
- **Risk classification & elevation:** **Medium Risk** (requires reboot; occasional OBS/VR driver regressions) | **Administrator**.
- **Risks and side effects:** Can occasionally cause OBS encoding stutter, VR frame-pacing jitter, or browser video hitching on specific driver branches; hence offered as an informed toggle (both enable and disable) rather than auto-applied.
- **Exact reversal / undo mechanism:** Snapshot original `HwSchMode` DWORD (or `<Absent>`); restore exact value/absence and prompt reboot.
- **How to measure before-and-after impact honestly:** Verify active `HwSchMode` after reboot and advise users to test frame-time stability (`1% low` / OBS dropped frames) in their specific workload.

---

### `OPT-014` — Restrict Delivery Optimization Internet P2P Peering
- **What it changes:** Checks active Delivery Optimization mode (`Get-DODownloadMode` / policy key). If configured for Internet peering (`3`), sets `HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DODownloadMode` (`REG_DWORD`) to `1` (LAN peering only) or `0` (HTTP only, no peering) per user selection.
- **Why it might help:** Prevents Windows Update from uploading update chunks to external internet peers, eliminating unexpected upload bandwidth saturation and bufferbloat lag spikes on asymmetric cable/DSL connections.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** Any internet-connected PC (especially asymmetric broadband or metered/data-capped plans).
- **Expected realistic benefit:** Eliminates unsolicited WAN background upload bursts from Delivery Optimization; improves latency stability during gaming/video calls while updates are active.
- **Risk classification & elevation:** **Low Risk** | **Administrator**.
- **Risks and side effects:** Setting `0` prevents multiple PCs on the same home LAN from sharing update downloads locally (use `1` on multi-PC homes); does **not** impair Windows Update reliability or speed from Microsoft CDN.
- **Exact reversal / undo mechanism:** Snapshot prior `DODownloadMode` DWORD (or `<Absent>`); undo restores exact value or deletes policy value so Windows returns to default Settings control.
- **How to measure before-and-after impact honestly:** Confirm `Get-DODownloadMode` returns `Lan` (`1`) or `HttpOnly` (`0`) and inspect `Get-DeliveryOptimizationStatus` (`BytesToInternetPeers == 0`).

---

### `OPT-015` — Reversible Windows Privacy & Shell Noise Reductions
- **What it changes:** Applies user-selected toggles across documented settings (each independently checkable):
  1. `HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo\Enabled = 0`
  2. `HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy\TailoredExperiencesWithDiagnosticDataEnabled = 0`
  3. `HKCU\Software\Microsoft\Siuf\Rules\NumberOfSIUFInPeriod = 0` & `PeriodInNanoSeconds = 0`
  4. `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager` suggestion/tip flags (`SubscribedContent-338388Enabled`, `338389`, `338393`, `353694`, `353696`, `SoftLandingEnabled`, `SystemPaneSuggestionsEnabled`, `RotatingLockScreenOverlayEnabled` -> `0`)
  5. `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ShowSyncProviderNotifications = 0` (+ `Start_IrisRecommendations = 0` on Windows 11 `>= 22621`)
  6. Optional (Admin): `HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\AllowTelemetry = 1` (Required only — explicitly warns Windows Insider users and explains Home/Pro clamp `0 -> 1`) and `HKLM\SOFTWARE\Policies\Microsoft\Windows\System` Activity History cloud upload (`PublishUserActivities = 0`, `UploadUserActivities = 0`).
- **Why it might help:** Stops targeted ad ID tracking, nagging feedback popups, Start Menu / Lock Screen promotional overlays, and optional diagnostic uploads—without weakening OS security or breaking updates.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2 (version-gating `Start_IrisRecommendations`).
- **Hardware requirements:** None.
- **Expected realistic benefit:** Cleaner, distraction-free Windows shell and measurably reduced personal telemetry/promotional background fetches; negligible raw CPU/FPS change (honestly framed as privacy & UX quality, not speed).
- **Risk classification & elevation:** **Low Risk** | **Standard User** (items 1–5) / **Administrator** (item 6).
- **Risks and side effects:** Setting `AllowTelemetry = 1` opts out of Windows Insider Preview flights; disabling `RotatingLockScreenOverlayEnabled` hides Spotlight trivia links (not Spotlight wallpapers themselves). Does **not** break Defender, Store, or Windows Update.
- **Exact reversal / undo mechanism:** Every single touched registry path/value is recorded with its exact prior value (or `<Absent>`) in the JSON undo journal; one-click revert restores exact prior state.
- **How to measure before-and-after impact honestly:** Deterministic registry verification (pass/fail per toggle) matching corresponding Windows Settings UI toggles.

---

### `OPT-016` — Safe Optional Non-Essential Service Hardening (Conservative Allowlist Only)
- **What it changes:** Adjusts `StartType` via Service Control Manager (`ChangeServiceConfigW` / `Set-Service`) strictly for user-confirmed entries from the Section 5.2 Conservative Allowlist (`RemoteRegistry -> Disabled`, `Fax -> Disabled`, `MapsBroker -> Manual`, `RetailDemo -> Disabled`; optional off-by-default `Spooler -> Manual` with Print-to-PDF warning). Hard-guarded against the 50+ service Immutable Blocklist.
- **Why it might help:** Reduces minor unnecessary attack surface (`RemoteRegistry`) and prevents `MapsBroker` from starting automatically on PCs that never use offline Windows Maps.
- **Supported Windows versions:** Windows 11 (all builds) and Windows 10 22H2.
- **Hardware requirements:** Context-dependent (no fax modem, no offline maps, no printers for `Spooler`).
- **Expected realistic benefit:** Minor attack-surface hygiene and ~1–2 fewer auto-start services (`10–30 MB` RAM); honestly framed as hygiene, not a gaming performance boost.
- **Risk classification & elevation:** **Medium Risk** (SCM changes require care) | **Administrator**.
- **Risks and side effects:** Disabling `Spooler` breaks printing and **Microsoft Print to PDF** (off by default); disabling `Fax` breaks dial-up fax hardware.
- **Exact reversal / undo mechanism:** Record original `StartType` (`Automatic`, `AutomaticDelayedStart`, `Manual`, `Disabled`) and running state in undo journal; undo calls `ChangeServiceConfigW` to restore exact prior configuration and restarts if previously running.
- **How to measure before-and-after impact honestly:** Query SCM (`QueryServiceConfigW`) confirming exact `dwStartType` transition before vs. after.

---

## 15. Rejected Placebo Tweaks & Unsafe Practices

PC Steward explicitly **refuses** to implement any of the following widely marketed "PC optimizer" myths and dangerous hacks:

| Rejected Tweak / Practice | Why Common Optimizers Push It | Engineering Reality & Why PC Steward Rejects It |
|---|---|---|
| **RAM Cleaners / Standby List Purgers** (`EmptyWorkingSet`, `SetProcessWorkingSetSize(-1, -1)`, Mem Reduct) | Makes Task Manager show lower "In use" RAM percentage for a screenshot. | Evicts active code/data from RAM into the Standby/Pagefile, causing **immediate hard page faults, microstutters, and extra SSD writes** the moment you switch back to your apps or game. Windows automatically reclaims Standby RAM in microseconds when needed. |
| **Disabling the Pagefile (`pagefile.sys`)** | Myth that "with 16–32 GB RAM you don't need virtual memory and disabling it forces everything into RAM." | Windows commits virtual memory for mappings, crash dumps, and memory-mapped allocations even when physical RAM is free. Disabling the pagefile causes **abrupt out-of-memory crashes**, prevents BSOD kernel minidumps, and does **not** make active working sets faster. |
| **Disabling `SysMain` (Superfetch) Globally** | Old Windows 7 myth that Superfetch "causes 100% disk usage." | On **HDDs**, disabling `SysMain` severely **slows down** app launch times. On modern **Windows 10/11 SSDs**, Windows automatically tunes `SysMain` to avoid harmful prefetching. Blanket disabling is outdated folklore. |
| **Disabling Windows Defender, Firewall, SmartScreen, or Windows Update** | Falsely pitched as "debloating" or "gaining FPS." | Catastrophic security degradation exposing users to ransomware, credential stealers, and unpatched kernel CVEs—for virtually zero measurable real-world performance gain on modern multi-core CPUs. |
| **TCP / Nagle Registry Tweaks** (`TcpAckFrequency`, `TCPNoDelay`, `DefaultTTL`, disabling `autotuninglevel`, `NetworkThrottlingIndex`) | Viral "lower gaming ping" registry scripts. | Games using UDP (almost all modern shooters/MOBAs) **ignore TCP Nagle completely**; games using TCP already set `TCP_NODELAY` per socket in code. Disabling Nagle globally increases ACK packet overhead, and disabling TCP Receive Window Auto-Tuning **destroys high-speed WAN download throughput**. |
| **`Win32PrioritySeparation` Snake Oil** | Forum folklore claiming obscure hex values (e.g., `0x26`, `0x28`, `0x16`) improve mouse feel or FPS. | Alters scheduler quantum length/variable boost in ways that lack reproducible framerate improvements and can introduce audio dropouts or background thread starvation. |
| **Legacy NT Memory Registry Keys** (`LargeSystemCache`, `IoPageLockLimit`, `DisablePagingExecutive`, `SecondLevelDataCache`) | Copy-pasted from Windows XP/2000 tweaking guides. | `IoPageLockLimit` and `SecondLevelDataCache` are ignored on modern 64-bit Windows; `LargeSystemCache = 1` on desktop Windows can exhaust system PTEs/kernel memory and crash GPU drivers or cause severe stuttering; `DisablePagingExecutive` wastes RAM locking unused driver code. |
| **Forcing "Ultimate Performance" or `PROCTHROTTLEMIN = 100%` on Laptops** | Claims to eliminate CPU lag. | Modern Intel HWP / AMD CPPC2 ramps clocks in `< 1 ms`. Pinning min CPU to 100% cooks laptop thermals, drains battery rapidly, spins fans at idle, and can **reduce** peak single-core Turbo Boost by wasting thermal headroom. |
| **Disabling Modern Standby via `PlatformAoAcOverride = 0` / `CsEnabled = 0`** | Attempts to force legacy S3 sleep on S0ix laptops. | Modern laptop UEFI firmware frequently lacks valid S3 ACPI tables; forcing S3 causes sleep/wake freezes, black screens, or BSODs. |
| **Date-Only Driver Updaters & Unverified Mirror Sites** | Scares users with "140 outdated drivers from 2006!" to sell subscriptions. | Microsoft intentionally dates inbox drivers `2006-06-21` for PnP ranking (verified: 140/229 drivers on host). Blindly replacing signed OEM drivers from third-party mirrors causes BSODs, broken audio/Wi-Fi, and supply-chain malware risk. |
| **Bundling Ring-0 Kernel Drivers (`WinRing0x64.sys`, `InpOutx64.sys`, `RTCore64.sys`)** | Used to read raw CPU MSR/SuperIO temperatures. | Known vulnerable BYOVD (Bring Your Own Vulnerable Driver) attack surface blocked by HVCI/Memory Integrity and Defender's Vulnerable Driver Blocklist. |
| **Registry "Cleaners" / Mass Orphan-Key Deleters** | Claims deleting 500 unused registry keys "speeds up Windows." | The Windows Registry is an indexed B-tree hive mapped in memory; deleting a few hundred KB of stale keys yields **0.0% measurable speedup** while risking broken COM registrations, Office repairs, and uninstaller failures. |
| **Forced BIOS / UEFI Flashing** | Bundled in aggressive driver updaters. | Power loss during flash bricks the motherboard; BIOS updates trigger BitLocker TPM PCR7 recovery lockouts. Must remain an explicit, user-driven OEM operation. |

---

*End of Technical Reference.*
