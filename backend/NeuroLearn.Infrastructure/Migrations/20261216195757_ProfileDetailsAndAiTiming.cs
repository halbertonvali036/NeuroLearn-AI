using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProfileDetailsAndAiTiming : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Biography",
                table: "Profiles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EducationLevel",
                table: "Profiles",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ElapsedMs",
                table: "AiRequests",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Biography",
                table: "Profiles");

            migrationBuilder.DropColumn(
                name: "EducationLevel",
                table: "Profiles");

            migrationBuilder.DropColumn(
                name: "ElapsedMs",
                table: "AiRequests");
        }
    }
}
