# Privacy Policy & Local-Only Architecture

PC Steward is designed from the ground up to operate **strictly locally on your Windows device**. It does not operate backend servers, does not collect telemetry, does not profile your hardware, and does not transmit personal data.

## Zero-Collection Commitments

PC Steward makes the following verifiable technical commitments (audited in code and enforced by automated static and runtime tests):

- **Zero Telemetry & Analytics**: No crash reporting SDKs, usage metrics, behavioral tracking, feature-usage pings, or third-party analytics libraries exist in the codebase.
- **Zero Background Network Activity**: Under default settings, PC Steward makes **zero** outbound network requests at launch, during hardware/driver/storage/startup/power/privacy scans, or in the background.
- **Zero HTTP Client Code in Core**: `PcSteward.Core` contains zero references to `HttpClient`, `WebClient`, `HttpWebRequest`, or raw network sockets.
- **Zero Account or Cloud Sync**: No sign-in, license check, cloud profile, or remote configuration fetch is performed.
- **Zero Personal File Inspection**: Storage analysis inspects only allowlisted OS temporary/cache directories (`%TEMP%`, Explorer thumbnail cache, DirectX shader cache, crash dumps, and optional `%WINDIR%\Temp`). Personal folders (`Documents`, `Desktop`, `Pictures`, `Music`, `Videos`, `Downloads`, `OneDrive`, `AppData\Roaming`) are explicitly blocked from cleanup by `SecurityPolicyGuard`.
- **Zero Hidden Certificate Revocation Fetches**: Authenticode signature verification (`WinVerifyTrust`) uses `WTD_CACHE_ONLY_URL_RETRIEVAL` so verifying local driver packages does not silently trigger outbound CRL/OCSP traffic.

## Hardware Identifiers Explicitly Omitted

Even for purely local inspection and optional user-exported diagnostic reports, PC Steward intentionally **never queries, stores, serializes, or exports** persistent hardware or machine tracking identifiers. Every WMI `SELECT` query in `PcSteward.Core` explicitly omits:

| Omitted Identifier Property | Hardware / OS Scope |
| --- | --- |
| `SerialNumber` | Motherboard (`Win32_BaseBoard`), BIOS (`Win32_BIOS`), RAM (`Win32_PhysicalMemory`), Disks (`MSFT_PhysicalDisk`, `Win32_DiskDrive`), Battery XML |
| `UUID` | SMBIOS System UUID (`Win32_ComputerSystemProduct`) |
| `ProcessorId` | CPU silicon ID (`Win32_Processor`) |
| `MACAddress` | Network adapter hardware address (`Win32_NetworkAdapter`) |
| `IdentifyingNumber` | OEM chassis/product serial identifier |
| `MachineGuid` | Windows cryptographic machine GUID |
| `UniqueId` | Physical disk unique storage identifier (`MSFT_PhysicalDisk`) |

Automated tests in `SecurityPolicyTests.cs`, `LiveHostReadOnlyIntegrationTests.cs`, and `SecurityAuditTests.cs` verify both WMI queries and serialized `HardwareProfile` payloads contain none of these identifiers.

## Data Stored Locally on Your PC

All application state remains strictly on your local disk under `%LocalAppData%\PcSteward\`:

| Local File / Directory | Purpose | Leaves Your PC? |
| --- | --- | --- |
| `%LocalAppData%\PcSteward\settings.json` | Theme preference, reduced-motion override, opt-in driver lookup toggle, restore point toggle, driver backup folder path | Never |
| `%LocalAppData%\PcSteward\journal.json` (and `.bak`) | Integrity-checked SHA-256 rollback history of applied optimizations, startup toggles, privacy settings, power plan switches, cleanup counts, and driver backups | Never |
| `%LocalAppData%\PcSteward\snapshots.json` | Local before/after system measurement snapshots (CPU%, memory usage, free disk space, process count, boot duration) | Never |
| `%LocalAppData%\PcSteward\DriverBackups\` | Pre-install driver packages exported via `pnputil.exe /export-driver` for rollback | Never |

You may delete `%LocalAppData%\PcSteward\` at any time to remove all local history and preferences (note that deleting `journal.json` or `DriverBackups` removes PC Steward's automated undo records for prior changes).

## Disclosed Opt-In Network Behavior

PC Steward performs external network activity **only** in two explicit, user-initiated scenarios:

1. **Optional Windows Update Driver Search**:
   - Disabled by default (`AppSettingsModel.AllowExternalDriverLookups = false`, `queryWindowsUpdateOnline = false`).
   - Only when the user explicitly requests a Windows Update driver check does `ComWindowsUpdateDriverQuery` invoke Windows' built-in `Microsoft.Update.Session` COM API (`searcher.Online = true`) to perform a read-only search (`IsInstalled=0 and Type='Driver' and IsHidden=0`) against Microsoft Windows Update.
   - Every dispatched query is recorded in the in-app **Network Audit Log** (`INetworkAuditLog`), displaying the timestamp, destination (`windowsupdate.com (Windows Update Agent)`), purpose, user-initiated status, and outcome.
2. **Opening Verified Official Vendor or Microsoft Documentation Links**:
   - When the user clicks a vendor portal link (Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, Microsoft Surface) or a Microsoft Learn documentation link, PC Steward validates the URL against `SecurityPolicyGuard.EnsureOfficialDriverUrl` (HTTPS, port 443, official DNS allowlist) and opens it in the user's default web browser. PC Steward never fetches or scrapes those pages itself.

## Redacted Diagnostic Report Export

If you manually choose **Export Redacted Diagnostic Report** (`ISettingsService.ExportRedactedDiagnosticReportAsync`), PC Steward writes a local JSON file to the path you select containing:
- Non-identifying hardware summary (`HardwareProfile`, omitting all serial numbers, UUIDs, processor IDs, and MAC addresses)
- Power, battery health, and thermal summary
- Journal entry count and active applied change count (excluding personal file lists)

PC Steward never uploads this file anywhere; sharing it is entirely your choice.

## Windows Privacy Controls Offered by PC Steward

PC Steward provides optional, reversible, standard-user (`HKCU`) toggles for documented Windows personalization and advertising settings (`WindowsPrivacyService`):
- Disable Windows Advertising ID (`AdvertisingInfo\Enabled`)
- Disable Tailored Experiences with Diagnostic Data (`Privacy\TailoredExperiencesWithDiagnosticDataEnabled`)
- Disable Start Menu App Launch Tracking (`Explorer\Advanced\Start_TrackProgs`)
- Disable Windows Tips & Suggested Content in Settings (`ContentDeliveryManager\SubscribedContent-338393Enabled`)
- Disable Start Menu App Suggestions (`ContentDeliveryManager\SystemPaneSuggestionsEnabled`)
- Disable Lock Screen Tips and Fun Facts (`ContentDeliveryManager\RotatingLockScreenOverlayEnabled`)
- Silence Windows Feedback Prompts (`Siuf\Rules\NumberOfSIUFInPeriod`)

Each control requires explicit user confirmation, records exact pre-change state in the local transaction journal, can be reverted individually or in batch, and leaves Windows Update, Microsoft Defender, SmartScreen, and Microsoft account sign-in completely intact.
