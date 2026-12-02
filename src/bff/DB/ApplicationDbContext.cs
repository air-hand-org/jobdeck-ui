using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;

namespace ui.Bff.DB;

public sealed class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options
) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<PostgresUISession> Sessions { get; set; } = null!;
    public DbSet<PostgresUIUserProfile> Profiles { get; set; } = null!;

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema("ui");

        builder.Entity<PostgresUISession>(entity =>
        {
            entity.HasOne(s => s.Profile)
                .WithOne()
                .HasForeignKey<PostgresUIUserProfile>(p => p.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
