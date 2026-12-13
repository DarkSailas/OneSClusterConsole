using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Tests.Web;

/// <summary>Хост консоли для тестов: вместо Negotiate — схема, берущая пользователя и роль из заголовков.</summary>
public sealed class ConsoleWebFactory : WebApplicationFactory<Program>
{
    public const string RoleHeader = "X-Test-Role";

    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "OneSClusterConsole.WebTests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Console:DataDirectory", DataDirectory);
        builder.UseSetting("Console:Ras:ConnectTimeoutSeconds", "3");
        builder.UseSetting("Console:Ras:RequestTimeoutSeconds", "3");
        builder.UseSetting("Console:DefaultCredentials:User", "");
        builder.UseSetting("Console:Licenses:Enabled", "false");
        builder.UseSetting("Access:Rules:0:Role", "Operator");
        builder.UseSetting("Access:Rules:1:Role", "Viewer");
        builder.UseSetting("Access:Rules:1:ViewLicenses", "true");
        builder.ConfigureServices(services =>
        {
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                options.DefaultScheme = TestAuthHandler.SchemeName;
            }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            // Negotiate обрабатывает каждый запрос и требует Kestrel; в TestServer он не нужен.
            services.AddSingleton<IAuthenticationSchemeProvider, NoRequestHandlerSchemeProvider>();
        });
    }

    private sealed class NoRequestHandlerSchemeProvider(IOptions<AuthenticationOptions> options) : AuthenticationSchemeProvider(options)
    {
        public override Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync() =>
            Task.FromResult(Enumerable.Empty<AuthenticationScheme>());
    }

    public HttpClient CreateClient(ConsoleRole role)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(RoleHeader, role.ToString());
        client.DefaultRequestHeaders.Add(AntiForgeryHeaderMiddleware.HeaderName, "1");
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Test";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(RoleHeader, out var roleHeader) || !Enum.TryParse<ConsoleRole>(roleHeader, out var role))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, $@"TEST\{role.ToString().ToLowerInvariant()}"),
                new(ClaimTypes.PrimarySid, $"S-1-5-21-9-9-9-{(int)role + 1000}"),
            };
            // Как у настоящего пользователя: Admin — из AdminGroups, Operator/Viewer — правила 0 и 1 на все серверы.
            var grant = role switch
            {
                ConsoleRole.Admin => new AccessGrant(true, [], ConsoleRole.Admin),
                ConsoleRole.Operator => new AccessGrant(false, [0], ConsoleRole.Operator),
                ConsoleRole.Viewer => new AccessGrant(false, [1], ConsoleRole.Viewer),
                _ => new AccessGrant(false, [], ConsoleRole.None),
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            principal.AddIdentity(ConsoleRoleClaimsTransformation.CreateIdentity(grant));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
