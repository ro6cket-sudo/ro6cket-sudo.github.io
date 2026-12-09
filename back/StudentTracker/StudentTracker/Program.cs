using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using StudentTracker.Auth;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Services;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 144L * 1024 * 1024);

var connection = builder.Configuration.GetConnectionString("StudentTracker")
    ?? throw new InvalidOperationException("Set ConnectionStrings__StudentTracker to a PostgreSQL connection string.");

builder.Services.AddDbContext<TrackerDb>(options => options.UseNpgsql(connection));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOpenApi();

const string combinedAuthScheme = "TrackerAuth";
builder.Services.AddAuthentication(combinedAuthScheme)
    .AddPolicyScheme(combinedAuthScheme, combinedAuthScheme, options =>
    {
        options.ForwardDefaultSelector = context =>
            AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header)
            && header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)
                ? TrackerAuthentication.SchemeName
                : SessionAuthenticationHandler.SchemeName;
    })
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
        SessionAuthenticationHandler.SchemeName,
        _ => { })
    .AddScheme<AuthenticationSchemeOptions, TrackerAuthentication>(
        TrackerAuthentication.SchemeName,
        _ => { });

builder.Services.AddAuthorization();

builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddScoped<ICredentialVerifier, PasswordCredentialVerifier>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<CommandExecutor>();
builder.Services.AddScoped<ProjectPolicy>();
builder.Services.AddScoped<ProjectService>();
builder.Services.AddScoped<ProjectQueries>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddScoped<DuplicateResolver>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<AttachmentService>();
builder.Services.AddScoped<IAttachmentStorage, PostgresAttachmentStorage>();
builder.Services.AddSingleton<IEmailGateway, SmtpEmailGateway>();
builder.Services.AddHostedService<EmailDeliveryWorker>();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TrackerDb>();
    var shouldMigrate = app.Configuration.GetValue<bool?>("Database:Migrate")
        ?? app.Configuration.GetValue("Database:AutoMigrate", app.Environment.IsDevelopment());
    if (shouldMigrate)
    {
        await db.Database.MigrateAsync();
    }

    await AccountProvisioning.Provision(
        db,
        scope.ServiceProvider.GetRequiredService<IPasswordHasher<UserAccount>>(),
        app.Configuration,
        CancellationToken.None);

    if (app.Configuration.GetValue("Auth:SeedDemoUsers", false))
    {
        var authService = scope.ServiceProvider.GetRequiredService<AuthService>();
        await authService.SeedDemoUsersAsync();
    }
}

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (TrackerFault fault)
    {
        await Results.Problem(statusCode: fault.Status, title: fault.Message).ExecuteAsync(context);
    }
    catch (DbUpdateConcurrencyException conflict)
    {
        app.Logger.LogWarning("Concurrent update for {EntityTypes}.",
            string.Join(", ", conflict.Entries.Select(e => e.Metadata.ClrType.Name)));
        await Results.Problem(statusCode: 409, title: "Данные изменились. Обновите их и повторите действие.")
            .ExecuteAsync(context);
    }
});

var frontendRoot = FindFrontendRoot(app.Environment.ContentRootPath);
if (frontendRoot is not null)
{
    var fileProvider = new PhysicalFileProvider(frontendRoot);

    app.Use(async (context, next) =>
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/back", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/.", StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next();
    });

    app.UseDefaultFiles(new DefaultFilesOptions
    {
        FileProvider = fileProvider
    });

    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = fileProvider
    });
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapOpenApi("/swagger/{documentName}/swagger.json");
    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "swagger";
    });
}

app.Run();

static string? FindFrontendRoot(string startPath)
{
    var dir = new DirectoryInfo(startPath);
    for (var i = 0; i < 6 && dir is not null; i++)
    {
        if (File.Exists(Path.Combine(dir.FullName, "index.html")))
        {
            return dir.FullName;
        }

        dir = dir.Parent;
    }

    return null;
}
