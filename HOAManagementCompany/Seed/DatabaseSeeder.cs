using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Seed;

/// <summary>
/// Orchestrates all sub-seeders in dependency order. Idempotent — checks for resident@nekohoa.dev before inserting.
/// Restricted to the Development and Dev environments (enforced in Program.cs).
/// </summary>
public class DatabaseSeeder(
    ApplicationDbContext db,
    IServiceProvider services,
    DocumentStorageInitializer documentStorageInitializer,
    ILogger<DatabaseSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        logger.LogInformation("Starting database seed...");

        await db.Database.MigrateAsync(ct);

        var authSeeder = new AuthSeeder(db, services, logger);
        if (await authSeeder.ShouldSeedAsync(ct))
        {
            var authResult = await authSeeder.SeedAsync(ct);
            await new PropertySeeder(db, authResult, logger).SeedAsync(ct);
            await new PaymentSeeder(db, authResult, logger).SeedAsync(ct);
            await new CommunitySeeder(db, authResult, logger).SeedAsync(ct);
            await new StorageSeeder(db, authResult, logger).SeedAsync(ct);
            await documentStorageInitializer.EnsureValidPdfsAsync(ct);
            logger.LogInformation("Seed complete.");
        }
        else
        {
            logger.LogInformation("Seed data already present — skipping full seed.");
        }

        // 025: runs on every startup, including a pre-seeded fork (pr-env) where the full
        // seed above is skipped — ensures the board-eligible E2E user exists. Idempotent.
        await authSeeder.EnsureBoardUserAsync(ct);

        // 027: demo board, manager and architectural applications. Idempotent, every startup.
        await new ArchitecturalSeeder(db, services, logger).SeedAsync(ct);

        // 030: the Company Administrator and the Onboarding community. Idempotent, every startup.
        await new CompanySeeder(db, services, services.GetRequiredService<IHostEnvironment>(), logger).SeedAsync(ct);

        // 033: a synthetic master association and searchable documents. Idempotent, every startup.
        await new DocumentKnowledgeSeeder(db, services.GetRequiredService<IDocumentStorage>(),
            services.GetRequiredService<IHostEnvironment>(), logger).SeedAsync(ct);
    }
}
