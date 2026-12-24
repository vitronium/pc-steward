# PC Steward Roadmap

This roadmap tracks planned capabilities grounded in safety, transparency, and accessibility. Features are only shipped once their underlying system behavior and rollback tests pass on real Windows hardware.

## v1.0 (Current Release)
- Native C# / WinUI 3 desktop application targeting Windows 11 with assessed Windows 10 22H2 (Build 19045) compatibility.
- Standard-user (`asInvoker`) read-only hardware, driver, startup, storage, power/battery, and thermal scanning.
- Verified multi-OEM driver inventory, opt-in Windows Update query, Authenticode signature verification, `pnputil` backup, and rollback.
- Atomic SHA-256-verified JSON transaction journal and before/after measurement comparison.
- Accessible WinUI 3 component library with Light, Dark, and High Contrast themes, keyboard navigation, and Narrator support.

## v1.1 (Near-Term Maintenance & Polish)
- **Scheduled Logon Task Management**: Extend Startup view to inspect and safely disable/re-enable non-Microsoft `LogonTrigger` scheduled tasks via Windows Task Scheduler COM without deleting task XML definitions.
- **Per-App Packaged StartupTask Support**: Read and toggle packaged MSIX `StartupTask` entries alongside classic `Run` / `StartupApproved` keys.
- **Display Refresh Rate Safe Switcher**: In-app refresh-rate switch using `ChangeDisplaySettingsExW` with mandatory 15-second auto-revert confirmation dialog.
- **Per-Operation Elevation Helper**: Support single-action elevated helper execution so users do not need to relaunch the full UI elevated for a single machine-wide change.
- **Authenticode Signed Releases & Winget Manifest**: Reproducible signed builds published to GitHub Releases and `winget`.

## v1.2 (Laptop Longevity & Diagnostics)
- **OEM Battery Charge-Threshold Detection**: Read-only detection and documentation links for vendor battery preservation tools (Lenovo Vantage/Commercial, Dell Power Manager, ASUS MyASUS, HP BIOS threshold, Surface Battery Limit) without proprietary unsigned kernel writes.
- **Storage Reliability & TRIM Diagnostics**: Elevated opt-in NVMe wear/temperature health history and safe SSD `Optimize-Volume -ReTrim` verification.
- **Localized UI Packs & Screen Reader Verification Suite**: Automated UIA tree assertions in CI and community translations starting with German, Spanish, Japanese, and French.

## Explicitly Out of Scope (Permanent Non-Goals)
- Kernel-level Ring-0 sensor drivers (such as WinRing0) that expand local privilege-escalation attack surfaces.
- One-click "FPS booster" scores, fake RAM cleaners, or undocumented registry switchboards.
- Automated BIOS/UEFI firmware flashing or scraping third-party driver download aggregators.
- Disabling Windows Defender, Firewall, SmartScreen, or Windows Update.
- User accounts, telemetry, cloud hardware profiling, or advertising.
