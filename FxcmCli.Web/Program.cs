using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Claims;
using FxcmCli.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

static string LocateWebRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "wwwroot");
        if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
    }
    return Path.Combine(AppContext.BaseDirectory, "wwwroot");
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = LocateWebRoot(),
});
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});

var options = WebOptions.FromEnvironment();

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<PasswordStore>();
builder.Services.AddSingleton<ProfileCatalog>();
builder.Services.AddSingleton<CliSessionManager>();
builder.Services.AddSingleton<NotifyDaemon>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NotifyDaemon>());
builder.Services.AddHostedService<IdleReaper>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "fxcmweb_auth";
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.HttpOnly = true;
        o.ExpireTimeSpan = TimeSpan.FromDays(30);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    });

var app = builder.Build();

_ = app.Services.GetRequiredService<PasswordStore>();

app.Logger.LogInformation("fxcmcli web wrapper 启动: cli={Cli} workdir={Dir} settings={Settings}",
    options.CliBin, options.CliWorkDir, options.SettingsPath);
if (!File.Exists(options.CliBin))
    app.Logger.LogWarning("未找到 fxcmcli 可执行文件: {Cli}，请检查 FXCMCLI_BIN 配置。", options.CliBin);

app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        var ct = ctx.Response.ContentType;
        if (ct is not null && (ct.Contains("javascript") || ct.Contains("text/css") || ct.Contains("text/html")))
            ctx.Response.Headers["Cache-Control"] = "no-cache";
        return Task.CompletedTask;
    });
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseWebSockets();
app.UseAuthentication();

app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    var isPublic = path.StartsWithSegments("/api/auth/login") || path.StartsWithSegments("/healthz");
    var isProtectedArea = path.StartsWithSegments("/api") || path.StartsWithSegments("/ws");
    if (!isPublic && isProtectedArea && ctx.User.Identity?.IsAuthenticated != true)
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }
    await next();
});

app.MapGet("/healthz", () => Results.Ok(new { ok = true, ts = DateTimeOffset.UtcNow }));

app.MapPost("/api/auth/login", async (LoginRequest req, PasswordStore store, HttpContext ctx) =>
{
    var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
    if (!LoginThrottle.TryBegin(ip))
        return Results.Json(new { error = "尝试次数过多，请稍后再试。" }, statusCode: 429);

    if (string.IsNullOrEmpty(req.Password) || !store.Verify(req.Password))
    {
        LoginThrottle.RecordFailure(ip);
        return Results.Json(new { error = "密码错误。" }, statusCode: 401);
    }

    LoginThrottle.Reset(ip);
    var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    return Results.Ok(new { ok = true });
});

app.MapPost("/api/auth/logout", async (HttpContext ctx) =>
{
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Ok(new { ok = true });
});

app.MapPost("/api/auth/password", async (ChangePasswordRequest req, PasswordStore store) =>
{
    try
    {
        store.SetPassword(req.Current ?? "", req.NewPassword ?? "");
        return Results.Ok(new { ok = true });
    }
    catch (UnauthorizedAccessException)
    {
        return Results.Json(new { error = "当前密码不正确。" }, statusCode: 401);
    }
    catch (ArgumentException ex)
    {
        return Results.Json(new { error = ex.Message }, statusCode: 400);
    }
});

app.MapGet("/api/profiles", (ProfileCatalog catalog) => Results.Ok(catalog.List()));

app.MapGet("/api/sessions", (CliSessionManager manager) => Results.Ok(
    manager.All.Select(p => new
    {
        id = p.Id,
        label = p.Label,
        profileId = p.ProfileId,
        startedAt = p.StartedAtUtc,
        hasExited = p.HasExited,
        exitCode = p.ExitCode,
    })));

app.MapPost("/api/sessions", (CreateSessionRequest req, CliSessionManager manager) =>
{
    try
    {
        var mode = req.ProfileId >= 0 ? "login" : req.Mode ?? "";
        var proc = manager.Start(req.ProfileId, mode, req.SetupName);
        return Results.Ok(new { id = proc.Id, label = proc.Label });
    }
    catch (ArgumentException ex)
    {
        return Results.Json(new { error = ex.Message }, statusCode: 400);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Json(new { error = ex.Message }, statusCode: 502);
    }
});

app.MapDelete("/api/sessions/{id}", async (string id, CliSessionManager manager) =>
    await manager.RemoveAsync(id) ? Results.Ok(new { ok = true }) : Results.NotFound());

app.MapPost("/api/notify/test", async (NotifyDaemon daemon) =>
{
    var results = await daemon.SendTestAsync();
    return Results.Ok(new
    {
        ok = results.Values.All(v => v.Ok),
        results = results.ToDictionary(kv => kv.Key, kv => new { ok = kv.Value.Ok, error = kv.Value.Error }),
    });
});

app.MapGet("/ws/term/{id}", async (string id, HttpContext ctx, CliSessionManager manager) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
        return Results.BadRequest("WebSocket required");

    var proc = manager.Get(id);
    if (proc is null)
        return Results.NotFound("session not found");

    var ws = await ctx.WebSockets.AcceptWebSocketAsync(new Microsoft.AspNetCore.Http.WebSocketAcceptContext
    {
        KeepAliveInterval = TimeSpan.FromSeconds(30),
    });
    await proc.AttachAsync(ws, ctx.RequestAborted);
    return Results.Empty;
});

app.Run();

internal static class LoginThrottle
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, (int Failures, DateTime LockedUntil)> States = new();

    public static bool TryBegin(string ip) =>
        !States.TryGetValue(ip, out var s) || DateTime.UtcNow >= s.LockedUntil;

    public static void RecordFailure(string ip)
    {
        States.AddOrUpdate(ip,
            _ => (1, DateTime.MinValue),
            (_, s) =>
            {
                var failures = s.Failures + 1;
                return failures >= MaxFailures ? (0, DateTime.UtcNow + Lockout) : (failures, DateTime.MinValue);
            });
        if (States.Count > 4096) Prune();
    }

    public static void Reset(string ip) => States.TryRemove(ip, out _);

    private static void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in States)
            if (now >= kv.Value.LockedUntil && kv.Value.Failures == 0)
                States.TryRemove(kv.Key, out _);
    }
}

internal sealed record LoginRequest(string? Password);
internal sealed record ChangePasswordRequest(string? Current, string? NewPassword);
internal sealed record CreateSessionRequest(int ProfileId = -1, string? Mode = null, string? SetupName = null);

