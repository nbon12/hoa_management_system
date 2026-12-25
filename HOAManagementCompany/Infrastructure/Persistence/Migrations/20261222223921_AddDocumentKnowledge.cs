using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentKnowledge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Authority",
                table: "HoaDocuments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.AddColumn<int>(
                name: "ConversionAttempts",
                table: "HoaDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ConversionError",
                table: "HoaDocuments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConversionLeaseUntil",
                table: "HoaDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SummaryIsDrafted",
                table: "HoaDocuments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConversionRetryAt",
                table: "HoaDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConversionStatus",
                table: "HoaDocuments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotRequested");

            migrationBuilder.AddColumn<string>(
                name: "CreatedByUserId",
                table: "HoaDocuments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FirstPageVersion",
                table: "HoaDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "PageCount",
                table: "HoaDocuments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReferenceNumber",
                table: "HoaDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn);

            migrationBuilder.AddColumn<string>(
                name: "ReviewStatus",
                table: "HoaDocuments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Draft");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                table: "HoaDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewedByUserId",
                table: "HoaDocuments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalFileName",
                table: "HoaDocuments",
                type: "character varying(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestedCategory",
                table: "HoaDocuments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestedVisibility",
                table: "HoaDocuments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Summary",
                table: "HoaDocuments",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SupersedesDocumentId",
                table: "HoaDocuments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Visibility",
                table: "HoaDocuments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Owner");

            migrationBuilder.CreateTable(
                name: "DocumentPageRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PageNumber = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    PreviousMarkdown = table.Column<string>(type: "text", nullable: false),
                    EditedByUserId = table.Column<string>(type: "text", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentPageRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentPageRevisions_HoaDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "HoaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentPages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uuid", nullable: false),
                    PageNumber = table.Column<int>(type: "integer", nullable: false),
                    Markdown = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false,
                        computedColumnSql: "to_tsvector('english'::regconfig, regexp_replace(\"Markdown\", '[^[:alnum:]]+', ' ', 'g'))", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentPages", x => x.Id);
                    table.CheckConstraint("CK_DocumentPages_PageNumber", "\"PageNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_DocumentPages_HoaDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "HoaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnowledgeAliases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Terms = table.Column<string[]>(type: "text[]", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnowledgeAliases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KnowledgeAliases_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HoaDocuments_ConversionStatus",
                table: "HoaDocuments",
                column: "ConversionStatus",
                filter: "\"ConversionStatus\" IN ('Pending', 'Converting')");

            migrationBuilder.CreateIndex(
                name: "IX_HoaDocuments_ReferenceNumber",
                table: "HoaDocuments",
                column: "ReferenceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HoaDocuments_SupersedesDocumentId",
                table: "HoaDocuments",
                column: "SupersedesDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPageRevisions_DocumentId_PageNumber_Version",
                table: "DocumentPageRevisions",
                columns: new[] { "DocumentId", "PageNumber", "Version" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPages_CommunityId",
                table: "DocumentPages",
                column: "CommunityId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPages_DocumentId_PageNumber",
                table: "DocumentPages",
                columns: new[] { "DocumentId", "PageNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentPages_SearchVector",
                table: "DocumentPages",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "GIN");

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeAliases_CommunityId",
                table: "KnowledgeAliases",
                column: "CommunityId");

            migrationBuilder.AddForeignKey(
                name: "FK_HoaDocuments_HoaDocuments_SupersedesDocumentId",
                table: "HoaDocuments",
                column: "SupersedesDocumentId",
                principalTable: "HoaDocuments",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Existing rows were backfilled as Owner above, because residents could already see them.
            // A row written without a visibility from now on must fail safe instead.
            migrationBuilder.Sql("ALTER TABLE \"HoaDocuments\" ALTER COLUMN \"Visibility\" SET DEFAULT 'Board';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HoaDocuments_HoaDocuments_SupersedesDocumentId",
                table: "HoaDocuments");

            migrationBuilder.DropTable(
                name: "DocumentPageRevisions");

            migrationBuilder.DropTable(
                name: "DocumentPages");

            migrationBuilder.DropTable(
                name: "KnowledgeAliases");

            migrationBuilder.DropIndex(
                name: "IX_HoaDocuments_ConversionStatus",
                table: "HoaDocuments");

            migrationBuilder.DropIndex(
                name: "IX_HoaDocuments_ReferenceNumber",
                table: "HoaDocuments");

            migrationBuilder.DropIndex(
                name: "IX_HoaDocuments_SupersedesDocumentId",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "Authority",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ConversionAttempts",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ConversionError",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ConversionLeaseUntil",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "SummaryIsDrafted",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ConversionRetryAt",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ConversionStatus",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "FirstPageVersion",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "PageCount",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ReferenceNumber",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewStatus",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "OriginalFileName",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "SuggestedCategory",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "SuggestedVisibility",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "Summary",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "SupersedesDocumentId",
                table: "HoaDocuments");

            migrationBuilder.DropColumn(
                name: "Visibility",
                table: "HoaDocuments");
        }
    }
}
