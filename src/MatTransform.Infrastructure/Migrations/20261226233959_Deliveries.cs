using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Deliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DeliveryId",
                schema: "public",
                table: "LogEntry",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Delivery",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "json", nullable: true),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Rows = table.Column<int>(type: "integer", nullable: true),
                    ColumnCount = table.Column<int>(type: "integer", nullable: true),
                    Found = table.Column<string>(type: "json", nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    PersonName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Delivery", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Delivery_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LogEntry_DeliveryId_Id",
                schema: "public",
                table: "LogEntry",
                columns: new[] { "DeliveryId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_AccountId",
                schema: "public",
                table: "Delivery",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_CreateDate",
                schema: "public",
                table: "Delivery",
                column: "CreateDate");

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_Sha256",
                schema: "public",
                table: "Delivery",
                column: "Sha256");

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_State",
                schema: "public",
                table: "Delivery",
                column: "State");

            migrationBuilder.AddForeignKey(
                name: "FK_LogEntry_Delivery_DeliveryId",
                schema: "public",
                table: "LogEntry",
                column: "DeliveryId",
                principalSchema: "public",
                principalTable: "Delivery",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LogEntry_Delivery_DeliveryId",
                schema: "public",
                table: "LogEntry");

            migrationBuilder.DropTable(
                name: "Delivery",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_LogEntry_DeliveryId_Id",
                schema: "public",
                table: "LogEntry");

            migrationBuilder.DropColumn(
                name: "DeliveryId",
                schema: "public",
                table: "LogEntry");
        }
    }
}
