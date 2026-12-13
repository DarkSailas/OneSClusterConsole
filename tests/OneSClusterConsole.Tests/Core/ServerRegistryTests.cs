using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Tests.Core;

public class ServerRegistryTests
{
    [Fact]
    public async Task Save_RenameToExistingAddress_IsRejected()
    {
        await using var data = new TestData();
        await data.Registry.SaveAsync(new RasServerEntry { Host = "app01", Port = 1545 });
        await data.Registry.SaveAsync(new RasServerEntry { Host = "app02", Port = 1545 });

        var act = () => data.Registry.SaveAsync(new RasServerEntry { Host = "APP01", Port = 1545 }, originalKey: "app02:1545");

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await data.Registry.GetAllAsync()).Select(s => s.Key).Should().Equal("app01:1545", "app02:1545");
    }

    [Fact]
    public async Task Save_UpdatesDescriptionAndRemoveDeletes()
    {
        await using var data = new TestData();
        await data.Registry.SaveAsync(new RasServerEntry { Host = " app01 ", Port = 1545, Description = "old" });

        await data.Registry.SaveAsync(new RasServerEntry { Host = "app01", Port = 1545, Description = "new" });
        (await data.Registry.FindAsync("APP01:1545"))!.Description.Should().Be("new");

        (await data.Registry.RemoveAsync("app01:1545")).Should().BeTrue();
        (await data.Registry.GetAllAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("", 1545)]
    [InlineData("app 01", 1545)]
    [InlineData("app01", 0)]
    [InlineData("app01", 70000)]
    public async Task Save_InvalidAddress_Throws(string host, int port)
    {
        await using var data = new TestData();
        var act = () => data.Registry.SaveAsync(new RasServerEntry { Host = host, Port = port });
        await act.Should().ThrowAsync<ArgumentException>();
    }
}
