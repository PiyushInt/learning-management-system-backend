using Lms.Api.Models;

namespace Lms.Api.Contracts;

public static class Responses
{
    public static object User(User user) => new { user.Id, user.Name, user.Email, role = user.Role.ToString() };
    public static object Course(Course course, bool includeTeacher = true, bool includeEmail = false)
    {
        var result = new Dictionary<string, object?> {
            ["id"] = course.Id, ["title"] = course.Title, ["description"] = course.Description,
            ["teacher_id"] = course.TeacherId, ["created_at"] = course.CreatedAt, ["updated_at"] = course.UpdatedAt
        };
        if (includeTeacher) result["teacher"] = includeEmail
            ? new { course.Teacher.Name, course.Teacher.Email } : (object)new { course.Teacher.Name };
        return result;
    }
    public static object Enrollment(Enrollment enrollment) => new {
        student_id = enrollment.StudentId, course_id = enrollment.CourseId, enrolled_at = enrollment.EnrolledAt
    };
    public static object Assignment(Assignment assignment, IEnumerable<Submission>? submissions = null)
    {
        var result = new Dictionary<string, object?> {
            ["id"] = assignment.Id, ["course_id"] = assignment.CourseId, ["title"] = assignment.Title,
            ["description"] = assignment.Description, ["due_date"] = assignment.DueDate, ["created_at"] = assignment.CreatedAt
        };
        if (submissions is not null) result["submissions"] = submissions.Select(x => Submission(x));
        return result;
    }
    public static object Submission(Submission submission, bool includeStudent = false)
    {
        var result = new Dictionary<string, object?> {
            ["id"] = submission.Id, ["assignment_id"] = submission.AssignmentId,
            ["student_id"] = submission.StudentId, ["content"] = submission.Content,
            ["grade"] = submission.Grade, ["status"] = submission.Status.ToString(), ["submitted_at"] = submission.SubmittedAt
        };
        if (includeStudent) result["student"] = new { submission.Student.Id, submission.Student.Name, submission.Student.Email };
        return result;
    }
}
