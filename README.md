# RouteWatch

RouteWatch is a .NET 10 Avalonia MVVM desktop application for retrieving, storing, filtering, summarizing, and exporting branch shipment records.

## Prerequisites

- Windows x64
- .NET 10 SDK (for building, testing, and publishing from source)
- Optional for manual API testing: `HubLink-Local-Server` (included in the PT6 package; no separate .NET runtime required)

## Configuration

`RouteWatch.Desktop/appsettings.json` (copied beside the executable) configures startup defaults:

```json
{
  "ApiBaseAddress": "http://127.0.0.1:5080",
  "DefaultBranch": "BR-001"
}
```

- `ApiBaseAddress`: Base URL of the HubLink service.
- `DefaultBranch`: Branch code loaded at startup (format `BR-###`).

Local SQLite data is persisted at `%LOCALAPPDATA%\RouteWatch-Student\shipments.db`.

## Build & Test

From `RouteWatch-Starter`:

```powershell
dotnet restore RouteWatch.sln
dotnet build RouteWatch.sln
dotnet test RouteWatch.sln
```

The `RouteWatch.Tests` project uses `FakeHttpHandler`, `TestEnvironment`, and temporary SQLite databases so all tests (`TC-01` through `TC-08` plus `ExampleHttpHandlerTest`) run offline without a live HubLink server.

## Launch

Run from source:

```powershell
dotnet run --project RouteWatch.Desktop
```

Or publish and launch the self-contained Windows x64 release:

```powershell
dotnet publish .\RouteWatch.Desktop\RouteWatch.Desktop.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64
.\publish\win-x64\RouteWatch.Desktop.exe
```

## Author

- Kamil (Individual / Solo Submission)

## AI-Assisted Contributions

AI assistance was used to diagnose defects in `RouteWatch.Core`, implement the `TC-01` through `TC-08` xUnit test suite in `RouteWatch.Tests/ShipmentTests.cs`, verify the self-contained Windows x64 build, and draft documentation.
