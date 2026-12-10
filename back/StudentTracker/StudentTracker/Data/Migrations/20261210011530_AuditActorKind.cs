using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentTracker.Data.Migrations
{
    public partial class AuditActorKind : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_History_ActorKind",
                table: "History",
                sql: "(\"ActorKind\" = 'User' AND \"ActorId\" IS NOT NULL) OR (\"ActorKind\" = 'System' AND \"ActorId\" IS NULL)");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_History_ActorKind",
                table: "History");
        }
    }
}
