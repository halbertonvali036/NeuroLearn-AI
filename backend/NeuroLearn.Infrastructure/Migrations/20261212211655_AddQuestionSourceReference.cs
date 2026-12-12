using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddQuestionSourceReference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceChunkId",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceDocumentId",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceQuote",
                table: "Questions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceChunkId",
                table: "Answers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceDocumentId",
                table: "Answers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceQuote",
                table: "Answers",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SourceChunkId",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "SourceDocumentId",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "SourceQuote",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "SourceChunkId",
                table: "Answers");

            migrationBuilder.DropColumn(
                name: "SourceDocumentId",
                table: "Answers");

            migrationBuilder.DropColumn(
                name: "SourceQuote",
                table: "Answers");
        }
    }
}
