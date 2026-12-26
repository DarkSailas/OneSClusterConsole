using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OneSClusterConsole.Core.Extensions;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Infrastructure;
using OneSClusterConsole.Web.Probe;
using OneSClusterConsole.Web.Security;
using OneSClusterConsole.Web.Workers;
using Serilog;
using Serilog.Events;

if (RasProbe.IsProbe(args))
{
    return await RasProbe.RunAsync(args);
}

try
{
    Console.Title = "1С: Cluster Console";
}
catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
{
    // Нет консоли — запуск службой.
}

string webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (!Directory.Exists(webRoot))
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        string candidate = Path.Combine(dir.FullName, "src", "OneSClusterConsole.Web", "wwwroot");
        if (Directory.Exists(candidate))
        {
            webRoot = candidate;
            break;
        }
        dir = dir.Parent;
    }
}

var webAppOptions = new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = webRoot,
};

var builder = WebApplication.CreateBuilder(webAppOptions);

builder.Host.UseWindowsService(options => options.ServiceName = "OneSClusterConsole");

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: Path.Combine(AppContext.BaseDirectory, "logs", "service-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

builder.Host.UseSerilog();

// Core: реестр серверов, пул RAS-соединений, учётные данные, аудит
builder.Services.AddOneSClusterConsoleCore(builder.Configuration);

// Ключи шифрования учётных данных: в каталоге данных, сами ключи защищены DPAPI учётной записи службы
var dataPaths = new DataPaths(builder.Configuration["Console:DataDirectory"] ?? "data");
builder.Services.AddDataProtection()
    .SetApplicationName("OneSClusterConsole")
    .PersistKeysToFileSystem(new DirectoryInfo(dataPaths.KeysDirectory))
    .ProtectKeysWithDpapi();

// Вход по Cookie (AD логин-пароль) и Windows/AD (Negotiate)
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
    {
        options.Cookie.Name = "OneSClusterConsole_Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = false;
        options.Events.OnValidatePrincipal = async context =>
        {
            var rules = context.HttpContext.RequestServices.GetRequiredService<IAccessRuleStore>().GetCurrentRules();
            var claim = context.Principal?.FindFirst(ConsoleRoleClaimsTransformation.RulesRevisionClaim)?.Value;
            if (!Guid.TryParse(claim, out var revision) || revision != rules.Revision)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }

            // Resolve rule indexes against the same snapshot that validated this session.
            context.HttpContext.Items[typeof(AccessRulesDocument)] = rules;
        };
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    })
    .AddNegotiate();
builder.Services.AddSingleton<AccessResolver>();
builder.Services.AddTransient<IClaimsTransformation, ConsoleRoleClaimsTransformation>();
builder.Services.AddAuthorization(options =>
{
    static AuthorizationPolicy RolePolicy(string role) => new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireRole(ConsoleRoleClaimsTransformation.RolePrefix + role)
        .Build();

    var viewer = RolePolicy("Viewer");
    options.AddPolicy(ConsolePolicies.Viewer, viewer);
    options.AddPolicy(ConsolePolicies.Operator, RolePolicy("Operator"));
    options.AddPolicy(ConsolePolicies.Admin, RolePolicy("Admin"));
    options.AddPolicy(ConsolePolicies.SuperAdmin, RolePolicy("SuperAdmin"));
    // Любой API требует как минимум роли наблюдателя, если явно не указано иное.
    options.FallbackPolicy = viewer;
});

builder.Services.AddHostedService<IdleConnectionWorker>();
builder.Services.AddHostedService<DiscoveryWorker>();
builder.Services.AddHostedService<LicenseMonitorWorker>();
builder.Services.AddHostedService<RepositoryRefreshWorker>();

builder.Services.AddControllers(options => options.Filters.Add<ApiExceptionFilter>())
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
{
    Title = "1С: Cluster Console Web API",
    Version = "v1",
    Description = "API веб-консоли администрирования кластеров 1С:Предприятие",
}));

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("1С: Cluster Console is running"));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "1С: Cluster Console Web API v1"));
}

const string contentSecurityPolicy =
    "default-src 'self'; script-src 'self'; style-src 'self'; font-src 'self'; " +
    "img-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    if (!context.Request.Path.StartsWithSegments("/swagger"))
    {
        headers.ContentSecurityPolicy = contentSecurityPolicy; // Swagger UI (только Development) использует inline-скрипты
    }
    await next(context);
});

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate",
});

app.UseRouting();
app.UseMiddleware<AntiForgeryHeaderMiddleware>();
app.UseAuthentication();
// Domain operations already write detailed audit records. Cover remaining commands
// and rejected requests without logging query strings, credentials or payloads.
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (context.User.Identity?.IsAuthenticated != true || !request.Path.StartsWithSegments("/api")
        || HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
    {
        await next();
        return;
    }
    var user = context.GetConsoleUser();
    var activity = System.Diagnostics.Activity.Current;
    bool ok = false;
    try
    {
        await next();
        ok = context.Response.StatusCode < 400;
    }
    finally
    {
        if (activity?.GetCustomProperty("ConsoleAudited") is not true)
        {
            var route = request.RouteValues;
            var target = string.Join("/", new[] { "serverKey", "clusterId", "infobaseId" }
                .Where(route.ContainsKey).Select(k => route[k]));
            await context.RequestServices.GetRequiredService<IAuditLog>().WriteAsync(user,
                $"{request.Method} {route["controller"]}.{route["action"]}", target, success: ok);
        }
    }
});
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();
app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html").AllowAnonymous();

try
{
    string url = builder.Configuration["Kestrel:Endpoints:Http:Url"] ?? "http://*:5080";
    Log.Information("Starting 1С: Cluster Console on {Url}", url);
    if (builder.Configuration.GetSection("Kestrel:Endpoints:Https").Exists() is false)
    {
        Log.Warning("HTTPS не настроен: пароли администраторов 1С, вводимые в консоли, передаются по сети открытым текстом. " +
                    "Добавьте Kestrel:Endpoints:Https с сертификатом.");
    }
    await app.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "1С: Cluster Console terminated unexpectedly");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Точка входа, доступная интеграционным тестам (WebApplicationFactory).</summary>
public partial class Program;
