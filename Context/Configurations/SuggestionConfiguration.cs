using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StayBook.Models.Entities;

namespace StayBook.Context.Configurations;

public sealed class SuggestionConfiguration : IEntityTypeConfiguration<Suggestion>
{
    public void Configure(EntityTypeBuilder<Suggestion> builder)
    {
        builder.ToTable("suggestions", t =>
        {
            t.HasCheckConstraint("ck_suggestions_kind", "kind IN ('idea','bug')");
            t.HasCheckConstraint("ck_suggestions_status", "status IN ('new','read','done')");
        });
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Kind).HasDefaultValue(Suggestion.KindIdea);
        builder.Property(s => s.Status).HasDefaultValue(Suggestion.StatusNew);
        builder.HasIndex(s => new { s.Status, s.CreatedAt }, "ix_suggestions_status_created_at");
        // Staff accounts are deactivated, never deleted (D-25), so a message always keeps its sender.
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}
