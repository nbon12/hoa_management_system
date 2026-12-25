using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using HOAManagementCompany.Seed;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Seed;

/// <summary>033 SC-003 — with no AI key, a resident can search the seeded documents. Runs on its own database.</summary>
public class DocumentKnowledgeSeederTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    private string? _database;

    protected override string DatabaseConnectionString() =>
        _database ??= Task.Run(() => Fixture.CreateFreshDatabaseAsync()).GetAwaiter().GetResult();

    private Task<Guid> SakuraAsync() => WithDbAsync(async db =>
    {
        var id = Guid.NewGuid();
        db.Communities.Add(new Domain.Entities.Community
        {
            Id = id, ManagementCompanyId = await DeploymentCompany.IdAsync(db), LegalName = "Sakura Heights HOA",
            CommunityName = "Sakura Heights", Status = CommunityStatus.Active,
        });
        // A row from the older seed, which this one fills in.
        db.HoaDocuments.Add(new HoaDocument
        {
            Id = Guid.NewGuid(), CommunityId = id, Name = "CC&R Declaration", Category = DocumentCategory.Governing, Visibility = DocumentVisibility.Owner,
            EffectiveDate = new DateOnly(2005, 6, 1), FileSizeLabel = "5.0 MB", Pinned = true, StorageKey = "documents/governing/ccr-declaration.pdf",
        });
        await db.SaveChangesAsync();
        return id;
    });

    private async Task SeedAsync(string environment = "Dev")
    {
        using var scope = NewScope();
        var sp = scope.ServiceProvider;
        await new DocumentKnowledgeSeeder(sp.GetRequiredService<ApplicationDbContext>(), sp.GetRequiredService<IDocumentStorage>(),
            new FakeEnvironment(environment), sp.GetRequiredService<ILogger<DatabaseSeeder>>()).SeedAsync();
    }

    private Task<string> SnapshotAsync() => WithDbAsync(async db => string.Join("|", await db.Communities.CountAsync(),
        await db.HoaDocuments.CountAsync(), await db.DocumentPages.CountAsync(), await db.KnowledgeAliases.CountAsync(), await db.ResponsibilityItems.CountAsync(), await db.ResponsibilitySources.CountAsync()));

    [Fact]
    public async Task SeedsTwoSearchableAssociations_Once()
    {
        var sakura = await SakuraAsync();
        await SeedAsync();
        var first = await SnapshotAsync();
        await SeedAsync();

        Assert.Equal("2|8|18|1|7|11", first);
        Assert.Equal(first, await SnapshotAsync());
        var (resident, _) = await CreateResidentAsync(await CreatePropertyAsync(sakura));
        // The sign clause conflicts between the two declarations, and both are found.
        var signs = await KnowledgeAsync(k => k.SearchAsync(resident, KnowledgeClient.Portal, "How many signs may I display?"));
        Assert.Contains(signs.Items, h => h.Title == "CC&R Declaration" && h.PageNumber == 3);
        Assert.Contains(signs.Items, h => h.Title == "Master Declaration of Covenants" && h.PageNumber == 3);
        // Contracts are for the board.
        var contract = await KnowledgeAsync(k => k.SearchAsync(resident, KnowledgeClient.Portal, "Juniper Lane mulch price"));
        Assert.DoesNotContain(contract.Items, h => h.Title.Contains("Contract"));

        // 036: a checked answer for each association, and rows left for the board to check.
        var roof = (await KnowledgeAsync(k => k.WhoIsResponsibleAsync(resident, KnowledgeClient.Portal, "Who repairs my roof?"))).Items;
        Assert.Equal(("Roofs and siding", "Sakura Heights", 3), (roof[0].Item, roof[0].Maintains, roof[0].Sources.Count));
        Assert.Equal("The city", (await KnowledgeAsync(k => k.WhoIsResponsibleAsync(resident, KnowledgeClient.Portal, "street lights"))).Items[0].Maintains);
        Assert.Empty((await KnowledgeAsync(k => k.WhoIsResponsibleAsync(resident, KnowledgeClient.Portal, "driveway"))).Items);

        // Every page's text is really in its PDF, so a citation opens the page it names.
        using var scope = NewScope();
        var storage = scope.ServiceProvider.GetRequiredService<IDocumentStorage>();
        foreach (var document in await WithDbAsync(db => db.HoaDocuments.Include(d => d.Pages).ToListAsync()))
        {
            using var pdf = PdfFile.Open((await storage.DownloadAsync(document.StorageKey))!);
            Assert.Equal(document.PageCount, pdf.PageCount);
            foreach (var page in document.Pages)
                Assert.Equal(Letters(page.Markdown), Letters(pdf.Text(page.PageNumber)));
        }
    }

    [Fact]
    public async Task LeavesADocumentSomeoneChangedAlone()
    {
        await SakuraAsync();
        await SeedAsync();
        await WithDbAsync(db => db.DocumentPages.ExecuteUpdateAsync(s => s.SetProperty(p => p.Markdown, "edited")));

        await SeedAsync();

        Assert.False(await WithDbAsync(db => db.DocumentPages.AnyAsync(p => p.Markdown != "edited")));
    }

    [Theory]
    [InlineData("Test")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task OutsideDevLikeEnvironments_SeedsNothing(string environment)
    {
        await SakuraAsync();
        var before = await SnapshotAsync();

        await SeedAsync(environment);

        Assert.Equal(before, await SnapshotAsync());
    }

    private static string Letters(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "HOAManagementCompany";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
