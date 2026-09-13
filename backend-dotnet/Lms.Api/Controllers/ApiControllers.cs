using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Lms.Api.Contracts;
using Lms.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace Lms.Api.Controllers;

[ApiController]
[Route("auth")]
public class AuthController(AuthService service) : ControllerBase
{
    [HttpPost("register"), EnableRateLimiting("register")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct) => StatusCode(201, await service.Register(request, ct));
    [HttpPost("login"), EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct) => Ok(await service.Login(request, ct));
}

[ApiController]
[Route("courses")]
public class CoursesController(LmsService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue("id")!);
    private (int Page, int Limit) Pagination()
    {
        var limit = int.TryParse(Request.Query["limit"], out var l) && l > 0 ? Math.Min(l, 100) : 20;
        var page = int.TryParse(Request.Query["page"], out var p) && p > 0 ? p : 1;
        return (Math.Min(page, int.MaxValue / limit), limit);
    }
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    { var (page, limit) = Pagination(); return Ok(await service.Courses(page, limit, null, ct)); }
    [HttpGet("enrolled"), Authorize(Roles = "STUDENT")]
    public async Task<IActionResult> Enrolled(CancellationToken ct)
    { var (page, limit) = Pagination(); return Ok(await service.Courses(page, limit, UserId, ct)); }
    [HttpGet("{id}")]
    public async Task<IActionResult> Get([Range(1, int.MaxValue)] int id, CancellationToken ct) => Ok(await service.Course(id, ct));
    [HttpPost, Authorize(Roles = "TEACHER")]
    public async Task<IActionResult> Create(CourseRequest request, CancellationToken ct) => StatusCode(201, await service.CreateCourse(request, UserId, ct));
    [HttpPost("{id}/enroll"), Authorize(Roles = "STUDENT")]
    public async Task<IActionResult> Enroll([Range(1, int.MaxValue)] int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EnrollmentRequest? request, CancellationToken ct)
        => StatusCode(201, await service.Enroll(id, UserId, ct));
    [HttpGet("{id}/assignments"), Authorize(Roles = "TEACHER,STUDENT")]
    public async Task<IActionResult> Assignments([Range(1, int.MaxValue)] int id, CancellationToken ct)
        => Ok(await service.Assignments(id, UserId, User.IsInRole("TEACHER"), ct));
    [HttpPost("{id}/assignments"), Authorize(Roles = "TEACHER")]
    public async Task<IActionResult> CreateAssignment([Range(1, int.MaxValue)] int id, AssignmentRequest request, CancellationToken ct)
        => StatusCode(201, await service.CreateAssignment(id, request, UserId, ct));
}

[ApiController]
[Route("assignments")]
public class AssignmentsController(LmsService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue("id")!);
    [HttpPost("{id}/submit"), Authorize(Roles = "STUDENT")]
    public async Task<IActionResult> Submit([Range(1, int.MaxValue)] int id, SubmissionRequest request, CancellationToken ct)
        => StatusCode(201, await service.Submit(id, UserId, request.Content, ct));
    [HttpGet("{id}/submissions"), Authorize(Roles = "TEACHER")]
    public async Task<IActionResult> Submissions([Range(1, int.MaxValue)] int id, CancellationToken ct)
        => Ok(await service.Submissions(id, UserId, ct));
}
