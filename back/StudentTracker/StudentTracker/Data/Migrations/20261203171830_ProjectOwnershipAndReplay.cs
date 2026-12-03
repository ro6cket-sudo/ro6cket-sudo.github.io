using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProjectOwnershipAndReplay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Submissions_TicketId_State",
                table: "Submissions");

            migrationBuilder.AddColumn<string>(
                name: "TitleSearch",
                table: "Tickets",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""UPDATE "Tickets" SET "TitleSearch" = upper("Title");""");

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "CommandReceipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequiresMembership",
                table: "CommandReceipts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TicketId",
                table: "Submissions",
                column: "TicketId",
                unique: true,
                filter: "\"State\" IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_CommandReceipts_ProjectId",
                table: "CommandReceipts",
                column: "ProjectId");

            ConfigureDeletionChecks(migrationBuilder, "DEFERRABLE INITIALLY DEFERRED");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            ConfigureDeletionChecks(migrationBuilder, "NOT DEFERRABLE");

            migrationBuilder.DropIndex(
                name: "IX_Submissions_TicketId",
                table: "Submissions");

            migrationBuilder.DropIndex(
                name: "IX_CommandReceipts_ProjectId",
                table: "CommandReceipts");

            migrationBuilder.DropColumn(
                name: "TitleSearch",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "CommandReceipts");

            migrationBuilder.DropColumn(
                name: "RequiresMembership",
                table: "CommandReceipts");

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TicketId_State",
                table: "Submissions",
                columns: new[] { "TicketId", "State" },
                unique: true,
                filter: "\"State\" IN (0, 1)");
        }

        private static void ConfigureDeletionChecks(MigrationBuilder migrationBuilder, string mode)
        {
            // These links point across branches of the same project's ownership tree.
            // The complete cascade must finish before checking those references.
            migrationBuilder.Sql($"""
                ALTER TABLE "Tickets" ALTER CONSTRAINT "FK_Tickets_Memberships_ProjectId_AssigneeMembershipId" {mode};
                ALTER TABLE "Tickets" ALTER CONSTRAINT "FK_Tickets_Tickets_ProjectId_CanonicalOriginalId" {mode};
                ALTER TABLE "Submissions" ALTER CONSTRAINT "FK_Submissions_Tickets_ProjectId_SelectedDuplicateId" {mode};
                ALTER TABLE "History" ALTER CONSTRAINT "FK_History_Tickets_TicketId" {mode};
                ALTER TABLE "History" ALTER CONSTRAINT "FK_History_Submissions_RelatedAttemptId" {mode};
                """);
        }
    }
}
