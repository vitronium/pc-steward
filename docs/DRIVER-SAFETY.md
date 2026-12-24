# Driver Discovery, Verification, and Rollback Safety

Updating Windows drivers carelessly is one of the fastest ways to cause black screens, broken Wi-Fi, audio loss, or unstable laptop sleep states. PC Steward treats driver management as a conservative verification workflow rather than an automated "update everything" button.

## Why Driver Date Alone Is Never Proof of an Outdated Driver

Many commercial driver-updater utilities scan `Win32_PnPSignedDriver.DriverDate` and alarm users with warnings about "2006 drivers." This is misleading: **Microsoft intentionally timestamps built-in Windows inbox drivers as `2006-06-21`** so that newer-dated OEM or hardware-vendor packages take priority during Windows Plug and Play ranking when an OEM supplies one.

On a typical modern Windows 10 or Windows 11 laptop, more than half of all installed device drivers legitimately carry the `2006-06-21` date. PC Steward detects this convention (`IsMicrosoftInboxTimestamp`) and explains it clearly instead of flagging healthy system drivers as outdated.

## Verified Sources Only

PC Steward restricts driver verification strictly to:
1. **Windows Update (`Microsoft.Update.Session`)**: Queried *only* when the user explicitly enables external driver lookups and triggers a check. Matches candidates using Hardware IDs (`PCI\VEN_...`, `ACPI\...`, `USB\...`) and device models for the exact installed Windows build and CPU architecture.
2. **Official Manufacturer Portals (HTTPS Allowlist)**: Curated, `SecurityPolicyGuard`-validated HTTPS URLs for:
   - **Silicon Vendors**: Intel, AMD, NVIDIA
   - **PC / Laptop OEMs**: Dell, HP, Lenovo, ASUS, Acer, MSI, Microsoft Surface

PC Steward **never** downloads executables from third-party driver aggregator websites, **never** bundles opaque driver downloaders, and reports *"No verified source available"* honestly when no official mapping exists.

## Pre-Install Verification and Recovery Workflow

When a user inspects and approves an individual local driver package (`.inf` with companion `.cat` security catalog):
1. **Firmware Exclusion Check**: PC Steward inspects both the device class (`Firmware`, `SystemFirmware`) and the `.inf` contents to ensure BIOS/UEFI firmware flashes are never automated.
2. **Authenticode Digital Signature & Integrity Verification**: Runs Windows `WinVerifyTrust` (`WINTRUST_ACTION_GENERIC_VERIFY_V2`, offline-safe with `CACHE_ONLY_URL_RETRIEVAL`) and computes the package SHA-256 hash. Unsigned or untrusted packages are blocked before elevation or staging.
3. **Explicit Individual Approval**: Users review device name, current version, risk classification, reboot requirement, and signature subject in `ChangePreviewDialog`.
4. **Automatic Pre-Install Driver Backup**: Before staging any package, PC Steward runs `pnputil.exe /export-driver <oemXX.inf> <backupDir>` to preserve the currently installed driver files and logs a `DriverBackupRecord` in the local transaction journal.
5. **Verified Rollback Path**: Users can restore any backed-up driver from **Optimization History** (`pnputil.exe /add-driver <backup.inf> /install`) or use Windows Device Manager (*Properties -> Driver -> Roll Back Driver*).

## BIOS and UEFI Firmware Policy

BIOS/UEFI updates carry irreversible bricking risk if power is lost or a mismatched image is flashed. PC Steward **never forces, queues, or installs BIOS/UEFI firmware updates**. Users should apply firmware updates only directly through their laptop/motherboard manufacturer's official guidance when resolving a specific hardware issue or security advisory.
