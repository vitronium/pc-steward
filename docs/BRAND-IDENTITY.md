# PC Steward — Brand Identity & Design Tokens

*Version 1.0 | Repository: `pc-steward`*

PC Steward's visual identity is built around **disciplined Swiss-grid precision and Windows Fluent 2 restraint**. The tool is a quiet, accountable systems custodian—not a loud gaming booster or scareware cleaner. Every color, icon, spacing step, and label exists to make Windows system state easier to inspect, verify, and reverse.

---

## 1. Logo System & Construction

### 1.1 Concept: The Chamfered Chassis & Interlocking Stewardship Keystone
The primary mark (`assets/brand/pc-steward-logo.svg`) is hand-authored vector geometry built on an exact **64×64 Swiss coordinate grid** (scaled ×4 to a `256×256` integer `viewBox`):

- **Outer Chamfered Chassis-Shield**: A 48×56-unit enclosure (`6:7` proportion) with 45° upper hardware chamfers (`8×8` units) and a 3:2 tapered base (`24×16` units). A flat upper bezel facet (`#2B6FB8`) separates the perimeter cleanly across both light and dark Windows taskbars without gradients, drop shadows, or glow effects.
- **Uniform Frame Wall**: Mathematically parallel `6.0`-unit (`24px` at 256×256) outer frame enclosing a recessed Deep Slate (`#1A2332`) instrument bay.
- **Interlocking Stewardship Brackets**: Two rotationally symmetric (`180°`) architectural brackets in Crisp White (`#F8FAFC`) and Cool Ice-Steel (`#C8D9EC`) occupying an exact `24×24`-unit (`96×96px`) square centered at the bay's optical centroid `(128, 116)`. The interlocking form suggests both the letter **S** (Steward) and reversible paired states (before-snapshot and active state).
- **Verified Keystone**: A centered `8×8`-unit (`32×32px`) Verified Teal-Slate square (`#2FA896`, `5.38:1` contrast against `#1A2332`) separated from both brackets by an exact `3.0`-unit (`12px`) air gap on all four sides.

### 1.2 Brand Asset Inventory

| Asset | Path | ViewBox / Dimensions | Intended Use |
| :--- | :--- | :--- | :--- |
| Primary Mark (SVG) | `assets/brand/pc-steward-logo.svg` | `256×256` | Documentation, web, high-DPI UI |
| Monochrome Dark (SVG) | `assets/brand/pc-steward-logo-mono-dark.svg` | `256×256` | Print, light backgrounds, single-ink badges |
| Monochrome Light (SVG) | `assets/brand/pc-steward-logo-mono-light.svg` | `256×256` | Dark headers, terminal/splash marks, watermarks |
| Horizontal Wordmark (SVG) | `assets/brand/pc-steward-wordmark.svg` | `540×160` | README header, documentation masthead |
| GitHub Banner (SVG / PNG) | `assets/brand/github-banner.svg`, `.png` | `1280×640` | GitHub social preview, release card |
| Display PNGs | `assets/brand/pc-steward-logo-{512,256,64}.png` | `512`, `256`, `64` px | Store/packaging, web favicons, docs |
| Windows Multi-Res Icon | `src/PcSteward.App/Assets/pc-steward.ico` | `16, 24, 32, 48, 64, 128, 256` px | Executable `<ApplicationIcon>`, taskbar, Explorer |
| WinUI 3 App Assets | `src/PcSteward.App/Assets/pc-steward-logo.png`, `pc-steward-logo-44.png` | `256×256`, `44×44` | About dialog, title bar, Windows tile assets |

> **Small-Size Hinting (`16×16` and `24×24`)**: Inside `pc-steward.ico`, the `16×16` and `24×24` frames use dedicated pixel-snapped interior bracket and keystone coordinates (`1px` crisp air gap around the central keystone) so taskbar and window title-bar rendering stays sharp without sub-pixel muddiness.

### 1.3 Clearspace, Minimum Size & Misuse Rules
- **Clearspace**: Maintain a minimum clearspace around the mark equal to **25% of the mark's width** (on a `256×256` bounding box, at least `64px` on all four sides; `16px` around a `64px` lockup). No text, borders, or UI controls may enter this zone.
- **Minimum Sizes**:
  - Emblem alone: `16×16 px` digital (use the pixel-hinted frame in `pc-steward.ico`), `8 mm` print.
  - Horizontal Wordmark: `180 px` minimum width digital (so the subtitle remains legible).
- **Misuse (Do Not)**:
  - Do not apply drop shadows, outer glows, neon highlights, metallic bevel filters, or linear/radial gradients to the mark.
  - Do not stretch, skew, rotate, or alter the `6:7` outer proportion of the chassis-shield.
  - Do not recolor the full-color mark outside the approved palette or place the monochrome dark variant on dark backgrounds (or monochrome light on light backgrounds).
  - Do not separate the interlocking brackets from the chamfered chassis-shield to form an unofficial secondary icon.
  - Do not pair the logo with exaggerated claims ("10x Faster PC", "1-Click Boost") or badge it as "Microsoft Certified" or "Official Windows Tool".

---

## 2. Color Palette & Verified WCAG Contrast Tokens

Every foreground/background pair below was computed against the WCAG 2.1 relative luminance formula. All text tokens satisfy **WCAG 2.1 AA (`≥ 4.5:1`)** or **AAA (`≥ 7.0:1`)**, and all UI boundaries satisfy **Non-Text Contrast (`≥ 3.0:1`)**.

### 2.1 Light Theme Tokens (`Default` / `Light` ResourceDictionary)

| Token Name | Hex | Role | Contrast Verified Against | Ratio | WCAG Rating |
| :--- | :--- | :--- | :--- | :---: | :---: |
| `CanvasBackground` | `#F6F8FA` | App window canvas | — | — | Surface |
| `CardBackground` | `#FFFFFF` | Elevated card / dialog | — | — | Surface |
| `SubtleSurface` | `#EDF1F6` | Inset panels, code blocks | — | — | Surface |
| `TextPrimary` | `#1A2332` | Deep Slate headings & body | `#FFFFFF` / `#F6F8FA` | `15.78:1` / `14.83:1` | AAA |
| `TextSecondary` | `#4A5A70` | Neutral Steel captions & labels | `#FFFFFF` / `#F6F8FA` | `7.03:1` / `6.60:1` | AAA / AA+ |
| `AccentPrimary` | `#1D5B9E` | Primary Slate-Blue controls & links | `#FFFFFF` / `#F6F8FA` | `6.90:1` / `6.48:1` | AA+ |
| `AccentHover` | `#16477C` | Hovered/pressed primary accent | `#FFFFFF` | `9.43:1` | AAA |
| `OnAccentText` | `#FFFFFF` | Label text inside `AccentPrimary` | `#1D5B9E` | `6.90:1` | AA+ |
| `BorderSubtle` | `#D5DEE8` | Card hairlines & dividers | Decorative | — | Structural |
| `BorderStrong` | `#64748B` | Input borders, checkbox outlines | `#FFFFFF` | `4.76:1` | AA (UI ≥ 3:1) |
| `StatusVerifiedFg` | `#1E7A6D` | Verified / Safe / Local badge text & icon | `#FFFFFF` / `#EDF8F6` | `5.17:1` / `4.77:1` | AA |
| `StatusVerifiedBg` | `#EDF8F6` | Verified badge tint | — | — | Surface |
| `StatusCautionFg` | `#9A5B00` | Caution / Review-first text & icon | `#FFFFFF` / `#FDF6E7` | `5.43:1` / `5.04:1` | AA |
| `StatusCautionBg` | `#FDF6E7` | Caution badge tint | — | — | Surface |
| `StatusRiskFg` | `#B42318` | High-impact / Warning text & icon | `#FFFFFF` / `#FDECEC` | `6.57:1` / `5.76:1` | AA+ |
| `StatusRiskBg` | `#FDECEC` | Risk badge tint | — | — | Surface |
| `StatusBlockedFg` | `#6D2849` | Policy-blocked / Refused action text & icon | `#FFFFFF` / `#F8ECF2` | `10.24:1` / `8.91:1` | AAA |
| `StatusBlockedBg` | `#F8ECF2` | Blocked badge tint | — | — | Surface |

### 2.2 Dark Theme Tokens (`Dark` ResourceDictionary)

| Token Name | Hex | Role | Contrast Verified Against | Ratio | WCAG Rating |
| :--- | :--- | :--- | :--- | :---: | :---: |
| `CanvasBackground` | `#121821` | Deep Slate window canvas | — | — | Surface |
| `CardBackground` | `#18202C` | Elevated card / dialog | — | — | Surface |
| `SubtleSurface` | `#1F2A3A` | Inset panels, code blocks | — | — | Surface |
| `TextPrimary` | `#F0F4F8` | Primary headings & body | `#121821` / `#18202C` | `16.13:1` / `14.82:1` | AAA |
| `TextSecondary` | `#9BAAC0` | Muted labels & metadata | `#121821` / `#18202C` | `7.56:1` / `6.95:1` | AAA / AA+ |
| `AccentFill` | `#3B82C4` | Dark-mode brand fill / active border / graphic | `#121821` | `4.39:1` | AA (UI ≥ 3:1) |
| `AccentText` | `#66A9E8` | Dark-mode inline links & accent text | `#121821` / `#18202C` | `7.13:1` / `6.56:1` | AAA / AA+ |
| `AccentButtonBg` | `#1D5B9E` | Solid primary button background (with `#FFFFFF` text) | `#FFFFFF` | `6.90:1` | AA+ |
| `OnAccentLightText` | `#0D131C` | Text when placed on `#66A9E8` chip | `#66A9E8` | `7.46:1` | AAA |
| `BorderSubtle` | `#29374A` | Card hairlines & dividers | Decorative | — | Structural |
| `BorderStrong` | `#63758D` | Input outlines, interactive borders | `#18202C` | `3.48:1` | AA (UI ≥ 3:1) |
| `StatusVerifiedFg` | `#38B8A6` | Verified / Safe / Local text & icon | `#18202C` / `#132C2A` | `6.69:1` / `6.03:1` | AA+ |
| `StatusVerifiedBg` | `#132C2A` | Verified badge tint | — | — | Surface |
| `StatusCautionFg` | `#E8A838` | Caution / Review-first text & icon | `#18202C` | `7.87:1` | AAA |
| `StatusRiskFg` | `#F2746B` | High-impact / Warning text & icon | `#18202C` | `5.84:1` | AA |
| `StatusBlockedFg` | `#E08AB5` | Policy-blocked / Refused action text & icon | `#18202C` | `6.61:1` | AA+ |

### 2.3 High Contrast Mode (`HighContrast` ThemeDictionary)
In WinUI 3, PC Steward **never hardcodes hex colors in `HighContrast`**. Every token binds to native Windows system theme keys so Aquatic, Desert, Dusk, and Night Sky contrast themes work automatically at **≥ 13.9:1 to 21:1** contrast:

| Semantic Token | WinUI 3 `HighContrast` System Resource | Reference Ratio (HC Black / HC White) |
| :--- | :--- | :--- |
| `CanvasBackground` / `CardBackground` | `SystemColorWindowColor` | Surface (`#000000` / `#FFFFFF`) |
| `TextPrimary` / `TextSecondary` | `SystemColorWindowTextColor` | `21.00:1` |
| `AccentPrimary` / Links | `SystemColorHotlightColor` | `14.37:1` (HC Black) / `13.99:1` (HC White) |
| Selected / Active Fill | `SystemColorHighlightColor` + `SystemColorHighlightTextColor` | System-enforced ≥ `7:1` |
| Control Borders & Card Frames | `SystemColorWindowTextColor` (`1.5px` solid outline) | `21.00:1` |
| Focus Indicator | `2px` outer `SystemColorWindowTextColor` + `1px` inner `SystemColorWindowColor` (or `SystemColorHighlightColor`) | `≥ 14:1` (`19.56:1` yellow focus on black) |
| Disabled Text / Controls | `SystemColorGrayTextColor` | System-defined disabled cue |
| Semantic Status Badges | `SystemColorWindowTextColor` border (`1.5px`) + **distinct silhouette SVG icon** + explicit text label | Never relies on color alone |

---

## 3. Typography Scale

PC Steward uses Windows' native **Segoe UI Variable** (`Segoe UI` fallback on Windows 10 22H2) for interface text and **Consolas** / **Cascadia Mono** for hardware IDs, registry paths, timestamps, and hashes.

| Role | Font Family | Size | Line Height | Weight | Tracking / Notes |
| :--- | :--- | :---: | :---: | :---: | :--- |
| Page Title | Segoe UI Variable Display | `28 px` | `36 px` | Semibold (`600`) | `-0.015em`; one `HeadingLevel="Level1"` per view |
| Section Heading | Segoe UI Variable Display | `20 px` | `28 px` | Semibold (`600`) | `HeadingLevel="Level2"` |
| Card Title / Group | Segoe UI Variable Text | `16 px` | `22 px` | Semibold (`600`) | `HeadingLevel="Level3"` |
| Body Default | Segoe UI Variable Text | `14 px` | `20 px` | Regular (`400`) | Primary readable prose (`≤ 72ch` max width) |
| Body Strong / Control | Segoe UI Variable Text | `14 px` | `20 px` | Semibold (`600`) | Buttons, table headers, nav items |
| Caption / Metadata | Segoe UI Variable Text | `12 px` | `16 px` | Regular (`400`) | Timestamps, secondary explanations; never below `12px` |
| Technical Monospace | Cascadia Mono / Consolas | `12.5 px` | `18 px` | Regular (`400`) | Hardware IDs (`PCI\VEN_...`), SHA-256 hashes, registry keys, tabular metrics |

- **Tabular Numerals**: All numeric measurements (CPU %, RAM GB, battery mWh, boot seconds, file sizes) use tabular figures so before/after columns align vertically without horizontal jitter.
- **Text Scaling**: Layouts must accommodate Windows Ease of Access text scaling up to **200%** and display DPI scaling up to **225%** without clipping buttons, overlapping badges, or hiding scrollbars.

---

## 4. Spacing, Elevation & Layout Restraint

- **Base Grid**: `4 px` micro-unit, `8 px` primary spacing rhythm.
- **Spacing Scale**: `4` (tight inline icon-text gap), `8` (related elements), `12` (card internal element rhythm), `16` (standard card padding & gutter), `24` (section gap & page margin), `32` (major zone separation).
- **Corner Radius**: `4 px` for badges/chips/inputs, `6 px` for cards and dialogs, `0–2 px` for technical data bars. Avoid pill-shaped bubbles everywhere; crisp architectural radii match Fluent 2 and the chamfered emblem.
- **Borders over Shadows**: Prefer crisp `1 px` structural borders (`BorderSubtle` in normal themes, `1.5 px` `SystemColorWindowTextColor` in High Contrast) over heavy drop shadows. Reserve subtle elevation strictly for transient popups and modal confirmation dialogs.
- **Motion & Reduced Motion**: Default transitions are short (`≤ 150 ms` ease-out) and purely functional (no bounce, parallax, or decorative loops). When Windows `UISettings.AnimationsEnabled` is `false` (Reduced Motion), all non-essential transitions disable immediately (`0 ms`).
- **Click & Focus Targets**: Every interactive button, checkbox, toggle, and navigation row maintains at least **`36×36 px`** (minimum `32×32 px` in dense tables with generous row padding) and a visible **`2 px` keyboard focus ring** with a `2 px` offset.

---

## 5. Custom SVG Icon System (`assets/icons/`)

All 16 icons are hand-authored on a unified **`24×24` integer/quarter-pixel grid** with `2 px` optical margin (live area `20×20`), consistent **`1.75 px` stroke weight**, `stroke-linecap="round"`, `stroke-linejoin="round"`, and `stroke="currentColor"` so they inherit Light, Dark, and High Contrast ink automatically.

### 5.1 Navigation Section Icons (10)

| File | Section | Visual Metaphor |
| :--- | :--- | :--- |
| `overview.svg` | Overview | Asymmetric 4-pane Swiss dashboard grid |
| `hardware.svg` | Hardware | CPU silicon package with symmetric contact pins and inner die |
| `performance.svg` | Performance | Restrained calibrated gauge arc with balanced needle and datum ticks |
| `drivers.svg` | Drivers | Hardware expansion module with edge pins and verified checkmark |
| `startup.svg` | Startup | Universal IEC boot-power symbol paired with ordered startup queue bars |
| `storage.svg` | Storage | Stacked dual-bay NVMe/SSD drive enclosure with indicator slots |
| `privacy.svg` | Privacy | Chamfered shield (echoing the brand mark) enclosing a compact padlock |
| `power-battery.svg` | Power & Battery | Horizontal laptop battery chassis with three calibrated charge cells |
| `history.svg` | History / Journal | Counter-clockwise rollback arc framing clock hands |
| `settings.svg` | Settings | Three horizontal calibration rails with offset rectangular detents |

### 5.2 Semantic Status Icons (6) — Silhouette-Distinguishable Accessibility
Status in PC Steward is **never communicated by color alone**. Every status pairs (1) a unique outer silhouette, (2) an explicit text label, and (3) a programmatic UIA name/state:

| File | Semantic State | Unique Outer Silhouette | Inner Glyph |
| :--- | :--- | :--- | :--- |
| `status-verified.svg` | Verified / Safe / Up to Date | **Circle** | Checkmark |
| `status-caution.svg` | Caution / Review Before Applying | **Upward Triangle** | Exclamation mark |
| `status-risk.svg` | High Impact / Hardware Risk | **45° Rotated Diamond** | Exclamation mark |
| `status-blocked.svg` | Blocked by Security Policy | **Regular Octagon** | Centered cross (`×`) |
| `status-rollback.svg` | Reversible / Rollback Available | **Open Counter-Clockwise Arc** | Centered restore anchor |
| `status-local-only.svg` | Local-Only / On-Device Processing | **Chamfered PC Chassis + Stand** | Padlock |

---

## 6. Voice & Tone Guidelines

PC Steward speaks like a **calm, experienced systems engineer** explaining what is actually happening on your machine.

### Core Principles
1. **Plain, concrete, verifiable language**: State the exact Windows setting, registry value, power plan, or driver source being inspected or modified.
2. **Honest about uncertainty and limits**: If an OEM does not publish a machine-readable driver catalog for a device, say *"No automated vendor check available — open official OEM support page"* instead of inventing an "Outdated!" warning.
3. **Calm about risk, never alarming**: Never use red scare banners for normal Windows behavior (such as Microsoft's `2006-06-21` inbox driver timestamp or harmless Windows background services).
4. **Respect user agency**: Describe what will change, whether a System Restore Point and transaction journal entry will be recorded, and how to undo it—before asking for confirmation or UAC elevation.

### Copy Comparisons

| Avoid (Hype / Scareware / AI Cliché) | Use Instead (PC Steward Standard) |
| :--- | :--- |
| *"Supercharge your PC and unleash blazing-fast performance effortlessly!"* | *"Inspect startup items, power settings, and measured idle load—and undo any change from the journal."* |
| *"CRITICAL: 14 Outdated Drivers Found! Fix Now!"* | *"2 updates found via Windows Update; 1 OEM driver check available on Lenovo Support. 11 inbox Windows drivers are current."* |
| *"Revolutionary next-generation optimization engine"* | *"Documented Windows settings with before/after measurements and rollback snapshots."* |
| *"1-Click Privacy Shield — Stop Microsoft Spying!"* | *"Review Windows diagnostic, advertising ID, and activity-history settings without disabling Defender or Windows Update."* |
| *"Click OK to optimize"* | *"Preview 3 changes (Standard user → UAC required for 1 system setting). A restore point and rollback entry will be created first."* |
