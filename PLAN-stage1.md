# PIMS — WinUI 3 Application Plan (Stage 1)

## Overview

Architecture, WinUI 3 layout, offline-first SQLite sync engine, pluggable SharePoint/OneDrive/Cloud SQL providers, wizard template system, and statistical dashboard for PIMS, tailored to the CWSS1 Software FAT NCR Register (`SCADA` sheet columns `A`–`M`, `DropDown` sheet, and `NCR Stats`).

## Domain Glossary

- **PIMS**: Project issue management system
- **NC**: Non-conformance
- **CR**: Change request
- **SAT**: Site acceptance testing
- **SFAT**: SCADA factory acceptance testing
- **GHD/WTA**: Design engineering company
- **JHG**: Civil construction company
- **CRC**: ******* Regional Council (end customer)
- **SGA**: ******* (PLC/SCADA developers)
- **TBC**: To be confirmed
- **FS**: Functional specification
- **PEFD**: Plain English functional description
- **DAF / DAFF**: Dissolved air filtration / dissolved air flotation filtration

---

## 1. Domain Analysis (From `Software FAT NCR Items.xlsx`)

Inspecting the workbook established the exact schema, constraints, and edge cases the application must handle:

- **Target Sheet and Columns**: `SCADA` worksheet, columns `A` through `M` only (row 1 is the title banner `CWSS1 Software FAT Non-Conformance Register`; row 2 holds headers; currently 523 items from `SFAT-NCR-100` to `SFAT-NCR-622`, rows 3–525). Columns `N` onward are ignored.
  - `A`: `Item No.` (string, `SFAT-NCR-xxx` sequence)
  - `B`: `Date` (Excel OADate serial)
  - `C`: `Category` (constrained to `DropDown!D1:D4`: `PLC / SCADA`, `FS`, `PEFD`, `Other`)
  - `D`: `Type` (constrained to `DropDown!B1:B4`: `CR`, `NC`, `Note`, `SAT`)
  - `E`: `Responsible` (constrained to `DropDown!E1:E5`: `SGA`, `CRC`, `GHD/WTA`, `JHG`, `Other`)
  - `F`: `Priority` (constrained to `DropDown!C1:C4`: `Low`, `Medium`, `High`, `TBD`)
  - `G`: `Section` (39 plant areas such as `Filtration`, `Backwash`, `WTP Main Plant`, `DAF`, `UV`, `Coagulant`, etc. — autocomplete combo box)
  - `H`: `NC / CR Details` (multi-line issue narrative referencing PEFD/FS sections and SCADA screens)
  - `I`: `Changes Made` (multi-line dated engineering log, e.g., `28/10/2026 OM: ...`)
  - `J`: `To be Actioned By` (constrained to `DropDown!E1:E5`: `SGA`, `CRC`, `GHD/WTA`, `JHG`, `Other`)
  - `K`: `Witnessed Status` (constrained to `DropDown!F1:F8`: `Not Ready`, `Ready`, `Witnessed`, `Witnessed / Doc Only`, `Doc Only`, `TBC @ SAT`, `N/A`, plus optional `RFIP`)
  - `L`: `Completed Date` (nullable Excel OADate serial)
  - `M`: `Signed` (newline-delimited initials such as `JH`, `MM`, `AM`, `KM`, `OM`, `IR`, `PS`, `TD`)
- **Critical Excel Edge Cases Discovered**:
  - `Table243` on `SCADA` spans `A2:N1048576` (to the bottom of Excel). Both Graph API and ClosedXML providers must read via `usedRange` / bounded `A2:M{lastPopulatedRow}` scanning and insert at `lastPopulatedRow + 1` rather than calling blind table-row list/append endpoints.
  - Data validations on `SCADA` have become fragmented across copy-pasted ranges (`x14:dataValidations`); the app should treat the `DropDown` worksheet (plus Settings overrides) as the single source of truth.
  - Column `M` (`Signed`) contains raw `_x000D_` artifacts and trailing spaces; the reader will normalize these into clean initial tokens and write back `\n`-separated initials.
  - `NCR Stats!K3` currently references `SCADA!L:L` instead of `SCADA!K:K` (causing `N/A` total to show `0` instead of `13`). The app dashboard will calculate metrics directly from the normalized local SQLite cache to avoid formula drift.

---

## 2. Recommended Architecture & Data Sync Strategy

An **offline-first architecture** gives instant search/filter responsiveness over 500+ multi-line records, works offline on site (SAT/SFAT), supports starting with OneDrive-synced Excel while Entra ID Graph permissions are arranged, and provides a clean migration path to Cloud SQL without changing the UI.

```mermaid
flowchart LR
    subgraph uiLayer [WinUI 3 App - MVVM]
        NavShell[NavigationView Shell]
        Dashboard[Dashboard View]
        Register[NCR Register Master-Detail]
        Connections[Connections and Sync View]
        Settings[Settings View]
    end

    subgraph coreLayer [Core and Sync Engine]
        SyncSvc[SyncService with Outbox and Conflict Diff]
        TemplateSvc[WizardTemplateService]
        StatsSvc[NcrStatsCalculator]
        LocalRepo[SQLite Cache + FTS5 Search]
    end

    subgraph remoteLayer [Pluggable IRemoteDataProvider]
        GraphProv["GraphExcelProvider (Entra ID + MSAL WAM)"]
        LocalExcelProv["ClosedXmlExcelProvider (OneDrive Synced File)"]
        CloudSqlProv["SqlServerProvider (Azure SQL / SQL Server)"]
    end

    NavShell --> Dashboard
    NavShell --> Register
    NavShell --> Connections
    NavShell --> Settings

    Dashboard --> StatsSvc --> LocalRepo
    Register --> LocalRepo
    Register --> TemplateSvc
    Connections --> SyncSvc
    Settings --> LocalRepo

    SyncSvc <--> LocalRepo
    SyncSvc <--> GraphProv
    SyncSvc <--> LocalExcelProv
    SyncSvc <--> CloudSqlProv
```

### Key Architectural Decisions

- **Target Stack**: WinUI 3 (Windows App SDK), .NET 10 (`net10.0-windows10.0.19041.0`, matching installed .NET SDK; MSIX or self-contained unpackaged deployment), `CommunityToolkit.Mvvm`, `CommunityToolkit.WinUI.UI.Controls.DataGrid`, `LiveChartsCore.SkiaSharpView.WinUI`, `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.SqlServer`, `ClosedXML`, `Microsoft.Identity.Client` (MSAL.NET with Windows Account Manager broker for Entra ID SSO), and `Microsoft.Graph`.
- **Local SQLite Cache (`Pims.Data`)**:
  - Stores `NcrItems` (columns A–M + `ExcelRowNumber`, `RowHash`, `LastSyncedUtc`, `IsDirty`), `LookupItems`, `Signatories`, `WizardTemplates`, `ConnectionProfiles`, and `PendingSyncChanges` (outbox).
  - Uses an **SQLite FTS5** virtual table indexing `ItemNo`, `Section`, `Details`, `ChangesMade`, and `Signed` for instantaneous full-text search combined with faceted filters.
- **Pluggable `IRemoteDataProvider` Implementations**:
  - **OneDrive-Synced Excel (`ClosedXmlExcelProvider`)**: Reads with `FileShare.ReadWrite` (even while Excel is open), writes safely with retry/backoff and row-hash verification, targets `SCADA!A2:M{n}` and `DropDown`. Zero Entra ID app registration required on day one.
  - **SharePoint Excel (`GraphExcelProvider`)**: Authenticates via MSAL.NET + Entra ID (`Sites.ReadWrite.All` or `Files.ReadWrite` delegated scopes), opens a persistent Graph Workbook session (`workbook-session-id`), reads/writes `SCADA` range `A2:M{n}` and `DropDown` directly in SharePoint with co-authoring support.
  - **Cloud SQL (`SqlServerProvider`)**: Connects to Azure SQL / SQL Server via Entra ID (`Active Directory Interactive` / `DefaultAzureCredential`) or SQL authentication, using the same normalized schema (`NcrItems`, `LookupItems`) plus an **Excel-to-SQL Migration** workflow that preserves all 523+ records, lookups, and offline SQLite caching.
- **Conflict Handling**: Before pushing dirty rows back to Excel or Cloud SQL, `SyncService` compares each row's stored `RowHash` against the current remote row. Clean changes push automatically; remote edits to the same row open a side-by-side field diff dialog (Keep Local / Take Remote / Merge).

---

## 3. Recommended WinUI 3 Layout

A **Fluent NavigationView shell** with a **Master-Detail split workspace** for the NCR register fits high-volume engineering issue tracking and multi-source connection management cleanly.

- **Window Shell (`MainWindow.xaml`)**:
  - Custom WinUI 3 TitleBar containing the app title, an **Active Connection Status Pill** (e.g., `SharePoint Excel - Synced 2m ago`, `OneDrive Local`, `Azure SQL`, or `Offline - 3 Pending`), a one-click **Sync Now** button, and the signed-in Entra ID user/initials badge.
  - Left `NavigationView` (collapsible pane) with four primary destinations:
    - **Dashboard** (`NCR Stats` & Close-Out Progress)
    - **NCR Register** (`SCADA` A–M issue tracker)
    - **Connections & Sync** (Excel/SharePoint/SQL profile management, sync outbox, migration)
    - **Settings** (Footer: cell choice lists, wizard templates, signatory presets, user initials, theme)

- **Page 1: Dashboard (`Views/DashboardPage.xaml`)**:
  - **Top KPI Cards**: Total Items, Overall Close-Out %, Open (`Not Ready` with `NC` / `CR` / `Note` split), `Ready to Witness`, `TBC @ SAT`, and Open High-Priority count.
  - **Interactive Close-Out Matrix** (matching and correcting `NCR Stats`): Rows for `Total`, `SGA`, `CRC`, `GHD/WTA`, `JHG`, `Other` (`To be Actioned By`); columns for `Not Ready` (plus `NC`/`CR`/`Note`), `Ready`, `Witnessed`, `Witnessed / Doc Only`, `Doc Only`, `TBC @ SAT`, `N/A`, and `% Closed`. Clicking any count navigates to **NCR Register** pre-filtered to that exact slice.
  - **Charts (`LiveCharts2`)**:
    - Cumulative Raised vs. Completed burn-down chart (using `Date` and `Completed Date`).
    - Open Items by `To be Actioned By` stacked by `Type` (`NC`, `CR`, `Note`, `SAT`).
    - Top 10 Open Items by Plant `Section` (`Filtration`, `Backwash`, `WTP Main Plant`, `DAF`, etc.).
    - Witnessed Status distribution donut chart.

- **Page 2: NCR Register (`Views/RegisterPage.xaml`) — Resizable Master-Detail Split**:
  - **Top Search & Filter Bar**:
    - Instant FTS5 search box across `Item No.`, `Section`, `NC / CR Details`, `Changes Made`, and `Signed`.
    - Multi-facet filter controls: Quick Filter Chips (`All`, `Open / Not Ready`, `Ready to Witness`, `My Action Items`, `High Priority`), plus dropdown filters for `Category`, `Type`, `Responsible`, `To be Actioned By`, `Priority`, `Section`, and `Witnessed Status`.
    - Command buttons: `+ New NCR` (auto-generates next `SFAT-NCR-xxx` and defaults `Date` to today), `Clear Filters`, and `Export View`.
  - **Left/Center Pane — High-Density DataGrid**:
    - Sortable, resizable columns (`Item No.`, `Date`, `Type`, `Priority` color badge, `Section`, truncated `Details`, `Action By`, `Witnessed Status` pill, `Completed Date`, and sync state dot).
  - **Right Pane — Collapsible Issue Inspector & Editor**:
    - Constrained `ComboBox` controls for `Category`, `Type`, `Responsible`, `Priority`, `To be Actioned By`, and `Witnessed Status` (strictly bound to `DropDown` / Settings lists).
    - `AutoSuggestBox` for `Section` (populated from existing plant sections + Settings catalog).
    - `CalendarDatePicker` for `Date` and `Completed Date` (prompts or auto-fills `Completed Date` when transitioning to `Witnessed` / `Witnessed / Doc Only`).
    - **`NC / CR Details` Editor + Quick Template Strip**: One-click wizard buttons above the textbox that insert structured prompt text (e.g., *PEFD/FS Discrepancy*, *SCADA Screen Defect*, *Variation / Clarification Request*).
    - **`Changes Made` Editor + Quick Append Strip**: One-click wizard buttons that append date- and initial-stamped templates (e.g., `{Date} {Initials}: PLC/SCADA modifications completed — [summary]. Ready to demonstrate.`, *Witnessed in Meeting*, *Screenshots Uploaded*, *Deferred to SAT*, *No Change Needed*).
    - **`Signed` Initials Picker**: Toggleable pill buttons for project signatories (`JH`, `MM`, `AM`, `KM`, `OM`, `IR`, `PS`, `TD`, etc.) plus one-click group presets (e.g., *SFAT Witness Group*, *+ Add My Initials*), serialized cleanly to newline-separated text.
    - Sticky `Save to Cache` / `Save & Sync` / `Revert` action bar.

- **Page 3: Connections & Sync (`Views/ConnectionsPage.xaml`)**:
  - **Connection Profiles List** (supports saving multiple profiles for switching between projects/environments):
    - *SharePoint Excel (Microsoft Graph)*: Entra ID Tenant/Client ID, interactive sign-in via WAM, SharePoint Site/Document Library/Workbook browser, worksheet (`SCADA`), column bounds (`A:M`), lookup sheet (`DropDown`).
    - *Local / OneDrive Excel (ClosedXML)*: File picker, optional auto-watch for external OneDrive updates, `Test Read` button showing detected row count and lookup counts.
    - *Local / Cloud SQL Database*: Connection builder (Server, Database, Entra ID / Windows / SQL Auth), `Test Connection`, `Initialize Schema`, and **Migrate Current Cache to Cloud SQL** action (copies all `NcrItems` and `LookupItems` while keeping local SQLite as the offline cache).
  - **Offline Cache & Sync Queue Panel**: Local SQLite database path and size, last sync time, list of pending local edits (Added / Modified) with `Push All`, `Pull Latest`, and `Discard` controls.

- **Page 4: Settings (`Views/SettingsPage.xaml`)**:
  - **Cell Choice Lists (Lookup Management)**: Inspect lists imported from `DropDown` (`Category`, `Type`, `Responsible`, `Priority`, `To be Actioned By`, `Witnessed Status`), manage `Section` options and `Signatory` initials/presets, and toggle whether local additions are allowed or written back to the remote source.
  - **Wizard Template Manager**: Create, edit, reorder, and delete quick-template buttons for `NC / CR Details` and `Changes Made`, supporting dynamic tokens (`{Date}`, `{Initials}`, `{Section}`, `{ItemNo}`), `Insert` vs. `Append` behavior, and optional companion field actions (e.g., auto-setting `Witnessed Status` to `Ready` or `Witnessed`).
  - **User & App Preferences**: Entra ID account info, User Initials (e.g., `KM`), date format (`dd/MM/yyyy`), default startup page, and Light/Dark/System theme.

---

## 4. Proposed Solution Structure

- `Pims.sln`
- `src/Pims.Core/` — Models (`NcrItem`, `LookupOption`, `WizardTemplate`, `ConnectionProfile`, `SyncConflict`, `NcrDashboardStats`), interfaces (`IRemoteDataProvider`, `ILocalCacheRepository`, `ISyncService`, `IAuthService`), `SignedInitialsParser`, `ItemNumberGenerator`, `TemplateExpander`, `NcrStatsCalculator`.
- `src/Pims.Data/` —
  - `Cache/NcrCacheDbContext.cs` (EF Core + SQLite + FTS5 search helper + Outbox)
  - `Providers/ClosedXmlExcelProvider.cs` (OneDrive-synced `.xlsx` A–M & `DropDown` reader/writer)
  - `Providers/GraphExcelProvider.cs` (MSAL.NET WAM Entra ID auth + Microsoft Graph Workbook API)
  - `Providers/SqlServerProvider.cs` (EF Core SQL Server / Azure SQL provider + migration service)
  - `Sync/SyncService.cs` (pull, push, row-hash conflict detection, resolution)
- `src/Pims.App/` — WinUI 3 app (`App.xaml.cs` with DI container, `MainWindow.xaml`, `Views/`, `ViewModels/`, `Controls/`, `Converters/`, `Styles/`).
- `tests/Pims.Tests/` — xUnit tests covering `SCADA` A–M parsing (including `Table243` `1,048,576`-row guard and `_x000D_` normalization), `DropDown` extraction, `NCR Stats` calculations, wizard token expansion, SQLite FTS5 queries, and sync conflict logic.

---

## 5. Phased Implementation Roadmap & Tasks

1. **Phase 1 — Solution Scaffold & Core Domain**: Create the 4-project WinUI 3 solution, domain models matching `SCADA` A–M, `Signed` normalizer, `ItemNo` generator, `NcrStatsCalculator`, and `TemplateExpander` with unit tests.
2. **Phase 2 — Local SQLite Offline Cache & ClosedXML Excel Provider**: Implement EF Core SQLite cache with FTS5 search, outbox tracking, and `ClosedXmlExcelProvider` (verified against `Software FAT NCR Items.xlsx` without mutating columns `N+`).
3. **Phase 3 — WinUI 3 Shell, NCR Register & Wizard Buttons**: Build `MainWindow` NavigationView shell, resizable Master-Detail `RegisterPage`, constrained dropdown editors, `Signed` chip selector, and inline quick-template wizard buttons.
4. **Phase 4 — Statistical Dashboard (`NCR Stats`)**: Build `DashboardPage` with KPI cards, interactive close-out matrix (click-to-filter into Register), and `LiveCharts2` burn-down/status/section charts.
5. **Phase 5 — Connections, Settings & Entra ID Graph Provider**: Build `ConnectionsPage` and `SettingsPage` (lookup list management, wizard template editor, connection profiles), implement `GraphExcelProvider` with MSAL.NET Entra ID authentication and conflict-resolution UI.
6. **Phase 6 — Cloud SQL Provider & Migration Tool**: Implement `SqlServerProvider` (local SQL Server / Azure SQL with Entra ID auth) and the one-click Excel-to-Cloud-SQL migration utility while preserving the SQLite offline cache.

### Implementation Checklist

- [x] Scaffold `Pims` solution (`Core`, `Data`, `App` WinUI 3, `Tests`) with DI, MVVM toolkit, and `SCADA` A–M domain models
- [x] Implement SQLite offline cache (EF Core + FTS5 full-text search + pending sync outbox) and row-hash conflict tracking
- [x] Implement `ClosedXmlExcelProvider` for `SCADA` A–M and `DropDown` sheet with `Table243` row-bound safety and `Signed` normalization
- [x] Build WinUI 3 `MainWindow` shell and Master-Detail NCR Register page with search/filter, constrained dropdowns, `Signed` chips, and quick-template wizard buttons
- [x] Build statistical Dashboard page replicating and expanding `NCR Stats` with KPI cards, clickable breakdown matrix, and `LiveCharts2` charts
- [x] Build Connections & Sync and Settings pages (connection profiles, lookup list overrides, signatory presets, wizard template manager, conflict diff dialog)
- [x] Implement `GraphExcelProvider` (Entra ID + MSAL.NET WAM + Microsoft Graph Workbook API) and `SqlServerProvider` (local/Azure SQL + Excel-to-SQL migration)
- [x] Add xUnit tests for Excel parsing edge cases, NCR stats accuracy, wizard template expansion, FTS5 search, and sync conflict resolution
