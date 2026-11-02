using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<Finding> Findings => Set<Finding>();
    public DbSet<FindingAttachment> FindingAttachments => Set<FindingAttachment>();
    public DbSet<FindingLink> FindingLinks => Set<FindingLink>();
    public DbSet<FindingAuditEvent> FindingAuditEvents => Set<FindingAuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseSerialColumns();

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.OidcIssuer).HasColumnName("oidc_issuer");
            entity.Property(e => e.OidcSubject).HasColumnName("oidc_subject");
            entity.Property(e => e.DisplayName).HasColumnName("display_name");
            entity.Property(e => e.Role).HasColumnName("role");
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.HasIndex(e => new { e.OidcIssuer, e.OidcSubject }).IsUnique();
        });

        modelBuilder.Entity<Asset>(entity =>
        {
            entity.ToTable("assets");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Name).HasColumnName("name");
            entity.Property(e => e.Component).HasColumnName("component");
            entity.Property(e => e.Description).HasColumnName("description");
        });

        modelBuilder.Entity<Finding>(entity =>
        {
            entity.ToTable("findings");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.AssetId).HasColumnName("asset_id");
            entity.Property(e => e.Severity).HasColumnName("severity");
            entity.Property(e => e.DiscoveryDate).HasColumnName("discovery_date");
            entity.Property(e => e.Status).HasColumnName("status").HasDefaultValue("new");
            entity.Property(e => e.Source).HasColumnName("source");
            entity.Property(e => e.ReportedByUserId).HasColumnName("reported_by_user_id");
            entity.Property(e => e.ReporterEmail).HasColumnName("reporter_email");
            entity.Property(e => e.AssignedToUserId).HasColumnName("assigned_to_user_id");
            entity.Property(e => e.DueAt).HasColumnName("due_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("CURRENT_TIMESTAMP");

            entity.HasOne(e => e.Asset).WithMany(e => e.Findings)
                .HasForeignKey(e => e.AssetId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.ReportedByUser).WithMany(e => e.ReportedFindings)
                .HasForeignKey(e => e.ReportedByUserId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.AssignedToUser).WithMany(e => e.AssignedFindings)
                .HasForeignKey(e => e.AssignedToUserId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<FindingAttachment>(entity =>
        {
            entity.ToTable("finding_attachments");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.FindingId).HasColumnName("finding_id");
            entity.Property(e => e.FileName).HasColumnName("file_name");
            entity.Property(e => e.ContentType).HasColumnName("content_type");
            entity.Property(e => e.Content).HasColumnName("content");
            entity.Property(e => e.UploadedByUserId).HasColumnName("uploaded_by_user_id");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("CURRENT_TIMESTAMP");

            entity.HasOne(e => e.Finding).WithMany(e => e.Attachments)
                .HasForeignKey(e => e.FindingId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.UploadedByUser).WithMany(e => e.UploadedAttachments)
                .HasForeignKey(e => e.UploadedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<FindingLink>(entity =>
        {
            entity.ToTable("finding_links");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.FindingId).HasColumnName("finding_id");
            entity.Property(e => e.RelatedFindingId).HasColumnName("related_finding_id");
            entity.Property(e => e.Relationship).HasColumnName("relationship");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("CURRENT_TIMESTAMP");

            entity.HasOne(e => e.Finding).WithMany(e => e.Links)
                .HasForeignKey(e => e.FindingId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.RelatedFinding).WithMany(e => e.RelatedLinks)
                .HasForeignKey(e => e.RelatedFindingId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.CreatedByUser).WithMany(e => e.CreatedLinks)
                .HasForeignKey(e => e.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<FindingAuditEvent>(entity =>
        {
            entity.ToTable("finding_audit_events");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.FindingId).HasColumnName("finding_id");
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.Action).HasColumnName("action");
            entity.Property(e => e.Details).HasColumnName("details");
            entity.Property(e => e.OccurredAt).HasColumnName("occurred_at").HasDefaultValueSql("CURRENT_TIMESTAMP");

            entity.HasOne(e => e.Finding).WithMany(e => e.AuditEvents)
                .HasForeignKey(e => e.FindingId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.ActorUser).WithMany(e => e.AuditEvents)
                .HasForeignKey(e => e.ActorUserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
