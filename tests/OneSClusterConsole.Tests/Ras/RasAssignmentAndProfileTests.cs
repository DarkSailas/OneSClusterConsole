using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Tests.Ras;

/// <summary>Требования назначения, профили безопасности и прерывание вызова: байты сверены с трафиком консоли 1С.</summary>
public class RasAssignmentAndProfileTests
{
    private static readonly Guid ClusterId = Guid.Parse("1417751e-1f71-412f-b5e3-0600979407a4");
    private static readonly Guid ServerId = Guid.Parse("e1359a7c-56c0-4df3-9fe8-82df5a7caf89");

    private static readonly RasConnectionOptions FastOptions = new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(3),
        RequestTimeout = TimeSpan.FromSeconds(3),
    };

    private static readonly SecurityProfileInfo Profile = new()
    {
        Name = "PROBE_PROFILE",
        Description = "PROBE_DESCR",
        FileSystemFullAccess = true,
        ComFullAccess = false,
        AddInFullAccess = true,
        ExternalAppFullAccess = false,
        InternetFullAccess = true,
        SafeModeProfile = true,
        FullPrivilegedMode = true,
        UnsafeExternalModuleFullAccess = true,
        CryptographyAllowed = false,
        RightExtension = true,
        RightExtensionDefinitionRoles = "ROLES_A",
        AllModulesExtension = false,
        ModulesAvailableForExtension = "MOD_AV",
        ModulesNotAvailableForExtension = "MOD_NA",
        PrivilegedModeRoles = "PRIV_ROLES",
    };

    // Тело сообщения 91 без uuid кластера (консоль 1С, сервис версий 10 и 5).
    private const string ProfileV10Hex =
        "0d50524f42455f50524f46494c450b50524f42455f44455343520100010001010101000107524f4c45535f4100064d4f445f4156064d4f445f4e410a505249565f524f4c4553";
    private const string ProfileV5Hex =
        "0d50524f42455f50524f46494c450b50524f42455f44455343520100010001010101000107524f4c45535f4100064d4f445f4156064d4f445f4e41";

    private static byte[] Write(Action<RasWriter> action)
    {
        var writer = new RasWriter();
        action(writer);
        return writer.WrittenSpan.ToArray();
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    [Theory]
    [InlineData(10, ProfileV10Hex)]
    [InlineData(9, ProfileV10Hex)]
    [InlineData(6, ProfileV5Hex)]
    [InlineData(5, ProfileV5Hex)]
    public void SecurityProfile_MatchesCapturedBytesAndRoundTrips(int version, string hex)
    {
        var bytes = Write(w => RasSerializer.WriteSecurityProfile(w, Profile, version));
        Hex(bytes).Should().Be(hex);

        var reader = new RasReader(bytes);
        var read = RasSerializer.ReadSecurityProfile(ref reader, version);
        reader.Remaining.Should().Be(0);
        var expected = version >= RasSerializer.PrivilegedModeRolesVersion ? Profile : Profile with { PrivilegedModeRoles = "" };
        read.Should().Be(expected);
    }

    [Fact]
    public void AssignmentRule_MatchesCapturedBytesAndRoundTrips()
    {
        var rule = new AssignmentRuleInfo
        {
            InfobaseName = "PROBE_IB",
            RuleType = AssignmentRuleType.Always,
            ApplicationExt = "PROBE_EXT",
            Priority = 7,
        };

        var bytes = Write(w => RasSerializer.WriteAssignmentRule(w, rule, 10));
        Hex(bytes).Should().Be("00000000000000000000000000000000" + "00" + "0850524f42455f4942" + "00000001" + "0950524f42455f455854" + "00000007");

        var reader = new RasReader(bytes);
        RasSerializer.ReadAssignmentRule(ref reader, 10).Should().Be(rule);
        reader.Remaining.Should().Be(0);
    }

    [Fact]
    public async Task RegisterAssignmentRule_SendsRuleAndPositionAndReturnsId()
    {
        var newId = Guid.NewGuid();
        await using var server = new FakeRasServer(request => request.Type switch
        {
            RasMessageType.RegAssignmentRuleRequest => new FakeReply.Message(RasMessageType.RegAssignmentRuleResponse, FakeRasServer.Body(w => w.WriteUuid(newId))),
            _ => new FakeReply.Void(),
        });
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        var id = await client.RegisterAssignmentRuleAsync(ClusterId, ServerId,
            new AssignmentRuleInfo { InfobaseName = "PROBE_IB", RuleType = AssignmentRuleType.Always, ApplicationExt = "PROBE_EXT", Priority = 7 }, 3);

        id.Should().Be(newId);
        var request = server.Requests.Single(r => r.Type == RasMessageType.RegAssignmentRuleRequest);
        Hex(request.Body).Should().Be(
            "1417751e1f71412fb5e30600979407a4e1359a7c56c04df39fe882df5a7caf8900000000000000000000000000000000000850524f42455f4942000000010950524f42455f4558540000000700000003");
    }

    [Fact]
    public async Task GetAssignmentRules_ParsesList()
    {
        var rules = new[]
        {
            new AssignmentRuleInfo { Id = Guid.NewGuid(), ObjectType = "Клиентское соединение", RuleType = AssignmentRuleType.Never, Priority = 1 },
            new AssignmentRuleInfo { Id = Guid.NewGuid(), InfobaseName = "upp", RuleType = AssignmentRuleType.Auto, Priority = 1000 },
        };
        await using var server = new FakeRasServer(request => request.Type switch
        {
            RasMessageType.GetAssignmentRulesRequest => new FakeReply.Message(RasMessageType.GetAssignmentRulesResponse, FakeRasServer.Body(w =>
            {
                w.WriteSize(rules.Length);
                foreach (var rule in rules)
                {
                    RasSerializer.WriteAssignmentRule(w, rule, 10);
                }
            })),
            _ => new FakeReply.Void(),
        });
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        var result = await client.GetAssignmentRulesAsync(ClusterId, ServerId);

        result.Should().Equal(rules);
    }

    [Fact]
    public async Task UnregisterApplyAndInterrupt_SendCapturedBodies()
    {
        var ruleId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var sessionId = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        await using var server = new FakeRasServer(_ => new FakeReply.Void());
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        await client.UnregisterAssignmentRuleAsync(ClusterId, ServerId, ruleId);
        await client.ApplyAssignmentRulesAsync(ClusterId, AssignmentApplyMode.Full);
        await client.ApplyAssignmentRulesAsync(ClusterId, AssignmentApplyMode.Partial);
        await client.InterruptCurrentServerCallAsync(ClusterId, sessionId, "PROBE_MESSAGE");

        const string cluster = "1417751e1f71412fb5e30600979407a4";
        Hex(server.Requests.Single(r => r.Type == RasMessageType.UnregAssignmentRuleRequest).Body)
            .Should().Be(cluster + "e1359a7c56c04df39fe882df5a7caf89" + "aaaaaaaabbbbccccddddeeeeeeeeeeee");
        server.Requests.Where(r => r.Type == RasMessageType.ApplyAssignmentRulesRequest).Select(r => Hex(r.Body))
            .Should().Equal(cluster + "00000001", cluster + "00000000");
        Hex(server.Requests.Single(r => r.Type == RasMessageType.InterruptCurrentServerCallRequest).Body)
            .Should().Be(cluster + "12345678123412341234123456789abc" + "0d50524f42455f4d455353414745");
    }

    [Theory]
    [InlineData("10.0", ProfileV10Hex)]
    [InlineData("5.0", ProfileV5Hex)]
    public async Task CreateSecurityProfile_WritesFieldsForNegotiatedVersion(string version, string hex)
    {
        await using var server = new FakeRasServer(_ => new FakeReply.Void(), version);
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        await client.CreateSecurityProfileAsync(ClusterId, Profile);
        await client.DropSecurityProfileAsync(ClusterId, "PROBE_PROFILE");

        const string cluster = "1417751e1f71412fb5e30600979407a4";
        Hex(server.Requests.Single(r => r.Type == RasMessageType.CreateSecurityProfileRequest).Body).Should().Be(cluster + hex);
        Hex(server.Requests.Single(r => r.Type == RasMessageType.DropSecurityProfileRequest).Body).Should().Be(cluster + "0d50524f42455f50524f46494c45");
    }

    [Fact]
    public async Task GetSecurityProfiles_ParsesListOnOldVersion()
    {
        await using var server = new FakeRasServer(request => request.Type switch
        {
            RasMessageType.GetSecurityProfilesRequest => new FakeReply.Message(RasMessageType.GetSecurityProfilesResponse, FakeRasServer.Body(w =>
            {
                w.WriteSize(1);
                RasSerializer.WriteSecurityProfile(w, Profile, 5);
            })),
            _ => new FakeReply.Void(),
        }, "5.0");
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        var profiles = await client.GetSecurityProfilesAsync(ClusterId);

        profiles.Should().ContainSingle().Which.Should().Be(Profile with { PrivilegedModeRoles = "" });
    }
}
