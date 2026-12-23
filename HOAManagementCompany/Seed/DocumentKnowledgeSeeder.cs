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
            await EnsureResponsibilitiesAsync(masterId, sakura.Id, ct);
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

    private sealed record SeedRow(
        string Item, string[] Aliases, ResponsibleParty Maintains, ResponsibleParty Pays, ResponsibleParty Insures, string? Notes, bool Accepted,
        (string Key, int Page, string Section)[] Sources);

    private const string MasterDeclarationKey = SeedPrefix + "master-declaration.pdf";
    private const string SakuraDeclarationKey = "documents/governing/ccr-declaration.pdf";

    // 036.
    private static readonly SeedRow[] MasterRows =
    [
        new("Stormwater ponds and perimeter trail", ["pond", "retention pond", "path"], ResponsibleParty.Community, ResponsibleParty.Community, ResponsibleParty.Community,
            null, true, [(MasterDeclarationKey, 2, "4.1")]),
        new("Boulevard pavement, curbs and street lights", ["street", "road", "lamp"], ResponsibleParty.City, ResponsibleParty.City, ResponsibleParty.Unknown,
            "The Master Association maintains the medians only.", true, [(MasterDeclarationKey, 2, "4.3")]),
        new("Water and sewer mains", ["water line", "pipe"], ResponsibleParty.Utility, ResponsibleParty.Utility, ResponsibleParty.Unknown,
            "Up to the meter.", true, [(MasterDeclarationKey, 2, "4.4")]),
    ];

    private static readonly SeedRow[] SakuraRows =
    [
        new("Roofs and siding", ["shingles", "gutters"], ResponsibleParty.Community, ResponsibleParty.Community, ResponsibleParty.Community,
            "An owner who damages a roof or siding pays for the repair.", true, [(SakuraDeclarationKey, 2, "3.1"), (SakuraDeclarationKey, 2, "3.4"), (SakuraDeclarationKey, 4, "6.1")]),
        new("Windows and doors", ["window", "front door"], ResponsibleParty.Owner, ResponsibleParty.Owner, ResponsibleParty.Unknown,
            null, true, [(SakuraDeclarationKey, 2, "3.3")]),
        new("Driveways, front walks and patios", ["driveway", "patio fence", "sidewalk"], ResponsibleParty.Owner, ResponsibleParty.Unknown, ResponsibleParty.Community,
            "The owner keeps them clean and in good repair. The association replaces a driveway or a patio fence when it is worn out.", false,
            [(SakuraDeclarationKey, 2, "3.2"), (SakuraDeclarationKey, 4, "6.1")]),
        new("Lawns outside the patios", ["grass", "mowing"], ResponsibleParty.Community, ResponsibleParty.Unknown, ResponsibleParty.Community,
            null, false, [(SakuraDeclarationKey, 1, "1.1"), (SakuraDeclarationKey, 2, "3.1")]),
    ];

    /// <summary>A few checked rows, and two for a board member to check. Only for a community with no rows at all.</summary>
    private async Task EnsureResponsibilitiesAsync(Guid masterId, Guid sakuraId, CancellationToken ct)
    {
        var boardMemberId = await db.Users.Where(u => u.Email == "board@nekohoa.dev").Select(u => u.Id).FirstOrDefaultAsync(ct);
        foreach (var (communityId, rows) in new[] { (masterId, MasterRows), (sakuraId, SakuraRows) })
        {
            if (await db.ResponsibilityItems.AnyAsync(r => r.CommunityId == communityId, ct))
                continue;
            var documents = await db.HoaDocuments.Where(d => d.CommunityId == communityId).ToDictionaryAsync(d => d.StorageKey, d => d.Id, ct);
            // Rows without their document would have no source, so they wait for a start that has it.
            foreach (var row in rows.Where(r => r.Sources.All(s => documents.ContainsKey(s.Key))))
            {
                Guid? Which(ResponsibleParty party) => party == ResponsibleParty.Community ? communityId : null;
                db.ResponsibilityItems.Add(new ResponsibilityItem
                {
                    Id = Guid.NewGuid(), CommunityId = communityId, Item = row.Item, Aliases = row.Aliases, Notes = row.Notes,
                    Maintains = row.Maintains, MaintainsCommunityId = Which(row.Maintains), Pays = row.Pays, PaysCommunityId = Which(row.Pays),
                    Insures = row.Insures, InsuresCommunityId = Which(row.Insures),
                    Confidence = row.Accepted ? ResponsibilityConfidence.Confirmed : ResponsibilityConfidence.Documented,
                    Visibility = DocumentVisibility.Owner, Status = row.Accepted ? ResponsibilityStatus.Accepted : ResponsibilityStatus.Proposed,
                    Drafted = true, CreatedAt = DateTimeOffset.UtcNow,
                    DecidedAt = row.Accepted ? DateTimeOffset.UtcNow : null, DecidedByUserId = row.Accepted ? boardMemberId : null,
                    Sources = row.Sources.Select(s => new ResponsibilitySource { Id = Guid.NewGuid(), DocumentId = documents[s.Key], PageNumber = s.Page, Section = s.Section }).ToList(),
                });
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
