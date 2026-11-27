# PIMS — WinUI 3 Application Plan (Stage 3)

## Purpose

Stage 3 adds an **About** page so operators and reviewers can:

1. Read a **brief description** of what PIMS is and how the offline-first / Excel sync model works.
2. Inspect a clear **SQLite database schema map** of the local cache (`%LocalAppData%\Pims\pims_cache.db`) — tables, keys, relationships, and the FTS5 search index.

This stage is documentation-and-UI focused: no new remote providers. It documents the cache that Stages 1–2 already use.

---

## Scope

| In scope | Out of scope |
| --- | --- |
| About page (description + schema map) | New sync / Excel providers |
| Navigation entry (footer, near Settings) | Editing the live DB from About |
| Optional: app version, cache path, open folder | Full ERD designer / DB browser |
| README / plan cross-links | Migrating schema (no table changes required) |

---

## 1. About Page — Product Description

### Content (short, operator-facing)

Keep to one screenful of prose above the schema section:

- **What it is**: WinUI 3 front-end for the CWSS1 Software FAT NCR Register (`SCADA` A–M).
- **Offline-first**: Local SQLite is the working store; Excel / SharePoint / SQL are remotes you Connect to explicitly.
- **Connect vs edit**: Register and Settings edits save to SQLite first; Connect / Sync / Cache & Diff push and pull against the active profile.
- **SharePoint via Desktop Excel**: Zero Entra Client ID; attach if the workbook is already open, otherwise launch on Connect; Excel is left running on app exit.
- **Cache & Diff**: Live compare only when already connected (does not auto-launch Excel).

### Optional metadata strip

- App name / version (from assembly `InformationalVersion` or package version)
- .NET / Windows App SDK note (one line)
- Local cache path (read-only `TextBlock` + **Open folder** button)
- Cached item count / pending count (from existing `AppStateService`)

### Tone

Plain language; reuse glossary terms from the README (NC, CR, SFAT, etc.) without dumping the full glossary on this page.

---

## 2. SQLite Schema Map

### Source of truth

Schema is defined by:

- EF Core model in `NcrCacheDbContext` / Core models
- FTS5 virtual table + triggers in `EnsureFts5SchemaAsync`
- ConnectionProfiles upgrade path in `EnsureConnectionProfileSchemaAsync`

About should **describe** this schema (static curated map), not scrape SQLite at runtime (avoids drift only if we forget to update the page — call out in checklist to update About when `NcrCacheDbContext` changes).

### Logical entity map

```mermaid
erDiagram
    NcrItems ||--o| PendingSyncChanges : "ItemNo (logical)"
    NcrItems ||--o| NcrItemsFts : "content_rowid = Id"
    LookupOptions }o--|| NcrItems : "constrains dropdown fields"
    SignatoryPresets }o--|| NcrItems : "fills Signed presets"
    WizardTemplates }o--|| NcrItems : "fills Details / ChangesMade"
    ConnectionProfiles }o--|| NcrItems : "active remote for sync"
    UserPreferences ||--|| UserPreferences : "singleton Id=1"

    NcrItems {
        int Id PK
        string ItemNo UK
        string Category
        string Type
        string WitnessedStatus
        string Details
        string ChangesMade
        string Signed
        string RemoteRowHash
        bool IsDirty
        bool IsNew
    }

    NcrItemsFts {
        int rowid FK
        string ItemNo
        string Section
        string Details
        string ChangesMade
        string Signed
    }

    PendingSyncChanges {
        int Id PK
        string ItemNo UK
        int ChangeType
        datetime ChangedUtc
        string Summary
    }

    LookupOptions {
        int Id PK
        int Field
        string Value
        int DisplayOrder
        bool IsEnabled
    }

    SignatoryPresets {
        int Id PK
        string Name UK
        string Initials
        int DisplayOrder
    }

    WizardTemplates {
        int Id PK
        string Name
        int TargetField
        int InsertMode
        string TemplateText
    }

    ConnectionProfiles {
        int Id PK
        string Name
        int ProviderType
        bool IsActive
        string SharePointLinkUrl
        string LocalFilePath
        datetime LastSyncedUtc
    }

    UserPreferences {
        int Id PK
        string UserInitials
        string Theme
        string StartupPage
    }
```

### Table catalogue (UI sections)

Present as expandable cards or a two-column list: **table name** → purpose → key columns.

| Table | Purpose |
| --- | --- |
| **NcrItems** | Cached SCADA A–M rows + sync metadata (`RemoteRowHash`, `IsDirty`, `IsNew`, `ExcelRowNumber`, timestamps) |
| **NcrItemsFts** | FTS5 virtual table (`content='NcrItems'`) for full-text search; kept in sync via `NcrItems_ai` / `_ad` / `_au` triggers |
| **PendingSyncChanges** | Outbox summary of dirty/new items awaiting push (`ItemNo`, `ChangeType`, `Summary`) |
| **LookupOptions** | Dropdown / section / signatory choice lists (`Field` + `Value` unique); remote + local overrides |
| **SignatoryPresets** | Named witness-group initial sets for Col M |
| **WizardTemplates** | Quick-template chips for Details / Changes Made |
| **ConnectionProfiles** | Local Excel / SharePoint-via-Excel / SQL profiles (`IsActive`, paths, SharePoint URLs, last sync) |
| **UserPreferences** | Singleton prefs (initials, theme, startup page, date format, wizard behaviour) |

### Relationship notes (callouts on the page)

- Most links are **logical**, not SQL foreign keys: e.g. `PendingSyncChanges.ItemNo` ↔ `NcrItems.ItemNo`; FTS `rowid` ↔ `NcrItems.Id`.
- `LookupOptions`, presets, and templates constrain or assist editing; they do not cascade-delete NCR rows.
- Exactly one `ConnectionProfiles` row should be `IsActive` for Connect / Sync / Cache compare.
- Dates on `NcrItems` are stored as `yyyy-MM-dd` strings via EF value converters.

### Optional “live stats” under the map

- `SELECT COUNT(*)` equivalents already exposed via cache APIs: NCR count, pending count, lookup count, profile count.
- DB file size (`FileInfo` on `App.LocalCacheDbPath`).

Do **not** expose raw SQL execution on this page.

---

## 3. UI / Navigation Design

```mermaid
flowchart TB
    Nav[NavigationView]
    About[AboutPage]
    Desc[App description + version + cache path]
    Map[Schema map Mermaid-like diagram or cards]
    Tables[Per-table expandable details]

    Nav -->|Footer: About| About
    About --> Desc
    About --> Map
    About --> Tables
```

### Placement

- Add **About** to `NavigationView.FooterMenuItems` (below or above Settings), glyph e.g. `E946` (Info) or `E9CE` (Help).
- Tag: `"About"` → `typeof(AboutPage)`.
- Optional: include `"About"` in Settings startup-page combo later; not required for Stage 3 MVP.

### Layout

1. **Header**: “About PIMS” + version.
2. **Description** card (1–2 short paragraphs + bullet list of Connect / offline rules).
3. **Local cache** strip: path, Open folder, rough size / counts.
4. **Schema map** card:
   - Prefer an embedded diagram (Mermaid rendered to SVG at build time, or a static PNG/SVG checked into `Assets/`, or a simple WinUI canvas/ItemsControl graph).
   - Fallback MVP: vertical stack of table cards with key columns listed — always ship this even if the visual diagram slips.
5. **ScrollViewer** wrapping the page; keep description above the fold on typical laptop heights.

### MVVM

| Piece | Responsibility |
| --- | --- |
| `AboutViewModel` | Version string, cache path, counts, open-folder command, curated `SchemaTableInfo` list |
| `AboutPage.xaml` | Bindings + schema presentation |
| `App.xaml.cs` / DI | `AddTransient<AboutViewModel>()` |
| `MainWindow` | Route `About` tag |

No changes to `SyncService` / Excel COM required.

---

## 4. Implementation Checklist

1. [x] Add `AboutViewModel` + `AboutPage` (XAML + code-behind).
2. [x] Register DI + nav footer item + `NavigateFrame` case.
3. [x] Write product description copy (aligned with current Connect / leave-Excel-on-exit behaviour).
4. [x] Curate schema table DTOs from `NcrCacheDbContext` (columns, indexes, purpose).
5. [x] Ship expandable table catalogue UI (MVP).
6. [ ] Add visual schema map (diagram asset or generated figure) — deferred; ASCII relationship strip shipped.
7. [x] Show version + cache path + Open folder.
8. [x] Update `README.md` roadmap link to Stage 3.
9. [ ] Manual check: About opens offline; Open folder reveals `pims_cache.db`; schema lists match EF model.

---

## 5. Acceptance Criteria

- User can open **About** from the nav footer without an Excel connection.
- Page shows a short, accurate product description (offline cache, Connect, SharePoint-via-Excel).
- Page shows the SQLite schema map covering all EF tables plus **NcrItemsFts** and trigger relationship.
- Cache path is visible; Open folder works on Windows.
- No schema mutation or sync side effects when visiting About.

---

## 6. Follow-ups (later stages)

- Deep-link from Cache & Diff empty state → About “how sync works”.
- Export schema as Markdown from About.
- Auto-generate column lists from EF model metadata to reduce doc drift.
- Startup page option: About (low priority).
