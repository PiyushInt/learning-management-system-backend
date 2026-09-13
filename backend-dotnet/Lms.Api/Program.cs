using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Lms.Api.Data;
using Lms.Api.Infrastructure;
using Lms.Api.Models;
using Lms.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql.NameTranslation;

var builder = WebApplication.CreateBuilder(args);
var settings = Settings.Read(builder.Configuration, builder.Environment);
var trustedProxies = (builder.Configuration["TRUSTED_PROXIES"] ?? "")
    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(IPAddress.Parse).ToArray();
builder.Services.Configure<ForwardedHeadersOptions>(options => {
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var proxy in trustedProxies) options.KnownProxies.Add(proxy);
});
builder.WebHost.ConfigureKestrel(options => { options.Limits.MaxRequestBodySize = 10 * 1024; options.AddServerHeader = false; });
builder.Services.AddSingleton(settings);
builder.Services.AddDbContext<LmsDbContext>(options => options.UseNpgsql(settings.ConnectionString, pg => {
    pg.SetPostgresVersion(15, 0);
    pg.MapEnum<Role>("Role", "public", LmsDbContext.EnumNames);
    pg.MapEnum<SubmissionStatus>("SubmissionStatus", "public", LmsDbContext.EnumNames);
}));
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LmsService>();
builder.Services.AddControllers(options => options.AllowEmptyInputInBodyModelBinding = true).AddJsonOptions(options => {
    options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    options.JsonSerializerOptions.PropertyNameCaseInsensitive = false;
});
builder.Services.Configure<ApiBehaviorOptions>(options => {
    options.InvalidModelStateResponseFactory = context => new BadRequestObjectResult(ApiErrors.Body(context.HttpContext,
        "Invalid request fields. Check required values, types, and allowed fields.", "VALIDATION_ERROR"));
});
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => {
    if (settings.CorsOrigins.Length > 0) policy.WithOrigins(settings.CorsOrigins);
    policy.WithMethods("GET", "POST", "PUT", "DELETE").WithHeaders("Content-Type", "Authorization");
}));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => {
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters {
        ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = true,
        ValidateIssuerSigningKey = true, RequireSignedTokens = true, RequireExpirationTime = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.JwtSecret)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256], RoleClaimType = "role", NameClaimType = "id", ClockSkew = TimeSpan.Zero
    };
    options.Events = new JwtBearerEvents {
        OnTokenValidated = context => {
            if (!int.TryParse(context.Principal?.FindFirstValue("id"), out var id) || id <= 0 ||
                context.Principal?.FindFirstValue("role") is not ("TEACHER" or "STUDENT"))
                context.Fail("Invalid claims");
            return Task.CompletedTask;
        },
        OnChallenge = context => {
            context.HandleResponse();
            var provided = !string.IsNullOrEmpty(context.Request.Headers.Authorization);
            return ApiErrors.Write(context.HttpContext, provided ? 403 : 401,
                provided ? "Invalid token." : "Access Denied: No Token Provided!", provided ? "FORBIDDEN" : "UNAUTHORIZED");
        },
        OnForbidden = context => ApiErrors.Write(context.HttpContext, 403, "Access denied. Insufficient permissions.", "FORBIDDEN")
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options => {
    foreach (var (name, limit, window) in new[] { ("login", settings.LoginLimit, TimeSpan.FromMinutes(15)), ("register", settings.RegisterLimit, TimeSpan.FromHours(1)) })
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window, QueueLimit = 0, AutoReplenishment = true }));
    options.OnRejected = async (context, ct) => {
        context.HttpContext.Response.StatusCode = 429;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        await context.HttpContext.Response.WriteAsJsonAsync(new { error = "TOO_MANY_REQUESTS", message = "Too many attempts, please try again later" }, ct);
    };
});
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);

var app = builder.Build();
if (args.Contains("--migrate") || args.Contains("--baseline"))
{
    using var scope = app.Services.CreateScope();
    await DatabaseSetup.Run(scope.ServiceProvider.GetRequiredService<LmsDbContext>(), args.Contains("--baseline"));
    return;
}
if (trustedProxies.Length > 0) app.UseForwardedHeaders();
app.Use(ApiErrors.Middleware);
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapGet("/", () => new { message = "Welcome to Mini LMS Backend API" });
app.MapGet("/health", () => new { status = "UP" });
app.MapGet("/ready", async (LmsDbContext db, CancellationToken ct) => {
    try { await db.Database.ExecuteSqlRawAsync("SELECT 1", ct); return Results.Json(new { status = "READY" }); }
    catch { return Results.Json(new { status = "UNAVAILABLE" }, statusCode: 503); }
});
app.Run();

public partial class Program;
