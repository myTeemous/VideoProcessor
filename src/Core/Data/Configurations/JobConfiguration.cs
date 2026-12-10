using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Core.Data.Configurations;

internal sealed class JobConfiguration : IEntityTypeConfiguration<Job>
{
    // jsonb stores keys in its own order, so the discriminator may not come first when the parameters are read back.
    private static readonly JsonSerializerOptions ParametersJson = new() { AllowOutOfOrderMetadataProperties = true };

    public void Configure(EntityTypeBuilder<Job> builder)
    {
        builder.HasKey(j => j.Id);

        // Deleting a Video deletes its Jobs and their Outputs.
        builder.HasOne<Video>().WithMany().HasForeignKey(j => j.VideoId).OnDelete(DeleteBehavior.Cascade);

        // The Worker's claim query: the oldest Pending Job first.
        builder.HasIndex(j => new { j.Status, j.CreatedAt });

        builder.Property(j => j.Operation).HasConversion<string>().HasMaxLength(32);
        builder.Property(j => j.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(j => j.ErrorMessage).HasMaxLength(Job.MaxErrorMessageLength);
        builder.Property(j => j.ClaimedBy).HasMaxLength(128);

        // The Worker records how a Job ended only if its claim still holds: the Job is still Processing on the
        // attempt it claimed, not taken back after its lease ran out or claimed again since.
        builder.Property(j => j.Status).IsConcurrencyToken();
        builder.Property(j => j.AttemptCount).IsConcurrencyToken();

        // One JSON shape per Operation, told apart by its discriminator. Parameter records compare by value,
        // so EF's default comparison detects changes correctly.
        builder.Property(j => j.Parameters)
            .HasColumnType("jsonb")
            .HasConversion(
                parameters => JsonSerializer.Serialize(parameters, ParametersJson),
                json => JsonSerializer.Deserialize<OperationParameters>(json, ParametersJson)!);

        builder.OwnsOne(j => j.Output, output =>
        {
            output.ToTable("Outputs");
            output.WithOwner().HasForeignKey("JobId");
            output.Property(o => o.MediaType).HasConversion<string>().HasMaxLength(16);
            output.Property(o => o.BlobName).HasMaxLength(64);
            output.HasIndex(o => o.BlobName).IsUnique();
            output.Property(o => o.ContentType).HasMaxLength(64);
            output.OwnsOne(o => o.Metadata, metadata =>
            {
                metadata.Property(m => m.Container).HasMaxLength(32);
                metadata.Property(m => m.VideoCodec).HasMaxLength(32);
                metadata.Property(m => m.AudioCodec).HasMaxLength(32);
                metadata.Ignore(m => m.HasVideo);
                metadata.Ignore(m => m.HasAudio);
            });
            output.Navigation(o => o.Metadata).IsRequired();
        });
    }
}
