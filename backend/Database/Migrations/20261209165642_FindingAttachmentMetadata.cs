using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Database.Migrations
{
    /// <inheritdoc />
    public partial class FindingAttachmentMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Covered by the new (finding_id, created_at) index.
            migrationBuilder.DropIndex(
                name: "IX_finding_attachments_finding_id",
                table: "finding_attachments");

            migrationBuilder.AddColumn<string>(
                name: "sha256",
                table: "finding_attachments",
                type: "character(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "size_bytes",
                table: "finding_attachments",
                type: "bigint",
                nullable: true);

            // Rows stored before this migration get their metadata from their own bytes, so the
            // NOT NULL and CHECK constraints below hold for old and new rows alike.
            migrationBuilder.Sql("""
                UPDATE finding_attachments
                SET size_bytes = octet_length(content),
                    sha256 = encode(sha256(content), 'hex'),
                    content_type = COALESCE(content_type, 'application/octet-stream'),
                    created_at = COALESCE(created_at, CURRENT_TIMESTAMP);
                DELETE FROM finding_attachments WHERE size_bytes = 0;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "sha256",
                table: "finding_attachments",
                type: "character(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character(64)",
                oldFixedLength: true,
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "size_bytes",
                table: "finding_attachments",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "created_at",
                table: "finding_attachments",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP",
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone",
                oldNullable: true,
                oldDefaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AlterColumn<string>(
                name: "content_type",
                table: "finding_attachments",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_finding_attachments_finding_created",
                table: "finding_attachments",
                columns: new[] { "finding_id", "created_at" });

            migrationBuilder.AddCheckConstraint(
                name: "finding_attachments_sha256_check",
                table: "finding_attachments",
                sql: "sha256 ~ '^[0-9a-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "finding_attachments_size_check",
                table: "finding_attachments",
                sql: "size_bytes > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_finding_attachments_finding_created",
                table: "finding_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "finding_attachments_sha256_check",
                table: "finding_attachments");

            migrationBuilder.DropCheckConstraint(
                name: "finding_attachments_size_check",
                table: "finding_attachments");

            migrationBuilder.DropColumn(
                name: "sha256",
                table: "finding_attachments");

            migrationBuilder.DropColumn(
                name: "size_bytes",
                table: "finding_attachments");

            migrationBuilder.AlterColumn<DateTime>(
                name: "created_at",
                table: "finding_attachments",
                type: "timestamp with time zone",
                nullable: true,
                defaultValueSql: "CURRENT_TIMESTAMP",
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone",
                oldDefaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AlterColumn<string>(
                name: "content_type",
                table: "finding_attachments",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.CreateIndex(
                name: "IX_finding_attachments_finding_id",
                table: "finding_attachments",
                column: "finding_id");
        }
    }
}
