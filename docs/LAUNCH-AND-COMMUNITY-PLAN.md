# PC Steward — Launch, Metadata & Community Engagement Plan

*Status: **DRAFT FOR USER REVIEW — NOTHING HAS BEEN PUBLISHED EXTERNALLY** | Version: `v1.0.0` Prep*

> [!IMPORTANT]
> **Publication Gate**: No repository metadata, release notes, social media posts, Reddit threads, or Hacker News submissions have been published externally. Every draft below is prepared strictly inside this repository for human review, editing, and explicit approval before anything goes public.

---

## 1. GitHub Repository Metadata & SEO

### 1.1 Exact GitHub Repository Description (139 characters — fits GitHub's 350-char limit cleanly)
```text
Open-source, local-only Windows 11/10 maintenance utility for everyday laptops, verified OEM/WU driver checks, reversible changes, and WinUI 3 accessibility.
```

*(Compact alternative, 118 characters, if you prefer an even tighter GitHub header):*
```text
Local-only Windows 11/10 maintenance utility with verified OEM/WU driver checks, undo journal, and WinUI 3 accessibility.
```

### 1.2 GitHub Repository Topics (12 exact topics)
```text
windows, windows-11, windows-10, pc-optimizer, system-optimization, driver-management, privacy, accessibility, winui3, csharp, open-source, laptop-maintenance
```

### 1.3 GitHub Social Preview Asset
- Upload `assets/brand/github-banner.png` (`1280×640`) under **Repository Settings → General → Social preview**.
- Vector source is maintained at `assets/brand/github-banner.svg`.

### 1.4 Documentation / Website SEO & OpenGraph Metadata Template
For a future GitHub Pages documentation site (`vitronium.github.io/pc-steward` or custom domain — replace placeholders before deploying):

```html
<title>PC Steward — Open-Source Windows 11 &amp; 10 Maintenance Utility</title>
<meta name="description" content="Local-only, MIT-licensed Windows 11 and Windows 10 maintenance utility built with WinUI 3. Standard-user read-only hardware and battery diagnostics, verified Windows Update and OEM driver checks, atomic undo journal, and Narrator/High Contrast accessibility.">
<meta name="keywords" content="Windows 11 maintenance, Windows 10 maintenance, open source PC utility, verified Windows drivers, laptop battery health, reversible Windows settings, WinUI 3 accessibility, local-only Windows tool">
<link rel="canonical" href="https://github.com/vitronium/pc-steward">

<!-- OpenGraph -->
<meta property="og:type" content="website">
<meta property="og:site_name" content="PC Steward">
<meta property="og:title" content="PC Steward — Transparent, Reversible Windows Maintenance">
<meta property="og:description" content="Standard-user read-only diagnostics, verified OEM &amp; Windows Update driver checks, atomic rollback journal, and native WinUI 3 accessibility. Zero telemetry, MIT-licensed.">
<meta property="og:url" content="https://github.com/vitronium/pc-steward">
<meta property="og:image" content="https://raw.githubusercontent.com/vitronium/pc-steward/main/assets/brand/github-banner.png">
<meta property="og:image:width" content="1280">
<meta property="og:image:height" content="640">
<meta property="og:image:alt" content="PC Steward emblem and architectural overview highlighting standard-user scans, verified OEM and Windows Update drivers, restore point undo journal, and WinUI 3 WCAG AA accessibility.">

<!-- Twitter / Mastodon Summary Card -->
<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:title" content="PC Steward — Open-Source Windows 11 &amp; 10 Maintenance Utility">
<meta name="twitter:description" content="Local-only Windows maintenance for everyday laptops, verified driver stewardship, reversible changes, and Narrator/High Contrast accessibility.">
<meta name="twitter:image" content="https://raw.githubusercontent.com/vitronium/pc-steward/main/assets/brand/github-banner.png">
<meta name="twitter:image:alt" content="PC Steward GitHub banner with chamfered slate-blue shield emblem and technical guarantees.">
```

---

## 2. Grounded `v1.0.0` GitHub Release Announcement Draft

> **Tag**: `v1.0.0` | **Title**: `PC Steward v1.0.0 — Initial Release`

```markdown
# PC Steward v1.0.0

PC Steward is an open-source (MIT), local-only maintenance utility for **Windows 11** and **Windows 10 22H2 (x64)** built with C#, .NET 8, and native WinUI 3 (`WindowsAppSDK 1.6`).

It is built for everyday laptop and desktop stewardship rather than gaming FPS chasing or aggressive OS debloating.

## What Is Included in v1.0.0

- **Standard-User Read-Only Diagnostics by Default**: Launches without a UAC prompt. Inspects hardware profile, storage health, AC/DC power configuration, laptop battery wear, installed PnP drivers, startup entries, and baseline measurements using standard Windows APIs—with no Ring-0 kernel drivers.
- **Verified Multi-OEM Driver Stewardship**: Inventories signed drivers via `Win32_PnPSignedDriver`, accounts accurately for Microsoft's `2006-06-21` inbox driver timestamp (no scareware date warnings), and checks only Windows Update (`Microsoft.Update.Session`) plus curated official OEM support metadata (Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, and Microsoft Surface). Before any driver write, PC Steward verifies Authenticode signatures, backs up the existing driver via `pnputil /export-driver`, and requires explicit per-driver confirmation. BIOS/firmware flashes are never forced.
- **Reversible Optimization & Atomic Transaction Journal**: Applies only documented, non-placebo Windows settings with exact before/after diffs, System Restore Point creation, and a persistent local JSON journal that survives reboots for one-click undo.
- **Hard Security & Privacy Boundaries**: Never weakens Windows Defender, Windows Firewall, SmartScreen, or Windows Update. Zero telemetry, zero hardware serial collection, and an explicit local Network Audit log showing any user-initiated driver metadata checks.
- **Assistive-Technology Accessibility**: Native WinUI 3 controls with full keyboard navigation, Windows Narrator landmarks and live regions, native High Contrast `ThemeDictionaries`, silhouette-distinct status icons (never color alone), Reduced Motion compliance, and 150%–225% DPI scaling support.

## Honest Scope & Prior Art

PC Steward does not claim to have invented evidence-based or reversible Windows tweaking. Several active open-source projects already cover important parts of this space well:
- **Argus** (`Ray-lea/Argus`) for fast live Task Manager replacement and 30-day process monitoring.
- **FrameProof** (`siiplasplas/FrameProof`) and **PulseOptimizer** (`PulseOptimizer-app/PulseOptimizer`) for PresentMon-validated gaming frame-time tuning and source-cited tweaks.
- **optimizerDuck** (`itsfatduck/optimizerDuck`) and **Tunero** (`jozuern/Tunero`) for broad Windows tweaking suites with revert mechanisms.

PC Steward focuses on the specific intersection those tools leave underserved: **standard-user read-only startup, verified multi-OEM driver backup/stewardship, everyday laptop battery and power care without Ring-0 drivers, and tested screen-reader / High Contrast accessibility across both Windows 11 and Windows 10 22H2**.

## Checksums & Verification

*(Populate from CI release build before publishing)*
- `PcSteward-1.0.0-win-x64.zip` — SHA-256: `<insert-sha256>`
- Build logs and source code are available directly in this repository under the MIT License.

## Reporting Issues

- General bugs: use the **Bug Report** issue template.
- Driver source discrepancies or missing OEM mappings: use the **Driver Source Report** template.
- Screen-reader, keyboard focus, scaling, or High Contrast issues: use the **Accessibility Issue** template (treated as first-class defects).
```

---

## 3. Authentic, Rule-Respecting Community Launch Drafts

Every draft below respects the norms and self-promotion rules of its target community:
- No hype words, no emoji spam, no fake benchmarks, no fabricated user stories.
- Explicitly discloses authorship, license, security limits, and how PC Steward differs from existing open-source tools.
- Post only **one** community at a time (staggered over 1–2 weeks) so maintainers can answer every technical question thoroughly rather than dumping links everywhere simultaneously.

---

### 3.1 Hacker News — `Show HN`

**Title** (`79 chars`, strictly within HN's 80-character limit):
```text
Show HN: PC Steward – Local-only Windows 11/10 maintenance, drivers, and a11y
```

**Link**: `https://github.com/vitronium/pc-steward`

**Author First Comment (immediately after posting)**:
```text
Hi HN — I built PC Steward, an MIT-licensed Windows 11 and Windows 10 22H2 maintenance utility written in C# (.NET 8 + WinUI 3).

Why build another Windows utility when good open-source projects already exist?
Before writing code, I reviewed five active open-source tools in this space: Argus (great Task Manager/monitor replacement), optimizerDuck (broad tweaker/debloater), FrameProof and PulseOptimizer (good PresentMon gaming validation and source-cited tweaks), and Tunero (solid revertable Win 11 suite). They already established evidence-backed, reversible tweaking well, so I'm not claiming novelty there.

What I kept noticing missing together:
1. Launching as a standard user without demanding UAC immediately just to inspect hardware, startup items, storage, or battery wear.
2. Verified driver management without scareware: inventorying `Win32_PnPSignedDriver`, not flagging Microsoft's 2006-06-21 inbox timestamps as "outdated", checking only Windows Update and official OEM sources (Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, Surface), verifying Authenticode signatures, exporting backups with `pnputil /export-driver` before installs, and never touching BIOS/firmware.
3. Everyday laptop care (battery capacity wear, safe AC/DC power settings without pinning CPUs or loading Ring-0 kernel drivers).
4. Accessibility treated as an engineering requirement rather than an afterthought — native WinUI 3 UIA trees, Narrator navigation, High Contrast ThemeDictionaries, silhouette-distinct status badges, and 200%+ scaling.

Architectural boundaries enforced in code and tests:
- Zero telemetry, no hardware serial number collection, and a local audit log for any user-triggered driver lookup.
- Hard policy guard preventing anything from weakening Windows Defender, Windows Firewall, SmartScreen, or Windows Update.
- Every write previews exact diffs, creates a restore point, and logs prior values in an atomic JSON journal that survives reboots for undo.

I'd particularly appreciate critique on the driver matching logic, Windows 10 22H2 fallback behavior, and any screen-reader or keyboard-navigation gaps you encounter.
```

---

### 3.2 Reddit — `r/Windows11`
*(Check r/Windows11 self-promotion / showcase flair rules before submitting; use appropriate Showcase/App flair and disclose original authorship.)*

**Title**:
```text
I built PC Steward, an open-source WinUI 3 maintenance tool focused on laptop health, verified drivers, and accessibility (no UAC needed to scan)
```

**Body**:
```markdown
Hi r/Windows11,

I'm sharing **PC Steward** (MIT-licensed, C# / .NET 8 / WinUI 3), an open-source maintenance utility I built for Windows 11 (with tested compatibility on Windows 10 22H2).

There are already solid open-source Windows utilities out there—like Argus for live monitoring, FrameProof and PulseOptimizer for gaming frame-time testing, and optimizerDuck/Tunero for broader tweaking. PC Steward isn't trying to replace a gaming benchmark suite or aggressive debloater. It focuses on conservative, everyday laptop and desktop maintenance:

- **Runs as a standard user for scans**: No UAC prompt on launch. Hardware info, battery design vs. full-charge wear, startup apps, storage overview, and driver inventory are all read-only via standard Windows APIs (no Ring-0 kernel drivers).
- **Honest driver checks**: Explains why Microsoft inbox drivers show `2006-06-21` instead of flagging them red, checks only Windows Update and curated official OEM sources, checks Authenticode signatures, backs up current drivers with `pnputil` first, and never pushes BIOS flashes.
- **Reversible changes only**: Shows the exact setting diff before applying, creates a System Restore Point, and saves prior values to a persistent undo journal.
- **Hard security guardrails**: Cannot disable or weaken Windows Defender, Firewall, SmartScreen, or Windows Update. Zero telemetry.
- **Accessibility-first WinUI 3**: Built to work properly with keyboard-only navigation, Windows Narrator, Windows High Contrast themes, Reduced Motion, and 150%–225% display scaling.

GitHub repo & release checksums: `https://github.com/vitronium/pc-steward`

Happy to answer questions about how any check works under the hood, and feedback on OEM driver coverage or WinUI 3 accessibility quirks is especially welcome.
```

---

### 3.3 Reddit — `r/opensource`
*(Verify current weekly showcase or project-share guidelines on r/opensource before posting.)*

**Title**:
```text
PC Steward (MIT) — Local-only Windows 11/10 maintenance utility in C#/WinUI 3 with verified driver backups, undo journal, and Narrator/High Contrast support
```

**Body**:
```markdown
I just tagged **v1.0.0** of **PC Steward**, an MIT-licensed desktop utility for Windows 11 and Windows 10 22H2 written in C# (.NET 8) and WinUI 3 (`WindowsAppSDK 1.6`).

Repository: `https://github.com/vitronium/pc-steward`

### Design Goals & Honest Scope
A lot of great open-source Windows tools already cover pieces of this—Argus for process monitoring, FrameProof and PulseOptimizer for source-cited gaming tweaks, optimizerDuck and Tunero for broader reversible tweaking. PC Steward builds on that same transparent, zero-telemetry philosophy while targeting four gaps I wanted solved together:

1. **Least-privilege default**: Launches cleanly without UAC; read-only diagnostics never request elevation and never collect hardware serial numbers.
2. **Verified multi-OEM driver workflow**: Uses `Win32_PnPSignedDriver`, Windows Update (`Microsoft.Update.Session`), and official OEM portals (Intel, AMD, NVIDIA, Dell, HP, Lenovo, ASUS, Acer, MSI, Surface), with Authenticode checks and `pnputil /export-driver` backups before installs.
3. **Conservative laptop maintenance**: Battery wear reporting, AC/DC power inspection, and documented reversible settings—no placebo registry tweaks, no Ring-0 sensor drivers, and automated tests guaranteeing Defender, Firewall, SmartScreen, and Windows Update cannot be weakened.
4. **Assistive-technology accessibility**: Native WinUI 3 UIA metadata, keyboard-only operation, High Contrast `ThemeDictionaries`, and status icons distinguishable by outer silhouette alone.

Everything runs locally with an explicit Network Audit log for user-initiated driver checks. Feedback, security review, and pull requests (especially OEM metadata improvements and accessibility testing) are welcome.
```

---

### 3.4 Reddit — `r/sysadmin`
*(Important: `r/sysadmin` strictly prohibits spammy self-promotion and expects high technical rigor, security candor, and zero marketing tone. Only post if sharing as an open-source security/audit technical write-up or during an allowed community thread—verify subreddit rules before posting.)*

**Title**:
```text
Open-source (MIT) least-privilege Windows 11/10 workstation/laptop maintenance tool — looking for security & driver-workflow review
```

**Body**:
```markdown
Hi r/sysadmin,

I've been building **PC Steward** (MIT, C# / .NET 8 / WinUI 3), a local-only Windows 11 & Windows 10 22H2 maintenance utility aimed at everyday users and smaller fleets who want transparent diagnostics without sketchy "driver updater" bundles or immediate admin elevation.

I'd value critical review from sysadmins on the security model and edge cases:

- **Privilege model**: Launches unelevated (`asInvoker`). All inventory and diagnostics (WMI/CIM hardware profile, battery capacity wear, `Win32_PnPSignedDriver`, startup items, storage, baseline measurements) are strictly read-only. Elevation is requested only per explicitly confirmed write action.
- **No kernel drivers / no IFEO hooks**: Intentionally avoids Ring-0 sensor drivers (to stay clear of HVCI/Memory Integrity, EDR alerts, and anti-cheat conflicts) and never hijacks `taskmgr.exe`.
- **Policy hard-stops**: A dedicated `SecurityPolicyGuard` (covered by automated tests) blocks any action that would weaken Defender, Windows Firewall, SmartScreen, or Windows Update.
- **Driver handling**: Never treats `2006-06-21` inbox driver timestamps as stale; queries only Windows Update (`Microsoft.Update.Session`) and curated official OEM URLs; enforces Authenticode signature validation and `pnputil /export-driver` backup prior to install; refuses to trigger BIOS/firmware updates.
- **Rollback**: Atomic local JSON transaction journal + System Restore Point prior to system writes.
- **Zero telemetry / no serial collection**: Local Network Audit log records any user-initiated driver lookup endpoint.

Repo: `https://github.com/vitronium/pc-steward`

What edge cases around Intune/GPO-managed endpoints, Windows Update deferral policies, or enterprise driver restrictions would you want handled more explicitly?
```

---

### 3.5 Reddit — `r/accessibility` (or `r/Blind` / assistive-tech testing communities)
*(Follow subreddit rules strictly; frame genuinely around requesting assistive-technology user feedback rather than promoting a product.)*

**Title**:
```text
Looking for Narrator, keyboard-only, and High Contrast feedback on an open-source Windows maintenance app (PC Steward)
```

**Body**:
```markdown
Hello r/accessibility,

Most Windows maintenance and driver tools either rely on custom-drawn UI toolkits that break screen readers or communicate warning states with color alone. I recently built **PC Steward**, a free MIT-licensed Windows 11 / Windows 10 maintenance utility in native WinUI 3, and treated accessibility as a core design constraint from day one:

- Built with standard WinUI 3 controls and semantic UIA landmarks/headings rather than custom canvases.
- Every status indicator pairs a distinct icon shape (circle for verified, triangle for caution, diamond for risk, octagon for blocked, open arrow for rollback) with explicit text and programmatic state—never color alone.
- Native Windows High Contrast `ThemeDictionaries` bound to system colors (no hardcoded hex values in High Contrast mode).
- Full keyboard navigation with visible 2px focus rings, Reduced Motion support, and layout testing up to 225% DPI scaling.
- Dedicated **Accessibility Issue** template on GitHub treated at the same priority as security bugs.

Repository: `https://github.com/vitronium/pc-steward`

If anyone here uses **Windows Narrator**, **NVDA**, **JAWS**, **Windows High Contrast**, or high zoom/DPI scaling on Windows 10/11 and has a few minutes to try the read-only scan mode (no admin privileges required), I would really appreciate honest feedback on anything that reads awkwardly, loses keyboard focus, or feels cluttered.
```

---

### 3.6 Mastodon / X (Short-Form Post & Thread)

**Single Post (Mastodon — ~460 chars, fits 500-char limit cleanly; attach `assets/brand/github-banner.png` with full alt text)**:
```text
Released PC Steward v1.0.0 — an MIT-licensed, local-only Windows 11 & 10 maintenance utility in C# / WinUI 3.

Built for everyday laptops rather than gaming benchmarks or debloating:
- Standard-user launch (no UAC needed to scan)
- Verified Windows Update & official OEM driver checks with pnputil backups
- Reversible changes via atomic undo journal + restore points
- Native WinUI 3 Narrator, keyboard, and High Contrast support
- Zero telemetry, no Ring-0 drivers

Repo: https://github.com/vitronium/pc-steward
#Windows11 #OpenSource #Accessibility #WinUI3
```

**Compact X Post (267 chars — fits 280-char limit cleanly; attach `github-banner.png` with alt text)**:
```text
PC Steward v1.0.0 (MIT) is out: a local-only Windows 11/10 maintenance utility built with WinUI 3.

Standard-user read-only scans, verified WU/OEM driver checks with pnputil backups, atomic undo journal, and Narrator/High Contrast support. Zero telemetry.

https://github.com/vitronium/pc-steward
```

**Image Alt Text (required whenever attaching `github-banner.png`)**:
```text
PC Steward repository banner on a deep slate background. On the left is a chamfered slate-blue shield emblem containing interlocking brackets around a teal square, paired with the title "PC Steward" and summary: "Reversible Windows maintenance built for everyday laptops, verified drivers, and assistive accessibility." On the right is a specification card listing four guarantees: Standard-User Scan Default, Verified Driver Provenance, Restore Point & Undo Journal, and Laptop Battery & Accessibility, built with C#, .NET 8, and WinUI 3 under the MIT license.
```

---

## 4. Community Engagement, Contributor Onboarding & Triage Plan

### 4.1 Strict Ethical & Integrity Rules
- **No spam or astroturfing**: Never cross-post identical links across dozens of subreddits/forums, never post uninvited promotional replies in unrelated threads, and never disguise maintainer comments as third-party users.
- **No star-buying, engagement pods, or review exchanges**: Organic adoption only.
- **No fabricated benchmarks or testimonials**: Never invent speed gains, battery runtime multipliers, or user quotes. Any published measurement must list exact hardware, OS build, methodology, and variance.
- **Respect peer projects**: Never disparage Argus, optimizerDuck, FrameProof, PulseOptimizer, Tunero, or other maintainers. When another tool fits a user's request better (e.g., someone asking for a Task Manager replacement → point them to Argus or Sysinternals Process Explorer; someone asking for PresentMon FPS A/B testing → point them to FrameProof or PulseOptimizer), recommend it plainly.

### 4.2 Issue Triage Priorities & SLAs (Best-Effort Solo/Small-Team Targets)

| Priority | Category | Template | Target First Response | Handling Rule |
| :--- | :--- | :--- | :---: | :--- |
| **P0** | Security policy bypass, unverified driver source, unexpected elevation, broken rollback | Security advisory / `bug_report.yml` | `≤ 24 hours` | Reproduce immediately; add regression test before release; publish clear advisory if impact is confirmed. |
| **P1** | Assistive-technology regressions (Narrator, NVDA/JAWS, focus trap, High Contrast, DPI clipping) | `accessibility_issue.yml` | `≤ 48 hours` | Treated at same engineering severity as core functional defects; never deferred indefinitely as "nice to have". |
| **P1** | Driver matching inaccuracies or broken official OEM metadata links | `driver_source_report.yml` | `≤ 72 hours` | Verify URL directly against official vendor domain; never add third-party mirror sites. |
| **P2** | General bugs, Windows 10 22H2 edge cases | `bug_report.yml` | `≤ 5 days` | Confirm OS build, standard vs. admin context, and journal log excerpt (scrubbed of any personal paths). |
| **P3** | Feature requests & conservative new maintenance modules | `feature_request.yml` | `≤ 7 days` | Evaluate against PC Steward's scope rubric: documented by Microsoft? Reversible? Safe without Ring-0? Respects Defender/Firewall/WU? |

### 4.3 Launch Week Rollout Schedule (Pending User Approval)
1. **Day 0 (Pre-flight)**: User reviews and approves repository description, topics, social preview banner (`assets/brand/github-banner.png`), release checksums, and demo video (`docs/DEMO-STORYBOARD.md`).
2. **Day 1 (GitHub Release)**: Publish `v1.0.0` release with SHA-256 checksums and clean README verification.
3. **Day 2 (Show HN)**: Post `Show HN` during US morning hours (13:00–16:00 UTC) when maintainers are available for 4+ continuous hours to answer technical questions.
4. **Day 5 (`r/opensource` or `r/Windows11`)**: Share one tailored post after incorporating any initial `Show HN` fixes or clarifications.
5. **Day 8 (`r/accessibility` + Mastodon/X)**: Share assistive-tech feedback invitation and short captioned demo clip after verifying any early bug fixes.
6. **Day 14 (Post-Launch Maintenance Release `v1.0.1`)**: Publish follow-up patch release summarizing real community bug reports, OEM driver metadata updates, and accessibility improvements with proper contributor attribution.
