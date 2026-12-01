# PIMS — WinUI 3 Application Plan (Stage 7)

## Purpose

Stage 7 aligns PIMS with a **standard WinUI / system desktop look**, and ensures **Windows system themes** (Light / Dark / Default) apply consistently across every page.

Theme switching already exists (`Default` / `Light` / `Dark` in Settings). The gaps are custom brushes, hardcoded `#hex` fills, and mixed control styles that fight the WinUI look.

---

## Goals

1. **Look and feel like a standard system UI application** — prefer WinUI controls/styles (`AccentButtonStyle`, default `Button`, system fills) over bespoke palettes.
2. **System themes should apply** — use `{ThemeResource …}` / system brushes everywhere; avoid light-only `#hex` fills; keep `RequestedTheme = Default` as the normal path.

---

## Scope

| In scope | Out of scope |
| --- | --- |
| Collapse custom page/card/button color system toward WinUI tokens | Full Fluent redesign / Mica title-bar chrome (optional later) |
| Unify button families across Register, Cache, Connections, Settings | Changing layout structure of pages |
| Remove or theme-dictionary hardcoded XAML/C# colors | Reworking chart library theming beyond brush sources |
| One consistent page background approach | New pages |
| Theme-aware Priority / Witnessed Status / Cache-diff brushes | High Contrast audit beyond basic ThemeResource usage |
| Version bump to **1.0.7** | |

---

## 1. Decisions locked

| Topic | Decision |
| --- | --- |
| Custom `PageCanvasBrush` / `CardSurfaceBrush` / `SecondaryBtn*` | **Retire** — map to WinUI system brushes |
| Page backgrounds | Inherit shell / use `ApplicationPageBackgroundThemeBrush` everywhere (no Cache-only canvas) |
| Secondary buttons | Default WinUI `Button`, or one **CompactButtonStyle** BasedOn default (**size only**) |
| Primary buttons | WinUI **`AccentButtonStyle`** only |
| Destructive | Thin style using system critical brushes (not `#C42B1C`) |
| Push / Pull action colors | Keep semantic meaning via **Light + Dark ThemeDictionaries**, not light-only hex in styles |
| Priority / Witnessed Status / Diff converters | Theme-aware brushes (Light + Dark) |
| Compact TextBox / ComboBox | **Keep** (density only) |
| Corner radius | Prefer WinUI `ControlCornerRadius`; avoid per-control 5/8/12 unless chips need pill shape |
| Settings theme options | Keep **Default / Light / Dark**; Default follows Windows |

---

## 2. What was wrong (baseline)

| Area | Issue |
| --- | --- |
| Register buttons | Mix of `CompactButtonStyle` (no radius), `AccentButtonStyle`, unstyled `ToggleButton` / `DropDownButton` |
| Cache / Connections buttons | Newer `Primary|Secondary|Push|Pull|DangerActionButtonStyle` with hardcoded fills |
| Page backgrounds | Cache + Connections set `PageCanvasBrush` (`#EEF2F7`); other pages inherit shell white/theme brush |
| Hardcoded XAML | Cache summary cards, Dashboard KPI colors, unsaved badges (`#D8820E`), icons |
| Converters | Priority / Status / Diff brushes baked as light-theme RGB |

---

## 3. Target token mapping

| Role | WinUI / app resource |
| --- | --- |
| Page canvas | `ApplicationPageBackgroundThemeBrush` (or inherit) |
| Card / panel surface | `CardBackgroundFillColorDefaultBrush` + `CardStrokeColorDefaultBrush` |
| Subtle panel | `SubtleFillColorSecondaryBrush` |
| Secondary text | `TextFillColorSecondaryBrush` |
| Primary button | `AccentButtonStyle` |
| Secondary button | Default `Button` / compact size style |
| Critical / danger | `SystemFillColorCriticalBrush` (bg) + contrasting foreground |
| Success / caution / attention | `SystemFillColorSuccessBrush` / `Caution` / `Attention` where suitable |
| Domain semantic (Waiting orange, Push amber, etc.) | App ThemeDictionary brushes that flip for Light/Dark |

---

## 4. Code touch points

| Area | Change |
| --- | --- |
| `Styles/ThemeResources.xaml` | Replace custom canvas/card/secondary brushes; slim button styles; semantic ThemeDictionaries |
| `MainWindow.xaml` | Ensure shell uses system page/layer brushes |
| `RegisterPage.xaml` | Compact + Accent only; theme unsaved badges |
| `CachePage.xaml` | Drop `PageCanvasBrush`; system cards; Accent / compact / semantic action styles |
| `ConnectionsPage.xaml` | Same as Cache for bg + buttons |
| `DashboardPage.xaml` | Theme KPI / status colors |
| `SettingsPage.xaml` / `AboutPage.xaml` | Replace remaining custom surface brushes |
| `CommonConverters.cs` | Theme-aware Priority / Status / Diff brushes |
| `Pims.App.csproj` | Version **1.0.7** |

---

## 5. Implementation order

1. `ThemeResources.xaml` + shared styles
2. Register (largest mixed-style surface)
3. Cache + Connections
4. Dashboard / Settings / About / dialogs
5. Converters
6. Version bump + build smoke-test (Light / Dark / Default)

---

## 6. Release notes (1.0.7)

- App chrome aligned with standard WinUI system look.
- Light / Dark / Default themes apply consistently across pages (no Cache-only canvas tint).
- Unified button styles: compact secondary + Accent primary; semantic Push/Pull/Danger via theme brushes.
- Hardcoded light-theme colors moved to ThemeResources / system brushes (status, priority, cache diff, dashboard KPIs).

---

## 7. Implementation checklist

- [x] Collapse custom page/card/secondary button brushes toward WinUI tokens
- [x] Unify button styles (compact size + Accent + semantic actions)
- [x] Normalize page backgrounds
- [x] Theme Register unsaved badges / remaining hex
- [x] Theme Cache summary cards + action buttons
- [x] Theme Connections buttons + background
- [x] Theme Dashboard KPI colors
- [x] Theme-aware Priority / Status / Diff converters
- [x] Settings / About / dialogs sweep
- [x] Version `1.0.7`
- [ ] Smoke-test Default / Light / Dark (manual)
