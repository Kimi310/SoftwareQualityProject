using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Database.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assets",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "text", nullable: false),
                    component = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("assets_pkey", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    oidc_issuer = table.Column<string>(type: "text", nullable: false),
                    oidc_subject = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: true, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("users_pkey", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "findings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    asset_id = table.Column<int>(type: "integer", nullable: false),
                    severity = table.Column<string>(type: "text", nullable: false),
                    discovery_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'new'::text"),
                    source = table.Column<string>(type: "text", nullable: false),
                    reported_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    reporter_email = table.Column<string>(type: "text", nullable: true),
                    assigned_to_user_id = table.Column<int>(type: "integer", nullable: true),
                    due_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("findings_pkey", x => x.id);
                    table.ForeignKey(
                        name: "findings_asset_id_fkey",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "findings_assigned_to_user_id_fkey",
                        column: x => x.assigned_to_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "findings_reported_by_user_id_fkey",
                        column: x => x.reported_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "finding_attachments",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    finding_id = table.Column<int>(type: "integer", nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    content_type = table.Column<string>(type: "text", nullable: true),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    uploaded_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("finding_attachments_pkey", x => x.id);
                    table.ForeignKey(
                        name: "finding_attachments_finding_id_fkey",
                        column: x => x.finding_id,
                        principalTable: "findings",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "finding_attachments_uploaded_by_user_id_fkey",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "finding_audit_events",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    finding_id = table.Column<int>(type: "integer", nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    details = table.Column<string>(type: "text", nullable: true),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("finding_audit_events_pkey", x => x.id);
                    table.ForeignKey(
                        name: "finding_audit_events_actor_user_id_fkey",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "finding_audit_events_finding_id_fkey",
                        column: x => x.finding_id,
                        principalTable: "findings",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "finding_links",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    finding_id = table.Column<int>(type: "integer", nullable: false),
                    related_finding_id = table.Column<int>(type: "integer", nullable: false),
                    relationship = table.Column<string>(type: "text", nullable: false),
                    created_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("finding_links_pkey", x => x.id);
                    table.ForeignKey(
                        name: "finding_links_created_by_user_id_fkey",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "finding_links_finding_id_fkey",
                        column: x => x.finding_id,
                        principalTable: "findings",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "finding_links_related_finding_id_fkey",
                        column: x => x.related_finding_id,
                        principalTable: "findings",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_finding_attachments_finding_id",
                table: "finding_attachments",
                column: "finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_attachments_uploaded_by_user_id",
                table: "finding_attachments",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_audit_events_actor_user_id",
                table: "finding_audit_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_audit_events_finding_id",
                table: "finding_audit_events",
                column: "finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_links_created_by_user_id",
                table: "finding_links",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_links_finding_id",
                table: "finding_links",
                column: "finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_links_related_finding_id",
                table: "finding_links",
                column: "related_finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_findings_asset_id",
                table: "findings",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_findings_assigned_to_user_id",
                table: "findings",
                column: "assigned_to_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_findings_reported_by_user_id",
                table: "findings",
                column: "reported_by_user_id");

            migrationBuilder.CreateIndex(
                name: "users_oidc_issuer_oidc_subject_key",
                table: "users",
                columns: new[] { "oidc_issuer", "oidc_subject" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "finding_attachments");

            migrationBuilder.DropTable(
                name: "finding_audit_events");

            migrationBuilder.DropTable(
                name: "finding_links");

            migrationBuilder.DropTable(
                name: "findings");

            migrationBuilder.DropTable(
                name: "assets");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
