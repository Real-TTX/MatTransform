using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Results : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "WrittenAt",
                schema: "public",
                table: "OutputFile",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "Held",
                schema: "public",
                table: "DeliveryRun",
                type: "json",
                nullable: false,
                defaultValue: """{"Columns":[],"Rows":[]}""");

            migrationBuilder.AddColumn<string>(
                name: "Order",
                schema: "public",
                table: "DeliveryRun",
                type: "json",
                nullable: true);

            migrationBuilder.Sql("""update "OutputFile" set "WrittenAt" = run."EndedAt" from "DeliveryRun" run where run."Id" = "OutputFile"."RunId" """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WrittenAt",
                schema: "public",
                table: "OutputFile");

            migrationBuilder.DropColumn(
                name: "Held",
                schema: "public",
                table: "DeliveryRun");

            migrationBuilder.DropColumn(
                name: "Order",
                schema: "public",
                table: "DeliveryRun");
        }
    }
}
