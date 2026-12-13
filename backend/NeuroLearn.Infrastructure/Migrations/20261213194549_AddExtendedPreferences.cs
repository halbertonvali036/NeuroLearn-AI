using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuroLearn.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExtendedPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // defaultValue set explicitly to match the C# property initializers (true/25) for existing rows -
            // EF's scaffolder otherwise emits the CLR type-default (false/0) regardless of the initializer.
            migrationBuilder.AddColumn<bool>(
                name: "Announcements",
                table: "Preferences",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "ExamReminders",
                table: "Preferences",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "PlanNotifications",
                table: "Preferences",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "PreferredStudyMinutes",
                table: "Preferences",
                type: "integer",
                nullable: false,
                defaultValue: 25);

            migrationBuilder.AddColumn<bool>(
                name: "SidebarCompact",
                table: "Preferences",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "StudyReminders",
                table: "Preferences",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Announcements",
                table: "Preferences");

            migrationBuilder.DropColumn(
                name: "ExamReminders",
                table: "Preferences");

            migrationBuilder.DropColumn(
                name: "PlanNotifications",
                table: "Preferences");

            migrationBuilder.DropColumn(
                name: "PreferredStudyMinutes",
                table: "Preferences");

            migrationBuilder.DropColumn(
                name: "SidebarCompact",
                table: "Preferences");

            migrationBuilder.DropColumn(
                name: "StudyReminders",
                table: "Preferences");
        }
    }
}
