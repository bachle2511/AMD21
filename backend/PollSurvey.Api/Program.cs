using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Controllers;
using PollSurvey.Api.Data;
using PollSurvey.Api.Hubs;
using PollSurvey.Api.Security;
using PollSurvey.Api.Services;

var builder = WebApplication.CreateBuilder(args);

var trustedProxyAddresses = builder.Configuration
    .GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
if (trustedProxyAddresses.Length > 0)
{
    var knownProxies = trustedProxyAddresses.Select(address =>
        IPAddress.TryParse(address, out var ipAddress)
            ? ipAddress
            : throw new InvalidOperationException("ReverseProxy:KnownProxies must contain valid IP addresses."))
        .ToArray();
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var address in knownProxies)
        {
            options.KnownProxies.Add(address);
        }
    });
}

builder.Services.AddDbContext<PollSurveyDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("PollSurvey");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Configure ConnectionStrings__PollSurvey before using the database.");
    }

    options.UseSqlServer(connectionString);
});

builder.Services.AddScoped<PollService>();
builder.Services.AddScoped<PollVotingService>();
builder.Services.AddScoped<PollAnalyticsService>();
builder.Services.AddScoped<PollResultsNotifier>();
builder.Services.AddOptions<PollExpiryOptions>()
    .BindConfiguration(PollExpiryOptions.SectionName)
    .Validate(options => options.IntervalSeconds > 0 &&
        TimeSpan.FromSeconds(options.IntervalSeconds) <= TimeSpan.FromMilliseconds(uint.MaxValue - 1),
        "PollExpiry:IntervalSeconds must be a positive interval supported by the timer.")
    .ValidateOnStart();
builder.Services.AddSingleton<PollExpiryBackgroundService>();
builder.Services.AddHostedService(services => services.GetRequiredService<PollExpiryBackgroundService>());
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PollSurvey.Api");
var keyRingPath = builder.Configuration["DataProtection:KeyRingPath"];
if (!string.IsNullOrWhiteSpace(keyRingPath))
{
    if (!Path.IsPathFullyQualified(keyRingPath))
    {
        throw new InvalidOperationException("DataProtection:KeyRingPath must be an absolute path.");
    }

    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));
}

builder.Services.AddSingleton<PollVoterCookie>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddSignalR();
builder.Services.AddSingleton(services => new FrontendCompatibility(
    services.GetRequiredService<IConfiguration>().GetSection("FrontendCompatibility:AllowedOrigins").Get<string[]>() ?? [],
    services.GetRequiredService<IWebHostEnvironment>().IsDevelopment()));
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<FrontendCompatibility>((options, compatibility) =>
    options.AddPolicy(FrontendCompatibility.CorsPolicy, policy => policy
    .WithOrigins(compatibility.AllowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .WithExposedHeaders("Date")
    .AllowCredentials()));
// Anyone can upload option images, so limit uploads per client address.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(PollImagesController.UploadRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});
builder.Services.AddHealthChecks()
    .AddCheck<PollDatabaseHealthCheck>("sql", timeout: TimeSpan.FromSeconds(3));

var app = builder.Build();
var frontendCompatibility = app.Services.GetRequiredService<FrontendCompatibility>();

if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    const int migrationAttempts = 30;
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<PollSurveyDbContext>();
            await database.Database.MigrateAsync();
            break;
        }
        catch when (attempt < migrationAttempts)
        {
            app.Logger.LogWarning("SQL Server is not ready for migrations (attempt {Attempt}/{Maximum}). Retrying in 2 seconds.",
                attempt, migrationAttempts);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

if (trustedProxyAddresses.Length > 0)
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseWhen(context => context.Request.Path.StartsWithSegments(FrontendPollsController.Route) ||
    context.Request.Path.StartsWithSegments(PollResultsHub.Route) ||
    context.Request.Path.StartsWithSegments(PollResultsHub.LegacyRoute), frontendTransport =>
{
    frontendTransport.UseCors(FrontendCompatibility.CorsPolicy);
    frontendTransport.Use(async (context, next) =>
    {
        var request = context.Request;
        var isNewHub = request.Path.StartsWithSegments(PollResultsHub.Route);
        var isLegacyHub = request.Path.StartsWithSegments(PollResultsHub.LegacyRoute);
        var isHub = isNewHub || isLegacyHub;
        var sameOrigin = PollRequestOrigin.IsAllowed(request);
        var allowedCrossOrigin = !sameOrigin && frontendCompatibility.IsAllowedOrigin(request);
        var isCompatibilityRequest = !isHub || allowedCrossOrigin || (isNewHub && sameOrigin);
        var allowedTransport = request.IsHttps ||
            (isCompatibilityRequest && frontendCompatibility.AllowsLocalHttp(context));

        if (allowedTransport && (sameOrigin || allowedCrossOrigin))
        {
            if (isCompatibilityRequest)
            {
                FrontendCompatibility.MarkRequest(context);
            }
            await next(context);
            return;
        }

        var title = allowedTransport ? "The request origin is not allowed." :
            isHub ? "HTTPS is required for the poll results hub." : "HTTPS is required.";
        if (!isHub)
        {
            await Results.Json(new { error = title }, statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
            return;
        }

        var code = allowedTransport ? "invalid_origin" : "https_required";
        await Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
    });
});

app.UseWhen(context => !FrontendCompatibility.IsCompatibilityRequest(context), remaining => remaining.UseHttpsRedirection());

app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<PollResultsHub>(PollResultsHub.Route).AllowAnonymous();
app.MapHub<PollResultsHub>(PollResultsHub.LegacyRoute).AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();

app.Run();

public partial class Program
{
}
