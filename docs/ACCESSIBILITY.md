# PC Steward — Accessibility Architecture & Verification Protocol

*Version 1.0 | Standards: WCAG 2.1 Level AA, Microsoft Fluent 2 Accessibility Guidelines, Windows UI Automation (UIA)*

Accessibility is a core architectural invariant of PC Steward—not an optional afterthought. Every screen, component, confirmation dialog, and diagnostic readout is built to operate completely via keyboard, Windows Narrator, Windows High Contrast themes, Ease of Access text scaling, and Reduced Motion settings.

---

## 1. Visual & Color Contrast Compliance (WCAG 2.1 AA / AAA)

All color tokens in [`Themes/DesignTokens.xaml`](../src/PcSteward.App/Themes/DesignTokens.xaml) align with the verified contrast matrix in [`BRAND-IDENTITY.md`](BRAND-IDENTITY.md):

- **Light Theme (`Light`)**:
  - Primary text (`#1A2332` on `#FFFFFF` / `#F6F8FA`): **15.78:1 / 14.83:1 (AAA)**
  - Secondary text (`#4A5A70` on `#FFFFFF` / `#F6F8FA`): **7.03:1 / 6.60:1 (AAA / AA+)**
  - Primary Slate-Blue accent (`#1D5B9E` on `#FFFFFF`): **6.90:1 (AA+)**; White text on `#1D5B9E` buttons: **6.90:1 (AA+)**
  - Control outlines (`#64748B` on `#FFFFFF`): **4.76:1 (exceeds WCAG 1.4.11 ≥ 3.0:1 Non-Text Contrast)**
  - All semantic badges (`Verified`, `Caution`, `Attention`, `Blocked`, `Neutral`): **4.77:1 to 10.24:1 (AA–AAA)**
- **Dark Theme (`Default`)**:
  - Primary text (`#F0F4F8` on `#121821` / `#18202C`): **16.13:1 / 14.82:1 (AAA)**
  - Secondary text (`#9BAAC0` on `#121821` / `#18202C`): **7.56:1 / 6.95:1 (AAA / AA+)**
  - Accent text/icons (`#60A5FA` / `#66A9E8` on `#18202C`): **≥ 6.5:1 (AA+)**; Solid primary buttons use `#1D5B9E` with `#FFFFFF` text (**6.90:1 AA+**)
  - Control outlines (`#63758D` on `#18202C`): **3.48:1 (AA UI contrast)**
- **Never Color Alone (WCAG 1.4.1)**:
  - Every `StatusBadge` and `RiskBadge` ALWAYS pairs:
    1. A distinct geometric `FontIcon` glyph (`Completed` circle-check for Verified, `Warning` triangle for Caution, `ErrorBadge` for Attention, `Lock` padlock for Blocked/Firmware Excluded, `Shield` for Admin Required, `Info` circle for Neutral),
    2. An explicit concise text label (e.g., `"Low Free Space"`, `"Firmware Excluded"`, `"Below Max (60 vs 144 Hz)"`), and
    3. A combined programmatic `AutomationProperties.Name` (e.g., `"Attention required: Low Free Space"`).
  - Storage drive capacity bars and battery charge bars always pair the `ProgressBar` with exact text readouts and semantic status badges.

---

## 2. Windows High Contrast Mode (`HighContrast` ThemeDictionary)

PC Steward provides a dedicated `ResourceDictionary x:Key="HighContrast"` in `Themes/DesignTokens.xaml` with **zero hardcoded hex colors**. Every surface, border, text color, button fill, and badge maps directly to native Windows system theme colors:

| Semantic Role | WinUI 3 System Resource |
| :--- | :--- |
| Window & Card Surfaces | `{ThemeResource SystemColorWindowColor}` |
| Primary & Secondary Text | `{ThemeResource SystemColorWindowTextColor}` |
| Disabled Controls / Labels | `{ThemeResource SystemColorGrayTextColor}` |
| Links & Interactive Accents | `{ThemeResource SystemColorHotlightColor}` |
| Primary Action Fill / Text | `{ThemeResource SystemColorHighlightColor}` / `{ThemeResource SystemColorHighlightTextColor}` |
| Card & Badge Borders | `2px` solid `{ThemeResource SystemColorWindowTextColor}` (`PcCardBorderThickness`, `PcBadgeBorderThickness`) |

- `AppStateService` queries `Windows.UI.ViewManagement.AccessibilitySettings.HighContrast` on launch and re-evaluates live on `ActualThemeChanged` and window activation (avoiding CoreWindow-only event marshaling crashes on unpackaged Windows 10). Whenever Windows High Contrast (Aquatic, Desert, Dusk, Night Sky) is active, PC Steward forces `ElementTheme.Default` so Windows High Contrast always overrides manual Light/Dark tints.
- `StatusBadge` and `RiskBadge` apply theme brushes exclusively through XAML `VisualStateManager` setters using `{ThemeResource ...}`, ensuring instant theme switching without stale cached brushes.

---

## 3. Keyboard Navigation, Focus Visuals & Shortcuts

Every operation in PC Steward is 100% reachable without a mouse:

### Global Keyboard Shortcuts & AccessKeys
| Shortcut / AccessKey | Action |
| :--- | :--- |
| `Ctrl + 1` / `Alt → 1` | Navigate to **Overview** |
| `Ctrl + 2` / `Alt → 2` | Navigate to **Hardware** |
| `Ctrl + 3` / `Alt → 3` | Navigate to **Performance** |
| `Ctrl + 4` / `Alt → 4` | Navigate to **Drivers** |
| `Ctrl + 5` / `Alt → 5` | Navigate to **Startup** |
| `Ctrl + 6` / `Alt → 6` | Navigate to **Storage** |
| `Ctrl + 7` / `Alt → 7` | Navigate to **Privacy** |
| `Ctrl + 8` / `Alt → 8` | Navigate to **Power and Battery** |
| `Ctrl + 9` / `Alt → 9` | Navigate to **Optimization History** |
| `Ctrl + 0` / `Alt → 0` | Navigate to **Settings** |
| `F5` | Refresh local read-only system scan |
| `Alt → R` | Page-level Refresh / Rescan action |
| `Alt → U` | Check Windows Update (Drivers) / Undo All Reversible (History) |
| `Alt → C` | Review & Clean Selected (Storage) |
| `Tab` / `Shift + Tab` | Logical top-to-bottom, left-to-right focus order |
| `Up` / `Down` Arrows | Navigate items inside `NavigationView`, `ListView`, and `ComboBox` |
| `Enter` / `Space` | Activate buttons, toggle `CheckBox` / `ToggleSwitch`, expand `Expander` panels |
| `Escape` | Dismiss `ChangePreviewDialog` safely without applying changes |

### Focus Indicators & Touch Targets
- All interactive controls set `UseSystemFocusVisuals="True"` with explicit `FocusVisualPrimaryThickness="2"`, `FocusVisualSecondaryThickness="1"`, and `FocusVisualMargin="-3"` so focus rings are unmistakable in Light, Dark, and High Contrast modes.
- All buttons, checkboxes, and action targets maintain at least **`36×36 px`** (`MinHeight="36"`, `MinWidth="36"`).
- `ChangePreviewDialog` sets `DefaultButton="Close"` so accidental `Enter` presses never apply system modifications without deliberate keyboard navigation to the Approve button.

---

## 4. Windows Narrator & Screen Reader (UIA) Architecture

- **Landmarks**:
  - Left `NavigationView`: `AutomationProperties.LandmarkType="Navigation"`, `AutomationProperties.Name="PC Steward main navigation"`.
  - Main workspace container: `AutomationProperties.LandmarkType="Main"`, `AutomationProperties.Name="Section workspace"`.
- **Heading Hierarchy**:
  - Every page renders exactly one `PageHeader` with `AutomationProperties.HeadingLevel="Level1"`.
  - Section containers use `HeadingLevel="Level2"`; item rows and device cards use `HeadingLevel="Level3"`.
  - Screen-reader users can jump cleanly between sections with Narrator's `H` (heading) and `D` (landmark) scan-mode keys.
- **Live Regions**:
  - `MainWindow` hosts a global `InfoBar` with `AutomationProperties.LiveSetting="Polite"`.
  - Whenever `AppStateService.AnnounceStatus(...)` fires (scan finished, optimization applied, rollback completed, elevation required, signature check failed), `MainWindow` raises `AutomationEvents.LiveRegionChanged` via `FrameworkElementAutomationPeer` so Narrator reads the announcement immediately without stealing keyboard focus.
- **Decorative Icon Hiding**:
  - Purely visual `FontIcon` glyphs and brand emblems inside labeled buttons, badges, and headers set `AutomationProperties.AccessibilityView="Raw"` so Narrator does not announce raw Unicode Private Use Area characters.
- **Grouped Readouts**:
  - `KeyValueSpecRow` and `MetricComparisonRow` expose consolidated `AutomationProperties.Name` strings (e.g., `"Display Refresh Rate: Running at 60 Hz (supports up to 144 Hz). Caution."`) while keeping technical values selectable for copy-paste (`IsTextSelectionEnabled="True"`).

---

## 5. Display Scaling (100%–225%+) & Responsive Reflow

- Application manifest (`app.manifest`) declares `<dpiAwareness>PerMonitorV2</dpiAwareness>`.
- No fixed-height clipping containers are used for prose or action rows. All text uses `TextWrapping="Wrap"` and readable `LineHeight` ratios.
- Custom reusable controls adapt dynamically on `SizeChanged`:
  - `PageHeader`: Moves `ActionContent` below title/subtitle when width `< 760px`.
  - `SettingActionRow`: Moves primary action button/toggle below summary when width `< 640px`.
  - `KeyValueSpecRow`: Switches from 2-column horizontal (`230px` / `*`) to stacked vertical below `520px`.
  - `MetricComparisonRow`: Stacks Before/After/Delta below metric name below `680px`.
  - `DriversPage`: Switches from side-by-side master-detail to stacked detail-below-list below `940px`.
  - `OverviewPage` quick links use `UniformGridLayout` (`MinItemWidth="136"`), wrapping automatically into as many rows as needed across 100%–225%+ scaling.

---

## 6. Reduced Motion Support

- `AppStateService` reads `Windows.UI.ViewManagement.UISettings.AnimationsEnabled` on launch and re-checks whenever window theme or focus state updates (`ActualThemeChanged` / `Window.Activated`).
- Users can also override motion explicitly on **Settings → Reduced Motion & Transitions** (`Follow Windows Setting`, `Always Reduce Motion`, or `Allow Standard Fluent Transitions`).
- Whenever `IsReducedMotionActive` is `true`, `MainWindow.NavigateToSection` passes `SuppressNavigationTransitionInfo` to `ContentFrame.Navigate(...)`, eliminating page slide/fade motion immediately. PC Steward never uses looping decorative animations or parallax effects.

---

## 7. Manual & Automated Verification Protocol

### A. Automated Live Smoke & Accessibility Environment Check
Run the built native executable with the built-in verification harness:
```powershell
& ".\src\PcSteward.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\PcSteward.exe" --verify-and-exit ".\verify-report.json"
```
Confirm in `verify-report.json`:
1. `"passed": true` and `"unhandledExceptions": []`
2. All 10 sections (`overview`, `hardware`, `performance`, `drivers`, `startup`, `storage`, `privacy`, `power`, `history`, `settings`) report `"rendered": true` with positive `actualWidth` and `actualHeight`.
3. `"networkRequestsMadeByDefault": 0`.
4. `accessibilityAndAppearance` reflects live `effectiveTheme`, `isHighContrast`, `windowsAnimationsEnabled`, and `isReducedMotionActive`.

### B. Windows Narrator Manual Checklist
1. Press `Win + Ctrl + Enter` to start **Windows Narrator**.
2. Launch PC Steward and verify Narrator announces `"PC Steward"` window title and `"System Overview, heading level 1"`.
3. Press `D` (Scan Mode landmarks): confirm Narrator cycles cleanly between `"PC Steward main navigation, navigation"` and `"Section workspace, main"`.
4. Press `Ctrl + 1` through `Ctrl + 0`: verify every page announces its `HeadingLevel="Level1"` title without focus loss.
5. On **Performance**, Tab to an optimization `Expander` and press `Space` to inspect registry keys, then Tab to `"Review & Apply..."` and press `Enter`: verify `ChangePreviewDialog` traps focus cleanly, announces exact registry keys and risk/reversibility status, and dismisses safely on `Escape`.
6. Trigger `F5` (Rescan): verify Narrator speaks `"System scan refreshed"` from the polite live region without moving keyboard focus.

### C. High Contrast & DPI Scaling Manual Checklist
1. Open **Windows Settings → Accessibility → Contrast themes**, enable **Night Sky** and **Desert**:
   - Confirm PC Steward Settings page displays `High Contrast Active (<Theme>)`.
   - Inspect all `StatusBadge` and `RiskBadge` instances across Overview, Hardware, Drivers, Storage, and History: verify `2px` crisp outlines, distinct geometric icons, and legible text with zero low-contrast leftovers.
2. Open **Windows Settings → System → Display**, test **150%** and **200%** scaling (and **Settings → Accessibility → Text size** at **150%**):
   - Resize window to narrow width (`~800px` logical) and verify zero clipped buttons, zero overlapping badges, and readable reflow across `PageHeader`, `KeyValueSpecRow`, `SettingActionRow`, `MetricComparisonRow`, and `DriversPage`.
3. Open **Windows Settings → Accessibility → Visual effects → Animation effects = Off**:
   - Confirm Settings page reflects `Windows animations OFF (Reduced Motion)` and switching sections uses zero page transitions.
