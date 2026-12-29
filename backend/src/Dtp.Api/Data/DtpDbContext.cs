using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Data;

public sealed class DtpDbContext(DbContextOptions<DtpDbContext> options) : DbContext(options)
{
    public DbSet<SchemaMeta> SchemaMeta => Set<SchemaMeta>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SchemaMeta>(e =>
        {
            e.ToTable("schema_meta");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasColumnName("key").HasMaxLength(64);
            e.Property(x => x.Value).HasColumnName("value").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
    }
}
