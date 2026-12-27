using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// 018 Sub-spec B, Payments Integrity. Forward-only (FR-B0).
    /// <list type="bullet">
    /// <item>New <c>SettlementReviewQueue</c> table (FR-B5). Additive.</item>
    /// <item><c>IX_LedgerEntries_TransactionId_EntryType</c>: at most one <c>Payment</c> entry per
    /// transaction (FR-B2). Historical won-dispute re-credits are first reclassified from
    /// <c>Payment</c> to <c>Credit</c> (Down does not revert them). Plain <c>CREATE UNIQUE INDEX</c> with no pre-flight pass: a historical
    /// duplicate settlement credit fails this migration and halts startup on purpose. Resolve it
    /// with <c>specs/018-security-hardening-subspec-b/runbooks/ledger-dup-index-failure.md</c>.</item>
    /// <item>The global <c>IX_PaymentTransactions_IdempotencyKey</c> is replaced by the per-property
    /// <c>IX_PaymentTransactions_PropertyId_IdempotencyKey</c> (FR-B4). Up always succeeds: rows that
    /// were globally unique are unique per property. Rollback note: Down recreates the global index,
    /// which fails if two properties have since used the same key. Before rolling back, set the key to
    /// NULL on all but one of the rows that share it (the index skips nulls). Never delete a payment row:
    /// it is an audit record.</item>
    /// </list>
    /// </summary>
    public partial class AddPaymentsIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_IdempotencyKey",
                table: "PaymentTransactions");

            migrationBuilder.CreateTable(
                name: "SettlementReviewQueue",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpectedAmount = table.Column<decimal>(type: "numeric(10,2)", nullable: false),
                    ProviderAmount = table.Column<decimal>(type: "numeric(10,2)", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolvedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolutionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SettlementReviewQueue", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SettlementReviewQueue_PaymentTransactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "PaymentTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SettlementReviewQueue_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_PropertyId_IdempotencyKey",
                table: "PaymentTransactions",
                columns: new[] { "PropertyId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            // Before 018 a won dispute re-credited with a second Payment row ("Dispute won – funds
            // restored – …"). Those rows are legitimate, not duplicate credits, and 018 writes them
            // as Credit. Reclassify the historical ones so the index below can build; the amount and
            // balance are unchanged, only the entry type moves.
            migrationBuilder.Sql("""
                UPDATE "LedgerEntries"
                SET "EntryType" = 'Credit'
                WHERE "EntryType" = 'Payment'
                  AND "TransactionId" IS NOT NULL
                  AND "Description" LIKE 'Dispute won%';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_TransactionId_EntryType",
                table: "LedgerEntries",
                columns: new[] { "TransactionId", "EntryType" },
                unique: true,
                filter: "\"TransactionId\" IS NOT NULL AND \"EntryType\" = 'Payment'");

            migrationBuilder.CreateIndex(
                name: "IX_SettlementReviewQueue_PropertyId",
                table: "SettlementReviewQueue",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_SettlementReviewQueue_Status",
                table: "SettlementReviewQueue",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_SettlementReviewQueue_TransactionId",
                table: "SettlementReviewQueue",
                column: "TransactionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SettlementReviewQueue");

            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_PropertyId_IdempotencyKey",
                table: "PaymentTransactions");

            migrationBuilder.DropIndex(
                name: "IX_LedgerEntries_TransactionId_EntryType",
                table: "LedgerEntries");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_IdempotencyKey",
                table: "PaymentTransactions",
                column: "IdempotencyKey",
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }
    }
}
