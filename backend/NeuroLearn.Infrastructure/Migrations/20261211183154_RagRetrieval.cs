using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RagRetrieval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<float[]>(
                name: "Embedding",
                table: "Chunks",
                type: "real[]",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmbeddingModel",
                table: "Chunks",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "SearchVector",
                table: "Chunks",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "to_tsvector('simple', \"Text\")",
                stored: true);

            migrationBuilder.CreateTable(
                name: "EmbeddingJobs",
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
                    table.PrimaryKey("PK_EmbeddingJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmbeddingJobs_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Chunks_SearchVector",
                table: "Chunks",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "GIN");

            migrationBuilder.CreateIndex(
                name: "IX_EmbeddingJobs_ClaimedUntil",
                table: "EmbeddingJobs",
                column: "ClaimedUntil");

            migrationBuilder.CreateIndex(
                name: "IX_EmbeddingJobs_DocumentId",
                table: "EmbeddingJobs",
                column: "DocumentId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmbeddingJobs");

            migrationBuilder.DropIndex(
                name: "IX_Chunks_SearchVector",
                table: "Chunks");

            migrationBuilder.DropColumn(
                name: "SearchVector",
                table: "Chunks");

            migrationBuilder.DropColumn(
                name: "Embedding",
                table: "Chunks");

            migrationBuilder.DropColumn(
                name: "EmbeddingModel",
                table: "Chunks");
        }
    }
}
