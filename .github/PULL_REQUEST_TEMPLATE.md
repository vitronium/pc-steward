## Summary

Describe what this pull request changes and why.

## Type of Change

- [ ] Bug fix
- [ ] New evidence-backed optimization or diagnostic
- [ ] Driver verification / catalog update
- [ ] Accessibility or UI improvement
- [ ] Security or rollback hardening
- [ ] Documentation or tests

## Safety & Privacy Checklist

- [ ] Read-only scanning works without administrator elevation
- [ ] No hardware serial numbers or personally identifying data are collected or transmitted
- [ ] No telemetry, analytics, or undisclosed network calls were introduced
- [ ] Does **not** disable or weaken Windows Defender, Firewall, SmartScreen, or Windows Update
- [ ] Every system change records its exact original state in the transaction journal and implements a tested undo path
- [ ] No placebo registry tweaks or unverified third-party driver downloads were added

## Accessibility Checklist (UI Changes)

- [ ] Keyboard-only navigation and visible focus indicators verified
- [ ] `AutomationProperties.Name` / `HeadingLevel` / `LiveSetting` verified
- [ ] No information communicated by color alone
- [ ] Verified in Light, Dark, and High Contrast themes
- [ ] Verified at 100%, 150%, and 200% Windows display scaling

## Testing

List commands run (`dotnet test`, UI/Narrator verification, Windows version/build tested):
