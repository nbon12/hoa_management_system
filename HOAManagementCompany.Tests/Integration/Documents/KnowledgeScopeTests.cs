using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>US1-S1…S6, SC-001: no operation returns a document outside the caller's scope.</summary>
public class KnowledgeScopeTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    public enum Caller { Resident, Accountant, BoardMember, CommunityManager, CompanyAdministrator, Stranger }

    public enum Operation { Catalog, Search, Read, Open }

    public static TheoryData<Caller, Operation> Matrix()
    {
        var data = new TheoryData<Caller, Operation>();
        foreach (var caller in Enum.GetValues<Caller>())
            foreach (var operation in Enum.GetValues<Operation>())
                data.Add(caller, operation);
        return data;
    }

    private static DocumentVisibility[] Expected(Caller caller) => caller switch
    {
        Caller.Resident or Caller.Accountant => [DocumentVisibility.Owner],
        Caller.BoardMember => [DocumentVisibility.Owner, DocumentVisibility.Board],
        Caller.CommunityManager or Caller.CompanyAdministrator =>
            [DocumentVisibility.Owner, DocumentVisibility.Board, DocumentVisibility.Manager],
        _ => []
    };

    private async Task<string> CreateCallerAsync(Caller caller, Guid companyId, Guid communityId) => caller switch
    {
        Caller.Resident => (await CreateResidentAsync(await CreatePropertyAsync(communityId))).UserId,
        Caller.Accountant => (await CreateStaffAsync(communityId, CommunityRole.Accountant)).UserId,
        Caller.BoardMember => (await CreateStaffAsync(communityId, CommunityRole.BoardMember)).UserId,
        Caller.CommunityManager => (await CreateManagerAsync(communityId)).UserId,
        Caller.CompanyAdministrator => (await CreateCompanyAdminAsync(companyId)).UserId,
        _ => await WithDbAsync(CreateUserAsync),
    };

    /// <summary>Which of these documents the operation reveals to the user.</summary>
    private async Task<HashSet<int>> VisibleAsync(string userId, Operation operation, IReadOnlyCollection<int> candidates)
    {
        var seen = new HashSet<int>();
        switch (operation)
        {
            case Operation.Catalog:
                seen.UnionWith((await KnowledgeAsync(k => k.CatalogAsync(userId, KnowledgeClient.Portal))).Items.Select(d => d.Number));
                break;
            case Operation.Search:
                var result = await KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Portal, "gazebo", limit: 25));
                seen.UnionWith(result.Items.Select(h => h.Number));
                // The count must not reveal hidden matches either.
                Assert.Equal(result.Items.Count, result.Total);
                break;
            case Operation.Read:
                foreach (var number in candidates)
                    try
                    {
                        await KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Portal, $"D{number}"));
                        seen.Add(number);
                    }
                    catch (DomainException ex) when (ex.Code == "DOCUMENT_NOT_FOUND")
                    {
                    }
                break;
            case Operation.Open:
                foreach (var number in candidates)
                    if (await KnowledgeAsync(k => k.FindStorageKeyAsync(userId, KnowledgeClient.Portal, number.ToString())) is not null)
                        seen.Add(number);
                break;
        }
        return seen;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task EachRole_GetsExactlyItsVisibilities_FromEveryOperation(Caller caller, Operation operation)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company);
        // Another company's community with the same words must stay out of reach (US1-S5).
        var elsewhere = await CreateCommunityInAsync(await CreateCompanyAsync());
        var numbers = new Dictionary<DocumentVisibility, int>();
        foreach (var visibility in Enum.GetValues<DocumentVisibility>())
        {
            numbers[visibility] = (await AddDocumentAsync(community, visibility, "The gazebo is here.")).ReferenceNumber;
            await AddDocumentAsync(elsewhere, visibility, "The gazebo is elsewhere.");
        }
        var outside = await WithDbAsync(db => db.HoaDocuments.Where(d => d.CommunityId == elsewhere).Select(d => d.ReferenceNumber).ToListAsync());
        var userId = await CreateCallerAsync(caller, company, community);

        var visible = await VisibleAsync(userId, operation, [.. numbers.Values, .. outside]);

        Assert.Equal(Expected(caller).Select(v => numbers[v]).Order(), visible.Order());
    }

    // US1-S2: hidden and missing are indistinguishable.
    [Fact]
    public async Task HiddenDocument_AnswersExactlyLikeAMissingOne()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Board, "Secret.");
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));

        var forHidden = await Assert.ThrowsAsync<DomainException>(() =>
            KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Mcp, $"D{hidden.ReferenceNumber}")));
        var forMissing = await Assert.ThrowsAsync<DomainException>(() =>
            KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Mcp, "D2000000000")));

        Assert.Equal((forMissing.Code, forMissing.Message, forMissing.StatusCode), (forHidden.Code, forHidden.Message, forHidden.StatusCode));
        Assert.Equal(404, forHidden.StatusCode);
    }

    // US1-S3, S4: one step up, Owner only, never down.
    [Theory]
    [InlineData(Caller.Resident)]
    [InlineData(Caller.BoardMember)]
    [InlineData(Caller.CommunityManager)]
    public async Task RightsInASubAssociation_ReachOnlyTheParentsOwnerDocuments(Caller caller)
    {
        var company = await CreateCompanyAsync();
        var grandparent = await CreateCommunityInAsync(company);
        var parent = await CreateCommunityInAsync(company, parentId: grandparent);
        var child = await CreateCommunityInAsync(company, parentId: parent);
        var sibling = await CreateCommunityInAsync(company, parentId: parent);
        await AddDocumentAsync(grandparent, DocumentVisibility.Owner, "gazebo");
        var parentOwner = await AddDocumentAsync(parent, DocumentVisibility.Owner, "gazebo");
        await AddDocumentAsync(parent, DocumentVisibility.Board, "gazebo");
        await AddDocumentAsync(parent, DocumentVisibility.Manager, "gazebo");
        await AddDocumentAsync(sibling, DocumentVisibility.Owner, "gazebo");
        var userId = await CreateCallerAsync(caller, company, child);

        foreach (var operation in new[] { Operation.Catalog, Operation.Search })
            Assert.Equal([parentOwner.ReferenceNumber], await VisibleAsync(userId, operation, []));
    }

    [Theory]
    [InlineData(Caller.Resident)]
    [InlineData(Caller.CommunityManager)]
    public async Task RightsInTheParent_GiveNothingInItsSubAssociations(Caller caller)
    {
        var company = await CreateCompanyAsync();
        var parent = await CreateCommunityInAsync(company);
        var child = await CreateCommunityInAsync(company, parentId: parent);
        await AddDocumentAsync(child, DocumentVisibility.Owner, "gazebo");
        var userId = await CreateCallerAsync(caller, company, parent);

        Assert.Empty(await VisibleAsync(userId, Operation.Search, []));
        Assert.Empty(await VisibleAsync(userId, Operation.Catalog, []));
    }

    [Theory]
    [InlineData(CommunityStatus.Archived)]
    [InlineData(CommunityStatus.Onboarding)]
    public async Task ParentThatIsNotActive_IsNotReached(CommunityStatus status)
    {
        var company = await CreateCompanyAsync();
        var parent = await CreateCommunityInAsync(company, status);
        var child = await CreateCommunityInAsync(company, parentId: parent);
        await AddDocumentAsync(parent, DocumentVisibility.Owner, "gazebo");
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(child));

        Assert.Empty(await VisibleAsync(userId, Operation.Search, []));
    }

    // US1-S6: stored state decides, on the very next request.
    [Fact]
    public async Task EndedMembership_AndRemovedHome_LoseAccessAtOnce()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        await AddDocumentAsync(community, DocumentVisibility.Owner, "gazebo");
        var (member, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        var (resident, _) = await CreateResidentAsync(await CreatePropertyAsync(community));
        Assert.Single(await VisibleAsync(member, Operation.Search, []));
        Assert.Single(await VisibleAsync(resident, Operation.Search, []));

        await WithDbAsync(async db =>
        {
            var yesterday = Today.AddDays(-1);
            await db.CommunityMemberships.Where(m => m.UserId == member).ExecuteUpdateAsync(s => s.SetProperty(m => m.EndDate, yesterday));
            await db.UserProperties.Where(p => p.UserId == resident).ExecuteDeleteAsync();
        });

        Assert.Empty(await VisibleAsync(member, Operation.Search, []));
        Assert.Empty(await VisibleAsync(resident, Operation.Search, []));
    }

    [Theory]
    [InlineData(Caller.Resident)]
    [InlineData(Caller.CommunityManager)]
    [InlineData(Caller.CompanyAdministrator)]
    public async Task ArchivedCommunity_IsNotSearchable(Caller caller)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company, CommunityStatus.Archived);
        await AddDocumentAsync(community, DocumentVisibility.Owner, "gazebo");
        var userId = await CreateCallerAsync(caller, company, community);

        Assert.Empty(await VisibleAsync(userId, Operation.Search, []));
    }

    // FR-003: a community argument narrows and never widens.
    [Fact]
    public async Task CommunityArgument_CannotReachACommunityOutsideTheScope()
    {
        var company = await CreateCompanyAsync();
        var mine = await CreateCommunityInAsync(company);
        var other = await CreateCommunityInAsync(company);
        await AddDocumentAsync(other, DocumentVisibility.Owner, "gazebo");
        var (userId, _) = await CreateManagerAsync(mine);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Mcp, "gazebo", other.ToString())));

        Assert.Equal("COMMUNITY_NOT_FOUND", ex.Code);
    }

    // The scope levels and the management capability must agree on who sees more than Owner documents.
    [Theory]
    [InlineData(CommunityRole.Resident)]
    [InlineData(CommunityRole.Accountant)]
    [InlineData(CommunityRole.BoardMember)]
    [InlineData(CommunityRole.CommunityManager)]
    public async Task RolesAboveOwner_AreExactlyTheRolesThatMayManage(CommunityRole role)
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateStaffAsync(community, role);
        using var scope = NewScope();
        var resolver = scope.ServiceProvider.GetRequiredService<ICommunityScopeResolver>();

        var may = await resolver.CanAccessAsync(Principal(userId), community, CommunityCapability.ManageDocuments);

        Assert.Equal(DocumentScopeResolver.LevelFor(role) > DocumentVisibility.Owner, may);
    }
}
