# Contributing to PC Steward

Thank you for considering a contribution to PC Steward. This project is designed to be safe enough for everyday Windows users, transparent enough for systems engineers, and genuinely usable with assistive technology.

## Core Engineering Principles

Before opening an issue or pull request, please note our non-negotiable boundaries:

1. **No placebo tweaks or fabricated claims**: Every optimization must map to a documented Windows mechanism, state realistic expectations, and define how to measure its effect honestly.
2. **Never weaken Windows security**: Pull requests that disable or degrade Windows Defender, Windows Firewall, SmartScreen, Windows Update, UAC, BitLocker, or Core Isolation (HVCI) will be rejected.
3. **Reversibility by design**: Every configuration change must record its exact original state in the local transaction journal (`JsonTransactionJournalService`) and provide an automated undo test verifying full restoration.
4. **Least-privilege read-only scanning**: Diagnostics and hardware/driver/storage/startup inspection must work as a standard user (`asInvoker`) without requesting UAC elevation on startup.
5. **Privacy preservation**: Never query, store, or transmit hardware serial numbers, SMBIOS UUIDs, processor IDs, or MAC addresses. Never add telemetry, analytics, or undisclosed outbound requests.
6. **Accessibility is required for every UI change**: All new controls and screens must support keyboard-only navigation, visible focus visuals, Windows Narrator (`AutomationProperties`), Light/Dark/High Contrast `ThemeDictionaries`, 100%–225% display scaling, reduced motion, and zero color-only state signaling.

## Local Development Setup

### Prerequisites
- Windows 11 (primary) or Windows 10 22H2 (Build 19045, x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`8.0.4xx` or newer)
- Optional: Visual Studio 2022 with the *Windows App SDK C#* workload (CLI builds work without Visual Studio using `dotnet build`)

### Build and Test Commands

```powershell
# Restore dependencies
dotnet restore PcSteward.sln -r win-x64

# Run all unit, security, rollback, and read-only integration tests
dotnet test tests/PcSteward.Core.Tests/PcSteward.Core.Tests.csproj -r win-x64 -p:Platform=x64

# Build the native WinUI 3 application
dotnet build src/PcSteward.App/PcSteward.App.csproj -r win-x64 -p:Platform=x64
```

## Adding a New Optimization

Every new optimization in `SafeOptimizationEngine` must include:
1. Documentation entry in [docs/SYSTEM-OPTIMIZATION-RESEARCH.md](docs/SYSTEM-OPTIMIZATION-RESEARCH.md) citing official Microsoft documentation, Windows 11 vs. Windows 10 behavior, hardware requirements, risks, and reversal steps.
2. Hardware/OS qualification predicate (`QualificationCheck`).
3. Explicit `SettingChangePreview` showing exact keys/values before user approval.
4. Automated xUnit tests in `tests/PcSteward.Core.Tests` covering unconfirmed rejection, apply, re-evaluation, and exact rollback.

## Reporting Security or Accessibility Issues

- Security vulnerabilities: see [SECURITY.md](SECURITY.md).
- Accessibility barriers: use the [Accessibility Issue template](.github/ISSUE_TEMPLATE/accessibility_issue.yml).
