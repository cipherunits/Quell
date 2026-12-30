---
name: quell-components
description: Catalog, integration patterns, and usage rules for Quell's reusable Avalonia UI UserControl components. Use whenever building a new view or modal, composing UI from existing components (buttons, editor, tables, modals, settings panels, terminal, navigation, or tool windows), wiring DataContexts and StyledProperties, or adding a new reusable component to Quell.
---

# Quell UI Components Skill

This skill enables fast, consistent reuse of **Quell's** modular `UserControl` components located under `Components/`.
Always check whether an existing component already solves the UI need before writing new XAML markup.

For complete API details, directory layout, and copy-pasteable XAML/C# examples, read [COMPONENTS.md](../../../COMPONENTS.md).

---

## 1. Quick Integration Rules

1. **XML Namespace & Class Namespace:**
   - Every component `UserControl` lives in the CLR namespace `Quell.Components`, regardless of its subfolder (`Components/Buttons/`, `Components/Modals/`, `Components/Tables/`, etc.).
   - Import in any `.axaml` view or parent component with:
     ```xml
     xmlns:components="using:Quell.Components"
     ```
2. **Reuse Before Creating:**
   - Primary / Secondary / Danger / Ghost buttons -> native `Button` with shared style classes in [`quell-design-system`](../quell-design-system/SKILL.md) (`quell-btn-primary`, `classic-tool-btn`, `quell-btn-danger`, `classic-menu-btn`, `panel-icon-btn`).
   - Custom modal dialogs -> **always** wrap body inside `ModalOverlayComponent` (`IsOpen`, `CloseCommand`, `DialogMaxWidth`, `DialogMaxHeight`, `DialogMargin`, `DialogVerticalAlignment`, `UseSurfaceBackground`) instead of duplicating backdrop/card/entrance chrome.
   - Panel title bars -> `ToolWindowHeaderComponent` (`Title`, `CloseCommand`).
   - Query result toolbars & footers -> `TableToolbarComponent`, `TablePaginationComponent`.
3. **Theme & GPU/CPU Compliance:**
   - All components must adhere to [`quell-design-system`](../quell-design-system/SKILL.md) (dynamic `{DynamicResource App*Brush}` tokens, zero emojis, GPU-gated motion, popup overlay flags) and [`quell-customization-system`](../quell-customization-system/SKILL.md) when introducing customizable color tokens.
4. **Top-Level Modals via `ModalHostOverlayComponent`:**
   - Register every new full-viewport modal once inside `Components/Modals/ModalHostOverlayComponent.axaml` with sequential `ZIndex` (`100`+); both `Views/MainWindow.axaml` and `Views/MainView.axaml` mount `ModalHostOverlayComponent` automatically.

---

## 2. Component Lookup Catalog

### 2.1 Buttons (`Resources/ClassicStyles.axaml`)
Use native `Button` controls with shared style classes (`quell-btn-primary`, `classic-tool-btn`, `quell-btn-danger`, `classic-menu-btn`, `panel-icon-btn`, `row-inline-btn`) instead of wrapper `UserControl`s.

### 2.2 Editor & IntelliSense (`Components/Editor/`)
| Component | DataContext / API | Use Case |
| :--- | :--- | :--- |
| `EditorComponent` | `EditorViewModel` | Multi-tab SQL workspace with zoom (`ZoomIn`/`ZoomOut`/`ResetZoom`) and autocomplete |
| `EditorTabStripComponent` | `EditorViewModel`, event `TabSelected` | Uniform auto-expanding document tab strip with close & add actions |
| `SqlIntelliSenseOverlayComponent` | `UpdateFilter()`, `PositionAt()`, `SelectNext()`, `SelectPrevious()`, `CommitSelected()`, `Hide()`, events `ItemCommitted`, `Dismissed` | In-tree floating SQL keyword & snippet autocomplete overlay |
| `LiveSyntaxPreviewComponent` | `SettingsModalViewModel` | Mini live SQL syntax highlight preview card |

### 2.3 Tables & Grids (`Components/Tables/`)
| Component | DataContext | Use Case |
| :--- | :--- | :--- |
| `QueryResultTableComponent` | `QueryResultTableViewModel` | Excel-grade query results `DataGrid` with `ROW #` gutter, alternating columns, context menu, and shadow-free loading overlay |
| `TableToolbarComponent` | `QueryResultTableViewModel` | Search filter, refresh, execution stats, and export toolbar |
| `TablePaginationComponent` | `QueryResultTableViewModel` | Selection status and pagination summary bar |
| `SchemaPropertiesTableComponent` | `SchemaPropertiesTableViewModel` | Table column metadata, PK/FK, nullability, and defaults grid |

### 2.4 Modals & Dialogs (`Components/Modals/`)
| Component | DataContext / API | Use Case |
| :--- | :--- | :--- |
| `ModalOverlayComponent` | StyledProperties: `IsOpen`, `CloseCommand`, `CloseOnBackdropClick`, `DialogMaxWidth`, `DialogMaxHeight`, `DialogMargin`, `DialogVerticalAlignment`, `UseSurfaceBackground`, `ModalContent` | Universal responsive modal backdrop, card chrome & GPU entrance wrapper used by all 13 modals |
| `ModalHostOverlayComponent` | `MainViewModel` | Single top-level modal host shared by `MainWindow` and `MainView` |
| `ConnectDatabaseModalComponent` | `ConnectDatabaseModalViewModel` | Database connection configuration & live test dialog (`ZIndex="100"`) |
| `ConfirmActionModalComponent` | `ConfirmActionModalViewModel` | Destructive action confirmation dialog (`ZIndex="101"`) |
| `ExportDataModalComponent` | `ExportDataModalViewModel` | CSV / JSON / SQL / TSV data export dialog (`ZIndex="102"`) |
| `SettingsModalComponent` | `SettingsModalViewModel` | Composed preferences & customization modal (`ZIndex="103"`) |
| `EditCellModalComponent` | `EditCellModalViewModel` (`SampleQueryResult.EditCellModal`) | Graphical cell editor & `UPDATE` SQL generator (`ZIndex="104"`) |
| `DatabaseDiagramModalComponent` | `DatabaseDiagramModalViewModel` | Interactive ER diagram canvas with pan/zoom/drag & `DiagramSurfaceControl` (`ZIndex="105"`) |
| `UpdateModalComponent` | `UpdateModalViewModel` | 3-step update flow: Available -> Downloading -> Ready (`ZIndex="106"`) |
| `ImportDataModalComponent` | `ImportDataModalViewModel` | Visual Excel/CSV import & column mapping via `MappingSurfaceControl` (`ZIndex="107"`) |
| `ForeignKeyInspectorModalComponent` | `ForeignKeyInspectorModalViewModel` (`SampleQueryResult.ForeignKeyInspectorModal`) | Quick foreign-key referenced record inspector (`ZIndex="108"`) |
| `UserManagementModalComponent` | `UserManagementModalViewModel` | Multi-engine user, role, and permission management modal (`ZIndex="109"`), composed with `UserIdentityTabComponent`, `UserPermissionsTabComponent`, and `UserSqlPreviewTabComponent` |
| `DryRunModalComponent` | `DryRunModalViewModel` | Safe & isolated Blast-Radius Dry Run pre-flight dialog (`ZIndex="110"`) |
| `SaveQueryModalComponent` | `SaveQueryModalViewModel` | Save query filename, folder selector, and disk directory dialog (`ZIndex="111"`) |
| `CreateFolderModalComponent` | `CreateFolderModalViewModel` | Unified query & database folder creation dialog with disk location picker (`ZIndex="112"`) |

### 2.5 Settings Sub-Components (`Components/Settings/`)
All bind to `SettingsModalViewModel` inside `SettingsModalComponent`:
- `SettingsCategoriesNavComponent` — Left category navigation list
- `ThemeSelectionCardsComponent` — Light / Dark / System theme selector cards
- `TableAppearanceModelsComponent` — Excel / Flat / Compact / High-Contrast table UI models & grid settings
- `SyntaxColorSelectorComponent` — 6 SQL keyword color presets
- `TableCustomizationComponent` — Row height, font size, gutter, and color presets
- `PanelCustomizationComponent` — Color Maker (RGB/Hex), borders, sidebar, editor, and quick bundles
- `ShortcutsSettingsComponent` — Keyboard shortcut viewer & key capture
- `TerminalSettingsComponent` — Default shell, emulator typography, and CLI binary paths
- `PerformanceSettingsComponent` — Hardware graphics adapter info & `Auto` / `GPU` / `CPU` rendering mode cards

### 2.6 Navigation, Panels, Terminal & Splash
| Component | Folder | DataContext / API | Use Case |
| :--- | :--- | :--- | :--- |
| `NavbarComponent` | `Navigation/` | `NavbarViewModel` | Top window chrome, hamburger menu strip, and responsive action toolbar |
| `NavbarDatabaseSwitcherComponent` | `Navigation/` | `NavbarViewModel` | Active target database/server switcher pill and searchable flyout |
| `WindowChromeControlsComponent` | `Navigation/` | `NavbarViewModel` | Desktop minimize, maximize/restore, and close window controls |
| `StatusBarComponent` | `Navigation/` | `MainViewModel` | Bottom status bar with ready state, update pill, and connection badges |
| `ToolWindowHeaderComponent` | `Navigation/` | `Title`, `CloseCommand` | Reusable dockable tool-window header bar |
| `SidebarComponent` | `Panels/` | `SidebarViewModel` | Composed left activity rail & expandable drawer orchestrator |
| `SidebarIconRailComponent` | `Panels/` | `SidebarViewModel` | Left 56px vertical activity icon rail |
| `SidebarExplorerPanelComponent` | `Panels/` | `SidebarViewModel` | Object Explorer tree, search, folder drag-drop & context menus |
| `SidebarSavedQueriesPanelComponent` | `Panels/` | `SidebarViewModel` | Saved queries folders, pinned queries, drag-drop & inline rename |
| `SidebarHistoryPanelComponent` | `Panels/` | `SidebarViewModel` | Query history search, segmented filter tabs & grouped history cards |
| `SidebarConnectionsPanelComponent` | `Panels/` | `SidebarViewModel` | Saved connections cards & context actions |
| `ImpactPreviewComponent` | `Panels/` | `ImpactPreviewViewModel` | Dry-run impact preview tab hosted in `FooterComponent` |
| `FooterComponent` | `Panels/` | `FooterViewModel` | Collapsible/maximizable bottom dock hosting Results, Schema, Impact Preview, and Terminal |
| `TerminalComponent` | `Terminal/` | `TerminalViewModel` | Multi-session tabbed PTY terminal host & CLI launcher |
| `TerminalSessionView` | `Terminal/` | `TerminalSessionViewModel` | Individual `Iciclecreek.Terminal` control host + missing-CLI fallback banner |
| `SplashScreenCardComponent` | `Splash/` | `SplashScreenViewModel` | Frameless startup splash card with SQLite preload progress |

---

## 3. Workflow: Using or Adding a Component

### Reusing an Existing Component
1. Locate the component in Section 2 above and inspect its section in [COMPONENTS.md](../../../COMPONENTS.md) (plus its `.axaml` / `.axaml.cs` if you need exact bindings).
2. Add `xmlns:components="using:Quell.Components"` to the host AXAML file.
3. Instantiate `<components:ComponentName ... />` and bind its expected `DataContext` or `StyledProperty` values.

### Creating a New Reusable Component
1. Place `<Name>Component.axaml` and `<Name>Component.axaml.cs` under the matching `Components/<Category>/` subfolder, using `x:Class="Quell.Components.<Name>Component"` and `namespace Quell.Components;`.
2. Follow [`quell-design-system`](../quell-design-system/SKILL.md) (dynamic `{DynamicResource App*Brush}` tokens, Fluent vector icons only, GPU-scoped motion).
3. Expose clean `StyledProperty` parameters (for generic UI primitives) or a dedicated ViewModel `x:DataType` (for feature panels/modals).
4. Document the new component in [COMPONENTS.md](../../../COMPONENTS.md) (directory tree + Section 3 usage guide + Section 4 MVVM hierarchy if applicable) and add it to the lookup tables in this `SKILL.md`.

---

## 4. Verification Checklist

After wiring or modifying any component:

```powershell
dotnet build Quell.csproj --configuration Release
dotnet run --configuration Release --no-build -- --verify
```
