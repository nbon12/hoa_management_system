using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDuesAndCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DuesFrom",
                table: "Properties",
                type: "date",
                nullable: false,
                defaultValueSql: "CURRENT_DATE");

            migrationBuilder.AddColumn<DateOnly>(
                name: "DuesMonth",
                table: "LedgerEntries",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnteredByName",
                table: "LedgerEntries",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnteredByUserId",
                table: "LedgerEntries",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "LedgerEntries",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UndoesEntryId",
                table: "LedgerEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CommunityDuesSettings",
                columns: table => new
                {
                    CommunityId = table.Column<Guid>(type: "uuid", nullable: false),
                    LateFeeEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LateFeeAmount = table.Column<decimal>(type: "numeric(10,2)", nullable: false),
                    LateFeeDays = table.Column<int>(type: "integer", nullable: false),
                    LateFeeFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunityDuesSettings", x => x.CommunityId);
                    table.ForeignKey(
                        name: "FK_CommunityDuesSettings_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_PropertyId_EntryType_DuesMonth",
                table: "LedgerEntries",
                columns: new[] { "PropertyId", "EntryType", "DuesMonth" },
                unique: true,
                filter: "\"DuesMonth\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_UndoesEntryId",
                table: "LedgerEntries",
                column: "UndoesEntryId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_LedgerEntries_LedgerEntries_UndoesEntryId",
                table: "LedgerEntries",
                column: "UndoesEntryId",
                principalTable: "LedgerEntries",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LedgerEntries_LedgerEntries_UndoesEntryId",
                table: "LedgerEntries");

            migrationBuilder.DropTable(
                name: "CommunityDuesSettings");

            migrationBuilder.DropIndex(
                name: "IX_LedgerEntries_PropertyId_EntryType_DuesMonth",
                table: "LedgerEntries");

            migrationBuilder.DropIndex(
                name: "IX_LedgerEntries_UndoesEntryId",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "DuesFrom",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "DuesMonth",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "EnteredByName",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "EnteredByUserId",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "UndoesEntryId",
                table: "LedgerEntries");
        }
    }
}
