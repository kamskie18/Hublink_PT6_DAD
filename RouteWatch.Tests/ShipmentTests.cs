using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RouteWatch.Core;
using RouteWatch.Desktop;
using Xunit;

namespace RouteWatch.Tests;

public sealed class ShipmentTests
{
    private static List<string[]> ParseCsv(string csv)
    {
        var rows = new List<string[]>();
        var currentRow = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var c = csv[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n')
                    {
                        i++;
                    }
                    currentRow.Add(field.ToString());
                    field.Clear();
                    rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                }
                else
                {
                    field.Append(c);
                }
            }
        }

        if (field.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(field.ToString());
            rows.Add(currentRow.ToArray());
        }

        return rows;
    }

    private static void AssertShipmentEqual(Shipment expected, Shipment actual)
    {
        Assert.Equal(expected.TrackingNumber, actual.TrackingNumber);
        Assert.Equal(expected.BranchCode, actual.BranchCode);
        Assert.Equal(expected.Origin, actual.Origin);
        Assert.Equal(expected.Destination, actual.Destination);
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.LastUpdatedUtc, actual.LastUpdatedUtc);
        Assert.Equal(TimeSpan.Zero, actual.LastUpdatedUtc.Offset);
    }

    [Fact]
    public async Task TC01_ValidApiResponseProcessing()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");

        var count = await env.Service.RefreshAsync("http://hublink.test", "BR-001");

        Assert.Equal(2, count);
        Assert.NotNull(env.Handler.LastRequest);
        Assert.Equal("/api/shipments", env.Handler.LastRequest!.AbsolutePath);
        Assert.Equal("?branchCode=BR-001", env.Handler.LastRequest.Query);

        var stored = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, stored.Count);

        var t1 = Assert.Single(stored, s => s.TrackingNumber == "TRACK-01");
        Assert.Equal("BR-001", t1.BranchCode);
        Assert.Equal("Cagayan de Oro", t1.Origin);
        Assert.Equal("Valencia", t1.Destination);
        Assert.Equal("Pending", t1.Status);
        Assert.Equal(DateTimeOffset.Parse("2026-11-10T08:30:00Z", CultureInfo.InvariantCulture), t1.LastUpdatedUtc);
        Assert.Equal(TimeSpan.Zero, t1.LastUpdatedUtc.Offset);

        var t2 = Assert.Single(stored, s => s.TrackingNumber == "TRACK-02");
        Assert.Equal("BR-001", t2.BranchCode);
        Assert.Equal("Depot, North", t2.Origin);
        Assert.Equal("Dock \"A\"", t2.Destination);
        Assert.Equal("InTransit", t2.Status);
        Assert.Equal(DateTimeOffset.Parse("2026-11-10T09:15:00Z", CultureInfo.InvariantCulture), t2.LastUpdatedUtc);
        Assert.Equal(TimeSpan.Zero, t2.LastUpdatedUtc.Offset);

        // Response for a different branch must be rejected without modifying existing data.
        env.Handler.Body = TestEnvironment.Fixture("branch-002.json");
        await Assert.ThrowsAsync<InvalidDataException>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterMismatch = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, afterMismatch.Count);
        AssertShipmentEqual(t1, afterMismatch[0]);
        AssertShipmentEqual(t2, afterMismatch[1]);
    }

    [Fact]
    public async Task TC02_HttpFailurePreservation()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");
        var before = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, before.Count);

        // Unsuccessful HTTP response whose body contains a valid empty shipment payload.
        env.Handler.Status = HttpStatusCode.InternalServerError;
        env.Handler.Body = TestEnvironment.Fixture("empty-001.json");

        await Assert.ThrowsAsync<HttpRequestException>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var after = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(before.Count, after.Count);
        for (var i = 0; i < before.Count; i++)
        {
            AssertShipmentEqual(before[i], after[i]);
        }
    }

    [Fact]
    public async Task TC03_InvalidJsonRecovery()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");
        var before = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, before.Count);

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("invalid.json");

        await Assert.ThrowsAnyAsync<Exception>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var after = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(before.Count, after.Count);
        for (var i = 0; i < before.Count; i++)
        {
            AssertShipmentEqual(before[i], after[i]);
        }
    }

    [Fact]
    public async Task TC04_IdempotentSynchronization()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");

        // Refresh branch-001.json twice.
        Assert.Equal(2, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));
        Assert.Equal(2, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterDuplicateRefresh = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, afterDuplicateRefresh.Count);
        Assert.Equal(2, afterDuplicateRefresh.Select(s => (s.BranchCode, s.TrackingNumber)).Distinct().Count());

        // Refresh branch-001-update.json: updates TRACK-01, inserts TRACK-03, retains TRACK-02.
        env.Handler.Body = TestEnvironment.Fixture("branch-001-update.json");
        Assert.Equal(2, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterUpdate = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(3, afterUpdate.Count);
        Assert.Equal(3, afterUpdate.Select(s => (s.BranchCode, s.TrackingNumber)).Distinct().Count());

        var t1 = Assert.Single(afterUpdate, s => s.TrackingNumber == "TRACK-01");
        Assert.Equal("Delivered", t1.Status);
        Assert.Equal(DateTimeOffset.Parse("2026-11-12T10:00:00Z", CultureInfo.InvariantCulture), t1.LastUpdatedUtc);

        var t2 = Assert.Single(afterUpdate, s => s.TrackingNumber == "TRACK-02");
        Assert.Equal("InTransit", t2.Status);
        Assert.Equal(DateTimeOffset.Parse("2026-11-10T09:15:00Z", CultureInfo.InvariantCulture), t2.LastUpdatedUtc);

        var t3 = Assert.Single(afterUpdate, s => s.TrackingNumber == "TRACK-03");
        Assert.Equal("Iligan", t3.Origin);
        Assert.Equal("Butuan", t3.Destination);
        Assert.Equal("Exception", t3.Status);
        Assert.Equal(DateTimeOffset.Parse("2026-11-12T11:00:00Z", CultureInfo.InvariantCulture), t3.LastUpdatedUtc);

        // Refresh empty-001.json: must not delete any existing records.
        env.Handler.Body = TestEnvironment.Fixture("empty-001.json");
        Assert.Equal(0, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterEmpty = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(3, afterEmpty.Count);
    }

    [Fact]
    public async Task TC05_BranchIsolation()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");

        env.Handler.Body = TestEnvironment.Fixture("branch-002.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-002");

        var br001 = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, br001.Count);
        Assert.All(br001, s => Assert.Equal("BR-001", s.BranchCode));
        var br001Track1 = Assert.Single(br001, s => s.TrackingNumber == "TRACK-01");
        Assert.Equal("Cagayan de Oro", br001Track1.Origin);
        Assert.Equal("Pending", br001Track1.Status);

        var br002 = await env.Service.GetBranchAsync("BR-002");
        Assert.Single(br002);
        var br002Track1 = Assert.Single(br002, s => s.TrackingNumber == "TRACK-01");
        Assert.Equal("BR-002", br002Track1.BranchCode);
        Assert.Equal("Davao", br002Track1.Origin);
        Assert.Equal("Tagum", br002Track1.Destination);
        Assert.Equal("Delivered", br002Track1.Status);

        var sum1 = ShipmentReports.Summarize(br001);
        Assert.Equal(new ShipmentSummary(2, 1, 1, 0, 0), sum1);

        var sum2 = ShipmentReports.Summarize(br002);
        Assert.Equal(new ShipmentSummary(1, 0, 0, 1, 0), sum2);

        var vm = new MainViewModel(env.Service) { BranchCode = "BR-002" };
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Single(vm.VisibleShipments);
        Assert.Equal("BR-002", vm.VisibleShipments[0].BranchCode);
        Assert.Equal(1, vm.TotalCount);
        Assert.Equal(1, vm.DeliveredCount);
        Assert.Equal(0, vm.PendingCount);
    }

    [Fact]
    public async Task TC06_FilteringAndSummaryAccuracy()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");

        var vm = new MainViewModel(env.Service) { BranchCode = "BR-001" };
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.VisibleShipments.Count);
        Assert.Equal(2, vm.TotalCount);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal(1, vm.InTransitCount);
        Assert.Equal(0, vm.DeliveredCount);
        Assert.Equal(0, vm.ExceptionCount);

        vm.SelectedStatus = "InTransit";
        var filtered = Assert.Single(vm.VisibleShipments);
        Assert.Equal("TRACK-02", filtered.TrackingNumber);
        Assert.Equal(1, vm.VisibleCount);

        // Summary must still reflect the complete branch collection.
        Assert.Equal(2, vm.TotalCount);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal(1, vm.InTransitCount);
        Assert.Equal(0, vm.DeliveredCount);
        Assert.Equal(0, vm.ExceptionCount);

        vm.SelectedStatus = "All";
        Assert.Equal(2, vm.VisibleShipments.Count);
        Assert.Equal(["TRACK-01", "TRACK-02"], vm.VisibleShipments.Select(s => s.TrackingNumber).ToArray());
    }

    [Fact]
    public async Task TC07_CsvExportCorrectness()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"routewatch-export-{Guid.NewGuid():N}.csv");
        try
        {
            await using var env = new TestEnvironment();
            await env.Service.InitializeAsync();

            var payload = """
                {
                  "branchCode": "BR-001",
                  "shipments": [
                    {
                      "trackingNumber": "TRACK-01",
                      "branchCode": "BR-001",
                      "origin": "Cagayan de Oro",
                      "destination": "Valencia",
                      "status": "Pending",
                      "lastUpdatedUtc": "2026-11-10T08:30:00Z"
                    },
                    {
                      "trackingNumber": "TRACK-02",
                      "branchCode": "BR-001",
                      "origin": "Depot, North\nBay 2",
                      "destination": "Dock \"A\"",
                      "status": "InTransit",
                      "lastUpdatedUtc": "2026-11-10T09:15:00Z"
                    }
                  ]
                }
                """;
            env.Handler.Status = HttpStatusCode.OK;
            env.Handler.Body = payload;
            await env.Service.RefreshAsync("http://hublink.test", "BR-001");

            var vm = new MainViewModel(env.Service)
            {
                BranchCode = "BR-001",
                ChooseExportFileAsync = _ => Task.FromResult<string?>(tempFile)
            };
            await vm.LoadCommand.ExecuteAsync(null);
            vm.SelectedStatus = "InTransit";

            await vm.ExportCommand.ExecuteAsync(null);

            Assert.True(File.Exists(tempFile));
            var csvText = await File.ReadAllTextAsync(tempFile);
            var rows = ParseCsv(csvText);

            Assert.Equal(2, rows.Count);
            Assert.Equal(["TrackingNumber", "Origin", "Destination", "Status", "LastUpdatedUtc"], rows[0]);
            Assert.Equal(
                ["TRACK-02", "Depot, North\nBay 2", "Dock \"A\"", "InTransit", "2026-11-10T09:15:00Z"],
                rows[1]);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task TC08_PersistenceAcrossApplicationSessions()
    {
        var dbDir = Path.Combine(Path.GetTempPath(), $"routewatch-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dbDir);
        var dbPath = Path.Combine(dbDir, "shipments.db");
        var connStr = $"Data Source={dbPath};Pooling=False";

        try
        {
            // Session 1: initialize, fetch, and dispose service/client.
            {
                var options1 = new DbContextOptionsBuilder<ShipmentDb>().UseSqlite(connStr).Options;
                using var handler = new FakeHttpHandler
                {
                    Status = HttpStatusCode.OK,
                    Body = TestEnvironment.Fixture("branch-001.json")
                };
                using var client1 = new HttpClient(handler);
                var service1 = new ShipmentService(client1, options1);
                await service1.InitializeAsync();
                await service1.RefreshAsync("http://hublink.test", "BR-001");
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            // Session 2: new DbContextOptions and ShipmentService pointing to the same SQLite file.
            {
                var options2 = new DbContextOptionsBuilder<ShipmentDb>().UseSqlite(connStr).Options;
                using var client2 = new HttpClient(new FakeHttpHandler());
                var service2 = new ShipmentService(client2, options2);
                var persisted = await service2.GetBranchAsync("BR-001");

                Assert.Equal(2, persisted.Count);

                var t1 = Assert.Single(persisted, s => s.TrackingNumber == "TRACK-01");
                Assert.Equal("BR-001", t1.BranchCode);
                Assert.Equal("Cagayan de Oro", t1.Origin);
                Assert.Equal("Valencia", t1.Destination);
                Assert.Equal("Pending", t1.Status);
                Assert.Equal(DateTimeOffset.Parse("2026-11-10T08:30:00Z", CultureInfo.InvariantCulture), t1.LastUpdatedUtc);

                var t2 = Assert.Single(persisted, s => s.TrackingNumber == "TRACK-02");
                Assert.Equal("BR-001", t2.BranchCode);
                Assert.Equal("Depot, North", t2.Origin);
                Assert.Equal("Dock \"A\"", t2.Destination);
                Assert.Equal("InTransit", t2.Status);
                Assert.Equal(DateTimeOffset.Parse("2026-11-10T09:15:00Z", CultureInfo.InvariantCulture), t2.LastUpdatedUtc);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dbDir)) Directory.Delete(dbDir, true);
        }
    }
}
