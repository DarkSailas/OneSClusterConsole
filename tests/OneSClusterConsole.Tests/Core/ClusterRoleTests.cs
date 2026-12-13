using FluentAssertions;
using OneSClusterConsole.Core.Models;
using Xunit;

namespace OneSClusterConsole.Tests.Core;

public class ClusterRoleTests
{
    [Fact]
    public void RoleForCluster_ClusterOperatorAndServerViewer_ReturnsHighestMatchingRole()
    {
        var server = Server("srv-1c", "PROD");
        var user = new ConsoleUser(
            "S-1-5-21-1",
            @"CORP\user",
            ConsoleRole.Operator,
            Scopes:
            [
                new AccessScope(ConsoleRole.Operator, [], [server.Key], ["buh"]),
                new AccessScope(ConsoleRole.Viewer, ["PROD"], [], [])
            ]);

        var buhClusterId = Guid.NewGuid();
        var zupClusterId = Guid.NewGuid();

        user.RoleForCluster(server, buhClusterId, "buh").Should().Be(ConsoleRole.Operator);
        user.CanAccessCluster(server, buhClusterId, "buh").Should().BeTrue();
        user.RoleForCluster(server, zupClusterId, "zup").Should().Be(ConsoleRole.Viewer);
        user.CanAccessCluster(server, zupClusterId, "zup").Should().BeTrue();
    }

    [Fact]
    public void RoleForCluster_ClusterScopeForAnotherServer_DoesNotApply()
    {
        var currentServer = Server("srv-1c-prod", "PROD");
        var user = new ConsoleUser(
            "S-1-5-21-2",
            @"CORP\user",
            ConsoleRole.Operator,
            Scopes:
            [
                new AccessScope(ConsoleRole.Operator, [], ["srv-1c-dev"], ["buh"])
            ]);

        var clusterId = Guid.NewGuid();

        user.RoleForCluster(currentServer, clusterId, "buh").Should().Be(ConsoleRole.None);
        user.CanAccessCluster(currentServer, clusterId, "buh").Should().BeFalse();
    }

    [Fact]
    public void RoleForCluster_SuperAdmin_ReturnsAdmin()
    {
        var server = Server("srv-1c", "PROD");
        var user = new ConsoleUser(
            "S-1-5-21-3",
            @"CORP\admin",
            ConsoleRole.None,
            IsSuperAdmin: true,
            Scopes: []);

        var clusterId = Guid.NewGuid();

        user.RoleForCluster(server, clusterId, "buh").Should().Be(ConsoleRole.Admin);
        user.CanAccessCluster(server, clusterId, "buh").Should().BeTrue();
    }

    [Fact]
    public void RoleForCluster_NullScopes_ReturnsUserRole()
    {
        var server = Server("srv-1c", "PROD");
        var user = new ConsoleUser(
            "S-1-5-21-4",
            @"CORP\operator",
            ConsoleRole.Operator,
            Scopes: null);

        var clusterId = Guid.NewGuid();

        user.RoleForCluster(server, clusterId, "buh").Should().Be(ConsoleRole.Operator);
        user.CanAccessCluster(server, clusterId, "buh").Should().BeTrue();
    }

    [Fact]
    public void RoleForCluster_MatchingAlias_AppliesScope()
    {
        var server = Server("srv-1c", "PROD");
        var user = new ConsoleUser(
            "S-1-5-21-5",
            @"CORP\user",
            ConsoleRole.Operator,
            Scopes:
            [
                new AccessScope(ConsoleRole.Operator, ["PROD"], [], ["BUH Production"])
            ]);

        var clusterId = Guid.NewGuid();

        user.RoleForCluster(server, clusterId, "cluster-01", "buh production").Should().Be(ConsoleRole.Operator);
        user.CanAccessCluster(server, clusterId, "cluster-01", "buh production").Should().BeTrue();
    }

    [Fact]
    public void ServerRoleFor_ClusterLimitedAdmin_DoesNotGrantServerAdmin()
    {
        var server = Server("srv-1c", "PROD");
        var user = new ConsoleUser(
            "S-1-5-21-1",
            @"CORP\user",
            ConsoleRole.Admin,
            Scopes:
            [
                new AccessScope(ConsoleRole.Admin, [], [server.Key], ["buh"]),
                new AccessScope(ConsoleRole.Viewer, ["PROD"], [], [])
            ]);

        user.RoleFor(server).Should().Be(ConsoleRole.Admin);
        user.ServerRoleFor(server).Should().Be(ConsoleRole.Viewer);
        user.RoleForCluster(server, Guid.NewGuid(), "buh").Should().Be(ConsoleRole.Admin);
    }

    [Fact]
    public void ServerRoleFor_ServerWideScopeOrSuperAdmin_ReturnsRole()
    {
        var server = Server("srv-1c", "PROD");
        new ConsoleUser("S-1", "op", ConsoleRole.Operator, Scopes: [new AccessScope(ConsoleRole.Operator, ["PROD"], [], [])])
            .ServerRoleFor(server).Should().Be(ConsoleRole.Operator);
        new ConsoleUser("S-2", "sa", ConsoleRole.Admin, IsSuperAdmin: true, Scopes: [])
            .ServerRoleFor(server).Should().Be(ConsoleRole.Admin);
        new ConsoleUser("S-3", "all", ConsoleRole.Operator)
            .ServerRoleFor(server).Should().Be(ConsoleRole.Operator);
    }

    private static RasServerEntry Server(string host, string group) => new()
    {
        Host = host,
        Port = 1545,
        Group = group
    };
}
