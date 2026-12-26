using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Tests.Core;

public sealed class RepositoryServiceTests : IDisposable
{
    private readonly string _tempDir;

    public RepositoryServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "OneSCCTest_Repos_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    [Fact]
    public async Task ServerInventory_RefreshReplacesRowsAndRejectsStaleOrForeignData()
    {
        var file = Path.Combine(_tempDir, "repo-live.json");
        var config = Options.Create(new ConsoleConfig
        {
            Repositories = new RepositoriesConfig { LiveFile = file, ServerHost = "repo.example.org" }
        });
        var service = new RepositoryService(config, new DataPaths(_tempDir), NullLogger<RepositoryService>.Instance);
        void Export(string name, int minutes = 0, string host = "repo.example.org") =>
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new
            {
                Host = host, CheckedAt = DateTimeOffset.UtcNow.AddMinutes(minutes),
                Items = new[] { new { Repository = name, Port = 1542, Host = host, ShortAddress = $"https://{host}/{name}" } }
            }));
        Export("one");
        (await service.RefreshAsync()).Items.Single().Repository.Should().Be("one");
        Export("two");
        (await service.RefreshAsync()).Items.Single().PreferredAddress.Should().Be("https://repo.example.org/two");
        Export("stale", -11);
        (await service.RefreshAsync()).Warning.Should().BeTrue();
        Export("foreign", 0, "another.example.org");
        (await service.RefreshAsync()).SourceKind.Should().NotBe("live");
    }

    [Fact]
    public void Current_WhenDisabled_ReturnsDisabledReport()
    {
        var config = Options.Create(new ConsoleConfig
        {
            Repositories = new RepositoriesConfig { Enabled = false }
        });
        var paths = new DataPaths(_tempDir);
        var service = new RepositoryService(config, paths, NullLogger<RepositoryService>.Instance);

        var report = service.Current;

        report.Enabled.Should().BeFalse();
        report.Items.Should().BeEmpty();
    }

    [Fact]
    public void Current_WithValidCsv_ParsesCorrectly()
    {
        string csvFile = Path.Combine(_tempDir, "repo-test.csv");
        string csvContent = "Хранилище;Платформа;Новый адрес (публикация);Старый адрес (crserver);Изменено;Примечание\r\n"
                          + "ERP_PROD;8.3.24;https://git.corp.local/repo/erp;tcp://app01:1542/erp;2026-03-15T12:00:00;Основная база ERP\r\n"
                          + "ZUP_DEV;8.3.22;https://git.corp.local/repo/zup;;;ЗУП разработка\r\n";
        File.WriteAllText(csvFile, csvContent);

        var config = Options.Create(new ConsoleConfig
        {
            Repositories = new RepositoriesConfig
            {
                Enabled = true,
                CsvPath = csvFile
            }
        });
        var paths = new DataPaths(_tempDir);
        var service = new RepositoryService(config, paths, NullLogger<RepositoryService>.Instance);

        var report = service.Current;

        report.Enabled.Should().BeTrue();
        report.Items.Should().HaveCount(2);

        var erp = report.Items[0];
        erp.Name.Should().Be("ERP_PROD");
        erp.Platform.Should().Be("8.3.24");
        erp.NewAddress.Should().Be("https://git.corp.local/repo/erp");
        erp.OldAddress.Should().Be("tcp://app01:1542/erp");
        erp.Note.Should().Be("Основная база ERP");

        var zup = report.Items[1];
        zup.Name.Should().Be("ZUP_DEV");
        zup.Platform.Should().Be("8.3.22");
    }

    [Fact]
    public async Task RefreshAsync_ReloadsDataFromDisk()
    {
        string csvFile = Path.Combine(_tempDir, "repo-dyn.csv");
        await File.WriteAllTextAsync(csvFile, "Хранилище;Платформа;Новый адрес (публикация);Старый адрес (crserver);Изменено;Примечание\r\nItem1;8.3;;;;\r\n");

        var config = Options.Create(new ConsoleConfig
        {
            Repositories = new RepositoriesConfig
            {
                Enabled = true,
                CsvPath = csvFile
            }
        });
        var paths = new DataPaths(_tempDir);
        var service = new RepositoryService(config, paths, NullLogger<RepositoryService>.Instance);

        var report1 = service.Current;
        report1.Items.Should().HaveCount(1);

        // Update file
        await File.WriteAllTextAsync(csvFile, "Хранилище;Платформа;Новый адрес (публикация);Старый адрес (crserver);Изменено;Примечание\r\nItem1;8.3;;;;\r\nItem2;8.3;;;;\r\n");

        var report2 = await service.RefreshAsync();
        report2.Items.Should().HaveCount(2);
        service.Current.Items.Should().HaveCount(2);
    }
    [Fact]
    public async Task RefreshAsync_PrefersExportAndUsesSnapshotWhenExportDisappears()
    {
        string snapshot = Path.Combine(_tempDir, "repositories");
        string export = Path.Combine(_tempDir, "export");
        Directory.CreateDirectory(snapshot);
        Directory.CreateDirectory(export);
        const string header = "Repository;OldAddress;NewAddress;ShortAddress;Directory\r\n";
        await File.WriteAllTextAsync(Path.Combine(snapshot, "repo-addresses.csv"),
            header + "Backup;tcp://repo:2042/Backup;;;E:/backup\r\n");
        string exportFile = Path.Combine(export, "repo-addresses.csv");
        await File.WriteAllTextAsync(exportFile, header +
            "Current;tcp://repo:2042/Current;https://repo/2042/storage.1ccr/Current;https://repo/Current;E:/active\r\n");
        var timestamp = new DateTime(2026, 10, 9, 10, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(exportFile, timestamp);

        var config = Options.Create(new ConsoleConfig
        {
            Repositories = new RepositoriesConfig { DirectoryPath = export }
        });
        var service = new RepositoryService(config, new DataPaths(_tempDir), NullLogger<RepositoryService>.Instance);

        service.Current.SourceKind.Should().Be("export");
        service.Current.SourceUpdatedAt.Should().Be(new DateTimeOffset(timestamp));
        var row = service.Current.Items.Should().ContainSingle().Subject;
        row.Name.Should().Be("Current");
        row.PreferredAddress.Should().Be("https://repo/Current");
        row.Directory.Should().Be("E:/active");

        // An export with recognized headers and no rows is an actual empty inventory.
        await File.WriteAllTextAsync(exportFile, header);
        (await service.RefreshAsync()).Items.Should().BeEmpty();

        File.Delete(exportFile);
        var fallback = await service.RefreshAsync();
        fallback.SourceKind.Should().Be("snapshot");
        fallback.Items.Should().ContainSingle().Which.PreferredAddress.Should().BeEmpty();
    }

    [Fact]
    public void Current_WithConfiguredShortAddressBase_UsesItOnlyForLegacyExportsOnThatHost()
    {
        string file = Path.Combine(_tempDir, "legacy.csv");
        File.WriteAllText(file, "Repository;OldAddress;NewAddress\r\n" +
            "App space;tcp://repo:2042/App space;https://repo/2042/storage.1ccr/App space\r\n" +
            "Other;tcp://other:2042/Other;https://other/2042/storage.1ccr/Other\r\n");
        var config = Options.Create(new ConsoleConfig
        {
            Repositories = new RepositoriesConfig { CsvFile = file, ShortAddressBaseUrl = "https://repo" }
        });
        var service = new RepositoryService(config, new DataPaths(_tempDir), NullLogger<RepositoryService>.Instance);

        service.Current.Items[0].PreferredAddress.Should().Be("https://repo/App%20space");
        service.Current.Items[1].PreferredAddress.Should().Be("https://other/2042/storage.1ccr/Other");
    }

}
