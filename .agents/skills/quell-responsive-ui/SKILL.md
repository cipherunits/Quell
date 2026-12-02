---
name: quell-responsive-ui
description: Responsive Avalonia UI layout breakpoints, mobile overlay drawer pattern, modal sizing rules, and horizontal overflow prevention for Quell across desktop, tablet, and mobile screens. Use whenever creating or editing views, modals, toolbars, navigation bars, or settings panels.
---

# Quell Responsive UI Design Rules

Ensures every Quell view, modal, toolbar, and settings panel adapts cleanly from **360px phone screens** up to **desktop monitors** without clipping or horizontal overflow.

---

## 1. Viewport Breakpoints

- **Mobile (`width < 600px`)**:
  - `NavbarComponent` engages `responsive-mobile`: hides app wordmark, secondary buttons (`New`, `Save`, `Disconnect`), and status text; clamps DB switcher width; wraps the hamburger menu strip inside a horizontal `ScrollViewer`.
  - `StatusBarComponent` engages `responsive-mobile` below `520px`, hiding secondary cursor/encoding text (`Ln 1, Col 1`, `UTF-8`).
- **Compact / Tablet Portrait (`width < 768px`)**:
  - `MainView` engages `compact-viewport`:
    - `SidebarComponent` stays on a `48px` rail when collapsed (`IsVisible && !IsExpanded`).
    - When expanded (`IsExpanded == true`), `SidebarComponent` floats over `CenterGrid` (`Grid.Column="0"`, `Grid.ColumnSpan="3"`, `ZIndex="51"`) with `SidebarOverlayBackdrop` (`ZIndex="50"`) behind it instead of crushing the SQL editor.
    - `CenterGrid` lowers editor `MinHeight` (`96px`) and scales `Footer` proportionally (`~35%` of viewport height).
- **Modal Inner Breakpoints (`width < 640px` / `< 520px`)**:
  - `SettingsModalComponent` switches `SettingsCategoriesNavComponent` into `compact-horizontal` (horizontal scrollable pill bar at top) below `640px`.
  - `ConnectDatabaseModalComponent` switches `EngineUniformGrid` from `1x4` to `2x2` below `520px`.

---

## 2. Mandatory Component Sizing Rules

1. **Modals Never Use Hardcoded `Width` / `Height`**:
   - Always use `MaxWidth="<desktopWidth>"`, `MaxHeight="<desktopHeight>"`, `HorizontalAlignment="Stretch"`, and `Margin="12"` (or `"14"`).
   - Keep `VerticalAlignment="Center"` for short dialogs and `VerticalAlignment="Stretch"` for workspace modals (`Settings`, `DatabaseDiagram`, `ImportData`).
2. **No Unwrapped Wide Toolbars**:
   - Any horizontal strip with search boxes, segmented tabs, or multiple action buttons (`TableToolbarComponent`, `TablePaginationComponent`, `SchemaPropertiesTableComponent`, `DatabaseDiagramModalComponent`, `ImportDataModalComponent`, `TerminalComponent`) must be wrapped in `<ScrollViewer HorizontalScrollBarVisibility="Auto" VerticalScrollBarVisibility="Disabled">`.
   - Use `MinWidth` + `MaxWidth` (e.g. `MinWidth="110" MaxWidth="184"`) on inline search inputs instead of fixed `Width`.
3. **Settings Form Label Columns**:
   - Keep two-column setting rows at `ColumnDefinitions="110, *"` or `"115, *"` (never `160+` fixed pixels) so sliders, `NumericUpDown`, and `TextBox` controls remain usable on `360px` phones.
4. **Verification Requirement**:
   - Run `dotnet run --configuration Release -- --verify` and ensure the responsive test block (`390x844` mobile & `960x1200` tablet/desktop) passes after layout changes.
