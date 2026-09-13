using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Lms.Api.Contracts;

public sealed class RegisterRequest
{
    [Required, MinLength(3)] public string Name { get; init; } = "";
    [Required, EmailAddress] public string Email { get; init; } = "";
    [Required, MinLength(6)] public string Password { get; init; } = "";
    [Required, RegularExpression("^(TEACHER|STUDENT)$")] public string Role { get; init; } = "";
}
public sealed class LoginRequest
{
    [Required, EmailAddress] public string Email { get; init; } = "";
    [Required] public string Password { get; init; } = "";
}
public sealed class CourseRequest
{
    [Required, MinLength(3)] public string Title { get; init; } = "";
    public string? Description { get; init; }
}
public sealed class AssignmentRequest : IValidatableObject
{
    [Required, MinLength(3)] public string Title { get; init; } = "";
    public string? Description { get; init; }
    [Required, JsonPropertyName("due_date")] public DateTimeOffset? DueDate { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (DueDate <= DateTimeOffset.UtcNow)
            yield return new ValidationResult("due_date must be in the future", [nameof(DueDate)]);
    }
}
public sealed class SubmissionRequest
{
    [Required] public string Content { get; init; } = "";
}
public sealed class EnrollmentRequest;
