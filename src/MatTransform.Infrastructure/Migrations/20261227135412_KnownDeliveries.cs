using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class KnownDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                schema: "public",
                table: "SupplierProfile",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Articles",
                schema: "public",
                table: "DeliveryRun",
                type: "json",
                nullable: false,
                defaultValue: "{\"key\":[],\"telling\":[],\"fields\":[],\"rows\":[],\"isWhole\":true}");

            migrationBuilder.AddColumn<string>(
                name: "Basis",
                schema: "public",
                table: "DeliveryRun",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ByItself",
                schema: "public",
                table: "DeliveryRun",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Levels",
                schema: "public",
                table: "DeliveryRun",
                type: "json",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "Supplier",
                schema: "public",
                table: "DeliveryRun",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Answers",
                schema: "public",
                table: "Delivery",
                type: "json",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "ReadColumns",
                schema: "public",
                table: "Delivery",
                type: "json",
                nullable: true);

            // Until now nothing went out without a person, and nobody was asked whether it may. So every profile that is there asks, until somebody says otherwise.
            foreach (var table in new[] { "ProfileVersion", "ProfileDraft" })
            {
                migrationBuilder.Sql($"""update "{table}" set "Content" = replace("Content"::text, '"alwaysAsk":false', '"alwaysAsk":true')::json""");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                schema: "public",
                table: "SupplierProfile");

            migrationBuilder.DropColumn(
                name: "Articles",
                schema: "public",
                table: "DeliveryRun");

            migrationBuilder.DropColumn(
                name: "Basis",
                schema: "public",
                table: "DeliveryRun");

            migrationBuilder.DropColumn(
                name: "ByItself",
                schema: "public",
                table: "DeliveryRun");

            migrationBuilder.DropColumn(
                name: "Levels",
                schema: "public",
                table: "DeliveryRun");

            migrationBuilder.DropColumn(
                name: "Supplier",
                schema: "public",
                table: "DeliveryRun");

            migrationBuilder.DropColumn(
                name: "Answers",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropColumn(
                name: "ReadColumns",
                schema: "public",
                table: "Delivery");
        }
    }
}
