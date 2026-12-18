using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketHub.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLdapLogin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LdapId",
                table: "Users",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_LdapId",
                table: "Users",
                column: "LdapId",
                unique: true,
                filter: "[LdapId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_LdapId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LdapId",
                table: "Users");
        }
    }
}
