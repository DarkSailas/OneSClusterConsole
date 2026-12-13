using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Tests.Core;

public class WindowsServiceTests
{
    [Theory]
    [InlineData(@"""C:\Program Files\1cv8\8.3.25.1445\bin\ragent.exe"" -debug -srvc -agent", OneSServiceKind.Agent)]
    [InlineData(@"C:\1cv8\bin\RAS.EXE cluster --service", OneSServiceKind.Ras)]
    [InlineData(@"""C:\Program Files\1cv8\bin\crserver.exe"" -srvc", OneSServiceKind.Crserver)]
    [InlineData(@"C:\Program Files\1cv8\8.3.24.1691\bin\ras.exe cluster --service", OneSServiceKind.Ras)]
    public void KindOf_RecognizesOneSExecutables(string pathName, OneSServiceKind kind) =>
        ServiceCommandLine.KindOf(pathName).Should().Be(kind);

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe -k netsvcs")]
    [InlineData(@"""C:\Program Files\Tools\ragent.exe.bak""")]
    [InlineData("")]
    public void KindOf_ReturnsNullForOtherServices(string pathName) =>
        ServiceCommandLine.KindOf(pathName).Should().BeNull();

    [Fact]
    public void Describe_Agent_ReadsQuotedOptions()
    {
        const string path = @"""C:\Program Files\1cv8\8.3.25.1445\bin\ragent.exe"" -debug -srvc -agent -regport 2541 -port 2540 -range 2560:2591 -d ""C:\Program Files\1cv8\srvinfo""";

        var service = ServiceCommandLine.Describe(new OneSWindowsService { Name = "1C:Enterprise 8.3 Server Agent" }, OneSServiceKind.Agent, path);

        service.Kind.Should().Be(OneSServiceKind.Agent);
        service.PlatformVersion.Should().Be("8.3.25.1445");
        service.Port.Should().Be(2540);
        service.RegPort.Should().Be(2541);
        service.PortRange.Should().Be("2560:2591");
        service.Directory.Should().Be(@"C:\Program Files\1cv8\srvinfo");
        service.CommandLine.Should().Be(path);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\1cv8\8.3.27.2342\bin\ragent.exe"" -srvc -agent", "x64")]
    [InlineData(@"""C:\Program Files (x86)\1cv8\8.3.17.1496\bin\ragent.exe"" -srvc -agent", "x86")]
    [InlineData(@"C:\Program Files (x86)\1cv8\8.3.17.1496\bin\ras.exe cluster --service", "x86")]
    [InlineData(@"D:\1cv8\8.3.24.1691\bin\ragent.exe -srvc -agent", "")]
    public void Describe_DetectsBitnessFromInstallFolder(string path, string bitness) =>
        ServiceCommandLine.Describe(new OneSWindowsService(), OneSServiceKind.Agent, path).Bitness.Should().Be(bitness);

    [Fact]
    public void Describe_Agent_UsesPlatformDefaults()
    {
        var service = ServiceCommandLine.Describe(new OneSWindowsService(), OneSServiceKind.Agent, @"C:\1cv8\bin\ragent.exe -srvc -agent");

        service.Port.Should().Be(1540);
        service.RegPort.Should().Be(1541);
        service.PortRange.Should().Be("1560:1591");
        service.PlatformVersion.Should().BeEmpty();
    }

    [Fact]
    public void Describe_Ras_ReadsPortAndAgentAddress()
    {
        var withOptions = ServiceCommandLine.Describe(new OneSWindowsService(), OneSServiceKind.Ras,
            @"""C:\Program Files\1cv8\8.3.24.1691\bin\ras.exe"" cluster --service --port=2545 app01:2540");
        withOptions.Port.Should().Be(2545);
        withOptions.AgentAddress.Should().Be("app01:2540");

        var defaults = ServiceCommandLine.Describe(new OneSWindowsService(), OneSServiceKind.Ras, @"C:\1cv8\bin\ras.exe cluster --service");
        defaults.Port.Should().Be(1545);
        defaults.AgentAddress.Should().Be("localhost:1540");
    }

    [Fact]
    public void Describe_UnquotedPathWithSpaces_ReadsVersionAndOptions()
    {
        var service = ServiceCommandLine.Describe(new OneSWindowsService(), OneSServiceKind.Ras,
            @"C:\Program Files\1cv8\8.3.24.1691\bin\ras.exe cluster --service --port=1645 app01:1640");

        service.PlatformVersion.Should().Be("8.3.24.1691");
        service.Port.Should().Be(1645);
        service.AgentAddress.Should().Be("app01:1640");
    }

    [Fact]
    public void Describe_Crserver_DefaultPortAndInvalidPortIgnored()
    {
        ServiceCommandLine.Describe(new OneSWindowsService(), OneSServiceKind.Crserver, @"C:\1cv8\bin\crserver.exe -srvc -port 99999")
            .Port.Should().Be(1542);
    }
}
