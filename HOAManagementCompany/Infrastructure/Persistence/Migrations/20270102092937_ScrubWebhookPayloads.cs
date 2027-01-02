using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScrubWebhookPayloads : Migration
    {
        /// <summary>
        /// Cuts the Stripe events stored so far down to what processing reads (006 FR-032a), as
        /// <c>StripePayloadScrubber</c> does for new ones. The list is a copy on purpose: a migration doesn't
        /// change after it ran. A payload that isn't JSON can't be retried either, so it is emptied.
        /// </summary>
        public const string ScrubSql = """
            CREATE FUNCTION scrub_stripe_payload(node jsonb) RETURNS jsonb LANGUAGE plpgsql AS $$
            BEGIN
                RETURN CASE jsonb_typeof(node)
                    WHEN 'object' THEN COALESCE((
                        SELECT jsonb_object_agg(f.key, scrub_stripe_payload(f.value)) FROM jsonb_each(node) AS f
                        WHERE f.key = ANY (ARRAY[
                            'id', 'object', 'api_version', 'created', 'livemode', 'type', 'request', 'data',
                            'amount', 'amount_received', 'amount_refunded', 'currency', 'status', 'reason',
                            'charge', 'latest_charge', 'payment_intent',
                            'last_payment_error', 'code', 'decline_code', 'message', 'payment_method',
                            'card', 'brand', 'funding', 'last4', 'us_bank_account', 'bank_name',
                            'metadata', 'propertyId', 'recurringId', 'period', 'grossAmount', 'feeAmount', 'method'])
                          AND NOT (f.key = 'id' AND node ->> 'object' = 'customer')), '{}')
                    WHEN 'array' THEN COALESCE((
                        SELECT jsonb_agg(scrub_stripe_payload(i.value) ORDER BY i.ordinality)
                        FROM jsonb_array_elements(node) WITH ORDINALITY AS i), '[]')
                    ELSE node
                END;
            END $$;
            CREATE FUNCTION scrub_stripe_text(payload text) RETURNS text LANGUAGE plpgsql AS $$
            BEGIN
                RETURN scrub_stripe_payload(payload::jsonb)::text;
            EXCEPTION WHEN data_exception THEN
                RETURN '{}';
            END $$;
            UPDATE "WebhookEventInbox" SET "Payload" = scrub_stripe_text("Payload"), "PayloadScrubbed" = true;
            DROP FUNCTION scrub_stripe_text(text);
            DROP FUNCTION scrub_stripe_payload(jsonb);
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "PayloadScrubbed",
                table: "WebhookEventInbox",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(ScrubSql);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookEventInbox_PayloadScrubbed",
                table: "WebhookEventInbox",
                column: "PayloadScrubbed",
                filter: "NOT \"PayloadScrubbed\"");
        }

        /// <summary>The scrubbed fields don't come back.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WebhookEventInbox_PayloadScrubbed",
                table: "WebhookEventInbox");

            migrationBuilder.DropColumn(
                name: "PayloadScrubbed",
                table: "WebhookEventInbox");
        }
    }
}
