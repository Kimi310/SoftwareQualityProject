using System;
using System.Collections.Generic;
using Database.Entities;
using Microsoft.EntityFrameworkCore;
using DotNetEnv;
using Npgsql;
using Service.Rules;


namespace Database;

public partial class AppDbContext : DbContext
{
    public AppDbContext()
    {
    }

    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Asset> Assets { get; set; }

    public virtual DbSet<Finding> Findings { get; set; }

    public virtual DbSet<FindingAttachment> FindingAttachments { get; set; }

    public virtual DbSet<FindingAuditEvent> FindingAuditEvents { get; set; }

    public virtual DbSet<FindingLink> FindingLinks { get; set; }

    public virtual DbSet<User> Users { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (optionsBuilder.IsConfigured) return;
    
        Env.TraversePath().NoClobber().Load();
    
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "localhost",
            Port = int.Parse(Env.GetString("POSTGRES_PORT", "5432")),
            Database = Env.GetString("POSTGRES_DB", "vulnerability_management"),
            Username = Env.GetString("POSTGRES_USER", "vms"),
            Password = Env.GetString("POSTGRES_PASSWORD")
        };
    
        optionsBuilder.UseNpgsql(cs.ConnectionString);
    }
    
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Asset>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("assets_pkey");

            entity.ToTable("assets");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Component).HasColumnName("component");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Name).HasColumnName("name");
        });

        modelBuilder.Entity<Finding>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("findings_pkey");

            entity.ToTable("findings", table => table.HasCheckConstraint("findings_status_check",
                $"status IN ({string.Join(", ", FindingStatuses.All.Select(status => $"'{status}'"))})"));

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Version).IsRowVersion();
            entity.Property(e => e.AssetId).HasColumnName("asset_id");
            entity.Property(e => e.AssignedToUserId).HasColumnName("assigned_to_user_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.DiscoveryDate).HasColumnName("discovery_date");
            entity.Property(e => e.DueAt).HasColumnName("due_at");
            entity.Property(e => e.ReportedByUserId).HasColumnName("reported_by_user_id");
            entity.Property(e => e.ReporterEmail).HasColumnName("reporter_email");
            entity.Property(e => e.Severity).HasColumnName("severity");
            entity.Property(e => e.Source).HasColumnName("source");
            entity.Property(e => e.Status)
                .HasDefaultValueSql($"'{FindingStatuses.New}'::text")
                .HasColumnName("status");
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Asset).WithMany(p => p.Findings)
                .HasForeignKey(d => d.AssetId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("findings_asset_id_fkey");

            entity.HasOne(d => d.AssignedToUser).WithMany(p => p.FindingAssignedToUsers)
                .HasForeignKey(d => d.AssignedToUserId)
                .HasConstraintName("findings_assigned_to_user_id_fkey");

            entity.HasOne(d => d.ReportedByUser).WithMany(p => p.FindingReportedByUsers)
                .HasForeignKey(d => d.ReportedByUserId)
                .HasConstraintName("findings_reported_by_user_id_fkey");
        });

        modelBuilder.Entity<FindingAttachment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("finding_attachments_pkey");

            entity.ToTable("finding_attachments", table =>
            {
                table.HasCheckConstraint("finding_attachments_size_check", "size_bytes = octet_length(content)");
                table.HasCheckConstraint("finding_attachments_sha256_check", "sha256 ~ '^[0-9a-f]{64}$'");
            });

            entity.HasIndex(e => new { e.FindingId, e.CreatedAt }, "ix_finding_attachments_finding_created");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Content).HasColumnName("content");
            entity.Property(e => e.ContentType).HasColumnName("content_type");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.FileName).HasColumnName("file_name");
            entity.Property(e => e.FindingId).HasColumnName("finding_id");
            entity.Property(e => e.SizeBytes).HasColumnName("size_bytes");
            entity.Property(e => e.Sha256).HasMaxLength(64).IsFixedLength().HasColumnName("sha256");
            entity.Property(e => e.UploadedByUserId).HasColumnName("uploaded_by_user_id");

            entity.HasOne(d => d.Finding).WithMany(p => p.FindingAttachments)
                .HasForeignKey(d => d.FindingId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("finding_attachments_finding_id_fkey");

            entity.HasOne(d => d.UploadedByUser).WithMany(p => p.FindingAttachments)
                .HasForeignKey(d => d.UploadedByUserId)
                .HasConstraintName("finding_attachments_uploaded_by_user_id_fkey");
        });

        modelBuilder.Entity<FindingAuditEvent>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("finding_audit_events_pkey");

            // The CHECK constraints mirror Service.Audit.AuditActions/AuditActorTypes. The append-only and
            // hash-chain triggers are created in the StructuredAuditTrail migration (EF has no API for them).
            entity.ToTable("finding_audit_events", table =>
            {
                table.HasCheckConstraint("finding_audit_events_action_check",
                    "action IN ('finding_created', 'finding_reported', 'assignee_changed', 'due_date_changed', "
                    + "'attachment_added', 'status_changed', 'details_edited')");
                table.HasCheckConstraint("finding_audit_events_actor_type_check",
                    "actor_type IN ('user', 'public_reporter', 'system')");
                table.HasCheckConstraint("finding_audit_events_actor_check",
                    "(actor_type = 'user') = (actor_user_id IS NOT NULL)");
            });

            entity.HasIndex(e => new { e.FindingId, e.OccurredAt }, "ix_finding_audit_events_finding_occurred");
            entity.HasIndex(e => e.OccurredAt, "ix_finding_audit_events_occurred");
            entity.HasIndex(e => e.ChainSeq, "ux_finding_audit_events_chain_seq").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Action).HasColumnName("action");
            entity.Property(e => e.ActorType).HasColumnName("actor_type");
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.ActorName).HasColumnName("actor_name");
            entity.Property(e => e.ActorRole).HasColumnName("actor_role");
            entity.Property(e => e.Details).HasColumnType("jsonb").HasColumnName("details");
            entity.Property(e => e.FindingId).HasColumnName("finding_id");
            entity.Property(e => e.OccurredAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("occurred_at");
            entity.Property(e => e.TraceId).HasColumnName("trace_id");
            // Filled by the insert trigger and read back after each insert.
            entity.Property(e => e.ChainSeq).HasColumnName("chain_seq").HasDefaultValueSql("0");
            entity.Property(e => e.PrevHash).HasMaxLength(64).IsFixedLength().HasColumnName("prev_hash")
                .ValueGeneratedOnAdd();
            entity.Property(e => e.RowHash).HasMaxLength(64).IsFixedLength().HasColumnName("row_hash")
                .HasDefaultValueSql("''");

            entity.HasOne(d => d.ActorUser).WithMany(p => p.FindingAuditEvents)
                .HasForeignKey(d => d.ActorUserId)
                .HasConstraintName("finding_audit_events_actor_user_id_fkey");

            entity.HasOne(d => d.Finding).WithMany(p => p.FindingAuditEvents)
                .HasForeignKey(d => d.FindingId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("finding_audit_events_finding_id_fkey");
        });

        modelBuilder.Entity<FindingLink>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("finding_links_pkey");

            entity.ToTable("finding_links");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.FindingId).HasColumnName("finding_id");
            entity.Property(e => e.RelatedFindingId).HasColumnName("related_finding_id");
            entity.Property(e => e.Relationship).HasColumnName("relationship");

            entity.HasOne(d => d.CreatedByUser).WithMany(p => p.FindingLinks)
                .HasForeignKey(d => d.CreatedByUserId)
                .HasConstraintName("finding_links_created_by_user_id_fkey");

            entity.HasOne(d => d.Finding).WithMany(p => p.FindingLinkFindings)
                .HasForeignKey(d => d.FindingId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("finding_links_finding_id_fkey");

            entity.HasOne(d => d.RelatedFinding).WithMany(p => p.FindingLinkRelatedFindings)
                .HasForeignKey(d => d.RelatedFindingId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("finding_links_related_finding_id_fkey");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("users_pkey");

            entity.ToTable("users");

            entity.HasIndex(e => new { e.OidcIssuer, e.OidcSubject }, "users_oidc_issuer_oidc_subject_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.DisplayName).HasColumnName("display_name");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.OidcIssuer).HasColumnName("oidc_issuer");
            entity.Property(e => e.OidcSubject).HasColumnName("oidc_subject");
            entity.Property(e => e.Role).HasColumnName("role");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
