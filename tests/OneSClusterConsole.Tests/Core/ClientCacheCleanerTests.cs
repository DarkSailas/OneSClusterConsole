using OneSClusterConsole.Core.Helpers;

namespace OneSClusterConsole.Tests.Core;

public sealed class ClientCacheCleanerTests : IDisposable
{
    private readonly string _profile = Path.Combine(Path.GetTempPath(), "OneSCacheTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Clear_RemovesGuidAndSnccntxInBothRoots_PreservesSettings()
    {
        foreach (string location in new[] { "Local", "Roaming" })
        {
            string root = Path.Combine(_profile, "AppData", location, "1C", "1cv8");
            foreach (string name in new[] { Guid.NewGuid().ToString(), "snccntx123", "settings" })
            {
                string folder = Path.Combine(root, name);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "data"), "test");
            }
            File.WriteAllText(Path.Combine(root, "ibases.v8i"), "test");
        }

        var result = ClientCacheCleaner.Clear(_profile);

        result.Cleared.Should().BeTrue();
        result.RemovedFolders.Should().Be(4);
        foreach (string location in new[] { "Local", "Roaming" })
        {
            string root = Path.Combine(_profile, "AppData", location, "1C", "1cv8");
            Directory.GetDirectories(root).Should().ContainSingle().Which.Should().EndWith("settings");
            File.Exists(Path.Combine(root, "ibases.v8i")).Should().BeTrue();
        }
    }

    [Fact]
    public void Clear_LockedFile_ReportsPartialFailureAndContinuesOtherRoot()
    {
        string local = Path.Combine(_profile, "AppData", "Local", "1C", "1cv8", "snccntx1");
        string roaming = Path.Combine(_profile, "AppData", "Roaming", "1C", "1cv8", "snccntx2");
        Directory.CreateDirectory(local);
        Directory.CreateDirectory(roaming);
        using var locked = new FileStream(Path.Combine(local, "locked"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var result = ClientCacheCleaner.Clear(_profile);

        result.Cleared.Should().BeFalse();
        result.RemovedFolders.Should().Be(1);
        Directory.Exists(roaming).Should().BeFalse();
        result.Message.Should().Contain("Local/snccntx1");
    }

    public void Dispose()
    {
        // Путь создаётся только этим тестом внутри Temp/OneSCacheTests.
        if (Directory.Exists(_profile)) Directory.Delete(_profile, true);
    }
}
