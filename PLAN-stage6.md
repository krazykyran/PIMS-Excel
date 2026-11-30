# PIMS — WinUI 3 Application Plan (Stage 6)

## Purpose

Stage 6 **reviews and revises** the built-in **WizardTemplates** seeded for the CWSS1 Software FAT NCR Register workflow — wording, coverage, auto-status behaviour, and alignment with current WitnessedStatus values (including **Waiting**).

Templates are operator prompts for Details / Changes Made; they should match real SFAT meeting language and status transitions.

---

## Scope

| In scope | Out of scope |
| --- | --- |
| Review / rewrite all built-in templates in `DefaultSeedData` | Wizard UI redesign (chip layout beyond Move Up/Down + status ComboBox) |
| Add / remove / rename built-ins as agreed | New token types beyond existing `{Date}`, `{Initials}`, `{Section}`, `{ItemNo}`, `{Type}`, `{Category}` |
| Align `AutoSetWitnessedStatus` with seeded WitnessedStatus list | Migrating / rewriting templates already saved in existing user DBs |
| Related seed tweaks (presets / WitnessedStatus / Waiting as open) | Changing TemplateExpander behaviour |
| Settings: reorder templates; Auto-status dropdown | Dashboard matrix column for Waiting (counts + donut only for now) |
| Operator setup (`setupCompleted`) + welcome dialog; Settings reset | Dedicated Not Ready / N/A / RFIP wizard buttons |
| Version bump to **1.0.5** | |

---

## 1. Decisions locked

| Topic | Decision |
| --- | --- |
| Keep both close-out paths | **Witnessed / Pending Doc** and **Docs / Screenshots Uploaded** both kept |
| Waiting coverage | New **Waiting on Response** template; **No Change Needed** auto-sets `Waiting` |
| Not Ready / N/A / RFIP wizards | **Skip** — set manually via status dropdown; Not Ready remains new-item default |
| Details scaffolds | Keep the three multi-line scaffolds (no new PLC/alarm templates this stage) |
| Completed date | Only **Witnessed in Meeting** and **Witnessed / Pending Doc** set Today |
| Existing installs | Seed runs only on empty tables; operators edit Settings or recreate cache |

---

## 2. Final built-in inventory

Source: `DefaultSeedData.GetDefaultWizardTemplates()`.

### Details (Replace)

| # | Name | Notes |
| --- | --- | --- |
| 1 | PEFD / FS Discrepancy | Observed / Expected / Action Required scaffold |
| 2 | SCADA Screen Issue | Screen / faceplate + issue + reference |
| 3 | Clarification / Variation | Scenario + question for GHD/WTA or CRC |

### Changes Made (Append)

| # | Name | Auto status | Auto completed date |
| --- | --- | --- | --- |
| 1 | Fix Ready to Witness | Ready | — |
| 2 | Witnessed in Meeting | Witnessed | Today |
| 3 | Witnessed / Pending Doc | Witnessed / Doc Only | Today |
| 4 | Docs / Screenshots Uploaded | Ready | — |
| 5 | Waiting on Response | Waiting | — |
| 6 | Deferred to SAT | TBC @ SAT | — |
| 7 | No Change Needed | Waiting | — |

### Related seed / open-status wiring

| Area | Change |
| --- | --- |
| WitnessedStatus lookups | Includes **Waiting** |
| Signatory presets | Single **SFAT Core Witness Group** → `JH, MM, KM, OM, PS, IR` |
| `NcrItem.IsOpen` / OnlyOpen filter / Open preset | Treat **Waiting** as open |
| Status donut | Waiting included in canonical distribution + colour |

---

## 3. Settings UX (done)

- **Move Up / Move Down** renumbers `DisplayOrder` within the same target (Details or Changes Made).
- **Auto-set Witnessed Status** is a ComboBox from WitnessedStatus lookups + blank (None).

---

## 4. Code touch points

| Area | Change |
| --- | --- |
| `DefaultSeedData` | Lookups, presets, final wizard set (**done**) |
| `SettingsViewModel` / `SettingsPage` | Reorder + status ComboBox (**done**) |
| `NcrItem` / `SqliteCacheRepository` / `RegisterViewModel` | Waiting ∈ open (**done**) |
| `NcrStatsCalculator` / `NcrDashboardStats` / donut palette | Waiting counts + distribution (**done**) |
| `CoreServicesTests` | Seed order uniqueness + Waiting coverage (**done**) |
| `Pims.App.csproj` | Version **1.0.5** (**done**) |

**Existing installs:** seed only runs when the relevant table is empty. Operators with an existing DB keep old rows unless they clear that table or recreate `%LocalAppData%\Pims\pims_cache.db`.

---

## 5. Release notes (1.0.5)

- Built-in wizard set revised: Witnessed / Pending Doc, Docs → Ready, Waiting on Response, No Change → Waiting.
- Settings: reorder wizard templates; Auto-set Witnessed Status dropdown.
- Waiting is a first-class open status (Open filter, stats distribution).
- Signatory seed: single SFAT Core Witness Group; WitnessedStatus seed includes Waiting.
- Fresh DB / empty WizardTemplates table only for seed updates.
- Operator setup: `setupCompleted` in `appsettings.json`. Missing/false → welcome dialog (covers upgrades stuck on default `KM`). Settings → **Reset Operator Setup…** clears identity and re-runs the dialog.
- Settings: Move Up / Move Down for Cell Choice Lists (persists `DisplayOrder`).

---

## 6. Implementation checklist

- [x] WitnessedStatus: add **Waiting**
- [x] Signatory presets: single **SFAT Core Witness Group** (`JH, MM, KM, OM, PS, IR`)
- [x] Add **Witnessed / Pending Doc** (`Witnessed / Doc Only` + completed date Today)
- [x] **Docs / Screenshots Uploaded** auto status → `Ready`
- [x] Add **Waiting on Response**; **No Change Needed** → `Waiting`
- [x] Fix duplicate `DisplayOrder` on Changes Made templates
- [x] Settings: Move Up / Move Down wizard templates
- [x] Settings: Auto-set Witnessed Status dropdown
- [x] Wire Waiting as open (IsOpen / OnlyOpen / Open preset / donut)
- [x] Finish review; lock final set (§1–§2)
- [x] Unit tests for seed wizard coverage
- [x] Version `1.0.5`
- [x] Release notes in this plan (§5)
- [x] Operator setup flag `setupCompleted` + welcome dialog (upgrades with default KM included)
- [x] Settings: Reset Operator Setup…
- [x] Settings: Move Up / Move Down for Cell Choice Lists (`DisplayOrder`)
- [x] Settings page layout overhaul (stacked cards, 33/66 list+editor, one field per line)
