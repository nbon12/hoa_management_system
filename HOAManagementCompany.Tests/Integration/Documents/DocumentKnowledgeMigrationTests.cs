using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>US3-S8 — documents from before this feature stay visible to owners; new ones default to Board.</summary>
public class DocumentKnowledgeMigrationTests(TestDatabaseFixture fixture) : IClassFixture<TestDatabaseFixture>
{
    [Fact]
    public async Task Upgrade_KeepsExistingDocumentsOpenToOwners_AndNumbersThem()
    {
        var cs = await fixture.CreateFreshDatabaseAsync(targetMigration: "20261027022709_AddArcReviewRefinements");
        var community = Guid.NewGuid();
        await using (var conn = new NpgsqlConnection(cs))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO "Communities" ("Id", "ManagementCompanyId", "LegalName", "CommunityName", "Status", "CreatedAt")
                SELECT @id, "Id", 'Legacy HOA', 'Legacy', 'Active', now() FROM "ManagementCompanies" LIMIT 1;
                INSERT INTO "HoaDocuments" ("Id", "CommunityId", "Name", "Category", "EffectiveDate", "FileSizeLabel", "Pinned", "StorageKey", "CreatedAt")
                SELECT gen_random_uuid(), @id, 'Legacy ' || n, 'Rules', '2020-01-01', '1 MB', false, 'legacy/' || n, now() FROM generate_series(1, 3) n;
                """, conn);
            cmd.Parameters.AddWithValue("id", community);
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var ctx = Context(cs))
            await ctx.GetService<IMigrator>().MigrateAsync();

        await using var db = Context(cs);
        var legacy = await db.HoaDocuments.Where(d => d.CommunityId == community).ToListAsync();
        Assert.Equal(3, legacy.Count);
        Assert.All(legacy, d => Assert.Equal(
            (DocumentVisibility.Owner, DocumentReviewStatus.Draft, DocumentConversionStatus.NotRequested, DocumentAuthority.Other),
            (d.Visibility, d.ReviewStatus, d.ConversionStatus, d.Authority)));
        Assert.Equal(3, legacy.Select(d => d.ReferenceNumber).Distinct().Count());
        Assert.All(legacy, d => Assert.True(d.ReferenceNumber > 0));

        var added = new HoaDocument
        {
            Id = Guid.NewGuid(), CommunityId = community, Name = "New", FileSizeLabel = "1 KB", StorageKey = "new", EffectiveDate = new DateOnly(2026, 1, 1),
        };
        db.HoaDocuments.Add(added);
        await db.SaveChangesAsync();
        Assert.Equal(DocumentVisibility.Board, added.Visibility);
        Assert.True(added.ReferenceNumber > legacy.Max(d => d.ReferenceNumber));
    }

    // The database's own default, for rows written by anything but this application.
    [Fact]
    public async Task ColumnDefault_IsBoard()
    {
        await using var conn = new NpgsqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT column_default FROM information_schema.columns WHERE table_name = 'HoaDocuments' AND column_name = 'Visibility'", conn);
        Assert.StartsWith("'Board'", (string?)await cmd.ExecuteScalarAsync());
    }

    private static ApplicationDbContext Context(string cs) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(cs).Options);
}
