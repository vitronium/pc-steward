# Architecture Overview

PC Steward is structured as a modular .NET 8 solution separating platform system logic (`PcSteward.Core`), native Windows presentation (`PcSteward.App`), and automated unit/security/integration verification (`PcSteward.Core.Tests`).

```
pc-steward/
├── src/
│   ├── PcSteward.Core/           # Pure Windows logic, guardrails, models, services
│   │   ├── Models/               # Immutable records (zero hardware serial fields)
│   │   ├── Security/             # SecurityPolicyGuard, NetworkAuditLog
│   │   └── Services/             # Scanner, Drivers, Optimizations, Startup, Storage,
│   │                             # Power/Battery, Privacy, Journal, Measurements, Settings
│   └── PcSteward.App/            # Native WinUI 3 (Windows App SDK 1.6) client
│       ├── Themes/               # Fluent 2 DesignTokens (Light, Dark, HighContrast)
│       ├── Controls/             # Reusable accessible component library
│       ├── Services/             # AppStateService (composition root + UI coordination)
│       ├── Views/                # 10 main sections + ChangePreviewDialog
│       └── Assets/               # Vector-derived icon and brand resources
├── tests/
│   └── PcSteward.Core.Tests/     # xUnit unit, security invariant, rollback, & live tests
├── assets/                       # Original SVG logo, icon set, banner, real screenshots
└── docs/                         # Competitor analysis, research, accessibility, audit, launch
```

## Key Architectural Invariants

1. **Least-Privilege Execution (`asInvoker`)**: `app.manifest` intentionally requests `asInvoker`. Read-only scans execute immediately as a standard user with zero UAC prompt. Machine-wide writes check `IElevationService.IsElevated` and explain clearly when Administrator permission is needed.
2. **Centralized Policy Enforcement (`SecurityPolicyGuard`)**: Every registry write (`IRegistryAccessor`), service check, cleanup file deletion (`EnsureSafeCleanupPath`), driver source URL (`EnsureOfficialDriverUrl`), and driver package class (`EnsureNotFirmwareDriverClass`) passes through immutable policy checks before touching Windows state.
3. **Dependency Inversion for Full Determinism**: Registry access (`IRegistryAccessor`), process execution (`ISystemCommandRunner`), elevation (`IElevationService`), restore points (`IRestorePointService`), and Windows Update COM queries (`IWindowsUpdateDriverQuery`) are injected via interfaces so every optimization and rollback path is verified deterministically in xUnit without mutating developer or CI hosts.
4. **Atomic Integrity-Checked Transaction Journal**: `JsonTransactionJournalService` writes to a temporary file and performs an atomic `File.Move(..., overwrite: true)` replacement into `%LocalAppData%\PcSteward\journal.json`. Each entry stores exact pre-change snapshots and a SHA-256 integrity hash verified prior to rollback.
5. **Standard User-Mode APIs Only (No Ring-0 Drivers)**: Hardware and thermal telemetry relies strictly on standard Windows APIs (`Win32_*`, `MSFT_PhysicalDisk`, DXGI `IDXGIAdapter1`, `EnumDisplaySettingsExW`, `Win32_PerfFormattedData_Counters_ThermalZoneInformation`, `powercfg /batteryreport /xml`, `WinVerifyTrust`, `pnputil.exe`). No unsigned or third-party kernel drivers are bundled or loaded.
6. **Windows 11 Primary, Windows 10 Assessed**: Target framework `net8.0-windows10.0.19041.0` with `TargetPlatformMinVersion=10.0.17763.0` and unpackaged `WindowsAppSDKSelfContained=true` runs natively on Windows 11 and Windows 10 22H2 (Build 19045). OS-specific optimizations (such as Windows 11 windowed flip/VRR optimization) are gated at runtime by `OperatingSystemInfo.BuildNumber`.
