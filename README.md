<p align="center">
  <img src="assets/brand/github-banner.png" alt="PC Steward — Open-source Windows 11 and Windows 10 maintenance utility focused on laptop stewardship, verified drivers, privacy, and assistive-technology accessibility" width="960" />
</p>

# PC Steward

**Safe, reversible, privacy-preserving Windows PC maintenance and driver stewardship — built natively with C# and WinUI 3.**

PC Steward is an open-source desktop utility for **Windows 11** (with assessed **Windows 10 22H2** compatibility). It helps everyday laptop and desktop users inspect hardware, verify drivers from official sources, clean allowlisted temporary caches, manage startup entries non-destructively, review battery and thermal conditions, apply reversible Windows privacy preferences, and measure real system conditions before and after changes.

It is **not** a registry switchboard, a gaming FPS booster, or a debloater that disables core Windows protections.

---

## Why PC Steward Exists (and How It Differs)

Several thoughtful open-source Windows utilities already exist—including [Argus](https://github.com/Ray-lea/Argus) (live Rust/GPUI Task Manager), [optimizerDuck](https://github.com/itsfatduck/optimizerDuck) (broad debloat and tweak suite), [FrameProof](https://github.com/siiplasplas/FrameProof) and [PulseOptimizer](https://github.com/PulseOptimizer-app/PulseOptimizer) (gaming PresentMon before/after validation), and [Tunero](https://github.com/jozuern/Tunero) (Windows 11 25H2+ gaming/PC suite).

PC Steward does **not** claim originality for rejecting placebo tweaks, keeping a reversible undo journal, or operating without telemetry—those tools already establish that baseline. Instead, PC Steward focuses on four areas that remain underserved together (see [docs/COMPETITOR-ANALYSIS.md](docs/COMPETITOR-ANALYSIS.md)):

1. **Verified Multi-OEM Driver Stewardship**: Matches installed drivers using Hardware IDs, device models, OS build, and architecture against Windows Update (`Microsoft.Update.Session`, opt-in only) and verified official HTTPS portals for **Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, and Microsoft Surface**. Recognizes Microsoft's `2006-06-21` inbox timestamp convention so healthy Windows drivers are never falsely flagged as outdated, enforces Authenticode signature verification (`WinVerifyTrust` + cryptographic INF-to-CAT attestation), exports backups via `pnputil /export-driver` before installing verified `.inf` packages, and **never forces BIOS or UEFI firmware updates**.
2. **Assistive-Technology-First Native WinUI 3 UI**: Built from a dedicated accessible WinUI 3 component library with full keyboard-only navigation (`Ctrl+1`–`Ctrl+0`, `F5`, access keys, visible focus visuals), Windows Narrator UI Automation (`AutomationProperties`, landmarks, heading hierarchy, polite live regions), Light/Dark/High Contrast `ThemeDictionaries` (`SystemColor*` tokens), 100%–225%+ display scaling reflow, Reduced Motion awareness, and zero color-only state signaling.
3. **Everyday Laptop Longevity Without Ring-0 Kernel Drivers**: Focuses on battery design vs. full-charge wear (`powercfg /batteryreport /xml` + WMI), Modern Standby (S0ix) awareness, AC/DC power plan hygiene (warning when laptops sit on High Performance), and standard user-mode ACPI thermal/frequency diagnostics—deliberately avoiding vulnerable Ring-0 kernel drivers.
4. **Least-Privilege Read-Only Default & Unbreakable Security Boundaries**: Launches as a standard user (`asInvoker`) with zero UAC prompt for all read-only scanning. Administrator elevation is requested only after explicit user confirmation for specific machine-wide writes, and automated security tests guarantee PC Steward can never weaken Windows Defender, Windows Firewall, SmartScreen, Windows Update, UAC, BitLocker, or Core Isolation (HVCI).

---

## Real Application Screenshots

All screenshots below were captured directly from the compiled native WinUI 3 `PcSteward.exe` running as a standard user on real Windows laptop hardware (zero mock data, zero automatic network calls).

### System Overview (Dark Mode)
![PC Steward System Overview showing live hardware summary, standard-user privilege indicator, and verified actionable findings including allowlisted temp caches and laptop High Performance power plan mismatch](assets/screenshots/overview-dark.png)

### Drivers & Official Sources (Dark Mode)
![PC Steward Drivers section showing honest driver verification policy explaining the 2006-06-21 Microsoft inbox timestamp convention, local inventory count with zero network calls, and official vendor portal mappings](assets/screenshots/drivers-dark.png)

### Power, Battery Health & Standard-API Thermals (Dark Mode)
![PC Steward Power and Battery section showing Windows Modern Standby S0ix notice, live battery design vs full-charge mWh capacity, 0.0 percent wear, charge cycle count, and AC power status](assets/screenshots/power-battery-dark.png)

### Hardware Specifications (Light Mode)
![PC Steward Hardware section in Light mode displaying read-only privacy banner confirming zero serial number collection, OS build compatibility mode, and processor details](assets/screenshots/hardware-light.png)

### Performance, Vetted Optimizations & Before/After Measurements (Dark Mode)
![PC Steward Performance section showing live display refresh rate check, standard-API CPU frequency and ACPI thermal counter, and vetted reversible Windows optimizations](assets/screenshots/performance-dark.png)

### Privacy Controls & Local Network Audit (Light Mode)
![PC Steward Privacy section in Light mode showing reversible HKCU Windows privacy controls and the local zero-telemetry network audit panel](assets/screenshots/privacy-light.png)

### Optimization History & Rollback Journal (Dark Mode)
![PC Steward Optimization History section showing persistent SHA-256 verified transaction journal and before-and-after system snapshots](assets/screenshots/history-dark.png)

---

## Core Features Across All 10 Sections

| Section | Capabilities |
| :--- | :--- |
| **Overview** (`Ctrl+1`) | Local read-only scan summary, form-factor and OS compatibility status, actionable verified findings, latest before/after snapshot summary. |
| **Hardware** (`Ctrl+2`) | Read-only CPU, GPU (64-bit DXGI VRAM & HAGS status), RAM slots/channel estimate, motherboard/BIOS, storage media/health, network adapters, displays (current vs. maximum refresh rate), and battery condition—**zero serial numbers, UUIDs, or MAC addresses collected**. |
| **Performance** (`Ctrl+3`) | Hardware- and OS-qualified reversible optimizations (Storage Sense safe defaults, Game DVR background capture off, Delivery Optimization LAN-only, Windows 11 windowed VRR, discrete-GPU HAGS, SSD NTFS Last-Access), top-memory process inspector, and real **Before-and-After Measurement** comparison separating configuration changes from measured deltas. |
| **Drivers** (`Ctrl+4`) | Signed driver inventory (`Win32_PnPSignedDriver`), opt-in Windows Update driver search, official HTTPS portals for 10 vendors, `pnputil` backup & rollback, cryptographic INF-to-CAT Authenticode signature verification, and strict BIOS/firmware exclusion. |
| **Startup** (`Ctrl+5`) | Reads HKCU/HKLM `Run` keys and Startup folder; enables/disables non-destructively via Windows Task Manager's official `StartupApproved` binary flags while preserving original entries and protecting Windows Security (`SecurityHealth`). |
| **Storage** (`Ctrl+6`) | Fixed-drive usage and low-space checks; strictly allowlisted temporary cache cleanup (User Temp, Thumbnail cache, DirectX Shader cache, Crash Dumps, elevated Windows Temp) with NTFS intermediate junction/reparse-point traversal protection and personal-folder blocking. |
| **Privacy** (`Ctrl+7`) | Seven documented, reversible HKCU Windows privacy controls (Advertising ID, Tailored Experiences, Start Launch Tracking, Settings Tips, Start Suggestions, Lock Screen Tips, Feedback Prompts) plus a live local **Network Audit Log** proving zero background requests. |
| **Power and Battery** (`Ctrl+8`) | Laptop/desktop adaptive guidance, Modern Standby (S0ix) detection, battery design vs. full-charge mWh capacity & cycle count, reversible Windows power plan switching, and user-mode ACPI thermal/frequency throttling diagnostics. |
| **Optimization History** (`Ctrl+9`) | Atomic, crash-safe SHA-256-verified JSON transaction journal (`%LocalAppData%\PcSteward\journal.json`) with exact prior-value snapshots, individual **Undo**, strict LIFO **Undo All Reversible**, and saved before/after snapshots. |
| **Settings** (`Ctrl+0`) | Theme preference (System / Light / Dark + live High Contrast detection), Reduced Motion override, opt-in External Driver Lookup consent (off by default), System Restore Point preference, driver backup folder selection, and redacted local JSON diagnostic report export. |

---

## Supported Windows Versions

| Platform | Status | Notes |
| :--- | :--- | :--- |
| **Windows 11 (22H2 / 23H2 / 24H2 / 25H2, x64)** | Primary Target | Full Fluent 2 native experience and all Windows 11 checks active (including Build 22621+ windowed VRR optimizations). |
| **Windows 10 22H2 (Build 19045, x64)** | Assessed & Live-Verified | Full core scanning, driver inventory, startup, storage, power/battery, privacy, and transaction journal verified directly on real Windows 10 Build 19045 hardware. Windows 11-specific settings are gated cleanly by build number. |
| **Windows 10 1809–21H2 (Build 17763+)** | Minimum SDK Floor | Read-only diagnostics supported; newer build-gated optimizations (such as HAGS on pre-19041) are automatically marked inapplicable. |

---

## Installation & Build Instructions

### Download Prebuilt Portable Release (Windows 11 / 10 x64)
1. Download `PC-Steward-v1.0.0-win-x64.zip` and `SHA256SUMS.txt` from [GitHub Releases](https://github.com/vitronium/pc-steward/releases/latest).
2. Verify the archive checksum in PowerShell:
   ```powershell
   Get-FileHash .\PC-Steward-v1.0.0-win-x64.zip -Algorithm SHA256
   ```
3. Extract the archive and run `PcSteward.exe` as a standard user (no installer or UAC elevation required to inspect hardware, drivers, startup items, storage, or battery health).

### Prerequisites (Building from Source)
- Windows 11 or Windows 10 (Build 19045+ recommended), 64-bit (`x64`)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`8.0.4xx` or newer) — Visual Studio is optional; CLI builds work standalone via NuGet (`Microsoft.WindowsAppSDK` + `Microsoft.Windows.SDK.BuildTools`).

### Build from Source

```powershell
git clone https://github.com/vitronium/pc-steward.git
cd pc-steward

# Restore dependencies
dotnet restore src/PcSteward.Core/PcSteward.Core.csproj -r win-x64
dotnet restore src/PcSteward.App/PcSteward.App.csproj -r win-x64
dotnet restore tests/PcSteward.Core.Tests/PcSteward.Core.Tests.csproj -r win-x64

# Run all 168 unit, security invariant, rollback, accessibility contract, and live read-only tests
dotnet test tests/PcSteward.Core.Tests/PcSteward.Core.Tests.csproj -c Release -r win-x64 -p:Platform=x64

# Build the unpackaged self-contained WinUI 3 application (Release, x64)
dotnet build src/PcSteward.App/PcSteward.App.csproj -c Release -r win-x64 -p:Platform=x64

# Launch as standard user (no UAC prompt required)
.\src\PcSteward.App\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\PcSteward.exe
```

### Automated Verification Harness

PC Steward includes a built-in verification CLI mode that runs a live local read-only scan, navigates across all 10 screens, and writes a JSON verification report without modifying any system settings:

```powershell
.\src\PcSteward.App\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\PcSteward.exe --verify-and-exit "$env:TEMP\pcsteward-verify.json" --theme dark
```

---

## Documentation

- **Market & Positioning**: [docs/COMPETITOR-ANALYSIS.md](docs/COMPETITOR-ANALYSIS.md)
- **Windows Optimization Research (Catalog & Rejected Placebos)**: [docs/SYSTEM-OPTIMIZATION-RESEARCH.md](docs/SYSTEM-OPTIMIZATION-RESEARCH.md)
- **Architecture Overview**: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- **Driver Discovery & Rollback Safety**: [docs/DRIVER-SAFETY.md](docs/DRIVER-SAFETY.md)
- **Accessibility & Narrator Verification**: [docs/ACCESSIBILITY.md](docs/ACCESSIBILITY.md)
- **Security Policy & Engineering Audit**: [SECURITY.md](SECURITY.md) · [docs/SECURITY-AUDIT.md](docs/SECURITY-AUDIT.md)
- **Privacy Guarantee**: [PRIVACY.md](PRIVACY.md)
- **Visual Identity & Demo Storyboard**: [docs/BRAND-IDENTITY.md](docs/BRAND-IDENTITY.md) · [docs/DEMO-STORYBOARD.md](docs/DEMO-STORYBOARD.md)
- **Release & Community Launch Plan (Draft — Internal Only)**: [docs/LAUNCH-AND-COMMUNITY-PLAN.md](docs/LAUNCH-AND-COMMUNITY-PLAN.md)
- **Contributing, Changelog & Roadmap**: [CONTRIBUTING.md](CONTRIBUTING.md) · [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md)

---

## License

Licensed under the [MIT License](LICENSE).
