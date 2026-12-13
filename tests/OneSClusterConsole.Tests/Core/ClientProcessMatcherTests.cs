using FluentAssertions;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Models;
using Xunit;

namespace OneSClusterConsole.Tests.Core;

public class ClientProcessMatcherTests
{
    [Fact]
    public void Match_QuotedInfobaseWithSpaces_FindsProcess()
    {
        var session = Session("1CV8C", SessionStartedAt, "Accounting Main");
        var process = Process(901, "1cv8c.exe", "/S \"srv\\Accounting Main\"", SessionStartedAt.AddSeconds(-10));
        ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId]
            .Status.Should().Be(ClientKillStatus.Ready);
    }

    [Fact]
    public void Match_UnreadableFingerprint_DoesNotOfferTermination()
    {
        var session = Session("1CV8C", SessionStartedAt, "buh");
        var process = Process(902, "1cv8c.exe", "", SessionStartedAt.AddSeconds(-10)) with { OwnerSid = "" };
        ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId]
            .Status.Should().NotBe(ClientKillStatus.Ready);
    }

    private static readonly DateTime SessionStartedAt = new(2026, 10, 25, 9, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan MaxStartDelay = TimeSpan.FromMinutes(5);

    [Theory]
    [InlineData("1CV8C", "1cv8c.exe")]
    [InlineData("1CV8", "1cv8.exe")]
    public void ExecutableFor_ClientApplication_ReturnsExecutable(string appId, string executable)
    {
        ClientProcessMatcher.ExecutableFor(appId).Should().Be(executable);
        ClientProcessMatcher.IsClientApp(appId).Should().BeTrue();
    }

    [Theory]
    [InlineData("RAS")]
    [InlineData("SrvrConsole")]
    [InlineData("Designer")]
    [InlineData("WebClient")]
    [InlineData("BackgroundJob")]
    [InlineData("COMConnection")]
    public void ExecutableFor_NonClientApplication_ReturnsNull(string appId)
    {
        ClientProcessMatcher.ExecutableFor(appId).Should().BeNull();
        ClientProcessMatcher.IsClientApp(appId).Should().BeFalse();
    }

    [Theory]
    [InlineData("pc01")]
    [InlineData("test-s-app01")]
    [InlineData("pc01.corp.local")]
    [InlineData("A1")]
    public void IsValidHost_ValidName_ReturnsTrue(string host)
    {
        ClientProcessMatcher.IsValidHost(host).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pc 01")]
    [InlineData("pc\\01")]
    [InlineData("pc\"01")]
    [InlineData(".pc01")]
    public void IsValidHost_InvalidName_ReturnsFalse(string? host)
    {
        ClientProcessMatcher.IsValidHost(host).Should().BeFalse();
    }

    [Theory]
    [InlineData("/IBConnectionString \"Srvr=\"\"srv\"\";Ref=\"\"buh\"\";\"")]
    [InlineData(@"/S srv\buh")]
    [InlineData(@"/S ""srv:1541\buh""")]
    public void ReferencedInfobases_ExplicitInfobase_ReturnsItsName(string commandLine)
    {
        ClientProcessMatcher.ReferencedInfobases(commandLine).Should().Equal("buh");
    }

    [Fact]
    public void ReferencedInfobases_NoExplicitInfobase_ReturnsEmpty()
    {
        ClientProcessMatcher.ReferencedInfobases("1cv8c.exe /N user").Should().BeEmpty();
    }

    [Fact]
    public void Match_SingleProcessInsideWindow_ReturnsReady()
    {
        var session = Session("1CV8C", SessionStartedAt, "buh");
        var process = Process(101, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(-20));

        var match = ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId];

        match.Status.Should().Be(ClientKillStatus.Ready);
        match.Process.Should().Be(process);
    }

    [Theory]
    [InlineData(121)]
    [InlineData(-301)]
    public void Match_ProcessOutsideStartWindow_ReturnsNotFound(int processOffsetSeconds)
    {
        var session = Session("1CV8C", SessionStartedAt, "buh");
        var process = Process(102, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(processOffsetSeconds));

        var match = ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId];

        match.Status.Should().Be(ClientKillStatus.NotFound);
        match.Process.Should().BeNull();
    }

    [Theory]
    [InlineData(@"/DESIGNER /S srv\buh")]
    [InlineData(@"1cv8.exe DESIGNER /S srv\buh")]
    public void Match_OneCv8DesignerProcess_ReturnsNotFound(string commandLine)
    {
        var session = Session("1CV8", SessionStartedAt, "buh");
        var process = Process(103, "1cv8.exe", commandLine, SessionStartedAt.AddSeconds(-10));

        var match = ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId];

        match.Status.Should().Be(ClientKillStatus.NotFound);
        match.Process.Should().BeNull();
    }

    [Fact]
    public void Match_ProcessReferencingAnotherInfobase_ReturnsNotFound()
    {
        var session = Session("1CV8C", SessionStartedAt, "buh");
        var process = Process(104, "1cv8c.exe", @"/S srv\zup", SessionStartedAt.AddSeconds(-10));

        var match = ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId];

        match.Status.Should().Be(ClientKillStatus.NotFound);
        match.Process.Should().BeNull();
    }

    [Fact]
    public void Match_TwoSessionsAndProcesses_AssignsNearestProcessOneToOne()
    {
        var firstSession = Session("1CV8C", SessionStartedAt, "buh");
        var secondSession = Session("1CV8C", SessionStartedAt.AddMinutes(1), "buh");
        var processNearestToBoth = Process(201, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(20));
        var remainingProcess = Process(202, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(-50));

        var matches = ClientProcessMatcher.Match(
            [firstSession, secondSession],
            [processNearestToBoth, remainingProcess],
            MaxStartDelay);

        matches[firstSession.SessionId].Status.Should().Be(ClientKillStatus.Ready);
        matches[firstSession.SessionId].Process.Should().Be(processNearestToBoth);
        matches[secondSession.SessionId].Status.Should().Be(ClientKillStatus.Ready);
        matches[secondSession.SessionId].Process.Should().Be(remainingProcess);
    }

    [Fact]
    public void Match_TwoFreeCandidatesWithinThirtySeconds_ReturnsAmbiguous()
    {
        var session = Session("1CV8C", SessionStartedAt, "buh");
        var nearest = Process(301, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(-10));
        var almostAsNear = Process(302, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(-35));

        var match = ClientProcessMatcher.Match([session], [nearest, almostAsNear], MaxStartDelay)[session.SessionId];

        match.Status.Should().Be(ClientKillStatus.Ambiguous);
        match.Process.Should().BeNull();
    }

    [Fact]
    public void Match_NonClientSession_ReturnsSkipped()
    {
        var session = Session("RAS", SessionStartedAt, "buh");
        var process = Process(401, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(-10));

        var match = ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId];

        match.Status.Should().Be(ClientKillStatus.Skipped);
        match.Process.Should().BeNull();
    }

    [Fact]
    public void Match_NeighbourSessionsStartedTogether_ReturnsAmbiguousForBoth()
    {
        // Два сеанса одного пользователя запущены почти одновременно — пары можно переставить.
        var firstSession = Session("1CV8C", SessionStartedAt, "buh");
        var secondSession = Session("1CV8C", SessionStartedAt.AddSeconds(10), "buh");
        var firstProcess = Process(501, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(-1));
        var secondProcess = Process(502, "1cv8c.exe", @"/S srv\buh", SessionStartedAt.AddSeconds(9));

        var matches = ClientProcessMatcher.Match([firstSession, secondSession], [firstProcess, secondProcess], MaxStartDelay);

        matches[firstSession.SessionId].Status.Should().Be(ClientKillStatus.Ambiguous);
        matches[secondSession.SessionId].Status.Should().Be(ClientKillStatus.Ambiguous);
    }

    [Theory]
    [InlineData("1CV8C", "1cv8c.exe", "")]
    [InlineData("1CV8", "1cv8.exe", "   ")]
    public void Match_UnreadableCommandLineWithMatchingOwner_ReturnsReady(string appId, string name, string commandLine)
    {
        var session = Session(appId, SessionStartedAt, "buh") with { UserName = @"DOMAIN\USER" };
        var process = Process(601, name, commandLine, SessionStartedAt.AddSeconds(-10));

        ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId]
            .Status.Should().Be(ClientKillStatus.Ready);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"/S srv\buh")]
    public void Match_AnotherOwner_ReturnsNotFound(string commandLine)
    {
        var session = Session("1CV8C", SessionStartedAt, "buh");
        var process = Process(602, "1cv8c.exe", commandLine, SessionStartedAt.AddSeconds(-10))
            with { Owner = @"CORP\other" };

        ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId]
            .Status.Should().Be(ClientKillStatus.NotFound);
    }

    [Theory]
    [InlineData("", "user")]
    [InlineData(@"CORP\user", "")]
    public void Match_UnreadableCommandLineWithoutKnownMatchingOwner_ReturnsNotFound(string owner, string userName)
    {
        var session = Session("1CV8C", SessionStartedAt, "buh") with { UserName = userName };
        var process = Process(603, "1cv8c.exe", "", SessionStartedAt.AddSeconds(-10)) with { Owner = owner };

        ClientProcessMatcher.Match([session], [process], MaxStartDelay)[session.SessionId]
            .Status.Should().Be(ClientKillStatus.NotFound);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"/S srv\buh")]
    public void Match_TerminalServerUsersStartedTogether_AssignsByOwner(string commandLine)
    {
        var firstSession = Session("1CV8C", SessionStartedAt, "buh");
        var secondSession = Session("1CV8C", SessionStartedAt, "buh") with { UserName = "OTHER" };
        var firstProcess = Process(604, "1cv8c.exe", commandLine, SessionStartedAt.AddSeconds(-10));
        var secondProcess = Process(605, "1cv8c.exe", commandLine, SessionStartedAt.AddSeconds(-10))
            with { Owner = @"CORP\other", OwnerSid = "S-1-5-21-1-1-1-2" };

        var matches = ClientProcessMatcher.Match([firstSession, secondSession], [secondProcess, firstProcess], MaxStartDelay);

        matches[firstSession.SessionId].Status.Should().Be(ClientKillStatus.Ready);
        matches[firstSession.SessionId].Process.Should().Be(firstProcess);
        matches[secondSession.SessionId].Status.Should().Be(ClientKillStatus.Ready);
        matches[secondSession.SessionId].Process.Should().Be(secondProcess);
    }

    private static ClientSessionRef Session(string appId, DateTime startedAt, string infobaseName) =>
        new(Guid.NewGuid(), appId, startedAt, infobaseName, "user");

    private static RemoteClientProcess Process(uint processId, string name, string commandLine, DateTime createdAt) =>
        new("pc01", processId, name, commandLine, createdAt, @"CORP\user", "S-1-5-21-1-1-1-1");
}
