# PIMS — Project Issue Management System

A WinUI 3 desktop front-end for managing the **CWSS1 Software FAT Non-Conformance Register** (`SCADA` worksheet, columns `A`–`M`), with offline-first local SQLite caching, pluggable Excel/SharePoint/SQL backends, quick-template entry wizards, and a live close-out statistics dashboard.

> **Status**: Planning complete — see [`PLAN-stage1.md`](PLAN-stage1.md) for the detailed Stage 1 architecture, UI layout, and phased roadmap.

## Key Features

- **Fast Search & Multi-Facet Filtering**: Local SQLite cache with FTS5 full-text search across item numbers, plant sections, issue details, change logs, and sign-off initials.
- **Constrained Cell Entry**: Dropdown fields (`Category`, `Type`, `Responsible`, `Priority`, `To be Actioned By`, `Witnessed Status`) bound to the workbook's `DropDown` worksheet, with optional overrides and signatory presets managed in Settings.
- **Quick-Template Wizard Buttons**: One-click pre-filled prompt templates for `NC / CR Details` and date/initial-stamped `Changes Made` logs, plus clickable signatory initial pills for `Signed`.
- **Statistical Close-Out Dashboard**: Live KPI cards, interactive close-out breakdown matrix by action owner and witnessed status (click any cell to filter the register), and progress charts (burn-down, open items by owner/type, and top plant sections).
- **Pluggable Data Sources & Offline Sync**:
  - **OneDrive-Synced Excel** (`ClosedXML`) — local `.xlsx` read/write without requiring an Entra ID App Registration upfront.
  - **SharePoint Excel** (`Microsoft Graph` + `MSAL.NET` / Entra ID) — direct co-authoring against the SharePoint-hosted workbook.
  - **Local / Cloud SQL** (`EF Core SQL Server` / Azure SQL) — migration target while retaining the local SQLite offline cache.

## Planned Solution Structure

```text
Pims.sln
├── src/
│   ├── Pims.Core/        # Domain models (SCADA A–M), interfaces, stats & template engines
│   ├── Pims.Data/        # SQLite FTS5 cache, ClosedXML, Graph Excel, Cloud SQL & sync service
│   └── Pims.App/         # WinUI 3 MVVM desktop application
└── tests/
    └── Pims.Tests/       # xUnit tests for Excel parsing, stats, templates, FTS5 & sync
```

## Tech Stack

- **UI**: WinUI 3 (Windows App SDK), .NET 10 (`net10.0-windows10.0.19041.0`), `CommunityToolkit.Mvvm`, `CommunityToolkit.WinUI.UI.Controls.DataGrid`, `LiveChartsCore.SkiaSharpView.WinUI`
- **Data & Sync**: Entity Framework Core (SQLite + FTS5, SQL Server), `ClosedXML`
- **Identity & Cloud**: `Microsoft.Identity.Client` (MSAL.NET with Windows Account Manager), `Microsoft.Graph`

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

See [`PLAN-stage1.md`](PLAN-stage1.md) for the full 6-phase implementation plan and checklist.
