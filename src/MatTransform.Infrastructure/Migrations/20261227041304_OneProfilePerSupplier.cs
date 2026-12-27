using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatTransform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OneProfilePerSupplier : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CountedAt",
                schema: "public",
                table: "ProfileDraft",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameKey",
                schema: "public",
                table: "ProfileDraft",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Wrong",
                schema: "public",
                table: "ProfileDraft",
                type: "integer",
                nullable: true);

            // two profiles for one supplier were possible until now: the later ones get a number, "Falkner (2)"
            migrationBuilder.Sql("""
                do $$
                declare
                    one record;
                    number int;
                    other text;
                begin
                    update public."ProfileDraft" set "NameKey" = left(lower(normalize("Name") collate "und-x-icu"), 100);
                    for one in
                        select "Id", "Name" from public."ProfileDraft" d
                        where exists (select 1 from public."ProfileDraft" o where o."NameKey" = d."NameKey" and o."Id" < d."Id") order by "Id"
                    loop
                        number := 1;
                        loop
                            number := number + 1;
                            other := left(one."Name", 90) || ' (' || number || ')';
                            exit when not exists (select 1 from public."ProfileDraft" where "NameKey" = lower(normalize(other) collate "und-x-icu"));
                        end loop;
                        update public."ProfileDraft" set "Name" = other, "NameKey" = lower(normalize(other) collate "und-x-icu"), "Revision" = "Revision" + 1 where "Id" = one."Id";
                    end loop;
                end $$;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileDraft_NameKey",
                schema: "public",
                table: "ProfileDraft",
                column: "NameKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProfileDraft_NameKey",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropColumn(
                name: "CountedAt",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropColumn(
                name: "NameKey",
                schema: "public",
                table: "ProfileDraft");

            migrationBuilder.DropColumn(
                name: "Wrong",
                schema: "public",
                table: "ProfileDraft");
        }
    }
}
