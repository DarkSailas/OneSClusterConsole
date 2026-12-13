using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;

namespace OneSClusterConsole.Tests.Core;

public class CredentialStoreTests
{
    private static readonly Guid Cluster = Guid.NewGuid();

    [Fact]
    public async Task SavedCredentials_AreEncryptedOnDisk()
    {
        await using var data = new TestData();
        var key = new CredentialKey("app01:1545", CredentialScope.Cluster, Cluster);

        await data.Credentials.SaveAsync(TestData.Admin, key, new RasCredentials("cluster-admin", "P@ssw0rd-very-secret"));

        string file = Directory.GetFiles(data.Paths.CredentialsDirectory).Single();
        string content = await File.ReadAllTextAsync(file);
        content.Should().NotContain("P@ssw0rd-very-secret").And.NotContain("cluster-admin");
        (await data.Credentials.GetAsync(TestData.Admin, key)).Should().Be(new RasCredentials("cluster-admin", "P@ssw0rd-very-secret"));
    }

    [Fact]
    public async Task Credentials_AreIsolatedBetweenUsers()
    {
        await using var data = new TestData();
        var key = new CredentialKey("app01:1545", CredentialScope.Cluster, Cluster);
        await data.Credentials.SaveAsync(TestData.Admin, key, new RasCredentials("admin", "1"));

        (await data.Credentials.GetAsync(TestData.Operator, key)).Should().BeNull();

        // Даже подложенный чужой файл не расшифровывается: назначение защиты привязано к SID.
        string adminFile = Directory.GetFiles(data.Paths.CredentialsDirectory).Single();
        File.Copy(adminFile, Path.Combine(data.Paths.CredentialsDirectory, TestData.Operator.Sid + ".json"));
        (await data.Credentials.GetAsync(TestData.Operator, key)).Should().BeNull();
    }

    [Fact]
    public async Task GetForCluster_ReturnsClusterAndInfobaseEntriesOnly()
    {
        await using var data = new TestData();
        var infobase = Guid.NewGuid();
        await data.Credentials.SaveAsync(TestData.Admin, new CredentialKey("app01:1545", CredentialScope.Cluster, Cluster), new RasCredentials("c", "1"));
        await data.Credentials.SaveAsync(TestData.Admin, new CredentialKey("APP01:1545", CredentialScope.Infobase, Cluster, infobase), new RasCredentials("i", "2"));
        await data.Credentials.SaveAsync(TestData.Admin, new CredentialKey("app01:1545", CredentialScope.Cluster, Guid.NewGuid()), new RasCredentials("other", "3"));
        await data.Credentials.SaveAsync(TestData.Admin, new CredentialKey("app02:1545", CredentialScope.Cluster, Cluster), new RasCredentials("other-server", "4"));

        var found = await data.Credentials.GetForClusterAsync(TestData.Admin, "app01:1545", Cluster);

        found.Select(f => f.Credentials.User).Should().BeEquivalentTo(["c", "i"]);
        found.Single(f => f.Key.Scope == CredentialScope.Infobase).Key.InfobaseId.Should().Be(infobase);
    }

    [Fact]
    public async Task Remove_DeletesEntry()
    {
        await using var data = new TestData();
        var key = new CredentialKey("app01:1545", CredentialScope.Agent);
        await data.Credentials.SaveAsync(TestData.Admin, key, new RasCredentials("agent", "1"));

        (await data.Credentials.RemoveAsync(TestData.Admin, key)).Should().BeTrue();
        (await data.Credentials.GetAsync(TestData.Admin, key)).Should().BeNull();
    }
}
