using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "public");

            migrationBuilder.CreateTable(
                name: "Account",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    EmailKey = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    Language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Theme = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    Disabled = table.Column<bool>(type: "boolean", nullable: false),
                    TwoFactorSecret = table.Column<string>(type: "text", nullable: true),
                    TwoFactorAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Account", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Invitation",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    EmailKey = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitation", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Job",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Lane = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Subject = table.Column<long>(type: "bigint", nullable: true),
                    Payload = table.Column<string>(type: "text", nullable: true),
                    State = table.Column<int>(type: "integer", nullable: false),
                    RunAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    Lost = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Job", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Setting",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Installation = table.Column<Guid>(type: "uuid", nullable: true),
                    PublicUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Mail = table.Column<string>(type: "json", nullable: true),
                    KeepDeliveries = table.Column<int>(type: "integer", nullable: false),
                    Seeded = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Setting", x => x.Id);
                    table.CheckConstraint("CK_Setting_Only", "\"Id\" = 1");
                });

            migrationBuilder.CreateTable(
                name: "Target",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Key = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "text", nullable: false),
                    TechnicalName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Fields = table.Column<string>(type: "json", nullable: false),
                    Words = table.Column<string>(type: "json", nullable: false),
                    Format = table.Column<int>(type: "integer", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Target", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AccountLink",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    ByAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountLink", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountLink_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AccountSession",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PasswordAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Persistent = table.Column<bool>(type: "boolean", nullable: false),
                    NeedsCode = table.Column<bool>(type: "boolean", nullable: false),
                    IpAddress = table.Column<string>(type: "text", nullable: true),
                    UserAgent = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountSession", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountSession_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AccountTries",
                schema: "public",
                columns: table => new
                {
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    FailedSignIns = table.Column<int>(type: "integer", nullable: false),
                    LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FailedCodes = table.Column<int>(type: "integer", nullable: false),
                    CodesLockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TwoFactorStep = table.Column<long>(type: "bigint", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountTries", x => x.AccountId);
                    table.ForeignKey(
                        name: "FK_AccountTries_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecoveryCode",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    CodeHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecoveryCode", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecoveryCode_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SavedRule",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Key = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Stage = table.Column<int>(type: "integer", nullable: false),
                    TargetId = table.Column<long>(type: "bigint", nullable: true),
                    Content = table.Column<string>(type: "json", nullable: false),
                    Format = table.Column<int>(type: "integer", nullable: false),
                    TestValues = table.Column<string>(type: "text", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedRule", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SavedRule_Target_TargetId",
                        column: x => x.TargetId,
                        principalSchema: "public",
                        principalTable: "Target",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TargetOutput",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    TargetId = table.Column<long>(type: "bigint", nullable: false),
                    Key = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Place = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "json", nullable: false),
                    Format = table.Column<int>(type: "integer", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TargetOutput", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TargetOutput_Target_TargetId",
                        column: x => x.TargetId,
                        principalSchema: "public",
                        principalTable: "Target",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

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
                    ReadColumns = table.Column<string>(type: "json", nullable: true),
                    Answers = table.Column<string>(type: "json", nullable: false),
                    Supplier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ProfileId = table.Column<long>(type: "bigint", nullable: true),
                    IsByHand = table.Column<bool>(type: "boolean", nullable: false),
                    Import = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<long>(type: "bigint", nullable: true),
                    WrittenRunId = table.Column<long>(type: "bigint", nullable: true),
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
                    Rules = table.Column<string>(type: "json", nullable: false),
                    Reasons = table.Column<string>(type: "json", nullable: false),
                    Sample = table.Column<string>(type: "json", nullable: false),
                    Held = table.Column<string>(type: "json", nullable: false),
                    Order = table.Column<string>(type: "json", nullable: true),
                    ByItself = table.Column<bool>(type: "boolean", nullable: false),
                    Input = table.Column<string>(type: "json", nullable: false),
                    Seen = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Basis = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Articles = table.Column<string>(type: "json", nullable: false),
                    Prices = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Levels = table.Column<string>(type: "json", nullable: false),
                    Supplier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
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
                    WrittenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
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
                name: "LogEntry",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Values = table.Column<string>(type: "json", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    DeliveryId = table.Column<long>(type: "bigint", nullable: true),
                    ProfileId = table.Column<long>(type: "bigint", nullable: true),
                    ActorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LogEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LogEntry_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_LogEntry_Delivery_DeliveryId",
                        column: x => x.DeliveryId,
                        principalSchema: "public",
                        principalTable: "Delivery",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PastList",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ProfileId = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Prices = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PastList", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProfileDraft",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DeliveryId = table.Column<long>(type: "bigint", nullable: true),
                    ProfileId = table.Column<long>(type: "bigint", nullable: true),
                    BaseVersionId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Content = table.Column<string>(type: "json", nullable: false),
                    Format = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Wrong = table.Column<int>(type: "integer", nullable: true),
                    CountedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileDraft", x => x.Id);
                    table.CheckConstraint("CK_ProfileDraft_Owner", "\"ProfileId\" is not null or \"DeliveryId\" is not null");
                    table.ForeignKey(
                        name: "FK_ProfileDraft_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ProfileDraft_Delivery_DeliveryId",
                        column: x => x.DeliveryId,
                        principalSchema: "public",
                        principalTable: "Delivery",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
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
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TargetId = table.Column<long>(type: "bigint", nullable: false),
                    CurrentVersionId = table.Column<long>(type: "bigint", nullable: true),
                    KnownColumns = table.Column<string>(type: "json", nullable: false),
                    FileStem = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AskNext = table.Column<int>(type: "integer", nullable: true),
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

            migrationBuilder.InsertData(
                schema: "public",
                table: "Setting",
                columns: new[] { "Id", "Installation", "KeepDeliveries", "Mail", "PublicUrl", "Seeded" },
                values: new object[] { 1, null, 50, null, null, false });

            migrationBuilder.CreateIndex(
                name: "IX_Account_EmailKey",
                schema: "public",
                table: "Account",
                column: "EmailKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountLink_AccountId",
                schema: "public",
                table: "AccountLink",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountLink_TokenHash",
                schema: "public",
                table: "AccountLink",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountSession_AccountId",
                schema: "public",
                table: "AccountSession",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountSession_TokenHash",
                schema: "public",
                table: "AccountSession",
                column: "TokenHash",
                unique: true);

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
                name: "IX_Delivery_Import",
                schema: "public",
                table: "Delivery",
                column: "Import");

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
                name: "IX_Delivery_Sha256",
                schema: "public",
                table: "Delivery",
                column: "Sha256");

            migrationBuilder.CreateIndex(
                name: "IX_Delivery_State",
                schema: "public",
                table: "Delivery",
                column: "State");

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
                name: "IX_Invitation_EmailKey",
                schema: "public",
                table: "Invitation",
                column: "EmailKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitation_TokenHash",
                schema: "public",
                table: "Invitation",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Job_Kind_Subject",
                schema: "public",
                table: "Job",
                columns: new[] { "Kind", "Subject" },
                unique: true,
                filter: "\"State\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Job_Lane_State_RunAt",
                schema: "public",
                table: "Job",
                columns: new[] { "Lane", "State", "RunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LogEntry_AccountId",
                schema: "public",
                table: "LogEntry",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_LogEntry_CreateDate",
                schema: "public",
                table: "LogEntry",
                column: "CreateDate");

            migrationBuilder.CreateIndex(
                name: "IX_LogEntry_DeliveryId_Id",
                schema: "public",
                table: "LogEntry",
                columns: new[] { "DeliveryId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_LogEntry_ProfileId_Id",
                schema: "public",
                table: "LogEntry",
                columns: new[] { "ProfileId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_OutputFile_RunId",
                schema: "public",
                table: "OutputFile",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_PastList_ProfileId_Sha256",
                schema: "public",
                table: "PastList",
                columns: new[] { "ProfileId", "Sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_AccountId",
                schema: "public",
                table: "ProfileDraft",
                column: "AccountId");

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
                name: "IX_RecoveryCode_AccountId",
                schema: "public",
                table: "RecoveryCode",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedRule_Key",
                schema: "public",
                table: "SavedRule",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SavedRule_NameKey",
                schema: "public",
                table: "SavedRule",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SavedRule_TargetId",
                schema: "public",
                table: "SavedRule",
                column: "TargetId");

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

            migrationBuilder.CreateIndex(
                name: "IX_Target_Key",
                schema: "public",
                table: "Target",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Target_NameKey",
                schema: "public",
                table: "Target",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TargetOutput_Key",
                schema: "public",
                table: "TargetOutput",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TargetOutput_TargetId_NameKey",
                schema: "public",
                table: "TargetOutput",
                columns: new[] { "TargetId", "NameKey" },
                unique: true);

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
                name: "FK_DeliveryRun_ProfileVersion_VersionId",
                schema: "public",
                table: "DeliveryRun",
                column: "VersionId",
                principalSchema: "public",
                principalTable: "ProfileVersion",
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
                name: "FK_PastList_SupplierProfile_ProfileId",
                schema: "public",
                table: "PastList",
                column: "ProfileId",
                principalSchema: "public",
                principalTable: "SupplierProfile",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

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
                name: "FK_Delivery_Account_AccountId",
                schema: "public",
                table: "Delivery");

            migrationBuilder.DropForeignKey(
                name: "FK_ProfileVersion_Account_AccountId",
                schema: "public",
                table: "ProfileVersion");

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
                name: "FK_ProfileVersion_SupplierProfile_ProfileId",
                schema: "public",
                table: "ProfileVersion");

            migrationBuilder.DropTable(
                name: "AccountLink",
                schema: "public");

            migrationBuilder.DropTable(
                name: "AccountSession",
                schema: "public");

            migrationBuilder.DropTable(
                name: "AccountTries",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Invitation",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Job",
                schema: "public");

            migrationBuilder.DropTable(
                name: "LogEntry",
                schema: "public");

            migrationBuilder.DropTable(
                name: "OutputFile",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PastList",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ProfileDraft",
                schema: "public");

            migrationBuilder.DropTable(
                name: "RecoveryCode",
                schema: "public");

            migrationBuilder.DropTable(
                name: "SavedRule",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Setting",
                schema: "public");

            migrationBuilder.DropTable(
                name: "TargetOutput",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Account",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DeliveryRun",
                schema: "public");

            migrationBuilder.DropTable(
                name: "SupplierProfile",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ProfileVersion",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Target",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Delivery",
                schema: "public");
        }
    }
}
