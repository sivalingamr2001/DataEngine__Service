namespace DataEngine.Core.Interfaces;

public interface ISeedingService
{
    Task SeedAsync(CancellationToken ct = default);
}
