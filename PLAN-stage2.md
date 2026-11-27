# PIMS — WinUI 3 Application Plan (Stage 2 Amendment)

## Purpose & Motivation

In corporate Microsoft 365 environments where IT restricts employee-created **Entra ID App Registrations (`Client ID`)**, the Stage 1 Microsoft Graph provider (`GraphExcelProvider` + `MsalAuthService`) cannot obtain an OAuth token without an IT-approved App ID.

Stage 2 replaces the Entra ID App Registration SharePoint provider with a **SharePoint via Desktop Excel** provider (`DesktopExcelComProvider`) that:

1. **Requires zero Entra ID App Registration / Client ID / IT approval** — it leverages the user's already-authenticated Microsoft 365 Desktop Excel installation.
2. **Preserves live SharePoint co-authoring** via Desktop Excel's built-in AutoSave.
3. **Smartly manages Excel sessions**:
   - First checks whether Desktop Excel already has the saved SharePoint workbook open and **attaches directly** to that live session (leaving the user's Excel window untouched).
   - Otherwise starts a **dedicated background Excel session**, opens the saved SharePoint link, and runs that Excel window **minimized** while PIMS is active (cleanly saving and closing only its own managed background session when PIMS exits).
4. **Keeps the entire Stage 1 offline-first architecture intact** — SQLite cache, FTS5 search, pending sync outbox, row-hash conflict detection, Register UI, Dashboard stats, `ClosedXmlExcelProvider`, and `SqlServerProvider` all continue working unchanged.

---

## Architecture Update

```mermaid
flowchart LR
    subgraph uiLayer [WinUI 3 App - MVVM]
        MainWin[MainWindow + Shutdown Hook]
        Connections[ConnectionsPage: Local / SharePoint via Excel / SQL]
        Register[NCR Register & Dashboard]
    end

    subgraph coreLayer [Core & Sync Engine]
        SyncSvc[SyncService: Outbox + Row-Hash Conflict Diff]
        LocalRepo[SQLite Cache + FTS5 Search]
    end

    subgraph remoteLayer [Pluggable IRemoteDataProvider]
        LocalExcelProv["ClosedXmlExcelProvider (Local / OneDrive File)"]
        SpExcelProv["DesktopExcelComProvider (SharePoint via Desktop Excel COM)"]
        SqlProv["SqlServerProvider (Local / Azure SQL)"]
    end

    subgraph desktopExcel [Microsoft 365 Desktop Excel]
        ExistingSession["Attached User Session (if workbook already open)"]
        ManagedSession["Dedicated Minimized Session (launched with saved link)"]
    end

    Connections --> SyncSvc
    Register --> LocalRepo
    SyncSvc <--> LocalRepo
    SyncSvc <--> LocalExcelProv
    SyncSvc <--> SpExcelProv
    SyncSvc <--> SqlProv
    SpExcelProv <--> ExistingSession
    SpExcelProv <--> ManagedSession
    MainWin -. "On Closed: Save & Quit Managed Session Only" .-> SpExcelProv
```

---

## 1. Removal of Entra ID App ID / Microsoft Graph SharePoint Connection

Cleanly remove all SharePoint Graph / MSAL code, UI fields, and packages that require an Entra ID Client ID:

- **Delete files**:
  - `src/Pims.Data/Providers/GraphExcelProvider.cs`
  - `src/Pims.Data/Auth/MsalAuthService.cs`
- **Remove interface & DI registrations**:
  - Remove `IAuthService` from `src/Pims.Core/Interfaces/ISyncService.cs`.
  - Remove `IAuthService` / `MsalAuthService` and `GraphExcelProvider` registrations from `src/Pims.Data/ServiceCollectionExtensions.cs`.
  - Remove `Microsoft.Identity.Client` and `Microsoft.Identity.Client.Broker` package references from `src/Pims.Data/Pims.Data.csproj` (note: `SqlServerProvider` uses `Microsoft.Data.SqlClient`'s built-in `ActiveDirectoryInteractive` and does not depend on `MsalAuthService`).
- **Update domain model (`src/Pims.Core/Models/ConnectionProfile.cs`)**:
  - Replace `RemoteProviderType.SharePointGraph = 1` with `RemoteProviderType.SharePointExcel = 1` (preserving enum integer `1` for backward compatibility with existing SQLite profiles).
  - Replace Entra/Graph-only fields (`TenantId`, `ClientId`, `DriveId`, `DriveItemId`, `WorkbookRelativePath`) with SharePoint-via-Excel fields (see Section 2) while ensuring safe, non-destructive SQLite schema upgrades for existing `pims_cache.db` files.
- **Clean up UI & ViewModels**:
  - Remove `IAuthService`, `SignInEntraCommand`, `SignOutEntraCommand`, `AuthStatusText`, Tenant ID / Client ID / Drive ID / Drive Item ID inputs from `ConnectionsViewModel.cs` and `ConnectionsPage.xaml`.
  - Update `AppStateService.cs` header badge label to `"SharePoint (Excel)"`.
  - Update `README.md` to reflect the SharePoint via Desktop Excel provider instead of Entra ID App Registration Graph setup.

---

## 2. SharePoint via Desktop Excel Provider (`DesktopExcelComProvider`)

### 2.1 Profile Configuration Fields (`ConnectionProfile`)

Stored in SQLite (with an idempotent `PRAGMA table_info` + `ALTER TABLE` upgrade step in `SqliteCacheRepository.InitializeAsync()` so existing databases upgrade seamlessly):

- `SharePointLinkUrl` *(string)*: The saved SharePoint link pasted by the user — supports **both**:
  - **Direct SharePoint workbook URL** (`https://<org>.sharepoint.com/sites/.../Software FAT NCR Items.xlsx`, e.g. from Excel *File → Info → Copy path* or SharePoint *Details → Path*), and
  - **SharePoint sharing link** (`https://<org>.sharepoint.com/:x:/s/...` or `/:x:/r/...`).
- `ResolvedWorkbookUrl` *(string)*: Automatically populated from `Workbook.FullName` the first time the workbook opens in Excel. Subsequent background launches use this direct URL so Excel opens silently and reliably without browser redirects.
- `WorkbookDisplayName` *(string)*: Optional cached filename (e.g. `Software FAT NCR Items.xlsx`) used alongside URL matching to recognize an already-open workbook in Desktop Excel.
- `RunExcelMinimized` *(bool, default `true`)*: Keeps PIMS-launched Excel sessions minimized (`xlMinimized`) rather than stealing focus.
- `KeepExcelSessionOpen` *(bool, default `true`)*: Keeps the background session warm between Pull/Push operations while PIMS is running for near-instant subsequent syncs, and closes it when PIMS exits.
- Existing schema fields (`WorksheetName = "SCADA"`, `DropdownWorksheetName = "DropDown"`, `HeaderRow = 2`, `MaxColumn = "M"`) continue to apply identically.

### 2.2 Session Discovery, Attach, and Background Launch Flow

All COM calls execute on a **dedicated single-threaded apartment (`STA`) worker thread** (serializing Excel COM access safely away from the WinUI 3 UI thread and handling `RPC_E_CALL_REJECTED` / `RPC_E_SERVERCALL_RETRYLATER` with bounded retry/backoff if the user is briefly editing a cell).

**Step 1 — Check Running Excel Instances First (Attach Mode):**
1. Enumerate running Excel application instances via the Windows Running Object Table (`IRunningObjectTable` / `GetActiveObject("Excel.Application")` + ROT enumeration across multiple Excel processes so we find the workbook even if more than one Excel instance is running).
2. Inspect every open `Workbook` across running instances and match against the saved profile using a normalized matcher (`SharePointWorkbookMatcher`):
   - Exact/normalized match against `ResolvedWorkbookUrl` or `SharePointLinkUrl` (case-insensitive, URL-decoded, stripping query parameters like `?web=1&e=...`), OR
   - Same SharePoint host + matching workbook filename (when the user saved a short `/:x:/s/...` sharing link and already opened the file in Excel).
3. **If found:**
   - Attach to that live workbook (`isManagedByPims = false`).
   - Do **not** alter its window state or close it when sync finishes or when PIMS exits.
   - Persist its resolved `Workbook.FullName` back to `ResolvedWorkbookUrl` so future cold launches can open it directly.

**Step 2 — Start a Dedicated Minimized Excel Session (Launch Mode):**
If no running Excel instance has the workbook open:
1. Determine the best URL to open: prefer `ResolvedWorkbookUrl` (if populated and ends in `.xlsx`/`.xlsm`), otherwise `SharePointLinkUrl`.
2. **Direct `.xlsx` SharePoint URL path (silent background launch):**
   - Create a dedicated `Excel.Application` COM instance (`Type.GetTypeFromProgID("Excel.Application")`) marked `isManagedByPims = true`.
   - Set `DisplayAlerts = false`, `Visible = true`, `WindowState = xlMinimized (-4140)` (minimized is preferable to `Visible = false` so any one-time M365 sign-in/sensitivity prompt remains reachable on the taskbar rather than hanging invisibly).
   - Call `Workbooks.Open(url, UpdateLinks: 0, ReadOnly: false)` using the user's active M365 Desktop Excel credentials.
   - Re-assert `WindowState = xlMinimized` after workbook open completes.
3. **Short sharing link fallback (`/:x:/s/...` or `/:x:/r/...`):**
   - If direct `Workbooks.Open` rejects a sharing redirect link, launch Office's URI protocol handler `ms-excel:ofe|u|<SharePointLinkUrl>`, poll running Excel instances (up to a configurable timeout, e.g. 25 seconds) until the SharePoint workbook appears, immediately minimize that window if requested, and save its `Workbook.FullName` into `ResolvedWorkbookUrl` so all future opens use the silent direct path.

**Step 3 — Session Lifecycle & Clean Shutdown:**
- Expose `IExcelSessionManager` / `IDisposable` on `DesktopExcelComProvider`:
  - Tracks only COM instances/workbooks created by PIMS (`isManagedByPims == true`).
  - When `KeepExcelSessionOpen == true`, keeps the minimized background workbook warm for fast subsequent `Test`, `Pull`, and `Push` calls.
  - When `MainWindow.Closed` fires (and in `AppDomain.ProcessExit` fallback), calls `CloseManagedSessionsAsync()` which triggers a clean `Workbook.Save()`, `Workbook.Close(false)`, `Application.Quit()`, and releases COM references — **never touching workbooks the user opened themselves**.
  - Provides a **"Close Background Excel"** button on `ConnectionsPage` if the user wants to close the minimized session manually at any time.

### 2.3 Safe Bulk Read & Write (`SCADA` A–M & `DropDown` B1:F40)

To stay fast and preserve `Table243` / columns `N+` safety:

- **Reading `SCADA` (`ReadAllItemsAsync`)**:
  - Read bounded 200-row chunks (`A3:M202`, `A203:M402`, ...) as 1-based `object[,]` arrays using `Range.Value2` (one COM round-trip per 200 rows; ~523 rows completes in < 1 second).
  - Stop cleanly when an entire 200-row chunk has no populated `ItemNo`, `Section`, or `Details` — completely immune to `Table243`'s `1,048,576`-row span.
  - Parse Excel OADate serial numbers and string dates consistently; normalize `Signed` via `SignedInitialsParser.Normalize(...)`; compute `NcrRowHasher.ComputeHash(...)`.
- **Reading `DropDown` (`ReadLookupsAsync`)**:
  - Single bulk `Range["B1:F40"].Value2` read mapped identically to `Type`, `Priority`, `Category`, `Responsible`/`ToBeActionedBy`, and `WitnessedStatus`.
- **Writing Items (`UpsertItemsAsync`)**:
  - Read current row map (`ItemNo` → `ExcelRowNumber`) first.
  - For each modified or new item, write **strictly `A{row}:M{row}`** as a 1×13 `object[,]` array (never touching columns `N+`).
  - Format `Date` (`B`) and `Completed Date` (`L`) using Excel OADate serial numbers and preserve `dd/MM/yyyy` number format on newly appended rows.
  - Normalize `Signed` (`M`) with `\n`-separated initials.
  - Call `Workbook.Save()` so Desktop Excel flushes changes immediately through SharePoint AutoSave / co-authoring.
- **Writing Lookups (`WriteLookupsAsync`)**:
  - Write single-column 2D array to `DropDown` column `B`/`C`/`D`/`E`/`F` and call `Workbook.Save()`.
- **Resilience & Clear Error Reporting**:
  - Automatic retry (e.g., 5 attempts with 400 ms backoff) on `RPC_E_CALL_REJECTED` (`0x80010001`) / `RPC_E_SERVERCALL_RETRYLATER` (`0x8001010A`), followed by a clear message: *"Excel is currently busy (a cell or dialog may be open for editing). Finish editing in Excel and retry."*
  - Detect read-only workbook openings (e.g. if the user lacks Edit permission or opened a read-only link) and fail Push early with an actionable message.

---

## 3. Connections UI & UX Improvements (`ConnectionsPage.xaml` & `ConnectionsViewModel.cs`)

When **SharePoint (via Desktop Excel)** is selected in `ConnectionsPage`:

1. **SharePoint Workbook Link** (`TextBox`): Paste either a SharePoint sharing link (`https://...sharepoint.com/:x:/...`) or direct `.xlsx` URL (*File → Info → Copy path*).
2. **Detect Open Excel Workbooks** button + inline picker: Scans running Desktop Excel windows and lists currently open SharePoint/local `.xlsx` workbooks so the user can click one to auto-fill the saved link with zero manual URL hunting.
3. **Resolved Direct URL** (read-only/subtle info text shown once resolved) + **Clear Resolved URL** helper if the file moves.
4. **Worksheet Schema settings** (shared with Local Excel): `Issue Worksheet` (`SCADA`), `DropDown Worksheet` (`DropDown`), `Header Row` (`2`).
5. **Session Behavior checkboxes**:
   - `Run background Excel minimized when launched by PIMS` (checked by default)
   - `Keep background Excel session warm while PIMS is open` (checked by default)
6. **Live Session Status Strip**: Shows current bridge state — e.g., `Attached to your open Excel window`, `Running minimized background session`, or `Not connected (will attach or launch on sync)` — plus a **Close Background Excel** button when a PIMS-managed session is active.

---

## 4. Testing & Verification Strategy

- **Unit Tests (`tests/Pims.Tests/`)**:
  - `SharePointWorkbookMatcherTests`: Verify URL normalization, query-string stripping, URL-encoded spaces (`%20` vs spaces), direct `.xlsx` URL matching, and short sharing-link host+filename matching.
  - `DesktopExcelComValueParserTests`: Verify 1-based COM `object[,]` array conversion for `SCADA` A–M rows (OADate dates, `_x000D_` signed normalization, blank trailing rows, `DropDown` extraction) without requiring a live SharePoint tenant in CI.
  - Optional local integration smoke test (guarded so CI/headless environments without Excel installed skip gracefully) verifying `DesktopExcelComProvider` read/write against a temporary `.xlsx` file.
- **Manual End-to-End Verification Checklist**:
  1. Open the SharePoint NCR workbook in Desktop Excel → click **Detect Open Excel Workbooks** → **Test Connection** → confirm PIMS attaches to the existing session and reads all 523 rows (`A:M`) and `DropDown` lookups.
  2. Close Desktop Excel completely → click **Pull Latest** in PIMS → confirm PIMS launches a minimized background Excel window with the saved SharePoint link, syncs cleanly, and keeps it minimized.
  3. Edit an NCR item in PIMS → click **Push Pending** → verify the edit appears in SharePoint/Excel Online without altering columns `N+`.
  4. Close PIMS → verify the PIMS-launched background Excel process closes cleanly while any unrelated user Excel workbooks remain open.

---

## 5. Stage 2 Implementation Checklist

- [x] Remove Entra ID App ID / Graph provider (`GraphExcelProvider.cs`, `MsalAuthService.cs`, `IAuthService`, MSAL NuGet packages, and Graph UI controls)
- [x] Update `ConnectionProfile` (`RemoteProviderType.SharePointExcel`, `SharePointLinkUrl`, `ResolvedWorkbookUrl`, `WorkbookDisplayName`, `RunExcelMinimized`, `KeepExcelSessionOpen`) + safe SQLite `ALTER TABLE` schema upgrade
- [x] Implement `SharePointWorkbookMatcher` and COM 2D-array row mapper in `Pims.Core` / `Pims.Data` with unit tests
- [x] Implement `DesktopExcelComProvider` with ROT multi-instance attach-first discovery, dedicated minimized background launch, short-link `ms-excel:` fallback + URL capture, `RPC_E_CALL_REJECTED` retry, and managed-session shutdown hook
- [x] Update `ConnectionsPage.xaml`, `ConnectionsViewModel.cs`, `AppStateService.cs`, and `MainWindow.xaml.cs` with the SharePoint via Desktop Excel UI, **Detect Open Excel Workbooks** picker, session status indicator, and clean exit cleanup
- [x] Update `README.md`, build `Pims.sln` (`x64`), run all unit tests, and verify end-to-end with Desktop Excel
