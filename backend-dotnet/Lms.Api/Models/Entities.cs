using NpgsqlTypes;

namespace Lms.Api.Models;

public enum Role { [PgName("TEACHER")] TEACHER, [PgName("STUDENT")] STUDENT }
public enum SubmissionStatus { [PgName("SUBMITTED")] SUBMITTED, [PgName("GRADED")] GRADED }

public class User
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public Role Role { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Course
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public int TeacherId { get; set; }
    public User Teacher { get; set; } = null!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Enrollment
{
    public int StudentId { get; set; }
    public int CourseId { get; set; }
    public DateTime EnrolledAt { get; set; } = DateTime.UtcNow;
}

public class Assignment
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Submission
{
    public int Id { get; set; }
    public int AssignmentId { get; set; }
    public int StudentId { get; set; }
    public User Student { get; set; } = null!;
    public required string Content { get; set; }
    public double? Grade { get; set; }
    public SubmissionStatus Status { get; set; } = SubmissionStatus.SUBMITTED;
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
}
