using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Posts;

/// <summary>040: what residents could already see stays visible, from the same moment.</summary>
public class PostPublishingMigrationTests(TestDatabaseFixture fixture) : IClassFixture<TestDatabaseFixture>
{
    [Fact]
    public async Task Upgrade_KeepsExistingPostsPublished()
    {
        var cs = await fixture.CreateFreshDatabaseAsync(targetMigration: "20270101002809_AddPaymentMaskedMethod");
        var community = Guid.NewGuid();
        await using (var conn = new NpgsqlConnection(cs))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO "Communities" ("Id", "ManagementCompanyId", "LegalName", "CommunityName", "NormalizedName", "Status", "CreatedAt")
                SELECT @id, "Id", 'Legacy HOA', 'Legacy', 'legacy', 'Active', now() FROM "ManagementCompanies" LIMIT 1;
                INSERT INTO "Announcements" ("Id", "CommunityId", "Title", "Body", "PublishedAt", "Category", "Pinned", "LikeCount", "CommentCount", "AuthorName")
                VALUES (gen_random_uuid(), @id, 'Old news', 'Text', '2026-03-01T12:00Z', 'Board', false, 0, 0, 'Board');
                INSERT INTO "CalendarEvents" ("Id", "CommunityId", "Title", "EventDate", "Category", "RsvpEnabled", "RsvpCount", "CreatedAt")
                VALUES (gen_random_uuid(), @id, 'Old event', '2026-05-01T12:00Z', 'Board', true, 12, '2026-04-01T12:00Z');
                """, conn);
            cmd.Parameters.AddWithValue("id", community);
            await cmd.ExecuteNonQueryAsync();
        }

        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(cs).Options);
        await db.GetService<IMigrator>().MigrateAsync();

        var news = await db.Announcements.SingleAsync(a => a.CommunityId == community);
        var calendarEvent = await db.CalendarEvents.SingleAsync(a => a.CommunityId == community);
        var (march, april) = (new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal((march, march, 1, false), (news.PublishedAt, news.UpdatedAt, news.Version, news.EmailResidents));
        Assert.Equal((april, april, 1, false), (calendarEvent.PublishedAt, calendarEvent.UpdatedAt, calendarEvent.Version, calendarEvent.EmailResidents));
    }
}
