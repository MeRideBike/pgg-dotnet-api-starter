using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;

namespace PGG.ApiStarter.Api.Data.Configurations;

public sealed class NoteConfiguration : IEntityTypeConfiguration<NoteItem>
{
    public void Configure(EntityTypeBuilder<NoteItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Notes");
        builder.HasKey(n => n.Id);

        builder.Property(n => n.Title)
            .HasMaxLength(120)
            .IsRequired();

        builder.Property(n => n.Content)
            .HasMaxLength(4000)
            .IsRequired();

        builder.Property(n => n.Tags)
            .HasJsonCollectionConversion(PersistenceJsonContext.Default.ListString, StringComparer.OrdinalIgnoreCase)
            .IsRequired();

        builder.Property(n => n.CreatedUtc)
            .IsRequired();

        builder.Property(n => n.UpdatedUtc)
            .IsRequired();

        builder.HasIndex(n => new { n.CreatedUtc, n.Id });
    }
}
