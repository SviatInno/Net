using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

public static class ProfileModelConfiguration
{
    public const string UserEmailUniqueIndex = "ux_users_email";

    public static void ConfigureProfile(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EmailChangeChallenge>(challenge =>
        {
            challenge.ToTable("email_change_challenges");
            challenge.HasKey(c => c.Id);
            challenge.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
            challenge.Property(c => c.UserId).HasColumnName("user_id");
            challenge.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            challenge.HasIndex(c => c.UserId, "ix_email_change_challenges_user_id");
            challenge.HasIndex(c => c.UserId, "ux_email_change_challenges_user_id_open")
                .IsUnique()
                .HasFilter("consumed_at IS NULL");
            challenge.Property(c => c.Method)
                .HasColumnName("method")
                .HasMaxLength(16)
                .HasConversion(m => LoginChallengeMethods.ToName(m), m => LoginChallengeMethods.FromName(m));
            challenge.Property(c => c.NewEmail).HasColumnName("new_email").HasMaxLength(UserEmail.MaxLength).IsRequired();
            challenge.Property(c => c.SecretHash).HasColumnName("secret_hash").IsRequired();
            challenge.Property(c => c.Attempts).HasColumnName("attempts");
            challenge.Property(c => c.CreatedAt).HasColumnName("created_at");
            challenge.Property(c => c.LastSentAt).HasColumnName("last_sent_at");
            challenge.Property(c => c.ConsumedAt).HasColumnName("consumed_at");
            challenge.Property(c => c.ConsumedReason)
                .HasColumnName("consumed_reason")
                .HasMaxLength(32)
                .HasConversion(
                    r => r == null ? null : EmailChangeConsumedReasons.ToName(r.Value),
                    r => r == null ? null : EmailChangeConsumedReasons.FromName(r));
            challenge.Ignore(c => c.ExpiresAt);
            challenge.Ignore(c => c.ResendAllowedAt);
        });

        modelBuilder.Entity<StorageCleanupJob>(job =>
        {
            job.ToTable("storage_cleanup_jobs");
            job.HasKey(j => j.Id);
            job.Property(j => j.Id).HasColumnName("id").ValueGeneratedNever();
            job.Property(j => j.ObjectKey).HasColumnName("object_key").HasMaxLength(PhotoKeys.MaxLength).IsRequired();
            job.Property(j => j.Reason)
                .HasColumnName("reason")
                .HasMaxLength(32)
                .HasConversion(r => StorageCleanupNames.ToName(r), r => StorageCleanupNames.ReasonFromName(r));
            job.Property(j => j.Status)
                .HasColumnName("status")
                .HasMaxLength(16)
                .HasConversion(s => StorageCleanupNames.ToName(s), s => StorageCleanupNames.StatusFromName(s));
            job.Property(j => j.Attempts).HasColumnName("attempts");
            job.Property(j => j.NextAttemptAt).HasColumnName("next_attempt_at");
            job.Property(j => j.CreatedAt).HasColumnName("created_at");
            job.Property(j => j.UpdatedAt).HasColumnName("updated_at");
            job.HasIndex(j => new { j.Status, j.NextAttemptAt }, "ix_storage_cleanup_jobs_status_next_attempt_at");
        });
    }
}
