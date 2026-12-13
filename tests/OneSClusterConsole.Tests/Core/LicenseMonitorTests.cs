using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Tests.Core;

public class LicenseMonitorTests
{
    private const string SlkPage = """
        <ul class="series">
            <li id="1C4E" class="serie li" storable>
                <div class="serie-header">
                    <h2><span class="serie-keyid">1C4E</span> 1С:Управление микрофинансовой организацией, КОРП</h2>
                </div>
                <div class="info-block">
                    <ul class="licenses">
                        <li class="license enabled virtual" id="1000001">
                            <div class="license-keyno">С/Н 1000001 <span class="license-regno">(рег.№ 10000001)</span></div>
                            <div class="license-keytype">Дополнительный 10 лиц.</div>
                            <div class="license-itn">ИНН 7700000000</div>
                            <div class="license-iec">КПП 770001001</div>
                            <div class="license-status">Доступен</div>
                        </li>
                    </ul>
                    <div class="tooltiped"><a href="#">\\app-01</a> (10.0.0.5)</div><div>rphost.exe</div>
                </div>
            </li>
        </ul>
        <ul class="series">
            <li id="EA49" class="serie li disabled" storable>
                <div class="serie-header">
                    <h2><span class="serie-keyid">EA49</span> Отраслевое решение</h2>
                </div>
                <div class="info-block">
                    <ul class="licences">
                        <li class="licence disabled virtual" id="2000001"><div class="licence-keyno">С/Н 2000001</div><div class="licence-keytype">Основной 5 лиц.</div><div class="licence-itn">ИНН 7700000000</div><div class="licence-status">Срок действия истёк 03.05.2026</div></li>
                    </ul>
                </div>
            </li>
        </ul>
        """;

    private const string GuardantPage = """
        <ol><img align="middle" src="code.gif">&nbsp;<a href="objparams.htm?code=1000000001">YUVERS+</a>
        <ol><img align="middle" src="nousbdon.gif">&nbsp;<a href="objparams.htm?dongle_id=439041025">Guardant Net II (0x1A2B3C01)</a>
        <ol><img align="middle" src="license.gif">&nbsp;<a href="objparams.htm?dongle_id=439041025&lms_id=-1">Общий ресурс ключа  (2/2)</a>
        <ol><a href="objparams.htm?lic_id=0">rphost.exe (app-01.corp.local)</a></ol>
        <ol><a href="objparams.htm?lic_id=1">rphost.exe (app-02.corp.local)</a></ol></ol></ol>
        <ol><img align="middle" src="usbdong.gif">&nbsp;<a href="objparams.htm?dongle_id=439041026">Guardant Net II (0x1A2B3C02)</a>
        <ol><img align="middle" src="license.gif">&nbsp;<a href="objparams.htm?dongle_id=439041026&lms_id=-1">Общий ресурс ключа  (1/31)</a>
        <ol><a href="objparams.htm?lic_id=2">rphost.exe (app-03.corp.local)</a></ol></ol></ol></ol>
        </body>
        """;

    private const string SentinelPage = """
        /*JSON:features*/
        {"ndx":"1","ven":"DWRDA","haspid":"100000000000000001","fid":"99","fn":"Format","isloc":"1","typ":"HASP-SL-AdminMode","logc":"3","logl":"50"},
        {"ndx":"2","ven":"68704","haspid":"200000000000000002","fid":"0","fn":"","isloc":"1","typ":"HASP-HL"},
        {"ndx":"3","ven":"68704","haspid":"300000000000000003","fid":"7","fn":"","isloc":"0","typ":"HASP-HL","logl":"Unlimited"}
        """;

    [Fact]
    public void ParseSlk_ReadsSeriesKeysAndConnections()
    {
        var licenses = LicensePageParser.ParseSlk(SlkPage);

        licenses.Should().HaveCount(2);
        var active = licenses[0];
        active.Series.Should().Be("1C4E");
        active.KeyId.Should().Be("1000001");
        active.RegNumber.Should().Be("10000001");
        active.Total.Should().Be(10);
        active.InUse.Should().Be(1);
        active.Active.Should().BeTrue();
        active.Medium.Should().Be("Программная");
        active.Organization.Should().Be("ИНН 7700000000 / КПП 770001001");
        active.Clients.Should().ContainSingle().Which.Should().StartWith("app-01 (10.0.0.5)");

        var expired = licenses[1];
        expired.Active.Should().BeFalse();
        expired.Total.Should().Be(5);
        expired.InUse.Should().Be(0);
        expired.Status.Should().Contain("истёк");
        expired.Clients.Should().BeEmpty();
    }

    [Fact]
    public void ParseGuardant_SplitsDonglesAndCountsClients()
    {
        var licenses = LicensePageParser.ParseGuardant(GuardantPage);

        licenses.Should().HaveCount(2);
        licenses[0].Product.Should().Contain("Ювелирсофт");
        licenses[0].KeyId.Should().Be("0x1A2B3C01");
        licenses[0].Total.Should().Be(2);
        licenses[0].InUse.Should().Be(2);
        licenses[1].Total.Should().Be(31);
        licenses[1].Clients.Should().Equal("rphost.exe (app-03.corp.local)");
    }

    [Fact]
    public void ParseSentinel_ReadsFeaturesAndLogins()
    {
        var licenses = LicensePageParser.ParseSentinel(SentinelPage);

        licenses.Should().HaveCount(2, "фича 0 без имени — служебная запись ключа");
        licenses[0].Product.Should().Contain("Далион");
        licenses[0].Medium.Should().Be("Программная");
        licenses[0].InUse.Should().Be(3);
        licenses[0].Total.Should().Be(50);
        licenses[1].Product.Should().Be("HASP, фича 7");
        licenses[1].Medium.Should().Be("Аппаратная");
        licenses[1].Total.Should().BeNull();
        licenses[1].Status.Should().Be("Ключ на другом сервере");
    }

    [Fact]
    public async Task Refresh_RunningServices_ProbesOnlyTheirMonitors()
    {
        var wmi = new FakeWindowsServiceManager();
        wmi.NamedServices["key01"] =
        [
            Service("LicenceServer30", "Running"),
            Service("hasplms", "Running"),
            Service("GLDS", "Stopped", "Auto"),
        ];
        var http = new FakeHttp { ["http://key01:9099/"] = SlkPage, ["http://key01:1947/_int_/tab_feat.html"] = SentinelPage };
        using var monitor = Create(wmi, http, "key01");

        var report = await monitor.RefreshAsync();

        http.Requested.Should().BeEquivalentTo("http://key01:9099/", "http://key01:1947/_int_/tab_feat.html");
        var host = report.Hosts.Should().ContainSingle().Subject;
        host.Environment.Should().Be("PROD");
        host.Services.Should().HaveCount(3);
        host.Endpoints.Should().OnlyContain(e => e.Ok);
        host.Licenses.Should().HaveCount(4);
        host.Health.Should().Be(LicenseHealth.Error);
        host.Problems.Should().Contain("Служба GLDS: остановлена").And.Contain("Неактивных лицензий: 1");
        monitor.Current.CheckedAt.Should().NotBeNull();
        monitor.Current.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task Refresh_WmiUnavailable_KeepsOnlyAnsweredMonitors()
    {
        var wmi = new FakeWindowsServiceManager();
        wmi.UnreachableHosts.Add("key02");
        wmi.UnreachableHosts.Add("key03");
        var http = new FakeHttp { ["http://key02:3185/monitor.htm"] = GuardantPage };
        using var monitor = Create(wmi, http, "key02", "key03");

        var report = await monitor.RefreshAsync();

        http.Requested.Should().HaveCount(6, "без WMI проверяются все три монитора на каждом хосте");
        var key02 = report.Hosts[0];
        key02.Endpoints.Should().ContainSingle().Which.Source.Should().Be(LicenseSource.Guardant);
        key02.Health.Should().Be(LicenseHealth.Warn);
        key02.Problems.Should().Contain(p => p.StartsWith("Службы не проверены"))
            .And.Contain(p => p.StartsWith("Заняты все места: Ювелирсофт (YUVERS+) (0x1A2B3C01)"));

        var key03 = report.Hosts[1];
        key03.Endpoints.Should().BeEmpty();
        key03.Health.Should().Be(LicenseHealth.Error);
        key03.Problems.Should().ContainSingle().Which.Should().StartWith("Нет ответа: WMI на key03 недоступен");
    }

    [Fact]
    public async Task Refresh_RunningServiceWithSilentMonitor_IsError()
    {
        var wmi = new FakeWindowsServiceManager();
        wmi.NamedServices["key04"] = [Service("LicenceServer30", "Running"), Service("HASP Loader", "Stopped", "Disabled")];
        using var monitor = Create(wmi, new FakeHttp(), "key04");

        var host = (await monitor.RefreshAsync()).Hosts.Single();

        host.Health.Should().Be(LicenseHealth.Error);
        host.Problems.Should().ContainSingle().Which.Should().StartWith("1С:СЛК не отвечает (key04:9099)");
    }

    [Fact]
    public async Task Refresh_NoLicenseServicesOnHost_IsError()
    {
        using var monitor = Create(new FakeWindowsServiceManager(), new FakeHttp(), "key05");

        var host = (await monitor.RefreshAsync()).Hosts.Single();

        host.Health.Should().Be(LicenseHealth.Error);
        host.Problems.Should().Equal("Службы ключей не найдены");
    }

    [Fact]
    public async Task Refresh_MonitorAnswersHttpError_IsNotProblem()
    {
        var wmi = new FakeWindowsServiceManager();
        wmi.NamedServices["key06"] = [Service("GLDS", "Running"), Service("hasplms", "Running")];
        var http = new FakeHttp { ["http://key06:3185/monitor.htm"] = GuardantPage };
        http.Status["http://key06:1947/_int_/tab_feat.html"] = HttpStatusCode.Forbidden;
        using var monitor = Create(wmi, http, "key06");

        var host = (await monitor.RefreshAsync()).Hosts.Single();

        var sentinel = host.Endpoints.Single(e => e.Source == LicenseSource.Sentinel);
        sentinel.Refused.Should().BeTrue();
        sentinel.Error.Should().Be("HTTP 403 Forbidden");
        host.Health.Should().Be(LicenseHealth.Warn, "закрытый монитор Sentinel не ошибка, предупреждение — только занятый ключ Guardant");
        host.Problems.Should().ContainSingle().Which.Should().StartWith("Заняты все места");
    }

    [Fact]
    public async Task Refresh_UnknownServicesButMonitorAnswers_IsWarning()
    {
        var http = new FakeHttp { ["http://key07:9099/"] = SlkPage };
        using var monitor = Create(new FakeWindowsServiceManager(), http, "key07");

        var host = (await monitor.RefreshAsync()).Hosts.Single();

        http.Requested.Should().HaveCount(3);
        host.Endpoints.Should().ContainSingle().Which.Source.Should().Be(LicenseSource.Slk);
        host.Health.Should().Be(LicenseHealth.Warn);
        host.Problems.Should().Contain("Службы из списка Services не найдены, монитор лицензий отвечает");
    }

    [Fact]
    public void Assess_FullKeysOfOneProduct_GroupedIntoOneWarning()
    {
        LicenseRecord Key(string id) => new() { Source = LicenseSource.Guardant, Product = "Ювелирсофт", KeyId = id, Total = 1, InUse = 1 };
        var endpoints = new[] { new LicenseEndpointStatus { Source = LicenseSource.Guardant, Ok = true } };

        var (health, problems) = LicenseMonitor.Assess("", [Service("GLDS", "Running")], endpoints, [Key("a"), Key("b"), Key("c")]);

        health.Should().Be(LicenseHealth.Warn);
        problems.Should().Equal("Заняты все места: Ювелирсофт, ключей 3");
    }

    [Fact]
    public void Config_DefaultServicesUsedOnlyWhenListEmpty()
    {
        new LicensesConfig().EffectiveServices.Should().Contain(["hasplms", "LicenceServer30", "GLDS", "HASP Loader"]);
        new LicensesConfig { Services = ["MyKeys"] }.EffectiveServices.Should().Equal("MyKeys");
    }

    private static WindowsServiceState Service(string name, string state, string startMode = "Auto") =>
        new() { Name = name, DisplayName = name, State = state, StartMode = startMode };

    private static LicenseMonitor Create(FakeWindowsServiceManager wmi, FakeHttp http, params string[] hosts) =>
        new(Options.Create(new ConsoleConfig
        {
            Licenses = new LicensesConfig
            {
                RequestTimeoutSeconds = 2,
                Servers = hosts.Select(h => new DiscoveryHost { Host = h, Environment = "PROD" }).ToList(),
            },
        }), wmi, NullLogger<LicenseMonitor>.Instance, http);

    /// <summary>Страницы мониторов по адресу; на остальные адреса — отказ соединения.</summary>
    private sealed class FakeHttp : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _pages = [];
        private readonly List<string> _requested = [];

        public string this[string url] { set => _pages[url] = value; }

        public Dictionary<string, HttpStatusCode> Status { get; } = [];

        public IReadOnlyList<string> Requested
        {
            get
            {
                lock (_requested)
                {
                    return [.. _requested];
                }
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            lock (_requested)
            {
                _requested.Add(url);
            }
            if (Status.TryGetValue(url, out var status))
            {
                return Task.FromResult(new HttpResponseMessage(status));
            }
            return _pages.TryGetValue(url, out var html)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) })
                : Task.FromException<HttpResponseMessage>(new HttpRequestException("Подключение не установлено"));
        }
    }
}
