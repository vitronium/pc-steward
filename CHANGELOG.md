# Changelog

All notable changes to PC Steward are documented in this file. This project adheres to [Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-24

### Added
- **Read-Only Hardware Scanner** (`WindowsHardwareScannerService`): Identifies CPU, GPU (with 64-bit DXGI dedicated VRAM detection), RAM configuration and channel estimate, motherboard/system model, laptop vs. desktop form factor, storage media/health, network adapters, displays (with current vs. maximum supported refresh-rate detection), battery wear (`powercfg /batteryreport /xml` + WMI fallback), and Windows 11/10 build compatibility—without collecting serial numbers or UUIDs.
- **Verified Multi-OEM Driver Discovery & Rollback** (`WindowsDriverDiscoveryService`, `OfficialVendorCatalog`): Inventories installed signed drivers, recognizes Microsoft's `2006-06-21` inbox timestamp convention, supports opt-in Windows Update driver search (`Microsoft.Update.Session`) and verified official HTTPS vendor portals for Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, and Microsoft Surface, verifies Authenticode signatures (`WinVerifyTrust`), exports pre-install backups (`pnputil /export-driver`), and blocks automated BIOS/firmware updates.
- **Safe Optimization Engine & Atomic Transaction Journal** (`SafeOptimizationEngine`, `JsonTransactionJournalService`): Curated catalog of evidence-based, reversible optimizations with explicit setting previews, hardware/OS qualification gating, SHA-256 journal entry integrity checks, individual and batch undo, and optional System Restore Point creation (`SRSetRestorePointW`).
- **Startup, Storage, Privacy, and Power/Battery Stewardship**: Non-destructive Task Manager-compatible `StartupApproved` toggling, strictly allowlisted temporary file cleanup with personal-folder and reparse-point guards, 7 reversible Windows privacy controls with local network audit log, safe laptop-aware power plan management, and standard-API thermal/frequency diagnostics with zero Ring-0 kernel drivers.
- **Before-and-After Measurement Engine** (`WindowsMeasurementService`): Captures timestamped local snapshots (idle CPU, RAM used, free storage, running processes, boot duration when logged, battery wear, power plan, ACPI thermal counters) and separates configuration changes from measured deltas.
- **Accessible Native WinUI 3 Interface** (`PcSteward.App`): Dedicated accessible component library and 10 native Fluent 2 sections verified for keyboard navigation, Windows Narrator UI Automation, Light/Dark/High Contrast `ThemeDictionaries`, DPI scaling, and Reduced Motion.
- **Automated Security, Rollback, and Integration Tests**: Full xUnit suite (`PcSteward.Core.Tests`) plus GitHub Actions CI workflow.
