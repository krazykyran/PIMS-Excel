# PIMS — WinUI 3 Application Plan (Stage 5)

## Purpose

Stage 5 adds an **indicative close-out ETA** to the Dashboard **Close-Out Burn-Down** card, using the Open Backlog trend to estimate when the backlog (and cumulative closed catching cumulative raised) may clear.

This is a planning aid for operators — not a hard schedule commitment.

---

## Scope

| In scope | Out of scope |
| --- | --- |
| Net burn-rate forecast from recent raised/closed history | Monte Carlo / PERT scheduling |
| Estimated clear date + status text on the burn-down card | Editing forecast parameters in Settings |
| Dashed forecast series on the burn-down chart | Per-owner or per-section forecasts |
| Version bump to **1.0.4** | Changing how historical burn-down points are built |

---

## 1. Forecast model

Raised dates are for the historical burn-down chart only. The ETA uses **CompletedDate** exclusively.

### Inputs

- Closed items with a valid `CompletedDate` (≤ today, year ≥ 2000)
- Current open = count of items that are not `IsClosed`

### Lookback

- **Last event** = latest `CompletedDate` among closed items
- Default **30 calendar days** ending on that last completed event
- `ClosesInLookback` = count of `CompletedDate`s in `(lastEvent − 30d, lastEvent]`
- `ClosedPerDay` = `ClosesInLookback / 30`

### ETA rules

| Condition | Result |
| --- | --- |
| Open = 0 | Status: cleared |
| No completed dates / `ClosedPerDay` ≤ 0 | Status: no clear ETA |
| `ClosedPerDay` > 0 | `EstimatedClearDate` = lastCompletedEvent + `ceil(open / ClosedPerDay)` |

No artificial horizon cap. A later **raised** date must not move the lookback window.

### Projection series (assumption)

From the day after the last **completed** event through the ETA:

- **Forecast Closed** continues at `ClosedPerDay`
- **Forecast Open** declines from current open at the same rate
- Draw as **dashed** lines; historical raised/closed series unchanged

Document on the card that this is indicative.

A **Show forecast** checkbox on the burn-down card toggles the ETA text and dashed series (default **on**; persisted in `appsettings.json` as `showBurnDownForecast`).

---

## 2. Code touch points

| Area | Change |
| --- | --- |
| `NcrDashboardStats` / new `BurnDownForecast` | Forecast fields + projected points |
| `NcrStatsCalculator` | `BuildForecast(...)` after `BuildBurnDown` |
| `DashboardViewModel` | Bind ETA text; append dashed forecast series; extend X labels |
| `DashboardPage.xaml` | Subtitle / ETA line under burn-down title |
| `CoreServicesTests` | Cover cleared / shrinking / not-shrinking cases |
| `Pims.App.csproj` | Version **1.0.4** |

---

## 3. UI copy

Under the burn-down chart title, show one line, for example:

- `Est. clear: 12 Apr 2026 (net −1.4 open/day over last 30 days)`
- `Backlog cleared`
- `No clear ETA — backlog not shrinking over last 30 days`

Tone: plain language; keep “indicative” visible in the subtitle or tooltip.

---

## 4. Implementation checklist

- [x] `BurnDownForecast` model + attach to `NcrDashboardStats`
- [x] Forecast math in `NcrStatsCalculator` (30-day lookback, 180-day cap)
- [x] Dashboard chart: dashed forecast series + extended axis labels
- [x] ETA status text on burn-down card
- [x] Unit tests for forecast outcomes
- [x] Version `1.0.4`
