using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Seed;

/// <summary>
/// 033 dev seed, dev-like environments only. Idempotent, every startup: adds a synthetic master
/// association above Sakura Heights and gives both associations documents that are already converted,
/// so search and the AI front doors work without an AI key. A document someone has converted, edited
/// or changed is left alone.
/// </summary>
public class DocumentKnowledgeSeeder(
    ApplicationDbContext db, IDocumentStorage storage, IHostEnvironment environment, ILogger logger)
{
    public const string MasterName = "Blossom Valley Master Association";
    private const string SeedPrefix = "documents/seed-033/";
    private const string SakuraLegalName = "Sakura Heights HOA";

    // (seed text, storage key, reviewed). Three replace the placeholder files of the older seed.
    private static readonly (string Name, string Key, bool Reviewed)[] MasterDocuments =
    [
        ("master-declaration", SeedPrefix + "master-declaration.pdf", true),
        ("master-budget", SeedPrefix + "master-budget.pdf", true),
        ("master-stormwater-contract", SeedPrefix + "master-stormwater-contract.pdf", false),
    ];

    private static readonly (string Name, string Key, bool Reviewed)[] SakuraDocuments =
    [
        ("sakura-declaration", "documents/governing/ccr-declaration.pdf", true),
        ("sakura-rules", "documents/rules/rules-2024.pdf", true),
        ("sakura-budget", "documents/2026/budget-2026.pdf", false),
        ("sakura-landscape-contract", SeedPrefix + "sakura-landscape-contract.pdf", false),
    ];

    private const string ScanKey = SeedPrefix + "sakura-pool-notice-scan.pdf";

    public async Task SeedAsync(CancellationToken ct = default)
    {
        if (!StartupOptions.IsDevLike(environment))
            return;
        var sakura = await db.Communities.FirstOrDefaultAsync(c => c.LegalName == SakuraLegalName, ct);
        if (sakura is null)
            return;

        try
        {
            var masterId = await EnsureMasterAsync(sakura, ct);
            foreach (var document in MasterDocuments)
                await EnsureDocumentAsync(masterId, document.Name, document.Key, document.Reviewed, ct);
            foreach (var document in SakuraDocuments)
                await EnsureDocumentAsync(sakura.Id, document.Name, document.Key, document.Reviewed, ct);
            await EnsureScanAsync(sakura.Id, ct);
            await EnsureWordGroupAsync(sakura.Id, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Object storage may be missing locally. The rest of the app still works; the next start retries.
            logger.LogError(ex, "DocumentKnowledgeSeeder could not finish.");
        }
    }

    private async Task<Guid> EnsureMasterAsync(Community sakura, CancellationToken ct)
    {
        var companyId = sakura.ManagementCompanyId;
        var master = await db.Communities.FirstOrDefaultAsync(c => c.ManagementCompanyId == companyId && c.CommunityName == MasterName, ct);
        if (master is null)
        {
            master = new Community
            {
                Id = Guid.NewGuid(), ManagementCompanyId = companyId, CommunityName = MasterName,
                LegalName = "Blossom Valley Master Association, Inc.", FormationDate = new DateOnly(2004, 9, 15),
                Status = CommunityStatus.Active, ActivatedAt = DateTimeOffset.UtcNow,
            };
            db.Communities.Add(master);
            var defaults = await db.CompanyDefaultSettings.FirstOrDefaultAsync(d => d.CompanyId == companyId, ct);
            db.CommunityArcSettings.Add(defaults?.CopyTo(master.Id) ?? CommunityArcSettings.Defaults(master.Id));
        }
        if (sakura.ParentCommunityId is null && master.Status == CommunityStatus.Active)
            sakura.ParentCommunityId = master.Id;
        await db.SaveChangesAsync(ct);
        return master.Id;
    }

    private async Task EnsureDocumentAsync(Guid communityId, string name, string key, bool reviewed, CancellationToken ct)
    {
        var row = await db.HoaDocuments.FirstOrDefaultAsync(d => d.CommunityId == communityId && d.StorageKey == key, ct);
        var untouched = row is null || row.ConversionStatus == DocumentConversionStatus.NotRequested;
        if (!untouched && await storage.ExistsAsync(key, ct))
            return;

        var source = SyntheticDocument.Load(name);
        // The file goes first: if storage fails, the row is still untouched and the next start retries.
        await storage.UploadAsync(key, source.ToPdf(), "application/pdf", ct);
        if (!untouched)
            return;

        if (row is null)
        {
            row = new HoaDocument
            {
                Id = Guid.NewGuid(), CommunityId = communityId, StorageKey = key, Name = source.Title, Category = source.Category,
                Visibility = source.Visibility, EffectiveDate = source.Effective, CreatedAt = DateTimeOffset.UtcNow, FileSizeLabel = "12 KB",
            };
            db.HoaDocuments.Add(row);
        }
        row.Authority = source.Authority;
        row.Summary = source.Summary;
        row.PageCount = source.Pages.Count;
        row.ConversionStatus = DocumentConversionStatus.Converted;
        if (reviewed)
        {
            row.ReviewStatus = DocumentReviewStatus.Reviewed;
            row.ReviewedAt = DateTimeOffset.UtcNow;
            row.ReviewedByUserId = await db.Users.Where(u => u.Email == "company@nekohoa.dev").Select(u => u.Id).FirstOrDefaultAsync(ct);
        }
        for (var i = 0; i < source.Pages.Count; i++)
            db.DocumentPages.Add(new DocumentPage
            {
                Id = Guid.NewGuid(), DocumentId = row.Id, CommunityId = communityId, PageNumber = i + 1, Markdown = source.Pages[i],
            });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A scan nobody has converted yet, so the page shows that state.</summary>
    private async Task EnsureScanAsync(Guid communityId, CancellationToken ct)
    {
        var exists = await db.HoaDocuments.AnyAsync(d => d.CommunityId == communityId && d.StorageKey == ScanKey, ct);
        if (exists && await storage.ExistsAsync(ScanKey, ct))
            return;
        await storage.UploadAsync(ScanKey, SyntheticDocument.ScanPdf(), "application/pdf", ct);
        if (exists)
            return;
        db.HoaDocuments.Add(new HoaDocument
        {
            Id = Guid.NewGuid(), CommunityId = communityId, StorageKey = ScanKey, Name = "Pool Resurfacing Notice (scan)",
            Category = DocumentCategory.Rules, Visibility = DocumentVisibility.Board, EffectiveDate = new DateOnly(2018, 4, 3),
            CreatedAt = DateTimeOffset.UtcNow, FileSizeLabel = "40 KB", PageCount = 1,
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureWordGroupAsync(Guid communityId, CancellationToken ct)
    {
        if (await db.KnowledgeAliases.AnyAsync(a => a.CommunityId == communityId, ct))
            return;
        db.KnowledgeAliases.Add(new KnowledgeAlias
        {
            Id = Guid.NewGuid(), CommunityId = communityId, Terms = ["pool", "swimming pool", "natatorium"], CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
