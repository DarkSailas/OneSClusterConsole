using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;
using OneSClusterConsole.Tests.Ras;

namespace OneSClusterConsole.Tests.Web;

public class ApiTests
{
    private static readonly Guid ClusterId = Guid.Parse("2d4d964d-f65c-4867-9373-51d86088a8c4");
    private static readonly Guid OtherClusterId = Guid.Parse("2d4d964d-f65c-4867-9373-51d86088a8c5");
    private static readonly Guid InfobaseId = Guid.Parse("0ffc4bc1-e541-4e1e-b3e8-4947845fe022");
    private static readonly Guid OtherInfobaseId = Guid.Parse("0ffc4bc1-e541-4e1e-b3e8-4947845fe023");
    private static readonly Guid SessionId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static readonly Guid OtherSessionId = Guid.Parse("11111111-2222-3333-4444-555555555556");
    private static readonly Guid ConnectionId = Guid.Parse("33333333-2222-3333-4444-555555555555");
    private static readonly Guid ProcessId = Guid.Parse("44444444-2222-3333-4444-555555555555");

    /// <summary>Кластер с администратором admin/secret, одной базой и одним сеансом.</summary>
    private sealed class FakeCluster
    {
        private volatile bool _authenticated;
        public int Terminated;
        public bool IncludeSecondCluster { get; init; }
        public bool IncludeSecondInfobase { get; init; }
        public bool IncludeScopedSession { get; init; }

        public FakeReply Handle(FakeRequest request)
        {
            switch (request.Type)
            {
                case RasMessageType.GetClustersRequest:
                    return new FakeReply.Message(RasMessageType.GetClustersResponse, FakeRasServer.Body(w =>
                    {
                        w.WriteSize(IncludeSecondCluster ? 2 : 1);
                        RasSerializer.WriteCluster(w, new ClusterInfo { Id = ClusterId, Name = "Кластер 1С", Host = "app14", Port = 2541 }, 10);
                        if (IncludeSecondCluster)
                            RasSerializer.WriteCluster(w, new ClusterInfo { Id = OtherClusterId, Name = "Другой кластер", Host = "app14", Port = 3541 }, 10);
                    }));
                case RasMessageType.GetAgentVersionRequest:
                    return new FakeReply.Message(RasMessageType.GetAgentVersionResponse, FakeRasServer.Body(w => w.WriteString("8.3.27.1936")));
                case RasMessageType.AuthenticateClusterRequest:
                    var reader = new RasReader(request.Body);
                    reader.ReadUuid();
                    _authenticated = reader.ReadString() == "admin" & reader.ReadString() == "secret";
                    return new FakeReply.Void();
            }

            if (!_authenticated)
            {
                return new FakeReply.Error("Администратор кластера не аутентифицирован");
            }

            return request.Type switch
            {
                RasMessageType.GetClusterAdminsRequest => new FakeReply.Message(RasMessageType.GetClusterAdminsResponse, FakeRasServer.Body(w => w.WriteSize(0))),
                RasMessageType.GetClusterInfoRequest => new FakeReply.Message(RasMessageType.GetClusterInfoResponse, FakeRasServer.Body(w =>
                    RasSerializer.WriteCluster(w, new ClusterInfo { Id = ClusterId, Name = "Кластер 1С", Host = "app14", Port = 2541 }, 10))),
                RasMessageType.GetInfobasesShortRequest => new FakeReply.Message(RasMessageType.GetInfobasesShortResponse, FakeRasServer.Body(w =>
                {
                    w.WriteSize(IncludeSecondInfobase ? 2 : 1);
                    RasSerializer.WriteInfobaseSummary(w, new InfobaseSummary { Id = InfobaseId, Name = "erp_prod", Description = "ERP" }, 10);
                    if (IncludeSecondInfobase)
                        RasSerializer.WriteInfobaseSummary(w, new InfobaseSummary { Id = OtherInfobaseId, Name = "another_base" }, 10);
                })),
                RasMessageType.GetInfobaseInfoRequest => new FakeReply.Message(RasMessageType.GetInfobaseInfoResponse, FakeRasServer.Body(w =>
                    RasSerializer.WriteInfobase(w, new InfobaseInfo { Id = InfobaseId, Name = "erp_prod" }, 10))),
                RasMessageType.GetInfobaseSessionsRequest => new FakeReply.Message(RasMessageType.GetInfobaseSessionsResponse,
                    FakeRasServer.Body(w =>
                    {
                        w.WriteSize(IncludeScopedSession ? 1 : 0);
                        if (IncludeScopedSession) WriteSession(w, SessionId, InfobaseId);
                    })),
                RasMessageType.GetInfobaseConnectionsShortRequest => new FakeReply.Message(RasMessageType.GetInfobaseConnectionsShortResponse,
                    FakeRasServer.Body(w =>
                    {
                        w.WriteSize(1);
                        w.WriteUuid(ConnectionId);
                        w.WriteString("1CV8");
                        w.WriteInt(0);
                        w.WriteTime(DateTime.MinValue);
                        w.WriteInt(1);
                        w.WriteString("test");
                        w.WriteUuid(InfobaseId);
                        w.WriteUuid(ProcessId);
                        w.WriteInt(1);
                    })),
                RasMessageType.InterruptCurrentServerCallRequest or RasMessageType.DisconnectRequest or RasMessageType.UpdateInfobaseRequest => new FakeReply.Void(),
                RasMessageType.GetSessionsRequest => new FakeReply.Message(RasMessageType.GetSessionsResponse, FakeRasServer.Body(w =>
                {
                    w.WriteSize(0);
                })),
                RasMessageType.TerminateSessionRequest => Terminate(),
                _ => new FakeReply.Error($"unexpected {request.Type}"),
            };
        }

        private static void WriteSession(RasWriter writer, Guid id, Guid baseId)
        {
            writer.WriteUuid(id);
            writer.WriteString("1CV8");
            writer.WriteInt(0);
            writer.WriteInt(0);
            writer.WriteLong(0);
            writer.WriteLong(0);
            writer.WriteInt(0);
            writer.WriteLong(0);
            writer.WriteUuid(ConnectionId);
            writer.WriteLong(0);
            writer.WriteLong(0);
            writer.WriteString("");
            writer.WriteInt(0);
            writer.WriteTime(DateTime.MinValue);
            for (int index = 0; index < 4; index++) writer.WriteInt(0);
            writer.WriteLong(0);
            writer.WriteLong(0);
            writer.WriteString("test");
            writer.WriteUuid(baseId);
            writer.WriteTime(DateTime.MinValue);
            writer.WriteBool(false);
            writer.WriteInt(0);
            writer.WriteInt(0);
            writer.WriteSize(0);
            writer.WriteString("ru");
            writer.WriteUuid(ProcessId);
            writer.WriteInt(1);
            writer.WriteTime(DateTime.MinValue);
            writer.WriteString("example-user");
            for (int index = 0; index < 9; index++) writer.WriteLong(0);
            writer.WriteInt(0);
            writer.WriteLong(0);
            writer.WriteInt(0);
            writer.WriteString("");
            for (int index = 0; index < 3; index++) writer.WriteLong(0);
            writer.WriteString("");
            writer.WriteString("");
        }

        private FakeReply Terminate()
        {
            Interlocked.Increment(ref Terminated);
            return new FakeReply.Void();
        }
    }

    private static async Task<string> RegisterAsync(HttpClient admin, int port)
    {
        var response = await admin.PostAsJsonAsync("/api/registry", new { host = "127.0.0.1", port, description = "Тестовый RAS", group = "DEV" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return $"127.0.0.1:{port}";
    }

    private static string Cluster(string serverKey) => $"/api/servers/{Uri.EscapeDataString(serverKey)}/clusters/{ClusterId}";

    [Fact]
    public async Task Anonymous_IsChallenged_AndHealthIsOpen()
    {
        await using var factory = new ConsoleWebFactory();
        var client = factory.CreateClient();

        (await client.GetAsync("/api/tree")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.OK);

        var about = await client.GetFromJsonAsync<JsonElement>("/api/about");
        about.GetProperty("version").GetString().Should().MatchRegex(@"^\d+\.\d+\.\d+$");
        about.GetProperty("buildDate").GetString().Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}$");
    }

    [Fact]
    public async Task Audit_AllRolesCanRead_AnonymousDenied()
    {
        await using var factory = new ConsoleWebFactory();
        var viewer = factory.CreateClient(ConsoleRole.Viewer);
        (await factory.CreateClient().GetAsync("/api/audit")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await viewer.PostAsync("/api/audit/views/clusters", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var entries = await viewer.GetFromJsonAsync<JsonElement>("/api/audit");
        entries.EnumerateArray().Should().Contain(e => e.GetProperty("action").GetString() == "view");
    }

    [Theory]
    [InlineData(ConsoleRole.Admin, HttpStatusCode.BadRequest)]
    [InlineData(ConsoleRole.Viewer, HttpStatusCode.Forbidden)]
    public async Task DropRejectsUnconfirmedIdentity(ConsoleRole role, HttpStatusCode expected)
    {
        await using var factory = new ConsoleWebFactory();
        using var request = new HttpRequestMessage(HttpMethod.Delete,
            $"/api/servers/demo/clusters/{Guid.NewGuid()}/infobases/{Guid.NewGuid()}")
        {
            Content = JsonContent.Create(new { username = "other", password = "test-marker" })
        };
        var client = factory.CreateClient(role);
        (await client.SendAsync(request)).StatusCode.Should().Be(expected);
        (await client.GetStringAsync("/api/audit")).Should().NotContain("test-marker");
    }

    [Fact]
    public void NetHasp_MergesKeysByServerAndKey()
    {
        var key = new { source = 5, host = "host", product = "NetHASP", keyId = "K", total = 500, inUse = 31 };
        var hosts = new List<OneSClusterConsole.Core.Models.LicenseHostStatus> { new() { Host = "HOST" } };
        var report = JsonSerializer.SerializeToElement(new { checkedAt = DateTimeOffset.UtcNow, licenses = new[] { key, key, key with { source = 2 } } });
        OneSClusterConsole.Core.Services.LicenseMonitor.MergeHasp(hosts, report);
        hosts.Single().Licenses.Single().InUse.Should().Be(31);
    }

    [Fact]
    public async Task Licenses_ViewerReadsReport_RefreshRejectedWhenDisabled()
    {
        await using var factory = new ConsoleWebFactory();
        var client = factory.CreateClient(ConsoleRole.Viewer);

        var report = await client.GetFromJsonAsync<JsonElement>("/api/licenses");
        report.GetProperty("enabled").GetBoolean().Should().BeFalse();
        report.GetProperty("hosts").GetArrayLength().Should().Be(0);
        (await client.PostAsync("/api/licenses/refresh", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.CreateClient().GetAsync("/api/licenses")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SharedCatalogs_RequireExplicitPermission()
    {
        await using var factory = new ConsoleWebFactory();
        var client = factory.CreateClient(ConsoleRole.Operator);

        (await client.GetAsync("/api/licenses")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/repositories")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient(ConsoleRole.Admin).GetAsync("/api/repositories")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ClusterScope_AlsoAppliesToDirectRequestsAndServerInventory()
    {
        await using var factory = new ConsoleWebFactory();
        await using var ras = new FakeRasServer(new FakeCluster { IncludeSecondCluster = true }.Handle);
        var admin = factory.CreateClient(ConsoleRole.Admin);
        string key = await RegisterAsync(admin, ras.Port);
        var server = $"/api/servers/{Uri.EscapeDataString(key)}";

        var store = factory.Services.GetRequiredService<IAccessRuleStore>();
        await store.SaveRulesAsync(new AccessRulesDocument
        {
            Rules = [new AccessRule { Role = ConsoleRole.Operator }, new AccessRule
            {
                Role = ConsoleRole.Viewer,
                Clusters = [ClusterId.ToString("D")]
            }]
        });

        var viewer = factory.CreateClient(ConsoleRole.Viewer);
        var tree = await viewer.GetFromJsonAsync<JsonElement>("/api/tree");
        tree.GetArrayLength().Should().Be(1);
        var clusters = tree[0].GetProperty("clusters");
        clusters.GetArrayLength().Should().Be(1);
        clusters[0].GetProperty("id").GetGuid().Should().Be(ClusterId);

        (await viewer.GetAsync($"{server}/clusters/{OtherClusterId:D}")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync($"{server}/windows-services")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await viewer.GetFromJsonAsync<JsonElement>("/api/registry")).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task PersonalInfobaseScope_FiltersInventoryAndProtectsAllOtherReads()
    {
        await using var factory = new ConsoleWebFactory();
        await using var ras = new FakeRasServer(new FakeCluster { IncludeSecondInfobase = true }.Handle);
        var admin = factory.CreateClient(ConsoleRole.Admin);
        string key = await RegisterAsync(admin, ras.Port);
        var store = factory.Services.GetRequiredService<IAccessRuleStore>();
        await store.SaveRulesAsync(new AccessRulesDocument
        {
            Rules = [new AccessRule(), new AccessRule
            {
                UserSid = "S-1-5-21-9-9-9-1001", Servers = [key], Clusters = [ClusterId.ToString("D")],
                InfobaseId = InfobaseId
            }]
        });

        var client = factory.CreateClient(ConsoleRole.Viewer);
        var tree = await client.GetFromJsonAsync<JsonElement>("/api/tree");
        tree[0].GetProperty("clusters")[0].GetProperty("infobasesOnly").GetBoolean().Should().BeTrue();
        string cluster = Cluster(key);
        var auth = await client.PostAsJsonAsync($"/api/servers/{Uri.EscapeDataString(key)}/credentials",
            new { scope = "Cluster", clusterId = ClusterId, infobaseId = Guid.Empty, user = "admin", password = "secret", remember = false });
        auth.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var bases = await client.GetFromJsonAsync<JsonElement>($"{cluster}/infobases");
        bases.GetArrayLength().Should().Be(1);
        bases[0].GetProperty("id").GetGuid().Should().Be(InfobaseId);
        var summaries = await client.GetFromJsonAsync<JsonElement>($"{cluster}/infobases?summariesOnly=true");
        summaries.GetArrayLength().Should().Be(1);
        summaries[0].GetProperty("id").GetGuid().Should().Be(InfobaseId);

        (await client.GetAsync($"{cluster}/infobases/{InfobaseId:D}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync($"{cluster}/sessions?infobaseId={InfobaseId:D}")).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var path in new[] { "", "/sessions", "/connections", "/locks", "/processes", "/check-dbms",
            $"/sessions/{Guid.NewGuid():D}/sql?infobaseId={InfobaseId:D}&spid=62",
            $"/infobases/{OtherInfobaseId:D}", $"/infobases/{OtherInfobaseId:D}/v8i",
            $"/sessions?infobaseId={OtherInfobaseId:D}" })
        {
            (await client.GetAsync(cluster + path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await client.GetAsync("/api/access-rules/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PersonalOperator_CanActOnlyOnObjectsFromAssignedInfobase()
    {
        await using var factory = new ConsoleWebFactory();
        var instance = new FakeCluster { IncludeSecondInfobase = true, IncludeScopedSession = true };
        await using var ras = new FakeRasServer(instance.Handle);
        var admin = factory.CreateClient(ConsoleRole.Admin);
        string key = await RegisterAsync(admin, ras.Port);
        var rule = new AccessRule
        {
            UserSid = "S-1-5-21-9-9-9-1002", Role = ConsoleRole.Operator, Servers = [key],
            Clusters = [ClusterId.ToString("D")], InfobaseId = InfobaseId
        };
        var document = new AccessRulesDocument { Rules = [rule] };
        (await admin.PutAsJsonAsync("/api/access-rules", document)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        rule.Role = ConsoleRole.Admin;
        (await admin.PutAsJsonAsync("/api/access-rules", document)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var client = factory.CreateClient(ConsoleRole.Operator);
        string cluster = Cluster(key);
        var node = (await client.GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("clusters")[0];
        node.GetProperty("role").GetString().Should().Be("Viewer");
        node.GetProperty("operatorInfobaseIds")[0].GetGuid().Should().Be(InfobaseId);
        var auth = await client.PostAsJsonAsync($"/api/servers/{Uri.EscapeDataString(key)}/credentials",
            new { scope = "Cluster", clusterId = ClusterId, infobaseId = Guid.Empty, user = "admin", password = "secret", remember = false });
        auth.StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.PostAsJsonAsync($"{cluster}/sessions/terminate",
            new { infobaseId = InfobaseId, sessionIds = new[] { SessionId, OtherSessionId } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync($"{cluster}/sessions/terminate",
            new { infobaseId = OtherInfobaseId, sessionIds = new[] { OtherSessionId } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync($"{cluster}/sessions/terminate",
            new { sessionIds = new[] { SessionId } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        instance.Terminated.Should().Be(0);

        (await client.PostAsJsonAsync($"{cluster}/sessions/terminate",
            new { infobaseId = InfobaseId, sessionIds = new[] { SessionId } })).StatusCode.Should().Be(HttpStatusCode.OK);
        instance.Terminated.Should().Be(1);
        (await client.PostAsJsonAsync($"{cluster}/sessions/interrupt",
            new { infobaseId = InfobaseId, sessionIds = new[] { SessionId } })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync($"{cluster}/connections/disconnect",
            new { infobaseId = InfobaseId, connectionId = ConnectionId, processId = OtherSessionId })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync($"{cluster}/connections/disconnect",
            new { infobaseId = InfobaseId, connectionId = ConnectionId, processId = ProcessId })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PatchAsJsonAsync($"{cluster}/infobases/{InfobaseId:D}/access",
            new { sessionsDeny = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PatchAsJsonAsync($"{cluster}/infobases/{OtherInfobaseId:D}/access",
            new { sessionsDeny = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await client.PostAsJsonAsync($"{cluster}/infobases", new { infobase = new { name = "created_base" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync($"{cluster}/infobases/{InfobaseId:D}", new { name = "changed" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.DeleteAsync($"{cluster}/infobases/{InfobaseId:D}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SavingDeveloperClusters_KeepsTheSavingAdminAndRejectsStaleEditsAndTickets()
    {
        const string alice = "S-1-5-21-9-9-9-1001";
        const string boris = "S-1-5-21-9-9-9-1002";
        const string server = "app01:9001";
        await using var factory = new ConsoleWebFactory();
        var auth = new Mock<IActiveDirectoryAuthService>();
        using var application = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(auth.Object);
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            });
        }));
        using var admin = application.CreateClient();
        using var viewer = application.CreateClient();
        admin.DefaultRequestHeaders.Add("X-OneSCC-Request", "1");
        viewer.DefaultRequestHeaders.Add("X-OneSCC-Request", "1");

        var store = application.Services.GetRequiredService<IAccessRuleStore>();
        await store.SaveRulesAsync(new AccessRulesDocument
        {
            AdminGroups = ["onesclusterconsole_admin", "support-admin"],
            Rules =
            [
                new AccessRule { Groups = ["legacy-viewers"], ViewRepositories = true },
                new AccessRule { UserSid = alice, Servers = [server], Clusters = [ClusterId.ToString("D")] },
                new AccessRule { UserSid = alice, Servers = [server], Clusters = [ClusterId.ToString("D")], InfobaseId = InfobaseId }
            ]
        });
        var revision = store.GetCurrentRules().Revision;
        auth.Setup(service => service.AuthenticateAsync("test-admin", "fixture", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthUserDto("TEST\\admin", "Admin", ConsoleRole.Admin, true, [], [], RulesRevision: revision));
        auth.Setup(service => service.AuthenticateAsync("test-viewer", "fixture", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthUserDto("TEST\\viewer", "Viewer", ConsoleRole.Viewer, false, [], [1], RulesRevision: revision));

        (await admin.PostAsJsonAsync("/api/auth/login", new { username = "test-admin", password = "fixture" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.PostAsJsonAsync("/api/auth/login", new { username = "test-viewer", password = "fixture" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        const string endpoint = "/api/access-rules/developers";
        var changes = new object[]
        {
            new { userSid = alice, serverKey = server, clusterId = ClusterId, enabled = false },
            new { userSid = boris, serverKey = server, clusterId = OtherClusterId, enabled = true, name = "Test assignment" }
        };
        (await viewer.PutAsJsonAsync(endpoint, new { revision, changes })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var saved = await admin.PutAsJsonAsync(endpoint, new { revision, changes });
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        var committed = store.GetCurrentRules();
        (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetGuid().Should().Be(committed.Revision);
        committed.AdminGroups.Should().Equal("onesclusterconsole_admin", "support-admin");
        committed.Rules.Should().Contain(rule => rule.UserSid == alice && rule.InfobaseId == InfobaseId);
        committed.Rules.Should().NotContain(rule => rule.UserSid == alice && rule.InfobaseId == null);
        committed.Rules.Should().Contain(rule => rule.UserSid == boris && rule.Role == ConsoleRole.Operator);
        committed.Rules.Should().Contain(rule => rule.UserSid == null && rule.ViewRepositories);

        (await admin.GetAsync("/api/access-rules")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.GetAsync("/api/tree")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await admin.PutAsJsonAsync(endpoint, new { revision, changes })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PutAsJsonAsync(endpoint, new { revision = committed.Revision, changes }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cookie_BecomesInvalidAfterRulesChange()
    {
        await using var factory = new ConsoleWebFactory();
        var auth = new Mock<IActiveDirectoryAuthService>();
        using var application = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(auth.Object);
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            });
        }));
        using var client = application.CreateClient();
        client.DefaultRequestHeaders.Add("X-OneSCC-Request", "1");

        var store = application.Services.GetRequiredService<IAccessRuleStore>();
        var original = new AccessRulesDocument
        {
            Rules = [new AccessRule { Groups = ["test-group"], ViewRepositories = true }]
        };
        await store.SaveRulesAsync(original);
        auth.Setup(service => service.AuthenticateAsync("test", "test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthUserDto("TEST\\test", "Test", ConsoleRole.Viewer, false, [], [0],
                RulesRevision: store.GetCurrentRules().Revision));

        (await client.PostAsJsonAsync("/api/auth/login", new { username = "test", password = "test" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/repositories")).StatusCode.Should().Be(HttpStatusCode.OK);

        await store.SaveRulesAsync(new AccessRulesDocument
        {
            Rules = [new AccessRule { Groups = ["another-group"], ViewRepositories = true }]
        });
        (await client.GetAsync("/api/repositories")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task StateChangingRequest_WithoutAntiForgeryHeader_IsRejected()
    {
        await using var factory = new ConsoleWebFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(ConsoleWebFactory.RoleHeader, "Admin");

        // Так выглядит запрос с чужой страницы: учётка Windows подставлена браузером, своего заголовка нет.
        var response = await client.PostAsync("/api/registry",
            new StringContent("""{"host":"evil","port":1545}""", Encoding.UTF8, "text/plain"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString().Should().Be("csrf");
        (await client.GetAsync("/api/registry")).StatusCode.Should().Be(HttpStatusCode.OK, "чтение без заголовка разрешено");
    }

    [Fact]
    public async Task AddServer_RequiresJsonContentType_AndResponsesCarrySecurityHeaders()
    {
        await using var factory = new ConsoleWebFactory();
        var admin = factory.CreateClient(ConsoleRole.Admin);

        var response = await admin.PostAsync("/api/registry", new StringContent("""{"host":"app01","port":1545}""", Encoding.UTF8, "text/plain"));

        response.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        response.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("frame-ancestors 'none'");
        response.Headers.GetValues("X-Content-Type-Options").Single().Should().Be("nosniff");
    }

    [Fact]
    public async Task UserWithoutRole_CanReadOnlyMe()
    {
        await using var factory = new ConsoleWebFactory();
        var client = factory.CreateClient(ConsoleRole.None);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        me.GetProperty("role").GetString().Should().Be("None");
        (await client.GetAsync("/api/registry")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Viewer_CannotChangeRegistry()
    {
        await using var factory = new ConsoleWebFactory();
        var viewer = factory.CreateClient(ConsoleRole.Viewer);

        (await viewer.GetAsync("/api/registry")).StatusCode.Should().Be(HttpStatusCode.OK);
        var add = await viewer.PostAsJsonAsync("/api/registry", new { host = "app01", port = 1545 });
        add.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ClusterFlow_CredentialsRequired_ThenSessionsAndTerminate()
    {
        var cluster = new FakeCluster();
        await using var ras = new FakeRasServer(cluster.Handle);
        await using var factory = new ConsoleWebFactory();
        var admin = factory.CreateClient(ConsoleRole.Admin);
        var operatorClient = factory.CreateClient(ConsoleRole.Operator);
        var viewer = factory.CreateClient(ConsoleRole.Viewer);
        string serverKey = await RegisterAsync(admin, ras.Port);

        var tree = await operatorClient.GetFromJsonAsync<JsonElement>("/api/tree");
        var node = tree.EnumerateArray().Single();
        node.GetProperty("agentVersion").GetString().Should().Be("8.3.27.1936");
        node.GetProperty("server").GetProperty("group").GetString().Should().Be("DEV");
        node.GetProperty("clusters")[0].GetProperty("name").GetString().Should().Be("Кластер 1С");

        var denied = await operatorClient.GetAsync($"{Cluster(serverKey)}/sessions");
        denied.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var error = await denied.Content.ReadFromJsonAsync<JsonElement>();
        error.GetProperty("code").GetString().Should().Be("credentials_required");
        error.GetProperty("scope").GetString().Should().Be("Cluster");

        var wrong = await operatorClient.PostAsJsonAsync($"/api/servers/{Uri.EscapeDataString(serverKey)}/credentials",
            new { scope = "Cluster", clusterId = ClusterId, infobaseId = Guid.Empty, user = "admin", password = "bad", remember = false });
        wrong.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var login = await operatorClient.PostAsJsonAsync($"/api/servers/{Uri.EscapeDataString(serverKey)}/credentials",
            new { scope = "Cluster", clusterId = ClusterId, infobaseId = Guid.Empty, user = "admin", password = "secret", remember = true });
        login.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var sessions = await operatorClient.GetAsync($"{Cluster(serverKey)}/sessions");
        sessions.StatusCode.Should().Be(HttpStatusCode.OK);

        (await viewer.PostAsJsonAsync($"{Cluster(serverKey)}/sessions/terminate", new { sessionIds = new[] { SessionId }, message = "x" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var terminate = await operatorClient.PostAsJsonAsync($"{Cluster(serverKey)}/sessions/terminate", new { sessionIds = new[] { SessionId }, message = "Обновление" });
        terminate.StatusCode.Should().Be(HttpStatusCode.OK);
        (await terminate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("terminated").GetInt32().Should().Be(1);
        cluster.Terminated.Should().Be(1);

        var audit = await admin.GetFromJsonAsync<JsonElement>("/api/audit");
        audit.EnumerateArray().Should().Contain(e => e.GetProperty("action").GetString() == "session-terminate");
        (await operatorClient.GetAsync("/api/audit")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task V8i_ContainsClusterAddressAndInfobaseName()
    {
        var cluster = new FakeCluster();
        await using var ras = new FakeRasServer(cluster.Handle);
        await using var factory = new ConsoleWebFactory();
        var admin = factory.CreateClient(ConsoleRole.Admin);
        string serverKey = await RegisterAsync(admin, ras.Port);
        await admin.PostAsJsonAsync($"/api/servers/{Uri.EscapeDataString(serverKey)}/credentials",
            new { scope = "Cluster", clusterId = ClusterId, infobaseId = Guid.Empty, user = "admin", password = "secret", remember = false });

        var response = await admin.GetAsync($"{Cluster(serverKey)}/infobases/{InfobaseId}/v8i");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("erp_prod.v8i");
        string text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('﻿');
        text.Should().StartWith("[erp_prod]").And.Contain("Connect=Srvr=\"app14:2541\";Ref=\"erp_prod\";");
    }

    [Fact]
    public async Task UnknownServer_Returns404_AndUnreachableServerReports502()
    {
        await using var factory = new ConsoleWebFactory();
        var admin = factory.CreateClient(ConsoleRole.Admin);

        (await admin.GetAsync($"/api/servers/nowhere:1545/clusters/{ClusterId}/sessions")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int deadPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        string serverKey = await RegisterAsync(admin, deadPort);

        var response = await admin.GetAsync($"{Cluster(serverKey)}/sessions");
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task TestServer_OnlyForConsoleAdmins_ReportsClustersWithoutSaving()
    {
        var cluster = new FakeCluster();
        await using var ras = new FakeRasServer(cluster.Handle);
        await using var factory = new ConsoleWebFactory();
        var admin = factory.CreateClient(ConsoleRole.Admin);
        var operatorClient = factory.CreateClient(ConsoleRole.Operator);
        var body = new { host = "127.0.0.1", port = ras.Port };

        (await operatorClient.PostAsJsonAsync("/api/registry/test", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await operatorClient.PostAsJsonAsync("/api/registry", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var response = await admin.PostAsJsonAsync("/api/registry/test", body);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var node = await response.Content.ReadFromJsonAsync<JsonElement>();
        node.GetProperty("error").ValueKind.Should().Be(JsonValueKind.Null);
        node.GetProperty("clusters")[0].GetProperty("name").GetString().Should().Be("Кластер 1С");
        (await admin.GetFromJsonAsync<JsonElement>("/api/registry")).GetArrayLength().Should().Be(0, "проверка не добавляет сервер");

        var bad = await admin.PostAsJsonAsync("/api/registry/test", new { host = "bad host", port = 1545 });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
