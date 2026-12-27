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
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value.ToUniversalTime(),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
