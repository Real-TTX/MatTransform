using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Profiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProfileDraft_Delivery_DeliveryId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_DeliveryId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_NameKey",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.AddColumn<long>(
                name: "BaseVersionId",
                schema: "public",
                table: "ProfileDraft",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ProfileId",
                schema: "public",
                table: "ProfileDraft",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ProfileId",
                schema: "public",
                table: "LogEntry",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ProfileId",
                schema: "public",
                table: "Delivery",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RunId",
                schema: "public",
                table: "Delivery",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Supplier",
                schema: "public",
                table: "Delivery",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "WrittenRunId",
                schema: "public",
                table: "Delivery",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeliveryRun",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DeliveryId = table.Column<long>(type: "bigint", nullable: false),
                    VersionId = table.Column<long>(type: "bigint", nullable: true),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    AppVersion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Read = table.Column<int>(type: "integer", nullable: false),
                    Good = table.Column<int>(type: "integer", nullable: false),
                    HeldBack = table.Column<int>(type: "integer", nullable: false),
                    Dropped = table.Column<int>(type: "integer", nullable: false),
                    Findings = table.Column<string>(type: "json", nullable: false),
                    Reasons = table.Column<string>(type: "json", nullable: false),
                    Sample = table.Column<string>(type: "json", nullable: false),
                    Input = table.Column<string>(type: "json", nullable: false),
                    Seen = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryRun", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeliveryRun_Delivery_DeliveryId",
                        column: x => x.DeliveryId,
                        principalSchema: "public",
                        principalTable: "Delivery",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OutputFile",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    RunId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    OutputKey = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    StoredAs = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Rows = table.Column<int>(type: "integer", nullable: false),
                    ChangedCharacters = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Guarded = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutputFile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OutputFile_DeliveryRun_RunId",
                        column: x => x.RunId,
                        principalSchema: "public",
                        principalTable: "DeliveryRun",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProfileVersion",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ProfileId = table.Column<long>(type: "bigint", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "json", nullable: false),
                    Format = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "json", nullable: false),
                    DraftId = table.Column<long>(type: "bigint", nullable: false),
                    DeliveryId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    AuthorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileVersion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProfileVersion_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ProfileVersion_Delivery_DeliveryId",
                        column: x => x.DeliveryId,
                        principalSchema: "public",
                        principalTable: "Delivery",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SupplierProfile",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Key = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TargetId = table.Column<long>(type: "bigint", nullable: false),
                    CurrentVersionId = table.Column<long>(type: "bigint", nullable: true),
                    KnownColumns = table.Column<string>(type: "json", nullable: false),
                    FileStem = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierProfile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierProfile_ProfileVersion_CurrentVersionId",
                        column: x => x.CurrentVersionId,
                        principalSchema: "public",
                        principalTable: "ProfileVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierProfile_Target_TargetId",
                        column: x => x.TargetId,
                        principalSchema: "public",
                        principalTable: "Target",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_BaseVersionId",
                schema: "public",
                table: "ProfileDraft",
                column: "BaseVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_DeliveryId",
                schema: "public",
                table: "ProfileDraft",
                column: "DeliveryId",
                unique: true,
                filter: "\"ProfileId\" is null");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_NameKey",
                schema: "public",
                table: "ProfileDraft",
                column: "NameKey",
                unique: true,
                filter: "\"ProfileId\" is null");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_ProfileId_AccountId",
                schema: "public",
                table: "ProfileDraft",
                columns: new[] { "ProfileId", "AccountId" },
                unique: true);

            migrationBuilder.Sql("""delete from "ProfileDraft" where "DeliveryId" is null"""); // nothing leads to it, and the rule below would stop the start

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProfileDraft_Owner",
                schema: "public",
                table: "ProfileDraft",
                sql: "\"ProfileId\" is not null or \"DeliveryId\" is not null");

            migrationBuilder.CreateIndex(
                name: "IX_LogEntry_ProfileId_Id",
                schema: "public",
                table: "LogEntry",
                columns: new[] { "ProfileId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_ProfileId_Id",
                schema: "public",
                table: "Delivery",
                columns: new[] { "ProfileId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_RunId",
                schema: "public",
                table: "Delivery",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_WrittenRunId",
                schema: "public",
                table: "Delivery",
                column: "WrittenRunId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryRun_DeliveryId",
                schema: "public",
                table: "DeliveryRun",
                column: "DeliveryId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryRun_VersionId",
                schema: "public",
                table: "DeliveryRun",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_OutputFile_RunId",
                schema: "public",
                table: "OutputFile",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersion_AccountId",
                schema: "public",
                table: "ProfileVersion",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersion_DeliveryId",
                schema: "public",
                table: "ProfileVersion",
                column: "DeliveryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersion_DraftId",
                schema: "public",
                table: "ProfileVersion",
                column: "DraftId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileVersion_ProfileId_Number",
                schema: "public",
                table: "ProfileVersion",
                columns: new[] { "ProfileId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierProfile_CurrentVersionId",
                schema: "public",
                table: "SupplierProfile",
                column: "CurrentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierProfile_Key",
                schema: "public",
                table: "SupplierProfile",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierProfile_NameKey",
                schema: "public",
                table: "SupplierProfile",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierProfile_TargetId",
                schema: "public",
                table: "SupplierProfile",
                column: "TargetId");

            migrationBuilder.AddForeignKey(
                name: "FK_Delivery_DeliveryRun_RunId",
                schema: "public",
                table: "Delivery",
                column: "RunId",
                principalSchema: "public",
                principalTable: "DeliveryRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Delivery_DeliveryRun_WrittenRunId",
                schema: "public",
                table: "Delivery",
                column: "WrittenRunId",
                principalSchema: "public",
                principalTable: "DeliveryRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Delivery_SupplierProfile_ProfileId",
                schema: "public",
                table: "Delivery",
                column: "ProfileId",
                principalSchema: "public",
                principalTable: "SupplierProfile",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_LogEntry_SupplierProfile_ProfileId",
                schema: "public",
                table: "LogEntry",
                column: "ProfileId",
                principalSchema: "public",
                principalTable: "SupplierProfile",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfileDraft_Delivery_DeliveryId",
                schema: "public",
                table: "ProfileDraft",
                column: "DeliveryId",
                principalSchema: "public",
                principalTable: "Delivery",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfileDraft_ProfileVersion_BaseVersionId",
                schema: "public",
                table: "ProfileDraft",
                column: "BaseVersionId",
                principalSchema: "public",
                principalTable: "ProfileVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfileDraft_SupplierProfile_ProfileId",
                schema: "public",
                table: "ProfileDraft",
                column: "ProfileId",
                principalSchema: "public",
                principalTable: "SupplierProfile",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_DeliveryRun_ProfileVersion_VersionId",
                schema: "public",
                table: "DeliveryRun",
                column: "VersionId",
                principalSchema: "public",
                principalTable: "ProfileVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfileVersion_SupplierProfile_ProfileId",
                schema: "public",
                table: "ProfileVersion",
                column: "ProfileId",
                principalSchema: "public",
                principalTable: "SupplierProfile",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Delivery_DeliveryRun_RunId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropForeignKey(
                name: "FK_Delivery_DeliveryRun_WrittenRunId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropForeignKey(
                name: "FK_Delivery_SupplierProfile_ProfileId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropForeignKey(
                name: "FK_LogEntry_SupplierProfile_ProfileId",
                schema: "public",
                table: "LogEntry");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfileDraft_Delivery_DeliveryId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfileDraft_ProfileVersion_BaseVersionId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfileDraft_SupplierProfile_ProfileId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierProfile_ProfileVersion_CurrentVersionId",
                schema: "public",
                table: "SupplierProfile");

            migrationBuilder.DropTable(
                name: "OutputFile",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DeliveryRun",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ProfileVersion",
                schema: "public");

            migrationBuilder.DropTable(
                name: "SupplierProfile",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_BaseVersionId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_DeliveryId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_NameKey",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_ProfileId_AccountId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProfileDraft_Owner",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropIndex(
                name: "IX_LogEntry_ProfileId_Id",
                schema: "public",
                table: "LogEntry");

            migrationBuilder.DropIndex(
                name: "IX_Delivery_ProfileId_Id",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropIndex(
                name: "IX_Delivery_RunId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropIndex(
                name: "IX_Delivery_WrittenRunId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropColumn(
                name: "BaseVersionId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                schema: "public",
                table: "LogEntry");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropColumn(
                name: "RunId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropColumn(
                name: "Supplier",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropColumn(
                name: "WrittenRunId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_DeliveryId",
                schema: "public",
                table: "ProfileDraft",
                column: "DeliveryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_NameKey",
                schema: "public",
                table: "ProfileDraft",
                column: "NameKey",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ProfileDraft_Delivery_DeliveryId",
                schema: "public",
                table: "ProfileDraft",
                column: "DeliveryId",
                principalSchema: "public",
                principalTable: "Delivery",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
