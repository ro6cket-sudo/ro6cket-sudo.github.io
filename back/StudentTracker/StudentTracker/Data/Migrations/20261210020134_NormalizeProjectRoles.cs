using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeProjectRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InvitationRoles",
                columns: table => new
                {
                    InvitationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvitationRoles", x => new { x.InvitationId, x.Role });
                    table.CheckConstraint("CK_InvitationRole_FunctionalRole", "\"Role\" IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_InvitationRoles_Invitations_InvitationId",
                        column: x => x.InvitationId,
                        principalTable: "Invitations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MembershipRoles",
                columns: table => new
                {
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipRoles", x => new { x.MembershipId, x.Role });
                    table.CheckConstraint("CK_MembershipRole_FunctionalRole", "\"Role\" IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_MembershipRoles_Memberships_MembershipId",
                        column: x => x.MembershipId,
                        principalTable: "Memberships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO "MembershipRoles" ("MembershipId", "Role")
                SELECT DISTINCT m."Id", r."Role"
                FROM "Memberships" m CROSS JOIN LATERAL unnest(m."Roles") AS r("Role");

                INSERT INTO "InvitationRoles" ("InvitationId", "Role")
                SELECT DISTINCT i."Id", r."Role"
                FROM "Invitations" i CROSS JOIN LATERAL unnest(i."Roles") AS r("Role");
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Membership_FunctionalRoles",
                table: "Memberships");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Invitation_Roles",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "Roles",
                table: "Memberships");

            migrationBuilder.DropColumn(
                name: "Roles",
                table: "Invitations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int[]>(
                name: "Roles",
                table: "Memberships",
                type: "integer[]",
                nullable: false,
                defaultValue: new int[0]);

            migrationBuilder.AddColumn<int[]>(
                name: "Roles",
                table: "Invitations",
                type: "integer[]",
                nullable: false,
                defaultValue: new int[0]);

            migrationBuilder.Sql("""
                UPDATE "Memberships" m SET "Roles" = ARRAY(
                    SELECT r."Role" FROM "MembershipRoles" r
                    WHERE r."MembershipId" = m."Id" ORDER BY r."Role");

                UPDATE "Invitations" i SET "Roles" = ARRAY(
                    SELECT r."Role" FROM "InvitationRoles" r
                    WHERE r."InvitationId" = i."Id" ORDER BY r."Role");
                """);

            migrationBuilder.DropTable(
                name: "InvitationRoles");

            migrationBuilder.DropTable(
                name: "MembershipRoles");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Membership_FunctionalRoles",
                table: "Memberships",
                sql: "cardinality(\"Roles\") BETWEEN 1 AND 2 AND \"Roles\" <@ ARRAY[1, 2]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Invitation_Roles",
                table: "Invitations",
                sql: "cardinality(\"Roles\") BETWEEN 1 AND 2 AND \"Roles\" <@ ARRAY[1, 2]");
        }
    }
}
