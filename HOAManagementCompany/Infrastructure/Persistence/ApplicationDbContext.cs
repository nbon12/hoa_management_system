using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Infrastructure.Persistence;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    // <!-- REPOWISE:START domain=schema -->
    // Schema ownership: HOAManagementCompany.Infrastructure.Persistence
    // <!-- REPOWISE:END -->

    public DbSet<UserProperty> UserProperties => Set<UserProperty>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordReset> PasswordResets => Set<PasswordReset>();
    public DbSet<NotificationChoice> NotificationChoices => Set<NotificationChoice>();
    public DbSet<EmailVerification> EmailVerifications => Set<EmailVerification>();
    public DbSet<PropertyClaimCode> PropertyClaimCodes => Set<PropertyClaimCode>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<Owner> Owners => Set<Owner>();
    public DbSet<AddressHistory> AddressHistories => Set<AddressHistory>();
    public DbSet<DirectoryField> DirectoryFields => Set<DirectoryField>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<RecurringPayment> RecurringPayments => Set<RecurringPayment>();
    public DbSet<DraftEntry> DraftEntries => Set<DraftEntry>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<Poll> Polls => Set<Poll>();
    public DbSet<PollOption> PollOptions => Set<PollOption>();
    public DbSet<PollVote> PollVotes => Set<PollVote>();
    public DbSet<Violation> Violations => Set<Violation>();
    public DbSet<ViolationEvent> ViolationEvents => Set<ViolationEvent>();
    public DbSet<ViolationPhoto> ViolationPhotos => Set<ViolationPhoto>();
    public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();
    public DbSet<EventRsvp> EventRsvps => Set<EventRsvp>();
    public DbSet<HoaDocument> HoaDocuments => Set<HoaDocument>();
    public DbSet<CommunityExpense> CommunityExpenses => Set<CommunityExpense>();

    // Document knowledge base (033-document-knowledge).
    public DbSet<DocumentPage> DocumentPages => Set<DocumentPage>();
    public DbSet<DocumentPageRevision> DocumentPageRevisions => Set<DocumentPageRevision>();
    public DbSet<KnowledgeAlias> KnowledgeAliases => Set<KnowledgeAlias>();
    public DbSet<AiConnection> AiConnections => Set<AiConnection>();
    public DbSet<AiConnectionSecret> AiConnectionSecrets => Set<AiConnectionSecret>();
    public DbSet<ResponsibilityItem> ResponsibilityItems => Set<ResponsibilityItem>();
    public DbSet<ResponsibilitySource> ResponsibilitySources => Set<ResponsibilitySource>();
    public DbSet<DocumentChatUsage> DocumentChatUsages => Set<DocumentChatUsage>();

    // Board member experience (025-board-overall-design).
    public DbSet<Community> Communities => Set<Community>();
    public DbSet<CommunityMembership> CommunityMemberships => Set<CommunityMembership>();

    // Company administration (030-company-administration).
    public DbSet<ManagementCompany> ManagementCompanies => Set<ManagementCompany>();
    public DbSet<CompanyAdministratorGrant> CompanyAdministratorGrants => Set<CompanyAdministratorGrant>();
    public DbSet<CompanyDefaultSettings> CompanyDefaultSettings => Set<CompanyDefaultSettings>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<InvitationDelivery> InvitationDeliveries => Set<InvitationDelivery>();

    // ── Board architectural review (027-board-arc-review) ───────────────────
    public DbSet<CommunityArcSettings> CommunityArcSettings => Set<CommunityArcSettings>();
    public DbSet<ArchitecturalApplication> ArchitecturalApplications => Set<ArchitecturalApplication>();
    public DbSet<ArchitecturalAttachment> ArchitecturalAttachments => Set<ArchitecturalAttachment>();
    public DbSet<ArchitecturalVote> ArchitecturalVotes => Set<ArchitecturalVote>();
    public DbSet<ArchitecturalOwnerComment> ArchitecturalOwnerComments => Set<ArchitecturalOwnerComment>();
    public DbSet<ArchitecturalInfoRequest> ArchitecturalInfoRequests => Set<ArchitecturalInfoRequest>();
    public DbSet<ArchitecturalApplicationDraft> ArchitecturalApplicationDrafts => Set<ArchitecturalApplicationDraft>();
    public DbSet<ArchitecturalDraftAttachment> ArchitecturalDraftAttachments => Set<ArchitecturalDraftAttachment>();

    // Payments (006-stripe-payments).
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<PaymentAuthorization> PaymentAuthorizations => Set<PaymentAuthorization>();
    public DbSet<AlertConsent> AlertConsents => Set<AlertConsent>();
    public DbSet<SettlementReviewItem> SettlementReviewQueue => Set<SettlementReviewItem>();
    public DbSet<WebhookEventInbox> WebhookEventInbox => Set<WebhookEventInbox>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<HoaPaymentConfig> HoaPaymentConfigs => Set<HoaPaymentConfig>();
    public DbSet<CommunityDuesSettings> CommunityDuesSettings => Set<CommunityDuesSettings>();
    public DbSet<Receipt> Receipts => Set<Receipt>();

    /// <summary>Postgres's own function, for queries only.</summary>
    public static string RegexpReplace(string source, string pattern, string replacement, string flags) => throw new NotSupportedException();

    // 040: columns announcements and events share. People are kept as ids without a foreign key, so that
    // deleting an account never deletes or blocks the record of a post.
    private static void ConfigurePost<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e) where T : class, IPost
    {
        e.Property(x => x.Version).HasDefaultValue(1);
        e.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        e.Property(x => x.EmailResidents).HasDefaultValue(false);
        // The job looks for posts that are due and not yet emailed.
        e.HasIndex(x => x.PublishedAt).HasFilter("\"EmailResidents\" AND \"EmailedAt\" IS NULL AND \"RemovedAt\" IS NULL");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDbFunction(typeof(ApplicationDbContext).GetMethod(nameof(RegexpReplace))!).HasName("regexp_replace").IsBuiltIn();

        builder.Entity<UserProperty>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.PropertyId }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.PropertyId);
            e.HasOne(x => x.User).WithMany(u => u.UserProperties)
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Property).WithMany(p => p.UserProperties)
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.SessionStamp).HasMaxLength(64);
            e.HasOne(x => x.User).WithMany(u => u.RefreshTokens)
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // 042 FR-003: links to choose a new password.
        builder.Entity<PasswordReset>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.EmailHash).HasMaxLength(64);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // 043 FR-003
        builder.Entity<NotificationChoice>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Type, x.PlaceId });
            e.Property(x => x.Type).HasMaxLength(30);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // 016-A FR-A3: email-verification gate.
        builder.Entity<EmailVerification>(e =>
        {
            e.HasIndex(x => new { x.Email, x.Purpose });
            e.HasIndex(x => x.ProofHash);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Purpose).HasMaxLength(32);
            e.Property(x => x.CodeHash).HasMaxLength(64);
            e.Property(x => x.ProofHash).HasMaxLength(64);
        });

        // 016-A FR-A1/A1a: one live (unredeemed) claim code per property.
        builder.Entity<PropertyClaimCode>(e =>
        {
            e.HasIndex(x => x.PropertyId).IsUnique().HasFilter("\"RedeemedAt\" IS NULL");
            e.Property(x => x.CodeHash).HasMaxLength(64);
            e.Property(x => x.DeliveredToContact).HasMaxLength(256);
            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Property>(e =>
        {
            e.HasIndex(x => x.CommunityId);
            e.HasIndex(x => x.AccountNumber).IsUnique();
            e.Property(x => x.AccountNumber).HasMaxLength(50);
            e.Property(x => x.MonthlyAssessment).HasColumnType("decimal(10,2)");
            e.Property(x => x.AnnualAssessment).HasColumnType("decimal(10,2)");
            // 039 FR-002: homes that existed at the release, and rows an older revision adds, start that day.
            e.Property(x => x.DuesFrom).HasDefaultValueSql("CURRENT_DATE");
            e.Property(x => x.LateFeeAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.FinanceChargeRate).HasColumnType("decimal(5,4)");
            e.HasOne(x => x.Community).WithMany(c => c.Properties)
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("Properties");
        });

        builder.Entity<Owner>(e =>
        {
            e.HasIndex(x => x.PropertyId).IsUnique();
            e.HasOne(x => x.Property).WithOne(p => p.Owner)
                .HasForeignKey<Owner>(x => x.PropertyId);
            e.ToTable("Owners");
        });

        builder.Entity<AddressHistory>(e =>
        {
            e.HasIndex(x => x.PropertyId);
            e.HasOne(x => x.Property).WithMany(p => p.AddressHistories)
                .HasForeignKey(x => x.PropertyId);
            e.ToTable("AddressHistories");
        });

        builder.Entity<DirectoryField>(e =>
        {
            e.HasIndex(x => new { x.PropertyId, x.FieldKey }).IsUnique();
            e.HasOne(x => x.Property).WithMany(p => p.DirectoryFields)
                .HasForeignKey(x => x.PropertyId);
            e.ToTable("DirectoryFields");
        });

        builder.Entity<LedgerEntry>(e =>
        {
            e.HasIndex(x => x.PropertyId);
            // Deterministic per-property balance recompute order (FR-007d, SC-009).
            e.HasIndex(x => new { x.PropertyId, x.Sequence }).IsUnique();
            // Kept explicit: the partial settlement-credit index below does not serve the FK lookup.
            e.HasIndex(x => x.TransactionId);
            // <!-- REPOWISE:START section=payments-integrity-indexes -->
            // Exactly-once settlement credit backstop (018 FR-B2/B3): at most one Payment entry per
            // transaction. Partial so compensating entries (repeat partial refunds, reversals, fees)
            // and transaction-less manual entries stay unconstrained. Authoritative across instances:
            // a second settler's INSERT fails and is collapsed to a no-op replay (WebhookProcessor).
            e.HasIndex(x => new { x.TransactionId, x.EntryType })
                .IsUnique()
                .HasDatabaseName(PaymentIndexNames.SettlementCredit)
                .HasFilter("\"TransactionId\" IS NOT NULL AND \"EntryType\" = 'Payment'");
            // <!-- REPOWISE:END -->
            e.Property(x => x.ChargeAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.PaymentAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.RunningBalance).HasColumnType("decimal(10,2)");
            e.Property(x => x.EntryType).HasConversion<string>();
            e.Property(x => x.FundCode).HasMaxLength(50);
            // 039 FR-001, FR-006: one charge of dues, and one late fee, for a home and month.
            e.HasIndex(x => new { x.PropertyId, x.EntryType, x.DuesMonth }).IsUnique()
                .HasDatabaseName(PaymentIndexNames.DuesMonth).HasFilter("\"DuesMonth\" IS NOT NULL");
            // 039 FR-011: an entry is undone once.
            e.HasIndex(x => x.UndoesEntryId).IsUnique();
            e.HasOne<LedgerEntry>().WithMany().HasForeignKey(x => x.UndoesEntryId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Property).WithMany(p => p.LedgerEntries)
                .HasForeignKey(x => x.PropertyId);
            // Audit/ledger rows persist independently of the transaction (no cascade).
            e.HasOne(x => x.Transaction).WithMany(t => t.LedgerEntries)
                .HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("LedgerEntries");
        });

        builder.Entity<RecurringPayment>(e =>
        {
            e.HasIndex(x => x.PropertyId).IsUnique();
            e.Property(x => x.FixedAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.ProcessingFee).HasColumnType("decimal(10,2)");
            e.Property(x => x.AmountType).HasConversion<string>();
            e.Property(x => x.Method).HasConversion<string>();
            e.Property(x => x.MethodFunding).HasConversion<string>();
            e.Property(x => x.VaultedPaymentMethodId).HasMaxLength(255);
            e.Property(x => x.MethodBrand).HasMaxLength(50);
            e.Property(x => x.MethodLast4).HasMaxLength(4);
            e.HasOne(x => x.Property).WithMany(p => p.RecurringPayments)
                .HasForeignKey(x => x.PropertyId);
            // 030 R9: who enrolled the schedule, and why it was cancelled.
            e.Property(x => x.CancellationReason).HasMaxLength(30);
            e.Property(x => x.NoticePeriod).HasMaxLength(7);
            e.Property(x => x.NoticeGross).HasColumnType("decimal(10,2)");
            e.Property(x => x.LimitedTo).HasColumnType("decimal(10,2)");
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.EnrolledByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("RecurringPayments");
        });

        builder.Entity<DraftEntry>(e =>
        {
            e.HasIndex(x => x.PropertyId);
            e.Property(x => x.Amount).HasColumnType("decimal(10,2)");
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne(x => x.Property).WithMany(p => p.DraftEntries)
                .HasForeignKey(x => x.PropertyId);
            e.ToTable("DraftEntries");
        });

        builder.Entity<Announcement>(e =>
        {
            e.HasIndex(x => x.CommunityId);
            e.Property(x => x.Category).HasConversion<string>();
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            ConfigurePost(e);
            e.ToTable("Announcements");
        });

        builder.Entity<Poll>(e =>
        {
            e.HasIndex(x => x.CommunityId);
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("Polls");
        });

        builder.Entity<PollOption>(e =>
        {
            e.Property(x => x.Percentage).HasColumnType("decimal(5,2)");
            e.HasOne(x => x.Poll).WithMany(p => p.Options)
                .HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("PollOptions");
        });

        builder.Entity<PollVote>(e =>
        {
            e.HasIndex(x => new { x.PollId, x.UserId }).IsUnique();
            e.HasOne(x => x.Poll).WithMany(p => p.Votes)
                .HasForeignKey(x => x.PollId);
            e.ToTable("PollVotes");
        });

        builder.Entity<Violation>(e =>
        {
            e.HasIndex(x => x.PropertyId);
            e.Property(x => x.FineAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.Category).HasConversion<string>();
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne(x => x.Property).WithMany(p => p.Violations)
                .HasForeignKey(x => x.PropertyId);
            e.HasIndex(x => x.CommunityId);
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RuleCited).HasMaxLength(300);
            e.ToTable("Violations");
        });

        // 041: history and photos are kept for good, so nothing cascades into them.
        builder.Entity<ViolationEvent>(e =>
        {
            e.HasIndex(x => new { x.ViolationId, x.Number }).IsUnique();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AuthorName).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.HasOne(x => x.Violation).WithMany(v => v.Events).HasForeignKey(x => x.ViolationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("ViolationEvents");
        });

        builder.Entity<ViolationPhoto>(e =>
        {
            e.Property(x => x.ContentType).HasMaxLength(50);
            e.Property(x => x.StorageKey).HasMaxLength(200);
            e.HasOne(x => x.Violation).WithMany(v => v.Photos).HasForeignKey(x => x.ViolationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Event).WithMany(v => v.Photos).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("ViolationPhotos");
        });

        builder.Entity<CalendarEvent>(e =>
        {
            e.HasIndex(x => x.CommunityId);
            e.Property(x => x.Category).HasConversion<string>();
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            ConfigurePost(e);
            e.Property(x => x.AuthorName).HasDefaultValue(string.Empty);
            e.ToTable("CalendarEvents");
        });

        builder.Entity<EventRsvp>(e =>
        {
            e.HasIndex(x => new { x.EventId, x.UserId }).IsUnique();
            e.HasOne(x => x.Event).WithMany(ev => ev.Rsvps)
                .HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("EventRsvps");
        });

        builder.Entity<HoaDocument>(e =>
        {
            e.HasIndex(x => x.CommunityId);
            e.Property(x => x.Category).HasConversion<string>();
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            // 033: citation number, visibility, review and conversion state. The database defaults only
            // fill rows that existed before 033: residents could already see all of them.
            e.Property(x => x.ReferenceNumber).UseIdentityAlwaysColumn();
            e.HasIndex(x => x.ReferenceNumber).IsUnique();
            e.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ReviewStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Authority).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ConversionStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.SuggestedVisibility).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.SuggestedCategory).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.OriginalFileName).HasMaxLength(260);
            e.Property(x => x.FirstPageVersion).HasDefaultValue(1);
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.ConversionError).HasMaxLength(500);
            e.HasIndex(x => x.ConversionStatus).HasFilter("\"ConversionStatus\" IN ('Pending', 'Converting')");
            e.HasOne<HoaDocument>().WithMany()
                .HasForeignKey(x => x.SupersedesDocumentId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("HoaDocuments");
        });

        builder.Entity<DocumentPage>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.PageNumber }).IsUnique();
            e.HasIndex(x => x.CommunityId);
            e.HasOne(x => x.Document).WithMany(x => x.Pages)
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            // Punctuation becomes spaces first, the way KnowledgeQuery splits what people type. Left alone,
            // Postgres indexes "3.2" and "pool/spa" as single words that no search for a part of them finds.
            e.Property(x => x.SearchVector).HasComputedColumnSql(
                "to_tsvector('english'::regconfig, regexp_replace(\"Markdown\", '[^[:alnum:]]+', ' ', 'g'))", stored: true);
            e.HasIndex(x => x.SearchVector).HasMethod("GIN");
            e.ToTable("DocumentPages", t =>
                t.HasCheckConstraint("CK_DocumentPages_PageNumber", "\"PageNumber\" >= 1"));
        });

        builder.Entity<DocumentPageRevision>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.PageNumber, x.Version });
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("DocumentPageRevisions");
        });

        builder.Entity<AiConnection>(e =>
        {
            e.Property(c => c.ClientName).HasMaxLength(80);
            e.Property(c => c.RedirectUri).HasMaxLength(500);
            e.Property(c => c.CodeChallenge).HasMaxLength(43);
            e.HasIndex(c => c.UserId);
            e.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("AiConnections");
        });

        builder.Entity<AiConnectionSecret>(e =>
        {
            e.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Hash).HasMaxLength(64);
            e.Property(s => s.UsedAt).IsConcurrencyToken();
            e.HasIndex(s => s.Hash).IsUnique();
            e.HasOne(s => s.Connection).WithMany(c => c.Secrets).HasForeignKey(s => s.ConnectionId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("AiConnectionSecrets");
        });

        builder.Entity<DocumentChatUsage>(e =>
        {
            e.Property(u => u.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(u => u.Model).HasMaxLength(100);
            // The two counts made before every question.
            e.HasIndex(u => new { u.CommunityId, u.AskedAt });
            e.HasIndex(u => new { u.UserId, u.AskedAt });
            e.HasOne(u => u.Community).WithMany().HasForeignKey(u => u.CommunityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(u => u.User).WithMany().HasForeignKey(u => u.UserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("DocumentChatUsages");
        });

        builder.Entity<ResponsibilityItem>(e =>
        {
            e.Property(x => x.Item).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Maintains).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Pays).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Insures).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Confidence).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.CommunityId, x.Status });
            e.HasOne(x => x.Community).WithMany().HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.MaintainsCommunity).WithMany().HasForeignKey(x => x.MaintainsCommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PaysCommunity).WithMany().HasForeignKey(x => x.PaysCommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.InsuresCommunity).WithMany().HasForeignKey(x => x.InsuresCommunityId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("ResponsibilityItems");
        });

        builder.Entity<ResponsibilitySource>(e =>
        {
            e.Property(x => x.Section).HasMaxLength(40);
            e.Property(x => x.Excerpt).HasMaxLength(300);
            e.HasOne(x => x.Item).WithMany(i => i.Sources).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Document).WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("ResponsibilitySources");
        });

        builder.Entity<KnowledgeAlias>(e =>
        {
            e.HasIndex(x => x.CommunityId);
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("KnowledgeAliases");
        });

        builder.Entity<CommunityExpense>(e =>
        {
            e.HasIndex(x => new { x.CommunityId, x.FiscalYear });
            e.Property(x => x.Amount).HasColumnType("decimal(10,2)");
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("CommunityExpenses");
        });

        // ── Payments (006-stripe-payments) ──────────────────────────────────
        builder.Entity<Owner>(e =>
        {
            // AlertPhone holds PII (E.164); encrypted at rest at the provider level (Neon, FR-029).
            e.Property(x => x.StripeCustomerId).HasMaxLength(255);
            e.Property(x => x.AlertPhone).HasMaxLength(32);
        });

        builder.Entity<PaymentTransaction>(e =>
        {
            e.HasIndex(x => x.PropertyId);
            e.HasIndex(x => x.OwnerId);
            e.HasIndex(x => x.StripeChargeId);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.CreatedAt);
            // One transaction per intent; collapse double-submits (FR-007a). Filtered (where not null).
            e.HasIndex(x => x.StripePaymentIntentId).IsUnique()
                .HasFilter("\"StripePaymentIntentId\" IS NOT NULL");
            // Per-tenant idempotency (018 FR-B4): a key is unique within a property, matching the
            // per-property replay lookup, so one property's key can never collide with another's.
            e.HasIndex(x => new { x.PropertyId, x.IdempotencyKey }).IsUnique()
                .HasDatabaseName(PaymentIndexNames.PropertyIdempotencyKey)
                .HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.Property(x => x.StripePaymentIntentId).HasMaxLength(255);
            e.Property(x => x.StripeChargeId).HasMaxLength(255);
            e.Property(x => x.StripeBalanceTransactionId).HasMaxLength(255);
            e.Property(x => x.StripePayoutId).HasMaxLength(255);
            e.Property(x => x.IdempotencyKey).HasMaxLength(255);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.FailureCode).HasMaxLength(100);
            e.Property(x => x.ReturnCode).HasMaxLength(100);   // Stripe codes ("insufficient_funds"), not only NACHA's R01.
            e.Property(x => x.MaskedMethod).HasMaxLength(50);
            e.Property(x => x.GrossAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.FeeAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.Total).HasColumnType("decimal(10,2)");
            e.Property(x => x.CumulativeRefundedAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.ProcessorFeeAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.PaymentMethod).HasConversion<string>();
            e.Property(x => x.CardFunding).HasConversion<string>();
            e.HasOne(x => x.Property).WithMany().HasForeignKey(x => x.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Owner).WithMany(o => o.PaymentTransactions).HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.PaidByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            e.ToTable("PaymentTransactions");
        });

        builder.Entity<PaymentAuthorization>(e =>
        {
            e.HasIndex(x => x.RecurringPaymentId);
            e.Property(x => x.MandateVersion).HasMaxLength(50);
            e.Property(x => x.StripeMandateId).HasMaxLength(255);
            // AcceptedIp is PII — encrypted at rest at the provider level (FR-029).
            e.Property(x => x.AcceptedIp).HasMaxLength(64);
            e.HasOne(x => x.RecurringPayment).WithMany(r => r.Authorizations)
                .HasForeignKey(x => x.RecurringPaymentId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("PaymentAuthorizations");
        });

        builder.Entity<AlertConsent>(e =>
        {
            e.HasIndex(x => new { x.OwnerId, x.Channel });
            e.Property(x => x.Channel).HasMaxLength(10);
            e.Property(x => x.Action).HasMaxLength(10);
            e.Property(x => x.SourceIp).HasMaxLength(64);
            e.HasOne(x => x.Owner).WithMany(o => o.AlertConsents)
                .HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("AlertConsents");
        });

        builder.Entity<SettlementReviewItem>(e =>
        {
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.PropertyId);
            // One review record per blocked settlement: a redelivery or reconcile sweep of the same
            // mismatched payment never queues it twice (018 FR-B5).
            e.HasIndex(x => x.TransactionId).IsUnique();
            e.Property(x => x.ExpectedAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.ProviderAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ResolutionNote).HasMaxLength(2000);
            e.HasOne(x => x.Property).WithMany().HasForeignKey(x => x.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Transaction).WithMany().HasForeignKey(x => x.TransactionId)
                .OnDelete(DeleteBehavior.Cascade);
            e.ToTable("SettlementReviewQueue");
        });

        builder.Entity<WebhookEventInbox>(e =>
        {
            e.HasIndex(x => x.StripeEventId).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.StripeEventId).HasMaxLength(255);
            e.Property(x => x.EventType).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.PayloadScrubbed).HasDefaultValue(false);   // What a version that doesn't know it writes.
            e.HasIndex(x => x.PayloadScrubbed).HasFilter("NOT \"PayloadScrubbed\"");
            e.ToTable("WebhookEventInbox");
        });

        builder.Entity<OutboxMessage>(e =>
        {
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.PostId).HasFilter("\"PostId\" IS NOT NULL");
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.DedupKey).HasMaxLength(255);
            // One row per dedup token; a re-run of a producing job is a no-op. Filtered (where not null).
            e.HasIndex(x => x.DedupKey).IsUnique()
                .HasFilter("\"DedupKey\" IS NOT NULL");
            e.HasOne<Owner>().WithMany(o => o.OutboxMessages)
                .HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
            // 027 R5: board emails target a user instead of an owner; exactly one is set.
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.RecipientUserId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("OutboxMessages", t => t.HasCheckConstraint(
                "CK_OutboxMessages_SingleRecipient",
                "(\"OwnerId\" IS NULL) <> (\"RecipientUserId\" IS NULL)"));
        });

        builder.Entity<HoaPaymentConfig>(e =>
        {
            e.HasIndex(x => x.CommunityId).IsUnique();
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.AllocationOrderJson).HasColumnType("jsonb");
            e.Property(x => x.CardFeeType).HasConversion<string>();
            e.Property(x => x.CardScope).HasConversion<string>();
            e.Property(x => x.CardFeeValue).HasColumnType("decimal(10,4)");
            e.Property(x => x.AchFeeValue).HasColumnType("decimal(10,4)");
            e.Property(x => x.NsfFeeAmount).HasColumnType("decimal(10,2)");
            e.ToTable("HoaPaymentConfigs");
        });

        builder.Entity<CommunityDuesSettings>(e =>
        {
            e.HasKey(x => x.CommunityId);
            e.HasOne(x => x.Community).WithOne().HasForeignKey<CommunityDuesSettings>(x => x.CommunityId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.LateFeeAmount).HasColumnType("decimal(10,2)");
            e.ToTable("CommunityDuesSettings");
        });

        builder.Entity<Receipt>(e =>
        {
            e.HasIndex(x => x.TransactionId).IsUnique();
            e.HasIndex(x => x.OwnerId);
            e.Property(x => x.ConfirmationNumber).HasMaxLength(50);
            e.Property(x => x.MaskedMethod).HasMaxLength(50);
            e.Property(x => x.GrossAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.FeeAmount).HasColumnType("decimal(10,2)");
            e.Property(x => x.Total).HasColumnType("decimal(10,2)");
            e.HasOne(x => x.Transaction).WithOne(t => t.Receipt)
                .HasForeignKey<Receipt>(x => x.TransactionId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("Receipts");
        });

        builder.Entity<DraftEntry>(e =>
        {
            e.HasOne(x => x.Transaction).WithMany().HasForeignKey(x => x.TransactionId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ── Board member experience (025-board-overall-design) ───────────────
        builder.Entity<Community>(e =>
        {
            // 030 FR-007 / R15: the community name is unique per management company, compared
            // without regard to case or surrounding spaces (NormalizedName). It replaces 025's
            // global, case-sensitive CommunityName index. The GUID Id is the identifier used in
            // all queries and API paths.
            e.HasIndex(x => new { x.ManagementCompanyId, x.NormalizedName }).IsUnique();
            e.HasIndex(x => new { x.ManagementCompanyId, x.Status });
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne(x => x.ManagementCompany).WithMany(c => c.Communities)
                .HasForeignKey(x => x.ManagementCompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ActivatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ArchivedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RestoredByUserId).OnDelete(DeleteBehavior.SetNull);
            // FR-003: self-referencing master/sub-association relation.
            e.HasOne(x => x.ParentCommunity).WithMany(c => c.SubCommunities)
                .HasForeignKey(x => x.ParentCommunityId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("Communities");
        });

        builder.Entity<CommunityMembership>(e =>
        {
            // A user cannot hold the same role twice in one community; they MAY hold
            // two different roles (each a separate row) — the resolver grants the
            // union of their capabilities (Clarifications 2026-08-23).
            e.HasIndex(x => new { x.UserId, x.CommunityId, x.Role }).IsUnique();
            e.HasIndex(x => x.CommunityId);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Role).HasConversion<string>();
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne(x => x.User).WithMany(u => u.Memberships)
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Community).WithMany(c => c.Memberships)
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("CommunityMemberships");
        });

        // ── Company administration (030-company-administration) ─────────────
        builder.Entity<ManagementCompany>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.ToTable("ManagementCompanies");
        });

        builder.Entity<CompanyDefaultSettings>(e =>
        {
            e.HasKey(x => x.CompanyId);
            e.Property(x => x.LapseRule).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.DecisionRule).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.Property(x => x.FormalDisapprovalStatement).HasMaxLength(1000);
            e.HasOne(x => x.Company).WithOne(c => c.DefaultSettings)
                .HasForeignKey<CompanyDefaultSettings>(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("CompanyDefaultSettings");
        });

        builder.Entity<CompanyAdministratorGrant>(e =>
        {
            // At most one live grant per user per company (R1); revoked rows are kept as history.
            e.HasIndex(x => new { x.CompanyId, x.UserId }).IsUnique()
                .HasFilter("\"RevokedAt\" IS NULL");
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Company).WithMany(c => c.AdministratorGrants)
                .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.GrantedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RevokedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Invitation>().WithMany().HasForeignKey(x => x.InvitationId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("CompanyAdministratorGrants");
        });

        builder.Entity<Invitation>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.RevokeReason).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.NormalizedEmail).HasMaxLength(256);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.LastSendError).HasMaxLength(200);

            // R6: a link token matches at most one invitation, and each target has at most one
            // open (Scheduled or Pending) invitation per kind.
            e.HasIndex(x => x.TokenHash).IsUnique().HasFilter("\"TokenHash\" IS NOT NULL");
            e.HasIndex(x => new { x.CommunityId, x.NormalizedEmail, x.Role }).IsUnique()
                .HasDatabaseName("IX_Invitations_OpenMembership")
                .HasFilter("\"Kind\" = 'Membership' AND \"State\" IN ('Scheduled','Pending')");
            e.HasIndex(x => new { x.PropertyId, x.NormalizedEmail }).IsUnique()
                .HasDatabaseName("IX_Invitations_OpenResidency")
                .HasFilter("\"Kind\" = 'Residency' AND \"State\" IN ('Scheduled','Pending')");
            e.HasIndex(x => new { x.CompanyId, x.NormalizedEmail }).IsUnique()
                .HasDatabaseName("IX_Invitations_OpenCompanyAdministrator")
                .HasFilter("\"Kind\" = 'CompanyAdministrator' AND \"State\" IN ('Scheduled','Pending')");
            e.HasIndex(x => new { x.CommunityId, x.State });
            e.HasIndex(x => x.PropertyId);
            e.HasIndex(x => new { x.SenderUserId, x.State });

            e.HasOne(x => x.Company).WithMany()
                .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Sender).WithMany()
                .HasForeignKey(x => x.SenderUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.AcceptedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RevokedByUserId).OnDelete(DeleteBehavior.SetNull);

            // data-model.md: the shape each kind needs, and a sender for all but setup-step
            // Company Administrator invitations.
            e.ToTable("Invitations", t => t.HasCheckConstraint("CK_Invitations_KindShape",
                "((\"Kind\" = 'Membership' AND \"CommunityId\" IS NOT NULL AND \"Role\" IS NOT NULL AND \"PropertyId\" IS NULL)"
                + " OR (\"Kind\" = 'Residency' AND \"CommunityId\" IS NOT NULL AND \"PropertyId\" IS NOT NULL AND \"Role\" IS NULL)"
                + " OR (\"Kind\" = 'CompanyAdministrator' AND \"CommunityId\" IS NULL AND \"PropertyId\" IS NULL AND \"Role\" IS NULL))"
                + " AND (\"SenderUserId\" IS NOT NULL OR \"Kind\" = 'CompanyAdministrator')"));
        });

        builder.Entity<InvitationDelivery>(e =>
        {
            e.HasIndex(x => new { x.NormalizedEmail, x.AttemptedAt });
            e.Property(x => x.NormalizedEmail).HasMaxLength(256);
            e.HasOne(x => x.Invitation).WithMany(i => i.Deliveries)
                .HasForeignKey(x => x.InvitationId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("InvitationDeliveries");
        });

        // ── Board architectural review (027-board-arc-review) ───────────────
        builder.Entity<CommunityArcSettings>(e =>
        {
            e.HasKey(x => x.CommunityId);
            e.Property(x => x.LapseRule).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.DecisionRule).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.Property(x => x.FormalDisapprovalStatement).HasMaxLength(1000);
            e.Property(x => x.LapseRuleCitation).HasMaxLength(300)
                .HasDefaultValue(Domain.Entities.CommunityArcSettings.DefaultLapseRuleCitation);
            e.HasOne(x => x.Community).WithOne()
                .HasForeignKey<CommunityArcSettings>(x => x.CommunityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("CommunityArcSettings");
        });

        builder.Entity<ArchitecturalApplication>(e =>
        {
            e.HasIndex(x => new { x.CommunityId, x.ApplicationNumber, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.CommunityId, x.Status, x.DueDate });
            e.HasIndex(x => x.PropertyId);
            e.HasIndex(x => x.PreviousRevisionId);
            e.Property(x => x.OwnerName).HasMaxLength(200);
            e.Property(x => x.ProjectTitle).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.Property(x => x.ConditionsOfApproval).HasMaxLength(2000);
            e.Property(x => x.OwnerReason).HasMaxLength(2000);
            e.Property(x => x.ProjectType).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.DecisionRule).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.LapseRule).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DecisionOutcome).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DecisionWording).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.DecisionSource).HasConversion<string>().HasMaxLength(20);
            e.Ignore(x => x.DisplayId);
            e.HasOne(x => x.Community).WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PreviousRevision).WithMany()
                .HasForeignKey(x => x.PreviousRevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.ClosedByUserId).OnDelete(DeleteBehavior.SetNull);
            // Resident submission (029): nullable additions only.
            e.Property(x => x.ContractorName).HasMaxLength(200);
            e.Property(x => x.ContractorContact).HasMaxLength(200);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.WithdrawnByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("ArchitecturalApplications", t =>
            {
                t.HasCheckConstraint("CK_ArchitecturalApplications_Revision", "\"Revision\" >= 1");
                t.HasCheckConstraint("CK_ArchitecturalApplications_RevisionLink",
                    "(\"Revision\" = 1) = (\"PreviousRevisionId\" IS NULL)");
                t.HasCheckConstraint("CK_ArchitecturalApplications_ConditionsOnlyWhenApproved",
                    "\"ConditionsOfApproval\" IS NULL OR \"DecisionOutcome\" = 'Approved'");
            });
        });

        builder.Entity<ArchitecturalAttachment>(e =>
        {
            e.HasIndex(x => x.ApplicationId);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.StorageKey).HasMaxLength(500);
            e.HasOne(x => x.Application).WithMany(a => a.Attachments)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ArchitecturalInfoRequest>().WithMany()
                .HasForeignKey(x => x.InfoRequestId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ArchitecturalOwnerComment>().WithMany()
                .HasForeignKey(x => x.OwnerCommentId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("ArchitecturalAttachments");
        });

        builder.Entity<ArchitecturalVote>(e =>
        {
            // FR-016: one vote per board member per application revision.
            e.HasIndex(x => new { x.ApplicationId, x.VoterUserId }).IsUnique();
            e.Property(x => x.Choice).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.HasOne(x => x.Application).WithMany(a => a.Votes)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Voter).WithMany()
                .HasForeignKey(x => x.VoterUserId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("ArchitecturalVotes");
        });

        builder.Entity<ArchitecturalInfoRequest>(e =>
        {
            e.HasIndex(x => x.ApplicationId);
            e.Property(x => x.Message).HasMaxLength(2000);
            e.HasOne(x => x.Application).WithMany(a => a.InfoRequests)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.RequestedBy).WithMany()
                .HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ResponseMessage).HasMaxLength(2000);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.RespondedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("ArchitecturalInfoRequests");
        });

        // 031: homeowner comments on their own application.
        builder.Entity<ArchitecturalOwnerComment>(e =>
        {
            e.HasIndex(x => x.ApplicationId);
            e.Property(x => x.Body).HasMaxLength(2000);
            e.HasOne(x => x.Application).WithMany(a => a.OwnerComments)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Author).WithMany()
                .HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("ArchitecturalOwnerComments");
        });

        // ── Resident architectural submission (029-resident-arc-requests) ───
        builder.Entity<ArchitecturalApplicationDraft>(e =>
        {
            e.HasIndex(x => x.PropertyId);
            // One open revise-and-resubmit draft per denied revision.
            e.HasIndex(x => x.PreviousRevisionId).IsUnique().HasFilter("\"PreviousRevisionId\" IS NOT NULL");
            e.Property(x => x.ProjectType).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.ProjectTitle).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.ContractorName).HasMaxLength(200);
            e.Property(x => x.ContractorContact).HasMaxLength(200);
            e.HasOne<Community>().WithMany()
                .HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.PreviousRevision).WithMany()
                .HasForeignKey(x => x.PreviousRevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("ArchitecturalApplicationDrafts", t =>
                t.HasCheckConstraint("CK_ArchitecturalApplicationDrafts_PlannedDates",
                    "\"PlannedCompletionDate\" IS NULL OR \"PlannedStartDate\" IS NULL OR \"PlannedCompletionDate\" >= \"PlannedStartDate\""));
        });

        builder.Entity<ArchitecturalDraftAttachment>(e =>
        {
            e.HasIndex(x => x.DraftId);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.StorageKey).HasMaxLength(500);
            e.HasOne(x => x.Draft).WithMany(d => d.Attachments)
                .HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationUser>().WithMany()
                .HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable("ArchitecturalDraftAttachments");
        });
    }
}
