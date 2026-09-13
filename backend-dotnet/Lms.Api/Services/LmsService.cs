using Lms.Api.Contracts;
using Lms.Api.Data;
using Lms.Api.Infrastructure;
using Lms.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Lms.Api.Services;

public sealed class LmsService(LmsDbContext db)
{
    public async Task<object> Courses(int page, int limit, int? studentId, CancellationToken ct)
    {
        var query = db.Courses.AsNoTracking().Include(x => x.Teacher).AsQueryable();
        if (studentId is not null) query = query.Where(x => db.Enrollments.Any(e => e.CourseId == x.Id && e.StudentId == studentId));
        var result = await query.OrderBy(x => x.Id).Skip((page - 1) * limit).Take(limit).ToListAsync(ct);
        return result.Select(x => Responses.Course(x, includeEmail: studentId is not null));
    }

    public async Task<object> Course(int id, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().Include(x => x.Teacher).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new ApiException(404, "NOT_FOUND", "Course not found");
        return Responses.Course(course);
    }

    public async Task<object> CreateCourse(CourseRequest request, int teacherId, CancellationToken ct)
    {
        var course = new Course { Title = request.Title, Description = request.Description, TeacherId = teacherId };
        db.Courses.Add(course);
        await db.SaveChangesAsync(ct);
        return Responses.Course(course, includeTeacher: false);
    }

    public async Task<object> Enroll(int courseId, int studentId, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(x => x.Id == courseId, ct)) throw new ApiException(404, "NOT_FOUND", "Course not found");
        if (await db.Enrollments.AnyAsync(x => x.CourseId == courseId && x.StudentId == studentId, ct))
            throw new ApiException(409, "STUDENT_ALREADY_ENROLLED", "Student already enrolled in this course.");
        var enrollment = new Enrollment { CourseId = courseId, StudentId = studentId };
        db.Enrollments.Add(enrollment);
        await db.SaveChangesAsync(ct);
        return new { message = "Enrolled successfully", enrollment = Responses.Enrollment(enrollment) };
    }

    public async Task<object> Assignments(int courseId, int userId, bool teacher, CancellationToken ct)
    {
        if (teacher) await OwnsCourse(courseId, userId, ct); else await Enrolled(courseId, userId, ct);
        var assignments = await db.Assignments.AsNoTracking().Where(x => x.CourseId == courseId).OrderBy(x => x.Id).ToListAsync(ct);
        var submissions = teacher ? [] : await db.Submissions.AsNoTracking()
            .Where(x => x.StudentId == userId && db.Assignments.Any(a => a.Id == x.AssignmentId && a.CourseId == courseId)).ToListAsync(ct);
        return assignments.Select(a => Responses.Assignment(a, teacher ? null : submissions.Where(s => s.AssignmentId == a.Id)));
    }

    public async Task<object> CreateAssignment(int courseId, AssignmentRequest request, int teacherId, CancellationToken ct)
    {
        await OwnsCourse(courseId, teacherId, ct);
        var assignment = new Assignment { CourseId = courseId, Title = request.Title, Description = request.Description,
            DueDate = request.DueDate!.Value.UtcDateTime };
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        return Responses.Assignment(assignment);
    }

    public async Task<object> Submit(int assignmentId, int studentId, string content, CancellationToken ct)
    {
        var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == assignmentId, ct)
            ?? throw new ApiException(404, "NOT_FOUND", "Assignment not found");
        if (DateTime.UtcNow > assignment.DueDate) throw new ApiException(400, "BAD_REQUEST", "Assignment is past its due date");
        await Enrolled(assignment.CourseId, studentId, ct);
        if (await db.Submissions.AnyAsync(x => x.AssignmentId == assignmentId && x.StudentId == studentId, ct))
            throw new ApiException(409, "CONFLICT", "Assignment already submitted");
        var submission = new Submission { AssignmentId = assignmentId, StudentId = studentId, Content = content };
        db.Submissions.Add(submission);
        await db.SaveChangesAsync(ct);
        return Responses.Submission(submission);
    }

    public async Task<object> Submissions(int assignmentId, int teacherId, CancellationToken ct)
    {
        var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == assignmentId, ct)
            ?? throw new ApiException(404, "NOT_FOUND", "Assignment not found");
        await OwnsCourse(assignment.CourseId, teacherId, ct);
        var submissions = await db.Submissions.AsNoTracking().Include(x => x.Student)
            .Where(x => x.AssignmentId == assignmentId).OrderBy(x => x.Id).ToListAsync(ct);
        return submissions.Select(x => Responses.Submission(x, includeStudent: true));
    }

    private async Task OwnsCourse(int courseId, int teacherId, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().SingleOrDefaultAsync(x => x.Id == courseId, ct)
            ?? throw new ApiException(404, "NOT_FOUND", "Course not found");
        if (course.TeacherId != teacherId) throw new ApiException(403, "FORBIDDEN", "Access denied: You do not own this course");
    }

    private async Task Enrolled(int courseId, int studentId, CancellationToken ct)
    {
        if (!await db.Courses.AnyAsync(x => x.Id == courseId, ct)) throw new ApiException(404, "NOT_FOUND", "Course not found");
        if (!await db.Enrollments.AnyAsync(x => x.CourseId == courseId && x.StudentId == studentId, ct))
            throw new ApiException(403, "FORBIDDEN", "Access denied: You are not enrolled in this course");
    }
}
