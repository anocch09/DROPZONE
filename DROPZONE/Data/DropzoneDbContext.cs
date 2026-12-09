using DROPZONE.Models;
using Microsoft.EntityFrameworkCore;

namespace DROPZONE.Data;

public class DropzoneDbContext : DbContext
{
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<TransferFile> TransferFiles => Set<TransferFile>();
    public DbSet<AppSettings> Settings => Set<AppSettings>();
    public DbSet<TrustedPeer> TrustedPeers => Set<TrustedPeer>();

    public DropzoneDbContext(DbContextOptions<DropzoneDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Transfer>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CreatedAtUtc);
            entity.Property(e => e.PeerDeviceName).HasMaxLength(256);
            entity.Property(e => e.PrimaryItemName).HasMaxLength(512);
            entity.HasMany(e => e.Files)
                  .WithOne(f => f.Transfer)
                  .HasForeignKey(f => f.TransferId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TransferFile>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RelativePath).HasMaxLength(1024);
            entity.Property(e => e.FileName).HasMaxLength(260);
        });

        modelBuilder.Entity<AppSettings>(entity =>
        {
            entity.HasKey(e => e.Id);
        });

        modelBuilder.Entity<TrustedPeer>(entity =>
        {
            entity.HasKey(e => e.DeviceId);
            entity.Property(e => e.CertificateThumbprint).HasMaxLength(128);
        });
    }
}
