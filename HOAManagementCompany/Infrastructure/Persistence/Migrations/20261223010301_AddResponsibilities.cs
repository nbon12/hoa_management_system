using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddResponsibilities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResponsibilitiesDraftedAt",
                table: "HoaDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ResponsibilityItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Item = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Aliases = table.Column<string[]>(type: "text[]", nullable: false),
                    Maintains = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Pays = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Insures = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    MaintainsCommunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    PaysCommunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    InsuresCommunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    Confidence = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Visibility = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Drafted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecidedByUserId = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResponsibilityItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResponsibilityItems_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResponsibilityItems_Communities_InsuresCommunityId",
                        column: x => x.InsuresCommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResponsibilityItems_Communities_MaintainsCommunityId",
                        column: x => x.MaintainsCommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResponsibilityItems_Communities_PaysCommunityId",
                        column: x => x.PaysCommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ResponsibilitySources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PageNumber = table.Column<int>(type: "integer", nullable: false),
                    Section = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Excerpt = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResponsibilitySources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResponsibilitySources_HoaDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "HoaDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ResponsibilitySources_ResponsibilityItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "ResponsibilityItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResponsibilityItems_CommunityId_Status",
                table: "ResponsibilityItems",
                columns: new[] { "CommunityId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ResponsibilityItems_InsuresCommunityId",
                table: "ResponsibilityItems",
                column: "InsuresCommunityId");

            migrationBuilder.CreateIndex(
                name: "IX_ResponsibilityItems_MaintainsCommunityId",
                table: "ResponsibilityItems",
                column: "MaintainsCommunityId");

            migrationBuilder.CreateIndex(
                name: "IX_ResponsibilityItems_PaysCommunityId",
                table: "ResponsibilityItems",
                column: "PaysCommunityId");

            migrationBuilder.CreateIndex(
                name: "IX_ResponsibilitySources_DocumentId",
                table: "ResponsibilitySources",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_ResponsibilitySources_ItemId",
                table: "ResponsibilitySources",
                column: "ItemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResponsibilitySources");

            migrationBuilder.DropTable(
                name: "ResponsibilityItems");

            migrationBuilder.DropColumn(
                name: "ResponsibilitiesDraftedAt",
                table: "HoaDocuments");
        }
    }
}
