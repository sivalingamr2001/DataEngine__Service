using DataEngine.API.Interfaces;
using DataEngine.Core;
using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Interfaces;
using Scalar.AspNetCore;

namespace DataEngine.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Core App Setup
        builder.Services.AddControllers();

        // 1. Native OpenAPI Document Generation Setup (.NET Core standard)
        builder.Services.AddOpenApi();

        // Database Configuration Extraction
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
        var provider = Enum.TryParse<DatabaseProvider>(builder.Configuration["ConnectionStrings:Provider"], true, out var parsedProvider)
            ? parsedProvider
            : DatabaseProvider.MySQL;

        builder.Services.AddDataEngineCore(new DatabaseConfig
        {
            ConnectionString = connectionString,
            Provider = provider
        });

        // Register IDynProcessRepository implementation
        builder.Services.AddScoped<IDynProcessRepository, DynProcessRepository>();

        var app = builder.Build();

        // Database Seeding Engine
        using (var scope = app.Services.CreateScope())
        {
            var seedingService = scope.ServiceProvider.GetRequiredService<ISeedingService>();
            await seedingService.SeedAsync();
        }

        // Middleware Mapping Pipeline
        if (app.Environment.IsDevelopment())
        {
            // Maps the metadata endpoint out to /openapi/v1.json
            app.MapOpenApi();

            // Mounts the interactive REST endpoint dashboard cleanly at /scalar/v1
            app.MapScalarApiReference(options =>
            {
                options.WithTitle("DataEngine Management API")
                       .WithTheme(ScalarTheme.Purple)
                       .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);
            });
        }

        app.UseHttpsRedirection();
        app.UseAuthorization();
        app.MapControllers();

        await app.RunAsync();
    }
}
