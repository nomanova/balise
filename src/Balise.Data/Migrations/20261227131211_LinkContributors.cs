using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Balise.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinkContributors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PrimaryContributorId",
                table: "Contributors",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contributors_PrimaryContributorId",
                table: "Contributors",
                column: "PrimaryContributorId");

            migrationBuilder.AddForeignKey(
                name: "FK_Contributors_Contributors_PrimaryContributorId",
                table: "Contributors",
                column: "PrimaryContributorId",
                principalTable: "Contributors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Contributors_Contributors_PrimaryContributorId",
                table: "Contributors");

            migrationBuilder.DropIndex(
                name: "IX_Contributors_PrimaryContributorId",
                table: "Contributors");

            migrationBuilder.DropColumn(
                name: "PrimaryContributorId",
                table: "Contributors");
        }
    }
}
