using DataEngine.Core;
using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Interfaces;

namespace DataEngine.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();

        // 3. Register your Data Engine with the unified configuration object
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
        var provider = Enum.TryParse<DatabaseProvider>(builder.Configuration["ConnectionStrings:Provider"], true, out var parsedProvider)
            ? parsedProvider
            : DatabaseProvider.MySQL;

        builder.Services.AddDataEngineCore(new DatabaseConfig
        {
            ConnectionString = connectionString,
            Provider = provider
        });

        var app = builder.Build();

        // Run initial data seeding before the app starts serving requests.
        using (var scope = app.Services.CreateScope())
        {
            var seedingService = scope.ServiceProvider.GetRequiredService<ISeedingService>();
            await seedingService.SeedAsync();
        }

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseHttpsRedirection();
        app.UseAuthorization();
        app.MapControllers();

        await app.RunAsync();
    }
}
