using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAutopayNoticeAmount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "LimitedOn",
                table: "RecurringPayments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LimitedTo",
                table: "RecurringPayments",
                type: "numeric(10,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NoticeGross",
                table: "RecurringPayments",
                type: "numeric(10,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NoticePeriod",
                table: "RecurringPayments",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LimitedOn",
                table: "RecurringPayments");

            migrationBuilder.DropColumn(
                name: "LimitedTo",
                table: "RecurringPayments");

            migrationBuilder.DropColumn(
                name: "NoticeGross",
                table: "RecurringPayments");

            migrationBuilder.DropColumn(
                name: "NoticePeriod",
                table: "RecurringPayments");
        }
    }
}
