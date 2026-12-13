using Microsoft.Extensions.Logging.Abstractions;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Services;
using Xunit;

namespace OneSClusterConsole.Tests.Core;

public sealed class SqlHostResolverTests
{
    [Theory]
    [InlineData("lab-s-sql07.example.int", "lab-s-sql07")]
    [InlineData("lab-s-sql07.example.int:1433", "lab-s-sql07:1433")]
    [InlineData("tcp:lab-s-sql07.example.int", "lab-s-sql07")]
    [InlineData("sql-1c-demohr_UU.service.consul", "sql-1c-demohr_uu")]
    [InlineData("TEST-S-SQL01", "test-s-sql01")]
    [InlineData("some-server.sub.domain.local", "some-server")]
    public void NormalizeServerName_ReturnsCleanName(string input, string expected)
    {
        string actual = ServerNameHelper.NormalizeServerName(input);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("host\\INSTANCE", "host", "\\INSTANCE")]
    [InlineData("host,1433", "host", ",1433")]
    [InlineData("host:5432", "host", ":5432")]
    [InlineData("tcp:host:1433", "host", ":1433")]
    [InlineData("simple-host", "simple-host", "")]
    public void SplitServer_SplitsCorrectly(string input, string expectedHost, string expectedSuffix)
    {
        var (host, suffix) = SqlHostResolver.SplitServer(input);
        Assert.Equal(expectedHost, host);
        Assert.Equal(expectedSuffix, suffix);
    }

    [Fact]
    public async Task ResolveAsync_ConsulService_ResolvesToPhysicalMachine()
    {
        var fakeConsul = new FakeConsulService(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["sql-1c-demohr_UU"] = "lab-s-sql07.example.int",
            ["sql-1c-UPP"] = "lab-s-sql01.example.int"
        });

        var resolver = new SqlHostResolver(fakeConsul, NullLogger<SqlHostResolver>.Instance);

        string resolved = await resolver.ResolveAsync("sql-1c-demohr_UU.service.consul");
        Assert.Equal("lab-s-sql07", resolved);

        string withInstance = await resolver.ResolveAsync("sql-1c-UPP.service.consul\\inst1");
        Assert.Equal("lab-s-sql01\\inst1", withInstance);
    }

    [Fact]
    public async Task ResolveAsync_NonConsulHost_NormalizesDirectly()
    {
        var fakeConsul = new FakeConsulService([]);
        var resolver = new SqlHostResolver(fakeConsul, NullLogger<SqlHostResolver>.Instance);

        string resolved = await resolver.ResolveAsync("lab-s-sql07.example.int");
        Assert.Equal("lab-s-sql07", resolved);
    }

    private sealed class FakeConsulService(Dictionary<string, string> mappings) : IConsulService
    {
        public Task<string?> GetServiceAddressAsync(string serviceName, CancellationToken cancellationToken = default)
        {
            mappings.TryGetValue(serviceName, out var address);
            return Task.FromResult(address);
        }
    }
}
