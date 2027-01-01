using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HOAManagementCompany.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPostPublishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PostId",
                table: "OutboxMessages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthorName",
                table: "CalendarEvents",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CreatedByUserId",
                table: "CalendarEvents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EmailResidents",
                table: "CalendarEvents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EmailedAt",
                table: "CalendarEvents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmailedCount",
                table: "CalendarEvents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "CalendarEvents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovedAt",
                table: "CalendarEvents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemovedByUserId",
                table: "CalendarEvents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAt",
                table: "CalendarEvents",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<string>(
                name: "UpdatedByUserId",
                table: "CalendarEvents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "CalendarEvents",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "Announcements",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<string>(
                name: "CreatedByUserId",
                table: "Announcements",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EmailResidents",
                table: "Announcements",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EmailedAt",
                table: "Announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmailedCount",
                table: "Announcements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovedAt",
                table: "Announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemovedByUserId",
                table: "Announcements",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAt",
                table: "Announcements",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<string>(
                name: "UpdatedByUserId",
                table: "Announcements",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Announcements",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Events had no publishing time: residents saw each one from the moment it was added.
            migrationBuilder.Sql("""
                UPDATE "CalendarEvents" SET "PublishedAt" = "CreatedAt", "UpdatedAt" = "CreatedAt";
                UPDATE "Announcements" SET "UpdatedAt" = "PublishedAt";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_PostId",
                table: "OutboxMessages",
                column: "PostId",
                filter: "\"PostId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_PublishedAt",
                table: "CalendarEvents",
                column: "PublishedAt",
                filter: "\"EmailResidents\" AND \"EmailedAt\" IS NULL AND \"RemovedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_PublishedAt",
                table: "Announcements",
                column: "PublishedAt",
                filter: "\"EmailResidents\" AND \"EmailedAt\" IS NULL AND \"RemovedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutboxMessages_PostId",
                table: "OutboxMessages");

            migrationBuilder.DropIndex(
                name: "IX_CalendarEvents_PublishedAt",
                table: "CalendarEvents");

            migrationBuilder.DropIndex(
                name: "IX_Announcements_PublishedAt",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "PostId",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "AuthorName",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "EmailResidents",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "EmailedAt",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "EmailedCount",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "RemovedByUserId",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "UpdatedByUserId",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "EmailResidents",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "EmailedAt",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "EmailedCount",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "RemovedByUserId",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "UpdatedByUserId",
                table: "Announcements");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Announcements");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "Announcements",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);
        }
    }
}
