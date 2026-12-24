# PC Steward — 2-Minute Demo Screencast Storyboard

*Target Runtime: 2:00 (120 seconds) | Format: 1920×1080 @ 60 fps, 150% DPI scaling on Windows 11 (or 100% crisp recording) | Audio: Dry studio voiceover, no background music louder than -28 LUFS (or voice-only + brief real Narrator audio clip in Scene 5).*

This storyboard is designed for a **real, unscripted-data screen capture** on an actual Windows 11 laptop. Do not stage fake error counts, do not splice synthetic FPS charts, and do not accelerate progress spinners misleadingly. Every screen shown must match actual shipping functionality in PC Steward v1.0.

---

## Pre-Recording Checklist
- **Machine state**: Standard (non-elevated) Windows 11 laptop account running on battery or AC with realistic installed apps, at least one real startup item, and real PnP drivers (including standard `2006-06-21` Microsoft inbox drivers).
- **Privacy hygiene**: Confirm no personal email address, private Wi-Fi SSID, or machine serial number is exposed in the capture (PC Steward itself never displays or collects hardware serial numbers).
- **Captions & Transcript**: Export an accurate `.srt` / `.vtt` caption track and a plain-text transcript alongside the video.
- **Cursor & Keystroke Overlay**: Enable a subtle keystroke overlay during Scene 5 so viewers can verify pure keyboard navigation (`Tab`, `Arrow`, `Enter`, `Escape`).

---

## Shot-by-Shot Storyboard

### Scene 1 — Launch Without UAC & Standard-User Overview (`0:00 – 0:20`, 20s)
- **Visuals**:
  - `0:00 – 0:05`: Start Menu / Desktop launch of **PC Steward**. Notice the crisp chamfered taskbar icon and **zero UAC elevation prompt** on startup.
  - `0:05 – 0:13`: **Overview** section loads in standard-user read-only mode. Highlight the top status strip showing `Read-Only Mode (Standard User)` and the `Local-Only` badge (chamfered chassis + padlock silhouette).
  - `0:13 – 0:20`: Click into **Hardware** and **Power & Battery**. Show real detected CPU, RAM, NVMe storage health, Windows build (`Windows 11` / assessed `Windows 10 22H2` compatibility indicator), AC/DC power plan, and actual laptop battery design capacity vs. full-charge capacity wear percentage—read via standard Windows APIs with zero Ring-0 kernel drivers.
- **On-Screen Callout (minimal lower-third)**: `Standard-user launch · Read-only diagnostics · No Ring-0 drivers`
- **Narration Script**:
  > "PC Steward is an open-source Windows maintenance utility built around a simple rule: inspecting your machine should never require administrator privileges. When it launches, there's no UAC prompt. Everything on Overview, Hardware, and Power & Battery—including laptop battery wear and AC/DC power state—is read through standard Windows APIs, completely locally, with no telemetry and no kernel drivers."

---

### Scene 2 — Verified Driver Check & Honest Status (`0:20 – 0:46`, 26s)
- **Visuals**:
  - `0:20 – 0:27`: Navigate to **Drivers**. Show the live PnP driver inventory populated from `Win32_PnPSignedDriver`, grouped cleanly by device class with signer, version, and hardware ID.
  - `0:27 – 0:36`: Point to a standard Microsoft inbox driver dated `2006-06-21`. Show PC Steward's calm, honest status badge: **Circle + Checkmark (`Verified — Windows Inbox Driver`)** with an inline note explaining why Microsoft stamps inbox drivers with `2006-06-21` so users are not scared into downloading third-party bundles.
  - `0:36 – 0:46`: Click **Check Verified Sources**. Show the explicit Network Audit indicator disclosing the exact Windows Update (`Microsoft.Update.Session`) / official OEM catalog check. Select one real candidate (or official OEM portal link for Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, or Surface) and hover/expand the pre-install safeguards panel: **Authenticode signature check**, **`pnputil /export-driver` backup**, **per-driver approval**, and **BIOS/firmware flashes never forced**.
- **On-Screen Callout**: `Windows Update + 10 Official OEM Portals · Authenticode & pnputil Backup`
- **Narration Script**:
  > "Most PC utilities either ignore drivers or run scareware scans that flag Microsoft's standard 2006 inbox timestamps as critical errors. PC Steward inventories your signed drivers, explains inbox timestamps honestly, and checks only Windows Update and curated official OEM sources. Before any driver is installed, it verifies the Authenticode signature, backs up the current driver with `pnputil`, and asks for explicit approval per device. If a vendor has no automated feed, it simply points you to the official support page."

---

### Scene 3 — Previewing & Applying a Reversible Optimization with Real Measurements (`0:46 – 1:16`, 30s)
- **Visuals**:
  - `0:46 – 0:54`: Open **Performance** (or **Startup** + **Performance**). Show baseline measurements captured before any change (e.g., active startup count, measured idle CPU %, RAM working set, current power/hibernation or documented Windows setting). Also briefly show a greyed-out/policy-protected note confirming Defender, Firewall, SmartScreen, and Windows Update cannot be weakened.
  - `0:54 – 1:04`: Select one or two conservative, documented optimizations (for example, disabling a non-essential user startup app and applying a documented power/visual responsiveness setting). Click **Preview Changes**. Show the exact diff sheet:
    - Setting name & Microsoft documentation reference
    - Exact current value → proposed value
    - Privilege scope (`Standard user` vs. `Elevation required`)
    - Pre-flight safeguard confirmation: `Create System Restore Point + Atomic JSON Journal Snapshot`
  - `1:04 – 1:16`: Click **Apply Selected Changes**. Show the targeted UAC prompt (if a system-scoped setting is included), live progress, and the refreshed **Before vs. After** measurement panel showing real, modest, honest numbers (never inflated).
- **On-Screen Callout**: `Exact Diff Preview · Restore Point + Prior-Value Snapshot · Measured Before/After`
- **Narration Script**:
  > "When you want to change something—like trimming startup items or applying a documented Windows setting—PC Steward refuses placebo registry tweaks and never touches Defender, Firewall, SmartScreen, or Windows Update. First, you review the exact before-and-after values and Microsoft documentation link. Only when you confirm does it request elevation for system-level writes, create a restore point, save the exact prior state to a local JSON journal, and re-measure your system afterward."

---

### Scene 4 — Transaction Journal & One-Click Undo (`1:16 – 1:34`, 18s)
- **Visuals**:
  - `1:16 – 1:23`: Navigate to **History** (`history.svg`). Show the newly recorded transaction entry with timestamp, exact modified keys/items, and the **Open Return Arrow (`Rollback Available`)** badge.
  - `1:23 – 1:34`: Click **Undo Transaction** → confirm → show the entry status update cleanly to `Reverted` and briefly switch back to **Startup / Performance** to show the original value restored identically.
- **On-Screen Callout**: `Atomic Transaction Journal · Survives Reboots · One-Click Undo`
- **Narration Script**:
  > "Every modification is written to a persistent transaction journal that survives reboots. If anything behaves differently than you expected, open History and click Undo to put the exact previous value back—no digging through the registry, no guessing what changed."

---

### Scene 5 — Assistive Technology: Keyboard-Only, High Contrast & Windows Narrator (`1:34 – 1:54`, 20s)
- **Visuals**:
  - `1:34 – 1:41`: Turn on **Windows High Contrast (Night Sky / Aquatic)** via `Left Alt + Left Shift + Print Screen` (or Settings toggle). Show PC Steward immediately adapting via native WinUI 3 `HighContrast` `ThemeDictionaries`: sharp system outlines, clear focus ring, and every semantic badge still distinguishable by **outer silhouette** (circle, triangle, diamond, octagon) plus explicit text.
  - `1:41 – 1:54`: Keep the mouse cursor parked off to the corner (keystroke overlay active). Press `Tab`, `Down Arrow`, `Enter`, and `Escape` to move cleanly through navigation landmarks, section headings, and action buttons while **Windows Narrator** briefly reads one real control aloud (e.g., *"Drivers, navigation item, 4 of 10... Status: Verified, Windows Inbox Driver"*).
- **On-Screen Callout**: `WinUI 3 Native UIA · High Contrast Themes · Full Keyboard & Narrator Support`
- **Narration Script**:
  > "Accessibility isn't bolted on later. Because PC Steward is built with native WinUI 3 controls, High Contrast themes bind directly to Windows system colors, status states use distinct shapes alongside text, and every workflow can be navigated completely by keyboard and Windows Narrator."

---

### Scene 6 — Honest Closing & Open-Source Repo (`1:54 – 2:00`, 6s)
- **Visuals**:
  - Return briefly to clean standard theme or end slate (`github-banner.png` layout) displaying:
    - PC Steward emblem & wordmark
    - `MIT License · Windows 11 & Windows 10 22H2 (x64)`
    - `github.com/<owner>/pc-steward` *(replace `<owner>` before export)*
- **Narration Script**:
  > "PC Steward is MIT-licensed, local-only, and built to be audited. Check the repository for source code, security guarantees, and release checksums."

---

## Editing & Accessibility Notes for Final Export
1. **No synthetic speedup claims**: Do not display overlay captions claiming percentage FPS gains or boot reductions unless measured on the exact recorded machine and clearly labeled with hardware model and test conditions.
2. **Real Narrator clip**: Capture actual Windows Narrator output at clean volume (duck main narration completely during the 3–4 second Narrator demonstration) so screen-reader users can hear real UIA tree quality rather than a simulated voice.
3. **Upload formats**:
   - Primary 1080p MP4 (H.264, AAC 48 kHz) with embedded `.vtt` captions for GitHub Release / documentation link.
   - Optional short 30-second silent captioned clip of Scenes 3 & 4 (diff preview → apply → undo) suitable for README or Mastodon/X attachment.
