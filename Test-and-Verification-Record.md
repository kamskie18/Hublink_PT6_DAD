# RouteWatch Test and Verification Record

## 1. Defects Diagnosed and Repaired

| Area | Defect in Starter | Fix Applied | File |
|---|---|---|---|
| HTTP Failure Handling | `RefreshAsync` did not check `response.EnsureSuccessStatusCode()`, allowing non-2xx responses with valid JSON bodies to succeed. | Added `response.EnsureSuccessStatusCode()` before reading JSON. | `RouteWatch.Core/ShipmentService.cs` |
| Invalid JSON Recovery | `RefreshAsync` caught `JsonException` and returned `0`, reporting failure as success. | Re-throws `InvalidDataException` on `JsonException` without modifying DB. | `RouteWatch.Core/ShipmentService.cs` |
| Idempotent Synchronization | `RefreshAsync` always inserted new `Shipment` entities, creating duplicates and failing to update existing records. | Upserts by `(BranchCode, TrackingNumber)` within a transaction; added unique index in `ShipmentDb`. | `RouteWatch.Core/ShipmentService.cs`, `RouteWatch.Core/ShipmentDb.cs` |
| Branch Isolation | `GetBranchAsync` omitted `.Where(x => x.BranchCode == branch)`, returning shipments from all branches. | Added `.Where(x => x.BranchCode == branch)` filter. | `RouteWatch.Core/ShipmentService.cs` |
| Summary Accuracy | `ShipmentReports.Summarize` counted `"Delivered"` for `InTransit` instead of `"InTransit"`. | Fixed `InTransit` count to `all.Count(s => s.Status == "InTransit")`. | `RouteWatch.Core/ShipmentReports.cs` |
| CSV Escaping | `ShipmentReports.Escape` returned raw strings, breaking CSV structure on commas, quotes, and newlines. | Implemented RFC 4180 quoting/escaping for `,`, `"`, `\r`, and `\n`. | `RouteWatch.Core/ShipmentReports.cs` |

## 2. Automated xUnit Test Results

Command executed after final repairs:

```powershell
dotnet test "PT6\RouteWatch-Starter\RouteWatch.sln" --no-restore
```

Result: **Passed! - Failed: 0, Passed: 9, Skipped: 0, Total: 9**

| Test ID | Method Name | Outcome | Verified Behavior |
|---|---|---|---|
| Example | `ExampleHttpHandlerTest.FakeHandlerReturnsTheConfiguredReply` | Passed | Supplied Arrange-Act-Assert handler example. |
| TC-01 | `ShipmentTests.TC01_ValidApiResponseProcessing` | Passed | Requests `/api/shipments?branchCode=BR-001`, persists all fields/UTC timestamps, rejects mismatched branch payload without altering DB. |
| TC-02 | `ShipmentTests.TC02_HttpFailurePreservation` | Passed | HTTP 500 with valid empty JSON body throws `HttpRequestException` and leaves stored records intact. |
| TC-03 | `ShipmentTests.TC03_InvalidJsonRecovery` | Passed | HTTP 200 with `invalid.json` throws and leaves stored records intact. |
| TC-04 | `ShipmentTests.TC04_IdempotentSynchronization` | Passed | Duplicate refresh creates no duplicates; update modifies `TRACK-01`, inserts `TRACK-03`, retains `TRACK-02`; empty payload deletes nothing. |
| TC-05 | `ShipmentTests.TC05_BranchIsolation` | Passed | `BR-001` and `BR-002` (both with `TRACK-01`) remain isolated across `GetBranchAsync`, `Summarize`, and `MainViewModel`. |
| TC-06 | `ShipmentTests.TC06_FilteringAndSummaryAccuracy` | Passed | `InTransit` filter displays only matching row while summary counts remain for full branch; `All` restores full list. |
| TC-07 | `ShipmentTests.TC07_CsvExportCorrectness` | Passed | Exports displayed subset only with exact header and RFC 4180 escaping for commas, quotes, and newlines, verified by CSV parser. |
| TC-08 | `ShipmentTests.TC08_PersistenceAcrossApplicationSessions` | Passed | File-backed SQLite records survive service/client disposal and are queried accurately in a new session. |

## 3. Manual Acceptance Checks

### MA-01 - Responsive External Operations
- **Code & Async Verification**: `MainViewModel.RefreshAsync` executes `ShipmentService.RefreshAsync` asynchronously (`await http.GetAsync(...)`), sets `IsBusy = true` (disabling `LoadCommand`, `RefreshCommand`, `ExportCommand`, and the delay checkbox to prevent overlapping refreshes), displays `"Refreshing {branch} using the 10-second delay test..."` while in progress, and preserves previously loaded records on failure (`"Refresh failed: ... Showing previously saved records if available."`).
- **Interactive GUI Check**: Pending interactive user walkthrough against `HubLink-Local-Server` (`Start-HubLink.cmd`) if live window interaction screenshots/observation are needed for submission.

### MA-02 - Self-Contained Application Release
- **Command**:
  ```powershell
  dotnet publish "PT6\RouteWatch-Starter\RouteWatch.Desktop\RouteWatch.Desktop.csproj" -c Release -r win-x64 --self-contained true -o "PT6\RouteWatch-Starter\publish\win-x64"
  ```
- **Outcome**: Passed. Published 243 files to `PT6\RouteWatch-Starter\publish\win-x64\`, including `RouteWatch.Desktop.exe`, `appsettings.json`, `coreclr.dll`, `hostfxr.dll`, `e_sqlite3.dll`, `av_libglesv2.dll`, `libHarfBuzzSharp.dll`, and `libSkiaSharp.dll`.
- **Launch Verification**: Launched `RouteWatch.Desktop.exe` directly outside Visual Studio (`WorkingDirectory = publish\win-x64`); process started and remained running (`Running=True`) without crashing.
