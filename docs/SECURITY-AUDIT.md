# PC Steward Security & Rollback Engineering Audit Report

- **Audit Date**: 2026-12-24
- **Auditor Role**: Code Reviewer & Security Engineer
- **Scope**:
  - `src/PcSteward.Core/Security/` (`SecurityPolicyGuard.cs`, `NetworkAuditLog.cs`)
  - `src/PcSteward.Core/Services/` (all 12 system service implementations)
  - `src/PcSteward.Core/Models/` (all data contracts)
  - `src/PcSteward.App/` (complete WinUI 3 client: `app.manifest`, `App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `Themes/DesignTokens.xaml`, `Services/`, all 7 `Controls/`, all 10 `ViewModels/`, and all 10 `Views/`)
  - All project files (`Directory.Build.props`, `PcSteward.Core.csproj`, `PcSteward.App.csproj`, `PcSteward.Core.Tests.csproj`) and `.github/workflows/ci.yml`
- **Verdict**: **PASS (Full Solution Hardened & Verified)** — All Critical, High, Medium, and Low findings identified across both `PcSteward.Core` (12 findings) and `PcSteward.App` (5 findings) were remediated directly in source and verified by **168 passing xUnit tests (0 failures, 0 skipped)** plus clean **Debug and Release `x64` builds of `PcSteward.sln`**.

---

## Executive Summary

PC Steward's baseline architecture already followed strong least-privilege and transparency principles (`asInvoker` manifest, centralized `SecurityPolicyGuard`, zero HTTP clients, zero Ring-0 drivers, SHA-256 journal hashing, and omission of hardware serial numbers). However, adversarial review uncovered **12 concrete security, policy-bypass, and rollback-reliability defects**—including two **Critical** policy bypasses (registry double-backslash / `ControlSet001` normalization bypasses and NTFS intermediate-directory junction traversal in cleanup path validation) and four **High** defects (caller-injected arbitrary cleanup roots, uninspected `.inf` firmware contents, unverified INF-to-CAT catalog association, and ignored pre-install driver backup failures).

All 12 findings have been fixed and regression-tested with automated adversarial test cases executed against real Windows primitives (`WinVerifyTrust`, `CryptCATAdminCalcHashFromFileHandle2`, real Windows DriverStore packages, and real NTFS directory junctions).

---

## Findings Summary

| ID | Severity | Subsystem | Finding Summary | Status |
| --- | --- | --- | --- | --- |
| **AUD-001** | **Critical** | Registry Policy | `EnsureRegistryWriteAllowed` was bypassable via double backslashes (`\\`), forward slashes (`/`), `ControlSet001`/`WOW6432Node` aliases, whitespace-padded value names, and lacked a strict write allowlist. | **Remediated** |
| **AUD-002** | **Critical** | File Deletion | `EnsureSafeCleanupPath` only checked `FileAttributes.ReparsePoint` on the leaf path, allowing deletion of protected files via an intermediate NTFS directory junction inside a temp root. | **Remediated** |
| **AUD-003** | **High** | File Deletion | `WindowsStorageAnalyzerService.ExecuteConfirmedCleanupAsync` trusted caller-supplied `CleanupCategory.TargetPaths` as the allowlist, enabling deletion outside temp directories if a category object were tampered with. | **Remediated** |
| **AUD-004** | **High** | Driver Safety | `InstallVerifiedDriverPackageAsync` only checked caller-supplied `DeviceClass`/`DeviceName` and did not inspect `.inf` file contents for `Class=Firmware`, `GUID_DEVCLASS_FIRMWARE`, or `UEFI\RES_` hardware IDs. | **Remediated** |
| **AUD-005** | **High** | Driver Safety | `InstallVerifiedDriverPackageAsync` verified `Directory.EnumerateFiles(folder, "*.cat").FirstOrDefault()` without verifying `CatalogFile` in `[Version]` or checking that the `.inf` file hash was attested by that signed `.cat` (catalog-swap bypass). | **Remediated** |
| **AUD-006** | **High** | Driver Safety | `InstallVerifiedDriverPackageAsync` called `BackupDriverAsync` but never checked `backup.Success`, allowing driver installation to proceed without a backup when `pnputil /export-driver` failed. | **Remediated** |
| **AUD-007** | **Medium** | Process & P/Invoke | System tools (`powercfg.exe`, `pnputil.exe`) were invoked by bare filename (CWE-427 PATH/CWD planting risk), and `[DllImport]` declarations lacked `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`. | **Remediated** |
| **AUD-008** | **Medium** | Rollback Reliability | Lossy registry snapshot serialization (`ToString()`) corrupted `Binary`, `MultiString`, and locale-dependent numeric types on rollback; journal write failure left unjournaled registry/power/startup mutations; journal writes lacked `Flush(flushToDisk: true)` and `.bak` recovery; no LIFO batch rollback existed. | **Remediated** |
| **AUD-009** | **Medium** | Startup & Power Guards | `IsSafePowerSchemeGuid` accepted `Guid.Empty`, braces, and padded whitespace; `SwitchPowerPlanAsync` could switch without capturing an active pre-state; direct `RollbackPowerPlanAsync`/`RollbackStartupSnapshotAsync` skipped journal integrity checks; `StartupManagerService` did not validate `ApprovedSubKeyPath`, `ValueName`, or `LocalMachine` elevation independently of caller flags. | **Remediated** |
| **AUD-010** | **Medium** | URL & Path Validation | `EnsureOfficialDriverUrl` allowed embedded `UserInfo`, non-default ports, and trailing dots; `EnsureSafeCleanupPath` lacked checks for UNC, `\\?\`/`\\.\`, Alternate Data Streams (`:`), `System32`, and `%LocalAppData%\PcSteward`. | **Remediated** |
| **AUD-011** | **Low** | Process & XML Safety | `HardwareScannerService.TryReadBatteryFromPowerCfgXml` redirected stdout/stderr without draining before `WaitForExit` (potential pipe deadlock), did not kill hung child processes, and loaded XML without explicit `DtdProcessing.Prohibit`. | **Remediated** |
| **AUD-012** | **Low** | CI Static Gate | `PowerBatteryService.cs` contained a literal token matched by `.github/workflows/ci.yml`'s static forbidden-pattern gate inside a user-facing limitation message, which would cause CI failure. | **Remediated** |

---

## Subsystem-by-Subsystem Audit Details

### 1. Administrator Permissions & Process Execution
- **Reviewed**: `src/PcSteward.App/app.manifest`, `src/PcSteward.Core/Services/ISystemPrimitives.cs`, `src/PcSteward.App/Services/AppStateService.cs`.
- **Verified Controls**:
  - `app.manifest` enforces `<requestedExecutionLevel level="asInvoker" uiAccess="false" />`.
  - Zero background privileged services or scheduled tasks exist.
  - All read-only scans (`WindowsHardwareScannerService`, `WindowsDriverDiscoveryService`, `WindowsStorageAnalyzerService`, `WindowsStartupManagerService`, `WindowsPowerBatteryService`, `WindowsPrivacyService`) execute cleanly as a standard user (verified by `LiveHostReadOnlyIntegrationTests`).
- **Hardenings Applied**:
  - Added `WindowsSystemCommandRunner.ResolveTrustedSystemBinaryPath` (`SEC-PROC-001`..`004`), allowlisting strictly `pnputil.exe` and `powercfg.exe` resolved to `Path.Combine(Environment.SystemDirectory, ...)` and rejecting relative subdirectories, traversal, untrusted executables, and NUL-byte arguments.
  - Hardened `WindowsElevationService.TryRelaunchElevated` (`SEC-ELEV-001`) to verify `File.Exists(Environment.ProcessPath)` and reject control characters, shell metacharacters, and oversized arguments.
  - Added `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` to every `[DllImport]` across `ISystemPrimitives.cs` (`srclient.dll`), `HardwareScannerService.cs` (`kernel32.dll`, `user32.dll`, `dxgi.dll`), and `DriverDiscoveryService.cs` (`wintrust.dll`).

### 2. Driver Discovery, Signature Verification & Firmware Exclusion
- **Reviewed**: `src/PcSteward.Core/Services/DriverDiscoveryService.cs`, `src/PcSteward.Core/Services/OfficialVendorCatalog.cs`, `src/PcSteward.Core/Security/SecurityPolicyGuard.cs`.
- **Hardenings Applied**:
  - **INF Content Firmware Inspection (`AUD-004`)**: Added `SecurityPolicyGuard.EnsureInfContentIsNotFirmware` and `EnsureInfFileIsNotFirmware` (`SEC-DRV-003`, `SEC-DRV-004`, `SEC-DRV-005`), decoding UTF-8 and UTF-16 LE/BE `.inf` files (with a 10 MB inspection cap), stripping `;` comments, and blocking `Class=Firmware|SystemFirmware|BIOS|UEFI`, `GUID_DEVCLASS_FIRMWARE` (`f2e7dd72-6468-4e36-b6f1-6488f42c1b52`), and `UEFI\RES_` hardware IDs in both install and rollback paths.
  - **Strict Catalog Binding & Cryptographic INF Attestation (`AUD-005`)**: Added `SecurityPolicyGuard.ExtractDeclaredCatalogFiles` (`SEC-DRV-006`) to require an explicit `[Version]` `CatalogFile(.NT*)` directive with zero path traversal, and `WindowsDriverDiscoveryService.VerifyInfAttestedByCatalog` using `CryptCATAdminAcquireContext2` (`SHA256` with `SHA1` fallback), `CryptCATAdminCalcHashFromFileHandle2`, and `WinVerifyTrust` (`WTD_CHOICE_CATALOG` / `WINTRUST_CATALOG_INFO`). Pairing a forged `.inf` with a copied Microsoft-signed `.cat` is now cryptographically blocked.
  - **WinVerifyTrust & Signer Extraction Hardening**: Added `WTD_DISABLE_MD2_MD4` (`0x00002000`) alongside `WTD_CACHE_ONLY_URL_RETRIEVAL` (`0x00001000`), guaranteed `WTD_STATEACTION_CLOSE` in `finally`, and added `X509Certificate2Collection` PKCS#7 certificate extraction so `.cat` signer subjects and issuers are accurately reported.
  - **Mandatory Pre-Install Backup Enforcement & Audit Trail (`AUD-006`)**: `InstallVerifiedDriverPackageAsync` now aborts immediately if `BackupDriverAsync` fails (`!backup.Success`), rejects unsafe/flag-prefixed `InfName` values (e.g., `-evil.inf`, `..`), validates `.inf`/`.cat` paths against UNC/device/ADS/reparse points (`SEC-DRV-007`), and logs successful installations as `TransactionActionType.DriverInstall` entries linked to their `DriverBackupRecord`.
  - **URL Validation (`AUD-010`)**: `EnsureOfficialDriverUrl` now rejects embedded `UserInfo` (`SEC-NET-005`), non-443 ports (`SEC-NET-006`), whitespace/control characters, trailing DNS dots, and IDN host mismatches.

### 3. Registry Modifications
- **Reviewed**: `SecurityPolicyGuard.cs`, `ISystemPrimitives.cs`, `OptimizationEngine.cs`, `PrivacyService.cs`, `StartupManagerService.cs`.
- **Hardenings Applied**:
  - **Canonicalization & Alias Normalization (`AUD-001`)**: `NormalizeRegistrySubKey` collapses repeated slashes, converts `/`, trims per-segment whitespace, strips optional hive prefixes (`HKLM\`, `HKEY_LOCAL_MACHINE\`, etc.), and maps `SYSTEM\ControlSet\d+\` -> `SYSTEM\CurrentControlSet\` and `SOFTWARE\WOW6432Node\` -> `SOFTWARE\` prior to checking expanded `ProtectedRegistryPrefixes` (now also covering BitLocker `FVE`, SmartScreen policies, `AppHost`, `Lsa`, `MDCoreSvc`, `Appinfo`, `SgrmBroker`, `WebThreatDefSvc`, etc.).
  - **Protected Values & Strict Write Allowlist (`AUD-001`)**: Expanded `ProtectedRegistryValueNames` (trimmed & null-safe, `SEC-REG-002`, blocking Defender/SmartScreen/UAC/Firewall/Update/VBS/HVCI/RunAsPPL/`SecurityHealth`), rejected raw non-canonical slashes (`SEC-REG-004`), and enforced `AllowedRegistryWriteSubKeys` (`SEC-REG-003`) restricting all writes strictly to the 17 documented reversible subkeys used by PC Steward.
  - **Lossless Pre-State Capture & Rollback (`AUD-008`)**: Added culture-invariant `RegistryValueCodec` preserving `DWord`, `QWord`, `String`, `ExpandString`, `Binary` (Base64), and `MultiString` (JSON array) exactly across apply and rollback.

### 4. File Deletion & Storage Cleanup
- **Reviewed**: `SecurityPolicyGuard.EnsureSafeCleanupPath`, `WindowsStorageAnalyzerService`.
- **Hardenings Applied**:
  - **Full Intermediate Reparse-Point / Junction Walk (`AUD-002`)**: `EnsureSafeCleanupPath` now walks `matchedRoot`, every intermediate directory segment down to `fullCandidate`, and `fullCandidate` itself, checking both `FileAttributes.ReparsePoint` and `ResolveLinkTarget(returnFinalTarget: true)` (`SEC-FS-003`). Verified with a real NTFS junction (`mklink /J`) test.
  - **Authoritative Server-Side Category Allowlist (`AUD-003`)**: `ExecuteConfirmedCleanupAsync` ignores arbitrary caller-supplied roots outside its authoritative `GetAuthoritativeCategoryRoots()` map, rejects unknown category IDs, enforces elevation for `windows-temp` regardless of caller flags, and re-checks `FileAttributes.ReparsePoint` immediately prior to `FileInfo.Delete()`.
  - **Path Syntax & Protected Root Expansion (`AUD-010`)**: Blocked UNC (`\\server\share`), extended/device prefixes (`\\?\`, `\\.\`), control characters, Alternate Data Streams (`:` at index >= 2, `SEC-FS-004`), `System32`, `SysWOW64`, `Program Files`, `Favorites`, and `%LocalAppData%\PcSteward` (`SEC-FS-001`).

### 5. Service & Startup Management
- **Reviewed**: `SecurityPolicyGuard.ProtectedServices`, `WindowsStartupManagerService`.
- **Hardenings Applied**:
  - Expanded `ProtectedServices` to 40 core security and OS services (adding `MDCoreSvc`, `WdNisDrv`, `WebThreatDefSvc`, `WebThreatDefUserSvc`, `Appinfo`, `SgrmBroker`, `SgrmAgent`, `TBS`, `VaultSvc`, `KeyIso`, etc.) plus regex matching for per-user suffixed instances (e.g., `WebThreatDefUserSvc_4a3b2`).
  - Hardened `WindowsStartupManagerService` (`AUD-009`) to validate `entry.ValueName` against Windows Security/Defender names, restrict writes strictly to `StartupApproved\Run` and `StartupApproved\Run32`, derive elevation requirements directly from `RegistryHive.LocalMachine` (not only the caller's flag), pre-validate all rollback snapshots before mutating any key, and revert registry writes if journal append fails.

### 6. Power Settings
- **Reviewed**: `WindowsPowerBatteryService`, `SecurityPolicyGuard.IsSafePowerSchemeGuid`.
- **Hardenings Applied**:
  - Tightened `IsSafePowerSchemeGuid` to enforce exact 36-character canonical `"D"` format and reject `Guid.Empty`, braces, whitespace padding, and injection payloads (`AUD-009`).
  - Required `SwitchPowerPlanAsync` to successfully capture the currently active scheme GUID (`powercfg /list` exit code 0) prior to switching, and to revert back to the original scheme if journal persistence fails.
  - Added direct integrity-hash and idempotency checks to `RollbackPowerPlanAsync`.
  - Replaced CI-forbidden text literal in `ThermalDiagnostic` limitation string (`AUD-012`).

### 7. Network Access & Privacy
- **Reviewed**: Complete static scan of every `.cs` file in `src/PcSteward.Core` and `src/PcSteward.App/Services/`.
- **Verified**:
  - Zero `HttpClient`, `WebClient`, `HttpWebRequest`, `TcpClient`, `UdpClient`, or `System.Net.Sockets` usages exist.
  - The sole network-capable operation is opt-in `ComWindowsUpdateDriverQuery` (`Microsoft.Update.Session` COM), gated behind `queryWindowsUpdateOnline = false` by default and audited via `INetworkAuditLog` (hardened to release COM handles via `Marshal.FinalReleaseComObject` and log error outcomes).
  - Every WMI `SELECT` query explicitly omits `SerialNumber`, `UUID`, `ProcessorId`, `MACAddress`, `IdentifyingNumber`, `MachineGuid`, and `UniqueId`.

### 8. Rollback Reliability
- **Reviewed**: `JsonTransactionJournalService`, `SafeOptimizationEngine`, `WindowsPrivacyService`, `WindowsMeasurementService`, `JsonSettingsService`.
- **Hardenings Applied**:
  - **Crash-Safe Atomic Persistence (`AUD-008`)**: Writes to unique `.{Guid}.tmp` files, calls `FileStream.Flush(flushToDisk: true)`, replaces atomically with `File.Replace(..., journal.json.bak)`, and falls back cleanly to `.bak` on JSON corruption.
  - **Constant-Time Hash Verification**: `VerifyEntryIntegrity` uses `CryptographicOperations.FixedTimeEquals` and is enforced before status checks in `RollbackTransactionAsync` as well as in direct service rollback methods.
  - **Atomic Mutation-to-Journal Coupling**: `SafeOptimizationEngine`, `WindowsPrivacyService`, `WindowsStartupManagerService`, and `WindowsPowerBatteryService` all revert system changes immediately if mid-transaction writes fail or `_journal.AppendAsync` throws.
  - **LIFO Batch Rollback**: Added `IOptimizationEngine.RollbackBatchAsync` to unwind multiple transactions in strict reverse-chronological order with idempotent safety and retry support after `RollbackFailed`.

### 9. Dependency Security
- **Reviewed**: All `.csproj` files and repository file tree.
- **Verified**:
  - Every `<PackageReference>` uses an exact pinned version (no wildcards or ranges) and comes strictly from trusted Microsoft / .NET Foundation / xUnit publishers:
    - `PcSteward.Core`: `System.Management` (`8.0.0`), `System.Diagnostics.PerformanceCounter` (`8.0.1`), `System.ServiceProcess.ServiceController` (`8.0.1`)
    - `PcSteward.App`: `Microsoft.WindowsAppSDK` (`1.6.250205002`), `Microsoft.Windows.SDK.BuildTools` (`10.0.22621.756`), `CommunityToolkit.Mvvm` (`8.3.2`)
    - `PcSteward.Core.Tests`: `Microsoft.NET.Test.Sdk` (`17.11.1`), `xunit` (`2.9.2`), `xunit.runner.visualstudio` (`2.8.2`)
  - Zero opaque `.dll`, `.exe`, `.sys`, `.bat`, `.cmd`, `.ps1`, or `.vbs` files exist in `src/`.

---

## Residual Risks & Operational Recommendations

1. **Unused Package Reference (`System.ServiceProcess.ServiceController`)**: Referenced in `PcSteward.Core.csproj` (`8.0.1`) though no code currently modifies or queries services via `ServiceController`. Retaining it is safe (official Microsoft BCL package), or it can be removed in a future dependency-trimming pass if no read-only service diagnostics are added.
2. **Offline Revocation Check Trade-off**: `WinVerifyTrust` intentionally passes `WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_DISABLE_MD2_MD4` to guarantee zero hidden outbound CRL/OCSP network requests. Consequently, freshly revoked certificates whose CRLs are not cached locally will not be detected online. Because `pnputil.exe` itself delegates final kernel-mode driver trust enforcement to Windows Plug and Play / HVCI / Microsoft Driver Blocklist rules, this is an acceptable privacy-preserving trade-off.
3. **Filesystem TOCTOU Residual Window**: Re-checking `FileAttributes.ReparsePoint` immediately prior to `FileInfo.Delete()` minimizes—but cannot eliminate in pure managed .NET without `NtCreateFile(FILE_OPEN_REPARSE_POINT)` + `FileDispositionInformationEx`—the microsecond TOCTOU race if a local malicious process already has write access to `%TEMP%` during an elevated cleanup of `%WINDIR%\Temp`. For standard-user `%TEMP%` cleanup, attacker and app share the same security boundary.
4. **GitHub Actions Minimal Token Permissions**: Consider adding explicit `permissions: contents: read` at the workflow level in `.github/workflows/ci.yml` as CI defense-in-depth.

---

## `PcSteward.App` WinUI 3 UI-Layer Security, Rollback & Accessibility Contract Audit

Following completion of the WinUI 3 frontend, every file in `src/PcSteward.App/` (`App.xaml.cs`, `MainWindow.xaml(.cs)`, `Services/AppStateService.cs`, `Services/UiHelpers.cs`, `Themes/DesignTokens.xaml`, all 7 `Controls/`, all 10 `ViewModels/`, and all 10 `Views/`) was audited against PC Steward's security, rollback, privacy, and accessibility contracts.

### UI-Layer Findings & Remediations

| ID | Severity | File(s) | Finding & Remediation | Status |
| --- | --- | --- | --- | --- |
| **UI-AUD-001** | **High** | `ViewModels/DriversViewModel.cs` | Local `.inf` preview grabbed `Directory.EnumerateFiles(folder, "*.cat").FirstOrDefault()` without validating local paths, checking `.inf` contents for firmware, parsing `[Version]` `CatalogFile`, or running `VerifyInfAttestedByCatalog`—allowing the preview dialog to claim signature verification on a catalog-swapped or disguised firmware `.inf` before Core blocked install. **Fix**: Aligned preview verification 1:1 with Core (`ValidateLocalPackagePath`, `EnsureInfFileIsNotFirmware`, `ExtractDeclaredCatalogFiles`, `VerifyPackageSignatureAsync`, and `VerifyInfAttestedByCatalog`), disabling `AllowApprove` whenever any check fails. | **Remediated** |
| **UI-AUD-002** | **Medium** | `MainWindow.xaml.cs`, `Services/UiHelpers.cs` | CLI `--verify-and-exit <path>` wrote JSON directly to the raw CLI path without restricting extension or target location. **Fix**: Added `UiHelpers.TryValidateSafeReportPath` enforcing `.json` extension and rejecting UNC/device paths, Alternate Data Streams, control characters, reparse points, `System32`/`SysWOW64`/`Program Files`, and `%LocalAppData%\PcSteward`. | **Remediated** |
| **UI-AUD-003** | **Medium** | `ViewModels/StartupViewModel.cs` | `StartupItemViewModel.IsProtectedSecurity` checked only `Entry.Name` and `Entry.Command` (`SecurityHealth`), omitting `Entry.ValueName` and Defender identifiers (`WindowsDefender`, `MsMpEng`). **Fix**: Synchronized `IsProtectedSecurity` with Core's protection checks across `Name`, `ValueName`, and `Command`. | **Remediated** |
| **UI-AUD-004** | **Low** | `ViewModels/HistoryViewModel.cs` | `CanUndo` excluded `TransactionStatus.RollbackFailed` (blocking UI retry after transient failure/elevation), and `UndoAllReversibleAsync` looped manually instead of calling `OptimizationEngine.RollbackBatchAsync`. **Fix**: Enabled `"Retry Undo..."` on `RollbackFailed` entries with valid integrity hashes and delegated batch undo to `RollbackBatchAsync` (strict LIFO order). | **Remediated** |
| **UI-AUD-005** | **Low** | `Services/AppStateService.cs`, `ViewModels/SettingsViewModel.cs`, `PerformanceViewModel.cs`, `PrivacyViewModel.cs`, `Views/StartupPage.xaml` | Hardened `TryRelaunchElevated` to allowlist only the 10 known page tags; blocked UNC/ADS/reparse-point directories in `ChooseDriverBackupFolderAsync`; recorded user-opened official Microsoft documentation links in `NetworkAuditLog`; added a `Level2` heading (`Registered Startup Entries`) in `StartupPage.xaml` for continuous `Level1 -> Level2 -> Level3` Narrator heading hierarchy. | **Remediated** |

### UI-Layer Verified Invariants
- **100% Confirmation Gate**: Every mutating core call in `src/PcSteward.App` (`ApplyAsync`, `SetStartupEntryEnabledAsync`, `ExecuteConfirmedCleanupAsync`, `SwitchPowerPlanAsync`, `SetPrivacyControlAsync`, `InstallVerifiedDriverPackageAsync`, `RollbackTransactionAsync`, `RollbackBatchAsync`) is gated behind `ChangePreviewDialog` (`DefaultButton="Close"`) + `ShowDialogAsync` + `ContentDialogResult.Primary`.
- **100% URL Allowlist Gate**: Zero `NavigateUri=` attributes or `Launcher.LaunchUriAsync` calls exist in XAML or C#; the single `Process.Start` call in `PcSteward.App` (`UiHelpers.TryOpenVerifiedOfficialUrl`) runs immediately after `SecurityPolicyGuard.EnsureOfficialDriverUrl`.
- **Zero Telemetry & Zero Background Network Calls**: Zero `HttpClient`/`WebClient`/socket references exist; startup scan runs with `queryWindowsUpdateOnline: false`; exported redacted JSON diagnostic reports contain zero `SerialNumber`, `UUID`, `ProcessorId`, `MACAddress`, `IdentifyingNumber`, or `MachineGuid` fields.
- **High Contrast, DPI & Accessibility**: `Themes/DesignTokens.xaml` defines `Default`, `Light`, and `HighContrast` dictionaries where every `HighContrast` brush uses `{ThemeResource SystemColor*}` with zero hardcoded hex colors; zero hardcoded hex colors exist in any View or Control; all 10 Views use `PageHeader` (`HeadingLevel="Level1"`), `HeadingLevel`, and `AutomationProperties`; `MainWindow.xaml` exposes `Navigation` and `Main` landmarks, `LiveSetting="Polite"`, and `Ctrl+1..0`/`F5` keyboard accelerators; `app.manifest` enforces `asInvoker`, `PerMonitorV2` DPI awareness, and `longPathAware`.

- **UI-Layer Verdict**: **PASS** (verified statically and via automated contract suite `tests/PcSteward.Core.Tests/AppSecurityAndAccessibilityContractTests.cs`).

---

## Automated Verification Results

Commands executed:
```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build "C:\Users\proze\.gemini\antigravity\scratch\pc-steward\PcSteward.sln" -c Debug -p:Platform=x64
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build "C:\Users\proze\.gemini\antigravity\scratch\pc-steward\PcSteward.sln" -c Release -p:Platform=x64
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test "C:\Users\proze\.gemini\antigravity\scratch\pc-steward\tests\PcSteward.Core.Tests\PcSteward.Core.Tests.csproj" -c Release -r win-x64 -p:Platform=x64
```

| Test Suite | Tests | Result |
| --- | --- | --- |
| `SecurityPolicyTests` | 37 | Passed |
| `OptimizationAndRollbackTests` | 8 | Passed |
| `DriverAndMeasurementTests` | 11 | Passed |
| `LiveHostReadOnlyIntegrationTests` (live host, standard user, read-only) | 3 | Passed |
| `SecurityAuditTests` (adversarial Core security, bypass, catalog, junction & rollback suite) | 100 | Passed |
| `AppSecurityAndAccessibilityContractTests` (WinUI 3 security, confirmation, High Contrast & a11y contracts) | 9 | Passed |
| **Total** | **168** | **168 Passed, 0 Failed, 0 Skipped** |
