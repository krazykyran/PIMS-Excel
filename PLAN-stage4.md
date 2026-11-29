# PIMS — WinUI 3 Application Plan (Stage 4)

## Purpose

Stage 4 upgrades the **NCR Register** filter bar so each of the six facet dropdowns can select **multiple values**, similar to Excel column filters.

Because the preferred WinUI chrome is unclear, this stage ships **six distinct multi-select UI prototypes** (one style per filter) so operators can compare them side by side. A follow-up pass will unify all six to the chosen style.

Editor ComboBoxes remain single-select. Dashboard drill-downs that set one value continue to work as a one-item selection.

---

## Scope

| In scope | Out of scope |
| --- | --- |
| Multi-value `NcrFilterCriteria` + SQLite `IN`-style matching | Unifying all six filters to one style (post-evaluation) |
| Six prototype multi-select controls on the Register filter bar | Multi-select on editor field ComboBoxes |
| ViewModel selected-collections, summaries, select-all/clear | DataGrid column-header filters |
| Dashboard / session callers updated for list criteria | New remote providers or schema migrations |
| Version bump to **1.0.2** for the prototype build | Changing Open / Dirty toggle behaviour |

---

## 1. Shared Backend

### `NcrFilterCriteria`

Update in `src/Pims.Core/Models/NcrDashboardStats.cs`:

- Replace single `string?` facet fields with lists:
  - `Category`, `Type`, `Priority`, `Section`, `ToBeActionedBy`, `WitnessedStatus`
  - Type: `IReadOnlyList<string>` (null or empty = no filter for that facet)
- Keep `SearchQuery`, `OnlyOpen`, `OnlyDirty` as today
- Update `HasAnyFilter` for list fields
- Add a small helper for Section `(Unspecified)` ↔ blank cell matching

### Query

Update `SqliteCacheRepository.SearchAndFilterAsync`:

- Within one facet: match **any** selected value (OR) via `Contains` / `IN`
- Across facets: **AND**
- Preserve existing FTS / OnlyOpen / OnlyDirty behaviour

### Callers

- `RegisterViewModel` — `ApplyFiltersAsync`, session persist/restore, `ApplyExternalFilter`, `ClearFiltersAsync`
- `DashboardViewModel` / dashboard page drill-downs — wrap single values in a one-element list
- `SqliteAndSyncTests` — adjust criteria construction

---

## 2. UI Prototypes (one style per filter)

Replace the six filter `ComboBox`es in `RegisterPage.xaml` (compact filter row). Keep the row layout. Temporarily label each caption with the style name (e.g. `Category · Checkboxes`) so evaluation is obvious.

| Filter | Prototype style | Closed control shows | Interaction |
| --- | --- | --- | --- |
| **Category** | Excel-like checkbox flyout | `All` / joined values / `N selected` | `DropDownButton` + Flyout: Select all, Clear, CheckBox list; apply on each toggle |
| **Type** | Multi-select ListView flyout | Same summary pattern | `DropDownButton` + `ListView` `SelectionMode="Multiple"` (row highlight, no checkboxes) |
| **Priority** | Toggle menu flyout | Same summary pattern | `DropDownButton` + `MenuFlyout` of `ToggleMenuFlyoutItem` |
| **Section** | Checkbox flyout + Apply/Cancel | Summary only updates on Apply | Same checklist as Category, but deferred apply (Excel “OK” feel) |
| **Action By** | Token/chip summary + checklist | Selected values as compact chips (or overflow `+N`) | Button opens checkbox flyout; closed state emphasizes tokens |
| **Witnessed Status** | Instant checklist under SplitButton/button | Summary text | Checkbox flyout; left click opens, optional Clear on secondary action |

Prefer a small user control **per style** under `src/Pims.App/Controls/` (e.g. `FilterCheckBoxFlyout.xaml`, `FilterMultiListFlyout.xaml`, …) so the follow-up unify pass is deleting five prototypes and cloning the winner—not rewriting a giant page code-behind.

### ViewModel support

In `RegisterViewModel`:

- Per facet: observable selected-value collections + `Summary` string for the closed control
- Helpers/commands: toggle value, select all, clear facet, apply deferred (Section only)
- Empty selection = no filter (same as today’s `(All)`)
- Wire change → `ApplyFiltersAsync` (except Section, which applies on Confirm)

---

## 3. Behaviour Rules (all styles)

- Within one facet: **OR**; across facets: **AND**
- **Clear** button clears all six facets (and search / open / dirty flags as today)
- Session restore / dashboard navigation pre-checks the corresponding values in the owning control
- Section still supports `(Unspecified)` for blank plant sections

---

## 4. Evaluation

1. Run the **1.0.2** build and open **NCR Register**
2. Exercise multi-select on each of the six controls
3. Report which style felt best (by filter name or style label)
4. Follow-up: replace the other five with the winning pattern and remove temporary style captions

---

## 5. Implementation Checklist

- [ ] `NcrFilterCriteria` list fields + `HasAnyFilter`
- [ ] `SearchAndFilterAsync` multi-value matching (+ Section unspecified)
- [ ] Dashboard / session / test callers updated
- [ ] `RegisterViewModel` multi-select state + summaries
- [ ] Six prototype controls under `Controls/` wired into `RegisterPage.xaml`
- [ ] Version `1.0.2` in `Pims.App.csproj`
- [ ] Manual compare; record preferred style for unify pass
