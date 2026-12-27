using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RowRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "TargetId",
                schema: "public",
                table: "SavedRule",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Rules",
                schema: "public",
                table: "DeliveryRun",
                type: "json",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateIndex(
                name: "IX_SavedRule_TargetId",
                schema: "public",
                table: "SavedRule",
                column: "TargetId");

            migrationBuilder.AddForeignKey(
                name: "FK_SavedRule_Target_TargetId",
                schema: "public",
                table: "SavedRule",
                column: "TargetId",
                principalSchema: "public",
                principalTable: "Target",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SavedRule_Target_TargetId",
                schema: "public",
                table: "SavedRule");

            migrationBuilder.DropIndex(
                name: "IX_SavedRule_TargetId",
                schema: "public",
                table: "SavedRule");

            migrationBuilder.DropColumn(
                name: "TargetId",
                schema: "public",
                table: "SavedRule");

            migrationBuilder.DropColumn(
                name: "Rules",
                schema: "public",
                table: "DeliveryRun");
        }
    }
}
