# PIMS — WinUI 3 Application Plan (Stage 8)

## Purpose

Stage 8 adds two Register workflows for focusing on a **personal working set** of NCRs:

1. **Item No list search** — paste/type a comma-separated list of numbers and show only matching rows.
2. **Stars** — mark items of interest in local metadata, then filter to starred only.

Implement **(2) Stars first**, then **(1) Item No list search**. Version bump to **1.0.8**.

---

## Goals

1. Operators can jump straight to a known set of Item Nos without fighting FTS AND-token search.
2. Operators can star items while browsing and later filter to that set (Gmail-style).
3. Stars stay **local-only** (never Excel A–M, never dirty/sync).

---

## Scope

| In scope | Out of scope |
| --- | --- |
| Separate Item No list box (comma-separated) on Register | Changing FTS top-search AND behaviour |
| Match Item No by trailing number **or** full Item No text | Prefix required in the typed list |
| Local star table keyed by `ItemNo` + Starred quick filter | Syncing stars to Excel / SharePoint / SQL |
| Quick preset / clear for starred | Per-user cloud sync of stars |
| Clear stars button next to the Starred preset | Placing Clear stars with New NCR / Export |
| Version **1.0.8** | Dashboard drill-down into starred / item-list |

---

## 1. Decisions locked

| Topic | Decision |
| --- | --- |
| List search UI | **Separate** control from the existing FTS `AutoSuggestBox` (not smart-detect inside free-text search) |
| List separator | **Comma** (trim whitespace; empty tokens ignored). Optional: also accept newline when pasted |
| Typed values | Numbers only needed, e.g. `100, 205, 310`. Full values like `SFAT-NCR-100` also accepted |
| Match rule | Item No matches if its **trailing digit run** equals a typed number, **or** the Item No equals a typed token (case-insensitive). Prefix from Settings is **not** required |
| List + FTS | Both can be active; criteria **AND** together with existing facets |
| Empty list box | No Item No list filter |
| Stars storage | SQLite local table / entity keyed by `ItemNo` (not a column on `NcrItems` that participates in sync) |
| Stars vs dirty | Toggling a star does **not** set `IsDirty` / `IsNew` and is never pushed/pulled |
| Star survival | Persist across app restarts; survive cache refresh that keeps the same Item Nos. Drop/orphan stars for Item Nos removed from cache is acceptable (or clean on refresh) |
| Implementation order | **Stars → List search → version bump** |

---

## 2. Feature A — Item No list search (implement first)

### UI (`RegisterPage.xaml`)

- Add a compact text field near the existing search box, e.g. placeholder:
  - `Item Nos: 100, 205, 310`
- Keep the current FTS search box unchanged (Details / Section / Signed / etc.).
- Clear Filters clears the Item No list as well as FTS + facets.
- Session restore includes the Item No list text.

### Criteria (`NcrFilterCriteria`)

Add something like:

- `IReadOnlyList<string>? ItemNoList` **or** keep raw string `ItemNoListQuery` and normalize in the repository
- Include in `HasAnyFilter`

Normalization:

- Split on `,` (and optionally `\n` / `\r`)
- Trim; drop blanks
- Distinct (ordinal ignore case)

### Query (`SqliteCacheRepository.SearchAndFilterAsync`)

When the list is non-empty:

- Filter `NcrItems` where Item No matches **any** list token (OR within the list)
- Matching helpers (Core, unit-testable):
  - Token `"SFAT-NCR-100"` → exact Item No match (ignore case)
  - Token `"100"` → match Item Nos whose trailing digits equal `100` (reuse the same trailing-digit idea as `ItemNumberGenerator`)
- Do **not** route this through FTS5
- Apply **before or after** FTS/facets; result is AND with other criteria

### ViewModel

- `ItemNoListQuery` (or similar) observable property
- Debounce similarly to the FTS search box (or apply on Enter / lost focus — prefer same debounce pattern for consistency)
- Wire into `BuildCriteria` / `ApplyFiltersAsync` / session state / `ClearFiltersAsync` / `ApplyExternalFilter` (leave list empty for dashboard drill-downs unless needed)

### Tests

- `100` matches `SFAT-NCR-100`
- `100,205` returns both
- Full `SFAT-NCR-100` still matches
- Leading zeros: decide explicitly — prefer numeric equality on trailing digit run (`0100` ↔ `100` **or** string equality of digit run; pick one and test it — recommend **integer equality** of trailing digits)
- Empty / whitespace-only tokens ignored
- List filter AND FTS still works

---

## 3. Feature B — Stars (implement second)

### Storage

New local entity, e.g. `StarredNcrItem`:

| Column | Notes |
| --- | --- |
| `ItemNo` | Primary key (string) |
| `StarredUtc` | Optional audit timestamp |

Wire in `NcrCacheDbContext` + ensure-create/migrate path used for other cache tables.

Repository APIs (names indicative):

- `GetStarredItemNosAsync`
- `IsStarredAsync` / bulk load into a `HashSet`
- `SetStarredAsync(itemNo, starred)`
- `ClearAllStarsAsync` (wired later by the Clear stars button)

### Model / UI binding

- Expose star state on Register list rows without treating it as remote data:
  - Either a thin VM wrapper / attached dictionary, or a non-synced `IsStarred` projection filled after query
- DataGrid: star column (toggle button / glyph) at the left
- Detail header: optional star toggle for the selected item

### Filter

- Add `OnlyStarred` to `NcrFilterCriteria` (like `OnlyDirty`)
- Quick preset button **Starred** beside Open / Unsynced
- Clear all stars action — follow-up **Clear stars** button (see §8)

### Sync / cache refresh rules

- Pull/push/diff ignore stars entirely
- After remote replace of cache rows, stars remain by `ItemNo` key
- Creating a new Item No does not auto-star

### Tests

- Toggle star persists and reloads
- `OnlyStarred` returns only starred Item Nos
- Star toggle does not mark item dirty
- Star for unknown/deleted Item No does not break filter

---

## 4. Code touch points

| Area | Change |
| --- | --- |
| `NcrFilterCriteria` | `ItemNoList` / query + `OnlyStarred`; update `HasAnyFilter` |
| `SqliteCacheRepository` | Item No list matching; starred join/filter; star CRUD |
| `NcrCacheDbContext` | `StarredNcrItems` table |
| `RegisterPage.xaml` (+ code-behind) | Item No list box; star column; Starred preset; Clear stars button |
| `RegisterViewModel` | List query property; star commands; criteria/session/clear; `HasStarredItems` + `ClearAllStarsCommand` |
| `AppStateService` / `RegisterViewSessionState` | Persist list query + OnlyStarred |
| `ItemNumberGenerator` or small helper | Shared trailing-digit parse for list match |
| `Pims.App.csproj` | Version **1.0.8** |
| Tests under `Pims.*Tests` | List match + star persistence/filter |

---

## 5. Implementation order

1. Star entity + repository CRUD
2. Star column / toggle + `OnlyStarred` + Starred preset
3. Criteria + repository Item No list filter + unit tests
4. Register UI list box + ViewModel/session/clear wiring
5. Version bump **1.0.8** + smoke-test

---

## 6. Release notes (1.0.8)

- Register: comma-separated Item No list filter (numbers only; prefix optional).
- Register: local stars per Item No with a Starred quick filter (does not sync).
- Register: **Clear stars** next to the Starred preset, enabled only when any items are starred.

---

## 7. Implementation checklist

- [x] `StarredNcrItems` local table + repository APIs
- [x] Star toggle in grid (and selected-item affordance)
- [x] `OnlyStarred` + Starred quick preset
- [x] Confirm stars never dirty/sync
- [x] Item No list criteria + SQLite match (trailing number / full Item No)
- [x] Register Item No list UI + debounce + clear/session
- [x] Unit tests for list matching + stars
- [x] Version `1.0.8`
- [x] Clear stars button next to Starred + `ClearAllStarsAsync` repository test
- [ ] Smoke-test star → filter Starred, then list paste

---

## 8. Follow-up — Clear all stars button

Add a compact **Clear stars** button next to the Starred quick preset on the Register toolbar, wired to the existing `ClearAllStarsAsync` cache API, with a ViewModel command and a small repository test.

### Placement

Add a compact **Clear stars** button immediately after the **Starred** preset in [`RegisterPage.xaml`](src/Pims.App/Views/RegisterPage.xaml) Col 2, before the result summary. Keep Col 3 (`New NCR` / Export) unchanged.

Use `CompactButtonStyle` (same family as presets), tooltip `"Remove star from all starred items"`, and enable only when stars exist.

### Implementation

1. **ViewModel** — [`RegisterViewModel.cs`](src/Pims.App/ViewModels/RegisterViewModel.cs)
   - Add `[ObservableProperty] private bool _hasStarredItems`.
   - Add `ClearAllStarsCommand` that:
     - calls `_cache.ClearAllStarsAsync()`
     - clears `IsStarred` on all loaded `Items` and sets `SelectedIsStarred = false`
     - if `OnlyStarredFilter` is on, empties `Items`, clears selection, and updates `ResultSummary`
     - sets `HasStarredItems = false` and persists session state
   - Refresh `HasStarredItems` after `ApplyFiltersAsync` and after `ToggleStarAsync` via `_cache.GetStarredItemNosAsync()` (accurate even when starred rows are outside the current filter).

2. **UI** — [`RegisterPage.xaml`](src/Pims.App/Views/RegisterPage.xaml)
   - After the Starred preset button:

```xml
<Button
    Content="Clear stars"
    Style="{StaticResource CompactButtonStyle}"
    Command="{x:Bind ViewModel.ClearAllStarsCommand}"
    IsEnabled="{x:Bind ViewModel.HasStarredItems, Mode=OneWay}"
    ToolTipService.ToolTip="Remove star from all starred items" />
```

3. **Test** — [`SqliteAndSyncTests.cs`](tests/Pims.Tests/SqliteAndSyncTests.cs)
   - Add a focused fact: star two items → `ClearAllStarsAsync` → `OnlyStarred` search is empty and `GetStarredItemNosAsync` is empty.

No new data-layer API — [`ILocalCacheRepository.ClearAllStarsAsync`](src/Pims.Core/Interfaces/ILocalCacheRepository.cs) / [`SqliteCacheRepository`](src/Pims.Data/Cache/SqliteCacheRepository.cs) already exist.

```mermaid
flowchart LR
  ClearBtn[Clear stars button] --> VM[ClearAllStarsCommand]
  VM --> Repo[ClearAllStarsAsync]
  Repo --> Table[StarredNcrItems]
  VM --> UI[Clear IsStarred / empty Starred view]
```

### Follow-up checklist

- [x] `HasStarredItems` + `ClearAllStarsCommand` and refresh hooks in `RegisterViewModel`
- [x] Clear stars button after Starred preset in `RegisterPage.xaml`
- [x] `SqliteCacheRepository` test for `ClearAllStarsAsync`
