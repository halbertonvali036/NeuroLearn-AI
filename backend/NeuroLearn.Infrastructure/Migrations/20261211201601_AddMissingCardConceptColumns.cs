using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingCardConceptColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<System.Guid>(
                name: "ConceptId",
                table: "Cards",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceReference",
                table: "Cards",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cards_ConceptId",
                table: "Cards",
                column: "ConceptId");

            migrationBuilder.AddForeignKey(
                name: "FK_Cards_Concepts_ConceptId",
                table: "Cards",
                column: "ConceptId",
                principalTable: "Concepts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Cards_Concepts_ConceptId",
                table: "Cards");

            migrationBuilder.DropIndex(
                name: "IX_Cards_ConceptId",
                table: "Cards");

            migrationBuilder.DropColumn(
                name: "ConceptId",
                table: "Cards");

            migrationBuilder.DropColumn(
                name: "SourceReference",
                table: "Cards");
        }
    }
}
