# PIMS — Project Issue Management System

A WinUI 3 desktop front-end (currently **v1.0.8**) for managing the **CWSS1 Software FAT Non-Conformance Register** (`SCADA` worksheet, columns `A`–`M`), with offline-first local SQLite caching, pluggable Excel/SharePoint/SQL backends, quick-template entry wizards, a live close-out statistics dashboard with burn-down forecasting, and full Windows Light/Dark theme support.

> **Plans**: Stages 1–8 are documented in [`PLAN-stage1.md`](PLAN-stage1.md) through [`PLAN-stage8.md`](PLAN-stage8.md) — see the [Roadmap](#roadmap) below for the full stage-by-stage breakdown.

## Key Features

- **Fast Search, Multi-Select Filtering & Personal Working Sets**:
  - Local SQLite cache with **FTS5 full-text search** across item numbers, plant sections, issue details, change logs, and sign-off initials, plus 3-state clickable header sorting and filtered CSV export.
  - Excel-style **multi-select checkbox flyouts** (`FilterCheckBoxFlyout`) for all six register facets (`Category`, `Type`, `Priority`, `Section`, `Action By`, `Witnessed Status`) — OR within a facet, AND across facets.
  - **Comma-separated Item No. list filter**: paste or type item numbers (`100, 205, 310` — prefix optional) or full item IDs (`SFAT-NCR-100`) to isolate an exact list of items alongside FTS and facet filters.
  - **Local Stars**: star/unstar items in the register or editor (`StarredNcrItems`, local-only and never synced or marked dirty) and filter with the **Starred** quick preset alongside `All`, `Open Only`, `Ready`, `High Open`, and `Unsynced`.
- **Constrained Cell Entry, Full-Page Editor & Quick-Template Wizards**:
  - Resizable bottom quick-edit pane plus a dedicated **Full-Page Issue Editor** (`Prev` / `Next` navigation).
  - Dropdown fields (`Category`, `Type`, `Responsible`, `Priority`, `To be Actioned By`, `Witnessed Status` including `Waiting`) bound to the workbook's `DropDown` worksheet (`B`–`F`), with optional overrides, Move Up / Move Down ordering, and signatory presets managed in Settings.
  - **Quick-Template Wizard Buttons**: one-click templates for `NC / CR Details` scaffolds and date/initial-stamped `Changes Made` logs (supporting `{Date}`, `{Initials}`, `{Section}`, `{ItemNo}`, `{Type}`, `{Category}`, companion auto-status transitions such as `Ready`, `Witnessed`, `Witnessed / Doc Only`, `Waiting`, and `TBC @ SAT`, plus optional auto-filled `Completed Date`), alongside clickable signatory initial pills and witness-group presets for `Signed`.
- **Statistical Close-Out Dashboard & Burn-Down Forecast**:
  - Live KPI cards, interactive close-out breakdown matrix by action owner and witnessed status (click any count or chart bar to filter the NCR Register), and progress charts (burn-down, witnessed status distribution including `Waiting`, open items by owner/type, and top 10 open plant sections).
  - **Indicative Burn-Down ETA Forecast**: 30-day lookback on `Completed Date` projecting an estimated backlog clear date and dashed forecast series on the burn-down chart, controlled by a persisted **Show forecast** toggle.
- **Pluggable Data Sources, Offline Sync & Cache Diff**:
  - **Local / OneDrive Excel** (`ClosedXML`) — local `.xlsx` read/write (`SCADA` `A`–`M` and `DropDown` `B`–`F`) without requiring Excel to be open.
  - **SharePoint via Desktop Excel** (`DesktopExcelComProvider`) — zero Entra ID App Registration / Client ID required. Attaches automatically if Desktop Excel already has your SharePoint workbook open, or launches a dedicated minimized Excel session on Connect using your saved SharePoint link and Microsoft 365 login while preserving SharePoint AutoSave co-authoring (Excel is left running on app exit; manual close is available in Connections).
  - **Local / Cloud SQL** (`EF Core SQL Server` / Azure SQL) — migration target while retaining the local SQLite offline cache.
  - **Cache & Diff View** — compares local SQLite cache against the active remote when connected (never auto-launches Excel) with field-level diff inspection, conflict detection, and per-item or bulk Push / Pull / Discard actions.
- **System Themes, Operator Setup & Built-in Documentation**:
  - **WinUI System Theme Alignment**: standard Windows desktop chrome with consistent **Default (System) / Light / Dark** theming across every page, card, button, and priority/status/diff converter.
  - **Operator Welcome Setup & Local Preferences**: first-run dialog for operator name and initials stored in `%LocalAppData%\Pims\appsettings.json` (alongside theme, burn-down forecast toggle, window placement, and Settings reset) with single-instance enforcement.
  - **About Page & Schema Reference**: product version/metadata, offline sync summary, local cache stats + Open Folder, fixed-position Excel workbook contract (`SCADA` `A`–`M` & `DropDown` `B`–`F`), and curated SQLite schema map (`NcrItems`, `NcrItemsFts`, `StarredNcrItems`, `PendingSyncChanges`, `LookupOptions`, `SignatoryPresets`, `WizardTemplates`, `ConnectionProfiles`).

## Solution Structure

```text
Pims.sln
├── src/
│   ├── Pims.Core/        # Domain models (SCADA A–M, stars, forecast), interfaces, stats, diff, sorter, item-list matcher & template engines
│   ├── Pims.Data/        # SQLite FTS5 cache & stars, ClosedXML, Desktop Excel COM bridge, SQL Server & sync service
│   └── Pims.App/         # WinUI 3 MVVM app (Dashboard, Register, Cache & Diff, Connections, About, Settings, themes & local settings)
└── tests/
    └── Pims.Tests/       # xUnit tests for Excel parsing, SharePoint matching, stats/forecast, templates, cache diff, item-list matching, stars, FTS5 & sync
```

## Tech Stack

- **UI**: WinUI 3 (Windows App SDK), .NET 10 (`net10.0-windows10.0.19041.0`), `CommunityToolkit.Mvvm`, `CommunityToolkit.WinUI.UI.Controls.DataGrid`, `LiveChartsCore.SkiaSharpView.WinUI`
- **Data & Sync**: Entity Framework Core (SQLite + FTS5, SQL Server), `ClosedXML`, Windows Desktop Excel COM Automation
- **Local Storage**: `%LocalAppData%\Pims\pims_cache.db` (SQLite offline cache, FTS5 index, pending outbox, local stars) and `%LocalAppData%\Pims\appsettings.json` (operator identity/setup, theme, forecast toggle, window placement)

## Domain Glossary

| Acronym | Meaning |
| --- | --- |
| **PIMS** | Project issue management system |
| **NC** | Non-conformance |
| **CR** | Change request |
| **SFAT** | SCADA factory acceptance testing |
| **SAT** | Site acceptance testing |
| **SGA** | ******* (PLC/SCADA developers) |
| **CRC** | ******* Regional Council (end customer) |
| **GHD/WTA** | Design engineering company |
| **JHG** | Civil construction company |
| **FS** | Functional specification |
| **PEFD** | Plain English functional description |
| **DAF / DAFF** | Dissolved air filtration / dissolved air flotation filtration |
| **TBC** | To be confirmed |

## Roadmap

- **Stage 1** — Foundation, offline SQLite cache, NCR Register, Dashboard & pluggable providers: [`PLAN-stage1.md`](PLAN-stage1.md)
- **Stage 2** — SharePoint via Desktop Excel COM bridge (replacing Entra App Registration): [`PLAN-stage2.md`](PLAN-stage2.md)
- **Stage 3** — About page & local SQLite schema map: [`PLAN-stage3.md`](PLAN-stage3.md)
- **Stage 4** — Multi-select Register facet filters (unified to Excel-style checkbox flyouts, v1.0.2): [`PLAN-stage4.md`](PLAN-stage4.md)
- **Stage 5** — Dashboard Close-Out Burn-Down indicative ETA forecast (v1.0.4): [`PLAN-stage5.md`](PLAN-stage5.md)
- **Stage 6** — Revised wizard templates, `Waiting` open status, operator welcome setup & Settings reordering (v1.0.5): [`PLAN-stage6.md`](PLAN-stage6.md)
- **Stage 7** — WinUI system chrome & Light / Dark / Default theme alignment (v1.0.7): [`PLAN-stage7.md`](PLAN-stage7.md)
- **Stage 8** — Local-only Stars & comma-separated Item No. list filter (v1.0.8): [`PLAN-stage8.md`](PLAN-stage8.md)
