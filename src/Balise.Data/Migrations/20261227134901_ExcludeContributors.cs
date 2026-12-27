using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Balise.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExcludeContributors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsExcluded",
                table: "Contributors",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsExcluded",
                table: "Contributors");
        }
    }
}
