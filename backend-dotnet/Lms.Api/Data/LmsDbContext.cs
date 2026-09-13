using System.Text.Json;
using Lms.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.NameTranslation;

namespace Lms.Api.Data;

public class LmsDbContext(DbContextOptions<LmsDbContext> options) : DbContext(options)
{
    // The translator participates in Npgsql's options identity; share it across contexts.
    public static NpgsqlNullNameTranslator EnumNames { get; } = new();
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    public DbSet<User> Users => Set<User>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<Submission> Submissions => Set<Submission>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.UseSerialColumns();
        model.Entity<User>(e => {
            e.ToTable("User");
            e.HasKey(x => x.Id).HasName("User_pkey");
            e.HasIndex(x => x.Email).IsUnique().HasDatabaseName("User_email_key");
            e.Property(x => x.Role).HasColumnType("\"Role\"");
        });
        model.Entity<Course>(e => {
            e.ToTable("Course");
            e.HasKey(x => x.Id).HasName("Course_pkey");
            e.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("Course_teacher_id_fkey");
        });
        model.Entity<Enrollment>(e => {
            e.ToTable("Enrollment");
            e.HasKey(x => new { x.StudentId, x.CourseId }).HasName("Enrollment_pkey");
            e.HasIndex(x => x.CourseId).HasDatabaseName("Enrollment_course_id_idx");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("Enrollment_student_id_fkey");
            e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("Enrollment_course_id_fkey");
        });
        model.Entity<Assignment>(e => {
            e.ToTable("Assignment");
            e.HasKey(x => x.Id).HasName("Assignment_pkey");
            e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("Assignment_course_id_fkey");
        });
        model.Entity<Submission>(e => {
            e.ToTable("Submission");
            e.HasKey(x => x.Id).HasName("Submission_pkey");
            e.HasIndex(x => new { x.AssignmentId, x.StudentId }).IsUnique()
                .HasDatabaseName("Submission_assignment_id_student_id_key");
            e.Property(x => x.Status).HasColumnType("\"SubmissionStatus\"").HasDefaultValue(SubmissionStatus.SUBMITTED);
            e.HasOne<Assignment>().WithMany().HasForeignKey(x => x.AssignmentId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("Submission_assignment_id_fkey");
            // Match the last applied Prisma SQL migration, which overrides the earlier CASCADE.
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("Submission_student_id_fkey");
        });

        // Prisma stored UTC clock values in timestamp(3) WITHOUT time zone.
        // Preserve those columns and restore UTC on reads so JSON still ends in Z.
        var utc = new ValueConverter<DateTime, DateTime>(
            value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified),
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
                if (property.ClrType == typeof(DateTime))
                {
                    property.SetColumnType("timestamp(3) without time zone");
                    property.SetValueConverter(utc);
                    if (property.Name is "CreatedAt" or "EnrolledAt" or "SubmittedAt")
                        property.SetDefaultValueSql("CURRENT_TIMESTAMP");
                }
            }
            // EF's conventional FK indexes were not present in the Prisma schema.
            foreach (var index in entity.GetIndexes().ToArray())
                if (!index.IsUnique && !(entity.ClrType == typeof(Enrollment) && index.Properties.Single().Name == "CourseId"))
                    entity.RemoveIndex(index);
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified))
        {
            if (entry.Entity is User user) user.UpdatedAt = DateTime.UtcNow;
            if (entry.Entity is Course course) course.UpdatedAt = DateTime.UtcNow;
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}
