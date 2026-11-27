# PIMS — Project Issue Management System

A WinUI 3 desktop front-end for managing the **CWSS1 Software FAT Non-Conformance Register** (`SCADA` worksheet, columns `A`–`M`), with offline-first local SQLite caching, pluggable Excel/SharePoint/SQL backends, quick-template entry wizards, and a live close-out statistics dashboard.

> **Plans**: See [`PLAN-stage1.md`](PLAN-stage1.md) (Stage 1 foundation), [`PLAN-stage2.md`](PLAN-stage2.md) (SharePoint via Desktop Excel), and [`PLAN-stage3.md`](PLAN-stage3.md) (About page & SQLite schema map).

## Key Features

- **Fast Search & Multi-Facet Filtering**: Local SQLite cache with FTS5 full-text search across item numbers, plant sections, issue details, change logs, and sign-off initials, plus 3-state clickable header sorting.
- **Constrained Cell Entry**: Dropdown fields (`Category`, `Type`, `Responsible`, `Priority`, `To be Actioned By`, `Witnessed Status`) bound to the workbook's `DropDown` worksheet, with optional overrides and signatory presets managed in Settings.
- **Quick-Template Wizard Buttons**: One-click pre-filled prompt templates for `NC / CR Details` and date/initial-stamped `Changes Made` logs, plus clickable signatory initial pills for `Signed`.
- **Statistical Close-Out Dashboard**: Live KPI cards, interactive close-out breakdown matrix by action owner and witnessed status (click any cell to filter the register), and progress charts (burn-down, open items by owner/type, and top plant sections).
- **Pluggable Data Sources & Offline Sync**:
  - **Local / OneDrive Excel** (`ClosedXML`) — local `.xlsx` read/write without requiring Excel to be open.
  - **SharePoint via Desktop Excel** (`DesktopExcelComProvider`) — zero Entra ID App Registration / Client ID required. Attaches automatically if Desktop Excel already has your SharePoint workbook open, or launches a dedicated minimized background Excel session using your saved SharePoint link and Microsoft 365 login while preserving SharePoint AutoSave co-authoring.
  - **Local / Cloud SQL** (`EF Core SQL Server` / Azure SQL) — migration target while retaining the local SQLite offline cache.

## Solution Structure

```text
Pims.sln
├── src/
│   ├── Pims.Core/        # Domain models (SCADA A–M), interfaces, stats, sorter & template engines
│   ├── Pims.Data/        # SQLite FTS5 cache, ClosedXML, Desktop Excel COM bridge, SQL Server & sync service
│   └── Pims.App/         # WinUI 3 MVVM desktop application
└── tests/
    └── Pims.Tests/       # xUnit tests for Excel parsing, SharePoint matching, stats, templates, FTS5 & sync
```

## Tech Stack

- **UI**: WinUI 3 (Windows App SDK), .NET 10 (`net10.0-windows10.0.19041.0`), `CommunityToolkit.Mvvm`, `CommunityToolkit.WinUI.UI.Controls.DataGrid`, `LiveChartsCore.SkiaSharpView.WinUI`
- **Data & Sync**: Entity Framework Core (SQLite + FTS5, SQL Server), `ClosedXML`, Windows Desktop Excel COM Automation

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

- Stage 1: [`PLAN-stage1.md`](PLAN-stage1.md)
- Stage 2 (SharePoint via Desktop Excel): [`PLAN-stage2.md`](PLAN-stage2.md)
- Stage 3 (About page & SQLite schema map): [`PLAN-stage3.md`](PLAN-stage3.md)
