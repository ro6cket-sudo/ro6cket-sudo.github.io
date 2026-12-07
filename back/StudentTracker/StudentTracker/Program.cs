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

var connectionString = builder.Configuration.GetConnectionString("StudentTracker")
    ?? "Host=127.0.0.1;Database=studenttracker;Username=studenttracker";

builder.Services.AddDbContext<TrackerDb>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddScoped<AuthService>();

builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
        SessionAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddAuthorization();

builder.Services.AddOpenApi();
builder.Services.AddSingleton<InMemoryTrackerStore>();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var app = builder.Build();

if (app.Configuration.GetValue("Database:AutoMigrate", app.Environment.IsDevelopment()))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TrackerDb>();
    await db.Database.MigrateAsync();

    if (app.Configuration.GetValue("Auth:SeedDemoUsers", false))
    {
        var authService = scope.ServiceProvider.GetRequiredService<AuthService>();
        await authService.SeedDemoUsersAsync();
    }
}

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
