using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DocumentIntelligence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DocumentConcept_Concepts_ConceptId",
                table: "DocumentConcept");

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentConcept_Documents_DocumentId",
                table: "DocumentConcept");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DocumentConcept",
                table: "DocumentConcept");

            migrationBuilder.RenameTable(
                name: "DocumentConcept",
                newName: "DocumentConcepts");

            migrationBuilder.RenameIndex(
                name: "IX_DocumentConcept_ConceptId",
                table: "DocumentConcepts",
                newName: "IX_DocumentConcepts_ConceptId");

            migrationBuilder.AddColumn<string>(
                name: "IntelligenceErrorCode",
                table: "Documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IntelligenceStatus",
                table: "Documents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "KeywordsJson",
                table: "Documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestedConceptsJson",
                table: "Documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestedPrerequisitesJson",
                table: "Documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Summary",
                table: "Documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_DocumentConcepts",
                table: "DocumentConcepts",
                columns: new[] { "DocumentId", "ConceptId" });

            migrationBuilder.CreateTable(
                name: "IntelligenceJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ClaimedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClaimId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntelligenceJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IntelligenceJobs_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IntelligenceJobs_ClaimedUntil",
                table: "IntelligenceJobs",
                column: "ClaimedUntil");

            migrationBuilder.CreateIndex(
                name: "IX_IntelligenceJobs_DocumentId",
                table: "IntelligenceJobs",
                column: "DocumentId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentConcepts_Concepts_ConceptId",
                table: "DocumentConcepts",
                column: "ConceptId",
                principalTable: "Concepts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentConcepts_Documents_DocumentId",
                table: "DocumentConcepts",
                column: "DocumentId",
                principalTable: "Documents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DocumentConcepts_Concepts_ConceptId",
                table: "DocumentConcepts");

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentConcepts_Documents_DocumentId",
                table: "DocumentConcepts");

            migrationBuilder.DropTable(
                name: "IntelligenceJobs");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DocumentConcepts",
                table: "DocumentConcepts");

            migrationBuilder.DropColumn(
                name: "IntelligenceErrorCode",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "IntelligenceStatus",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "KeywordsJson",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "SuggestedConceptsJson",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "SuggestedPrerequisitesJson",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "Summary",
                table: "Documents");

            migrationBuilder.RenameTable(
                name: "DocumentConcepts",
                newName: "DocumentConcept");

            migrationBuilder.RenameIndex(
                name: "IX_DocumentConcepts_ConceptId",
                table: "DocumentConcept",
                newName: "IX_DocumentConcept_ConceptId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_DocumentConcept",
                table: "DocumentConcept",
                columns: new[] { "DocumentId", "ConceptId" });

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentConcept_Concepts_ConceptId",
                table: "DocumentConcept",
                column: "ConceptId",
                principalTable: "Concepts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentConcept_Documents_DocumentId",
                table: "DocumentConcept",
                column: "DocumentId",
                principalTable: "Documents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
