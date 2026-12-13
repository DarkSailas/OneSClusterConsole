using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Tests.Core;

public class ClusterDiscoveryTests
{
    private static OneSWindowsService Ras(string host, int port, int agentPort, string state = "Running") => new()
    {
        Host = host, Name = $"1C:Enterprise RAS {port}", Kind = OneSServiceKind.Ras, State = state, Port = port, AgentAddress = $"{host}:{agentPort}",
    };

    private static OneSWindowsService Agent(string host, int port) => new()
    {
        Host = host, Name = $"1C:Enterprise Server Agent {port}", Kind = OneSServiceKind.Agent, State = "Running", Port = port,
    };

    private static ClusterDiscoveryService Create(TestData data, params DiscoveryHost[] hosts) =>
        new(data.WindowsServices, data.Registry,
            Options.Create(new ConsoleConfig { Discovery = new DiscoveryConfig { Servers = [.. hosts], ProbeRasPorts = [1545, 9010] } }),
            NullLogger<ClusterDiscoveryService>.Instance);

    [Fact]
    public async Task Run_AddsRasServersFromWmi_WithEnvironmentAsGroup()
    {
        await using var data = new TestData();
        data.WindowsServices.Services.AddRange([Ras("app01", 1545, 1540), Agent("app01", 1540), Ras("app02", 2545, 2540), Agent("app02", 2540)]);
        var discovery = Create(data, new DiscoveryHost { Host = "app01", Environment = "PROD" }, new DiscoveryHost { Host = "app02", Environment = "DEV" },
            new DiscoveryHost { Host = "APP01", Environment = "PROD" });

        var report = await discovery.RunAsync();

        Assert.Equal(2, report.Added);
        Assert.Equal(2, report.Hosts.Count);
        Assert.All(report.Hosts, h => Assert.Equal(DiscoveryHostStatus.Ok, h.Status));
        var all = await data.Registry.GetAllAsync();
        Assert.Contains(all, e => e.Key == "app01:1545" && e.Group == "PROD" && e.Discovered);
        Assert.Contains(all, e => e.Key == "app02:2545" && e.Group == "DEV");
        Assert.Same(report, discovery.LastReport);
    }

    [Fact]
    public async Task Run_Twice_DoesNotDuplicateAndKeepsManualEntry()
    {
        await using var data = new TestData();
        await data.Registry.SaveAsync(new RasServerEntry { Host = "app01", Port = 1545, Description = "ручная" });
        data.WindowsServices.Services.AddRange([Ras("app01", 1545, 1540), Agent("app01", 1540)]);
        var discovery = Create(data, new DiscoveryHost { Host = "app01", Environment = "PROD" });

        var first = await discovery.RunAsync();
        var second = await discovery.RunAsync();

        Assert.Equal((0, 1), (first.Added, first.Updated));
        Assert.Equal((0, 0), (second.Added, second.Updated));
        var entry = Assert.Single(await data.Registry.GetAllAsync());
        Assert.Equal("ручная", entry.Description);
        Assert.Equal("PROD", entry.Group);
    }

    [Fact]
    public async Task Run_AfterRemovingDiscoveredServer_DoesNotAddItAgainUntilSavedManually()
    {
        await using var data = new TestData();
        data.WindowsServices.Services.AddRange([Ras("app01", 1545, 1540), Agent("app01", 1540)]);
        var discovery = Create(data, new DiscoveryHost { Host = "app01", Environment = "PROD" });

        await discovery.RunAsync();
        Assert.True(await data.Registry.RemoveAsync("app01:1545"));
        var again = await discovery.RunAsync();

        Assert.Equal(0, again.Added);
        Assert.Empty(await data.Registry.GetAllAsync());

        // Исключение переживает перезапуск, а ручное добавление его снимает.
        var reloaded = new ServerRegistry(data.Paths, NullLogger<ServerRegistry>.Instance);
        Assert.Equal((0, 0), await reloaded.MergeDiscoveredAsync([new RasServerEntry { Host = "app01", Port = 1545 }]));
        await reloaded.SaveAsync(new RasServerEntry { Host = "app01", Port = 1545 });
        await reloaded.RemoveAsync("app01:1545");
        Assert.Equal((1, 0), await reloaded.MergeDiscoveredAsync([new RasServerEntry { Host = "app01", Port = 1545 }]));
    }

    [Fact]
    public async Task DiscoverHost_SkipsDisabledRas()
    {
        await using var data = new TestData();
        data.WindowsServices.Services.AddRange([Ras("app06", 1545, 1540) with { StartMode = "Disabled", State = "Stopped" }, Agent("app06", 1540)]);
        var discovery = Create(data);

        var result = await discovery.DiscoverHostAsync("app06", "PROD", CancellationToken.None);

        Assert.Empty(result.RasPorts);
        Assert.Equal(DiscoveryHostStatus.Warning, result.Status);
        Assert.Contains("отключена", result.Message);
    }

    [Fact]
    public async Task Run_WhileRunning_ThrowsAlreadyRunning()
    {
        await using var data = new TestData();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        data.WindowsServices.UnreachableHosts.Add("app07");
        var discovery = Create(data, new DiscoveryHost { Host = "app07", Environment = "PROD" });
        discovery.PortProbe = (_, _, _) => gate.Task;

        var first = discovery.RunAsync();
        await Assert.ThrowsAsync<DiscoveryAlreadyRunningException>(() => discovery.RunAsync());
        gate.SetResult(false);
        await first;
    }

    [Fact]
    public async Task DiscoverHost_WarnsAboutStoppedRasAndAgentWithoutRas()
    {
        await using var data = new TestData();
        data.WindowsServices.Services.AddRange([Ras("app03", 1545, 1540, "Stopped"), Agent("app03", 1540), Agent("app03", 2540)]);
        var discovery = Create(data);

        var result = await discovery.DiscoverHostAsync("app03", "PROD", CancellationToken.None);

        Assert.Equal(DiscoveryHostStatus.Warning, result.Status);
        Assert.Equal([1545], result.RasPorts);
        Assert.Equal([1540, 2540], result.AgentPorts);
        Assert.Contains("Stopped", result.Message);
        Assert.Contains("2540", result.Message);
    }

    [Fact]
    public async Task DiscoverHost_WmiUnavailable_FallsBackToTcpProbe()
    {
        await using var data = new TestData();
        data.WindowsServices.UnreachableHosts.Add("app04");
        var discovery = Create(data);
        discovery.PortProbe = (_, port, _) => Task.FromResult(port == 9010);

        var result = await discovery.DiscoverHostAsync("app04", "PROD", CancellationToken.None);

        Assert.Equal("TCP", result.Method);
        Assert.Equal(DiscoveryHostStatus.Warning, result.Status);
        Assert.Equal([9010], result.RasPorts);
    }

    [Fact]
    public async Task DiscoverHost_NothingReachable_IsError()
    {
        await using var data = new TestData();
        data.WindowsServices.UnreachableHosts.Add("app05");
        var discovery = Create(data);
        discovery.PortProbe = (_, _, _) => Task.FromResult(false);

        var result = await discovery.DiscoverHostAsync("app05", "DEV", CancellationToken.None);

        Assert.Equal(DiscoveryHostStatus.Error, result.Status);
        Assert.Empty(result.RasPorts);
    }
}
