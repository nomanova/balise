using Balise.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Balise.Data;

public class BaliseDbContext(DbContextOptions<BaliseDbContext> options) : DbContext(options)
{
    public DbSet<TrackedRepository> Repositories => Set<TrackedRepository>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<Contributor> Contributors => Set<Contributor>();

    public DbSet<Commit> Commits => Set<Commit>();

    public DbSet<PullRequest> PullRequests => Set<PullRequest>();

    public DbSet<PullRequestReview> PullRequestReviews => Set<PullRequestReview>();

    public DbSet<ProviderAccount> ProviderAccounts => Set<ProviderAccount>();

    public DbSet<JiraConnection> JiraConnections => Set<JiraConnection>();

    public DbSet<Issue> Issues => Set<Issue>();

    public DbSet<IssueStatusChange> IssueStatusChanges => Set<IssueStatusChange>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite returns dates without a kind, while Postgres only accepts UTC.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TrackedRepository>(entity =>
        {
            entity.ToTable("Repositories");
            entity.Property(r => r.Name).HasMaxLength(200);
            entity.Property(r => r.Url).HasMaxLength(500);
            entity.Property(r => r.Username).HasMaxLength(200);
            entity.Property(r => r.DefaultBranch).HasMaxLength(255);
            entity.Property(r => r.AnalysisFingerprint).HasMaxLength(64);
            entity.HasIndex(r => r.Url).IsUnique();
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.Property(p => p.Name).HasMaxLength(200);
            entity.HasIndex(p => p.Name).IsUnique();
            entity.HasMany(p => p.Repositories).WithMany().UsingEntity(
                "ProjectRepositories",
                right => right.HasOne(typeof(TrackedRepository)).WithMany().HasForeignKey("RepositoryId"),
                left => left.HasOne(typeof(Project)).WithMany().HasForeignKey("ProjectId"),
                join => join.HasKey("ProjectId", "RepositoryId"));
        });

        modelBuilder.Entity<Contributor>(entity =>
        {
            entity.Property(c => c.Name).HasMaxLength(200);
            entity.Property(c => c.Email).HasMaxLength(320);
            entity.HasIndex(c => c.Email).IsUnique();

            // MSSQL does not support cascading within a table.
            entity.HasOne<Contributor>().WithMany()
                .HasForeignKey(c => c.PrimaryContributorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Commit>(entity =>
        {
            entity.Property(c => c.Sha).HasMaxLength(64);
            entity.HasIndex(c => new { c.RepositoryId, c.Sha }).IsUnique();
            entity.HasIndex(c => c.AuthorDate);
            entity.HasIndex(c => new { c.ContributorId, c.AuthorDate });
            entity.HasOne(c => c.Repository).WithMany().OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(c => c.Contributor).WithMany().OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProviderAccount>(entity =>
        {
            entity.Property(a => a.ExternalId).HasMaxLength(100);
            entity.Property(a => a.Name).HasMaxLength(200);
            entity.HasIndex(a => new { a.Provider, a.ExternalId }).IsUnique();
            entity.HasOne(a => a.Contributor).WithMany().OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PullRequest>(entity =>
        {
            entity.Property(p => p.Title).HasMaxLength(500);
            entity.Property(p => p.Url).HasMaxLength(600);
            entity.HasIndex(p => new { p.RepositoryId, p.Number }).IsUnique();
            entity.HasIndex(p => p.MergedAt);
            entity.HasOne(p => p.Repository).WithMany().OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(p => p.Author).WithMany().OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(p => p.Reviews).WithOne().HasForeignKey(r => r.PullRequestId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PullRequestReview>(entity =>
            entity.HasOne(r => r.Reviewer).WithMany().OnDelete(DeleteBehavior.Restrict));

        modelBuilder.Entity<JiraConnection>(entity =>
        {
            entity.Property(c => c.Url).HasMaxLength(300);
            entity.Property(c => c.CloudId).HasMaxLength(64);
            entity.Property(c => c.Email).HasMaxLength(320);
        });

        modelBuilder.Entity<Issue>(entity =>
        {
            entity.Property(i => i.ExternalId).HasMaxLength(64);
            entity.Property(i => i.Key).HasMaxLength(64);
            entity.Property(i => i.Type).HasMaxLength(200);
            entity.Property(i => i.Status).HasMaxLength(200);
            entity.Property(i => i.InitialStatus).HasMaxLength(200);
            entity.HasIndex(i => i.ExternalId).IsUnique();
            entity.HasIndex(i => i.Key).IsUnique();
            entity.HasMany(i => i.StatusChanges).WithOne().HasForeignKey(c => c.IssueId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IssueStatusChange>(entity =>
        {
            entity.Property(c => c.FromStatus).HasMaxLength(200);
            entity.Property(c => c.ToStatus).HasMaxLength(200);
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value.ToUniversalTime(),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
