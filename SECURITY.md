# Security Policy

PC Steward is engineered as a conservative, least-privilege Windows maintenance and optimization utility. Every system-level operation is guarded by explicit policy enforcement, user confirmation, cryptographic or integrity verification where applicable, and reliable local rollback.

## Supported Versions

| Version | Supported Windows Targets | Security Updates |
| --- | --- | --- |
| `1.0.x` | Windows 11 (primary), Windows 10 2004–22H2 (Build 19041+, assessed compatibility) | Active |
| `< 1.0.0` | Pre-release / development builds | Not supported |

## Non-Negotiable Security Invariants

PC Steward enforces hard architectural invariants in `src/PcSteward.Core/Security/SecurityPolicyGuard.cs` and verifies them continuously in automated xUnit security tests (`tests/PcSteward.Core.Tests/SecurityPolicyTests.cs` and `SecurityAuditTests.cs`). Pull requests or code paths that violate any of the following invariants are unconditionally rejected:

1. **Zero Security Weakening**: PC Steward **never** disables, suspends, tampers with, or weakens:
   - Microsoft Defender Antivirus (`WinDefend`, `MDCoreSvc`, `WdNisSvc`, `WdBoot`, `WdFilter`, `Sense`, Tamper Protection, Real-Time Monitoring)
   - Windows Security Health (`SecurityHealthService`, `SecurityHealth` startup tray)
   - Windows Defender Firewall (`mpssvc`, `BFE`, FirewallPolicy profiles)
   - Microsoft Defender SmartScreen (`SmartScreenEnabled`, `EnableWebContentEvaluation`, `WebThreatDefSvc`)
   - Windows Update & Servicing (`wuauserv`, `UsoSvc`, `WaaSMedicSvc`, `TrustedInstaller`, `BITS`, `DoSvc`)
   - User Account Control / UAC (`EnableLUA`, `ConsentPromptBehaviorAdmin`, `PromptOnSecureDesktop`, `Appinfo`)
   - BitLocker Drive Encryption (`BDESVC`, `SOFTWARE\Policies\Microsoft\FVE`, `TBS`)
   - Core Isolation / HVCI / Credential Guard / LSA Protection (`DeviceGuard`, `Lsa`, `SgrmBroker`)
2. **Least-Privilege Execution (`asInvoker`)**:
   - `src/PcSteward.App/app.manifest` declares `level="asInvoker" uiAccess="false"`.
   - All read-only hardware, driver, storage, startup, power, and privacy inspections run as a standard user with zero UAC prompt.
   - PC Steward installs **no** persistent privileged Windows services, scheduled tasks, or auto-elevation helpers.
   - Machine-wide writes check `IElevationService.IsElevated` first and only request interactive UAC relaunch (`runas`) after explicit user action, with strict validation on relaunch arguments (`SEC-ELEV-001`).
3. **Zero Kernel Drivers (User-Mode Only)**:
   - PC Steward bundles **zero** Ring-0 kernel drivers (`.sys`) and never loads unsigned third-party hardware drivers to read CPU MSR registers.
   - All P/Invoke imports explicitly specify `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`, and all invoked system tools (`powercfg.exe`, `pnputil.exe`) are allowlisted and resolved strictly from `Environment.SystemDirectory` (`SEC-PROC-001`..`004`) using `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`).
4. **Strict Registry Allowlist + Security Denylist**:
   - Every registry write and delete passes through `SecurityPolicyGuard.EnsureRegistryWriteAllowed`.
   - Canonicalization collapses repeated slashes, rejects forward slashes and `..` traversal, normalizes `ControlSet001`/`ControlSet002` and `WOW6432Node` aliases, trims whitespace, and enforces protected prefix (`SEC-REG-001`) and protected value (`SEC-REG-002`) blocks before enforcing a strict allowlist of 17 documented, reversible registry subkeys (`SEC-REG-003`).
   - Exact pre-change existence, `RegistryValueKind`, and value payload (`DWord`, `QWord`, `String`, `ExpandString`, `Binary`, `MultiString`) are snapshotted prior to modification and reverted automatically if any partial write or journal persistence fails.
5. **Safe Allowlisted Cleanup & Traversal Protection**:
   - Cleanup is strictly opt-in, requires explicit confirmation, and only targets server-side allowlisted temporary categories (`%TEMP%`, Explorer `thumbcache_*.db`, `D3DSCache`, `CrashDumps` / WER `ReportArchive`, and elevated `%WINDIR%\Temp`).
   - Caller-injected paths outside the authoritative category roots are rejected (`SEC-FS-002`).
   - Personal folders (`Documents`, `Desktop`, `Pictures`, `Music`, `Videos`, `Downloads`, `OneDrive`, `AppData\Roaming`, `Favorites`), OS directories (`System32`, `SysWOW64`, `Program Files`), and PC Steward's own journal/backup directory (`%LocalAppData%\PcSteward`) are unconditionally forbidden (`SEC-FS-001`).
   - `SecurityPolicyGuard.EnsureSafeCleanupPath` blocks UNC paths, extended/device paths (`\\?\`, `\\.\`), Alternate Data Streams (`:`), and walks **every** directory component from root to target to block symbolic links and NTFS directory junctions (`SEC-FS-003`, `SEC-FS-004`).
   - Locked files and files modified within the last 5 minutes are skipped safely.

## Driver & Elevation Safety Model

Driver management is strictly verification-first and never performs silent or batch "update everything" installs:

1. **Verified Official Sources Only**:
   - Local driver scans perform zero network requests.
   - Optional Windows Update driver queries (`Microsoft.Update.Session` COM) execute only after explicit user action and are logged in `INetworkAuditLog`.
   - External vendor links are validated against `SecurityPolicyGuard.AllowedOfficialVendorDomains` (`SEC-NET-001`..`006`), requiring canonical HTTPS on port 443 with no embedded credentials, IP literals, or third-party driver aggregator domains.
2. **BIOS / UEFI Firmware Prohibition**:
   - Firmware device classes (`Firmware`, `SystemFirmware`, `BIOS`, `UEFI`), firmware device names, and raw `.inf` file contents declaring `Class=Firmware`, `GUID_DEVCLASS_FIRMWARE` (`{f2e7dd72-6468-4e36-b6f1-6488f42c1b52}`), or `UEFI\RES_` hardware IDs are blocked (`SEC-DRV-001`..`004`). PC Steward never flashes BIOS or UEFI firmware.
3. **Cryptographic Signature & Catalog Attestation**:
   - Only local `.inf` packages with a declared `[Version]` `CatalogFile` (validated against path traversal, `SEC-DRV-006`, and reparse/UNC/ADS attacks, `SEC-DRV-007`) can be staged.
   - PC Steward runs offline-safe Windows `WinVerifyTrust` (`WINTRUST_ACTION_GENERIC_VERIFY_V2` with `WTD_DISABLE_MD2_MD4` and `WTD_CACHE_ONLY_URL_RETRIEVAL`) on the companion `.cat` file **and** cryptographically verifies via `CryptCATAdminCalcHashFromFileHandle2` + `WINTRUST_CATALOG_INFO` that the `.inf` file's hash is attested inside that exact signed `.cat`. Unverified installers (`.exe`/`.msi`) and mismatched `.inf`/`.cat` pairs are blocked.
4. **Mandatory Pre-Install Backup & Rollback**:
   - Before staging any driver with `pnputil.exe /add-driver <inf> /install`, PC Steward exports the currently installed driver package via `pnputil.exe /export-driver` and records a `DriverBackupRecord`. If backup fails, driver installation is aborted before making any system modification.
   - Successful driver installs are logged in the integrity-checked transaction journal (`%LocalAppData%\PcSteward\journal.json`) with one-click rollback support.

## Rollback Integrity & Durability

- `JsonTransactionJournalService` writes each update to a unique temporary file, calls `FileStream.Flush(flushToDisk: true)`, and atomically swaps it into place using `File.Replace` (maintaining a last-known-good `journal.json.bak` recovery file).
- Every journal entry carries a SHA-256 integrity hash verified using constant-time comparison (`CryptographicOperations.FixedTimeEquals`) prior to any individual or LIFO batch rollback. Externally tampered journal entries are refused.

## Dependencies

PC Steward uses only minimal, pinned, official Microsoft / .NET Foundation / xUnit NuGet packages (`System.Management`, `System.Diagnostics.PerformanceCounter`, `System.ServiceProcess.ServiceController`, `Microsoft.WindowsAppSDK`, `Microsoft.Windows.SDK.BuildTools`, `CommunityToolkit.Mvvm`, and test packages in the test project). Zero opaque binaries, telemetry SDKs, or third-party kernel drivers are included.

## Reporting a Vulnerability

If you discover a security policy bypass, privilege escalation path, rollback integrity defect, or privacy leak in PC Steward:

1. **Do not open a public issue with exploit details before coordination.**
2. Report privately via **GitHub Security Advisories** ("Report a vulnerability" in the repository's **Security** tab), or contact the maintainers directly through the security contact listed in repository metadata.
3. Include:
   - Affected component, file path, and version (`1.0.x`)
   - Step-by-step reproduction or proof-of-concept test case
   - Assessed impact (e.g., policy rule bypassed, privilege boundary crossed)
4. **Response Targets**:
   - Initial acknowledgment within **48 hours**
   - Triage and severity assessment within **5 business days**
   - Coordinated remediation, regression test addition in `SecurityAuditTests.cs`, and advisory publication once a fix is verified.
