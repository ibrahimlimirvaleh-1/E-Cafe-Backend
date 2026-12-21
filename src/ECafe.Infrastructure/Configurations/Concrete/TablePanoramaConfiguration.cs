using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class TablePanoramaConfiguration : IEntityTypeConfiguration<TablePanorama>
{
    public void Configure(EntityTypeBuilder<TablePanorama> builder)
    {
        builder.ToTable("table_panoramas", "ops", table =>
        {
            table.HasCheckConstraint("ck_table_panorama_version", "version > 0");
            table.HasCheckConstraint("ck_table_panorama_geometry",
                "(file_id IS NULL AND width IS NULL AND height IS NULL) OR (file_id IS NOT NULL AND width IS NOT NULL AND height IS NOT NULL AND height > 0 AND width = 2::bigint * height)");
        });
        builder.HasKey(row => row.TableId);
        builder.Property(row => row.TableId).HasColumnName("table_id").ValueGeneratedNever();
        builder.Property(row => row.FileId).HasColumnName("file_id");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(row => row.Width).HasColumnName("width");
        builder.Property(row => row.Height).HasColumnName("height");
        builder.HasIndex(row => row.FileId).IsUnique().HasFilter("file_id IS NOT NULL");
        builder.HasOne(row => row.Table).WithOne().HasForeignKey<TablePanorama>(row => row.TableId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.File).WithMany(row => row.TablePanoramas).HasForeignKey(row => row.FileId).OnDelete(DeleteBehavior.Restrict);
    }
}
