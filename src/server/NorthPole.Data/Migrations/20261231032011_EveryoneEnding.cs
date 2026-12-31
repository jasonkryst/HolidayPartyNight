using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NorthPole.Data.Migrations
{
    /// <inheritdoc />
    public partial class EveryoneEnding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Ending",
                table: "games",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "podium");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Ending",
                table: "games");
        }
    }
}
