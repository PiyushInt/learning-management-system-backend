using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Lms.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Lms.Api.Tests;

public class ApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.Reset();
    public Task DisposeAsync() => Task.CompletedTask;
    private HttpClient Client(int? id = null, string role = "STUDENT")
    {
        var client = factory.CreateClient();
        if (id.HasValue) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(id.Value, role));
        return client;
    }
    private static string Token(int id, string role, DateTime? expiry = null, string? secret = null) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim("id", id.ToString(), ClaimValueTypes.Integer32), new Claim("role", role)],
            expires: expiry ?? DateTime.UtcNow.AddDays(1),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret ?? ApiFactory.Secret)), SecurityAlgorithms.HmacSha256)));
    private static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task LegacyNodePasswordAndTokenRemainCompatible()
    {
        using var client = Client();
        var response = await client.PostAsJsonAsync("/auth/login", new { email = "ta@test.com", password = "LegacyPassword123!" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("TEACHER", body.GetProperty("user").GetProperty("role").GetString());
        Assert.False(body.GetProperty("user").TryGetProperty("password_hash", out _));
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(body.GetProperty("token").GetString());
        Assert.Equal("1", jwt.Claims.Single(x => x.Type == "id").Value);
        Assert.Equal("HS256", jwt.Header.Alg);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.LegacyToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/courses/1/assignments")).StatusCode);
    }

    [Fact]
    public async Task RegistrationReturnsReactContractAndHandlesDuplicateEmail()
    {
        using var client = Client();
        var request = new { name = "New Student", email = "new@test.com", password = "Password123!", role = "STUDENT" };
        var response = await client.PostAsJsonAsync("/auth/register", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.True(body.TryGetProperty("token", out _));
        Assert.Equal("New Student", body.GetProperty("user").GetProperty("name").GetString());
        var duplicate = await client.PostAsJsonAsync("/auth/register", request);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("EMAIL_ALREADY_EXISTS", (await Json(duplicate)).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/auth/login", new { request.email, request.password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/auth/login", new { request.email, password = "wrong" })).StatusCode);
    }

    [Fact]
    public async Task EntireTeacherAndStudentWorkflowPreservesFieldsAndDates()
    {
        using var teacher = Client(1, "TEACHER");
        using var student = Client(3);
        var created = await teacher.PostAsJsonAsync("/courses", new { title = "New Course", description = "" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var course = await Json(created);
        var id = course.GetProperty("id").GetInt32();
        Assert.Equal(1, course.GetProperty("teacher_id").GetInt32());
        Assert.EndsWith("Z", course.GetProperty("created_at").GetString());
        Assert.False(course.TryGetProperty("teacher", out _));
        Assert.Equal(HttpStatusCode.Created, (await student.PostAsync($"/courses/{id}/enroll", null)).StatusCode);
        var deadline = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(5.5));
        var assignmentResponse = await teacher.PostAsJsonAsync($"/courses/{id}/assignments", new { title = "New Assignment", due_date = deadline.ToString("O") });
        Assert.Equal(HttpStatusCode.Created, assignmentResponse.StatusCode);
        var assignment = await Json(assignmentResponse);
        var assignmentId = assignment.GetProperty("id").GetInt32();
        var saved = assignment.GetProperty("due_date").GetDateTimeOffset();
        Assert.True(Math.Abs((saved - deadline).TotalMilliseconds) < 2);
        var submit = await student.PostAsJsonAsync($"/assignments/{assignmentId}/submit", new { content = "My work" });
        Assert.Equal(HttpStatusCode.Created, submit.StatusCode);
        Assert.Equal("SUBMITTED", (await Json(submit)).GetProperty("status").GetString());
        var studentAssignments = await Json(await student.GetAsync($"/courses/{id}/assignments"));
        Assert.Single(studentAssignments[0].GetProperty("submissions").EnumerateArray());
        Assert.EndsWith("Z", studentAssignments[0].GetProperty("due_date").GetString());
        var teacherAssignments = await Json(await teacher.GetAsync($"/courses/{id}/assignments"));
        Assert.False(teacherAssignments[0].TryGetProperty("submissions", out _));
        var submissions = await Json(await teacher.GetAsync($"/assignments/{assignmentId}/submissions"));
        Assert.Equal("sa@test.com", submissions[0].GetProperty("student").GetProperty("email").GetString());
    }

    [Fact]
    public async Task PublicAndEnrolledCourseResponsesKeepTeacherPrivacyAndPagination()
    {
        using var anonymous = Client();
        var list = await Json(await anonymous.GetAsync("/courses?limit=1&page=2"));
        Assert.Single(list.EnumerateArray());
        Assert.Equal(2, list[0].GetProperty("id").GetInt32());
        Assert.False(list[0].GetProperty("teacher").TryGetProperty("email", out _));
        var detail = await Json(await anonymous.GetAsync("/courses/1"));
        Assert.Equal("Teacher A", detail.GetProperty("teacher").GetProperty("name").GetString());
        using var student = Client(3);
        var enrolled = await Json(await student.GetAsync("/courses/enrolled"));
        Assert.Single(enrolled.EnumerateArray());
        Assert.Equal("ta@test.com", enrolled[0].GetProperty("teacher").GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/courses/9999")).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/courses/enrolled", null, "STUDENT", 401)]
    [InlineData("GET", "/courses/1/assignments", null, "STUDENT", 401)]
    [InlineData("GET", "/courses/1/assignments", 2, "TEACHER", 403)]
    [InlineData("GET", "/courses/1/assignments", 4, "STUDENT", 403)]
    [InlineData("GET", "/assignments/1/submissions", 2, "TEACHER", 403)]
    [InlineData("GET", "/assignments/1/submissions", 3, "STUDENT", 403)]
    [InlineData("POST", "/courses/1/enroll", 1, "TEACHER", 403)]
    [InlineData("POST", "/assignments/1/submit", 4, "STUDENT", 403)]
    [InlineData("POST", "/assignments/2/submit", 3, "STUDENT", 403)]
    [InlineData("POST", "/courses/1/assignments", 2, "TEACHER", 403)]
    public async Task AuthorizationMatrix(string method, string path, int? id, string role, int status)
    {
        using var client = Client(id, role);
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (path.EndsWith("/submit")) request.Content = JsonContent.Create(new { content = "work" });
        if (method == "POST" && path.EndsWith("/assignments")) request.Content = JsonContent.Create(new { title = "Hacked Assignment", due_date = DateTime.UtcNow.AddDays(1) });
        var response = await client.SendAsync(request);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.True((await Json(response)).GetProperty("error").TryGetProperty("requestId", out _));
    }

    [Fact]
    public async Task InvalidExpiredAndForgedTokensReturnExisting403Contract()
    {
        using var client = Client();
        foreach (var token in new[] { "invalid", Token(3, "STUDENT", DateTime.UtcNow.AddMinutes(-1)), Token(3, "STUDENT", secret: new string('x', 40)), Token(0, "STUDENT"), Token(3, "ADMIN") })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await client.GetAsync("/courses/enrolled");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("FORBIDDEN", (await Json(response)).GetProperty("error").GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task DuplicateEnrollmentAndSubmissionRemainSafeUnderConcurrency()
    {
        using var student = Client(3);
        var enrollments = await Task.WhenAll(student.PostAsync("/courses/2/enroll", null), student.PostAsync("/courses/2/enroll", null));
        Assert.Equal(new[] { 201, 409 }, enrollments.Select(x => (int)x.StatusCode).Order().ToArray());
        var submissions = await Task.WhenAll(student.PostAsJsonAsync("/assignments/1/submit", new { content = "A" }),
            student.PostAsJsonAsync("/assignments/1/submit", new { content = "B" }));
        Assert.Equal(new[] { 201, 409 }, submissions.Select(x => (int)x.StatusCode).Order().ToArray());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("999999999999")]
    public async Task InvalidIdsReturn400OnEveryParameterizedRoute(string id)
    {
        using var teacher = Client(1, "TEACHER");
        using var student = Client(3);
        var responses = new[] {
            await teacher.GetAsync($"/courses/{id}"), await student.PostAsync($"/courses/{id}/enroll", null),
            await teacher.GetAsync($"/courses/{id}/assignments"),
            await teacher.PostAsJsonAsync($"/courses/{id}/assignments", new { title = "Test", due_date = DateTime.UtcNow.AddDays(1) }),
            await student.PostAsJsonAsync($"/assignments/{id}/submit", new { content = "work" }),
            await teacher.GetAsync($"/assignments/{id}/submissions") };
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
    }

    [Fact]
    public async Task ValidationRejectsMissingMalformedUnknownAndExpiredInput()
    {
        using var teacher = Client(1, "TEACHER");
        using var student = Client(3);
        var responses = new[] {
            await teacher.PostAsync("/courses", null), await student.PostAsync("/assignments/1/submit", null),
            await teacher.PostAsJsonAsync("/courses", new { title = "ab" }),
            await teacher.PostAsJsonAsync("/courses", new { title = "Valid", teacher_id = 2 }),
            await student.PostAsJsonAsync("/courses/2/enroll", new { student_id = 4 }),
            await teacher.PostAsync("/courses", new StringContent("{bad", Encoding.UTF8, "application/json")),
            await teacher.PostAsJsonAsync("/courses/1/assignments", new { title = "Late", due_date = DateTime.UtcNow.AddDays(-1) }),
            await teacher.PostAsJsonAsync("/courses/1/assignments", new { title = "Missing" }) };
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        var assignment = await db.Assignments.FindAsync(1);
        assignment!.DueDate = DateTime.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await student.PostAsJsonAsync("/assignments/1/submit", new { content = "Late work" })).StatusCode);
    }

    [Fact]
    public async Task StudentOnlySeesOwnSubmission()
    {
        using var a = Client(3);
        using var b = Client(4);
        await b.PostAsync("/courses/1/enroll", null);
        await a.PostAsJsonAsync("/assignments/1/submit", new { content = "Private work" });
        var assignments = await Json(await b.GetAsync("/courses/1/assignments"));
        Assert.Empty(assignments[0].GetProperty("submissions").EnumerateArray());
    }

    [Fact]
    public async Task CourseDeletionCascadesAndStudentDeletionMatchesLegacyRestriction()
    {
        using var student = Client(3);
        await student.PostAsJsonAsync("/assignments/1/submit", new { content = "work" });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"User\" WHERE id=3"));
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Course\" WHERE id=1");
        Assert.False(await db.Assignments.AnyAsync(x => x.CourseId == 1));
        Assert.False(await db.Submissions.AnyAsync());
        Assert.False(await db.Enrollments.AnyAsync(x => x.CourseId == 1));
    }

    [Fact]
    public async Task HealthReadinessAndCorsWork()
    {
        using var client = Client();
        Assert.Equal("UP", (await Json(await client.GetAsync("/health"))).GetProperty("status").GetString());
        Assert.Equal("READY", (await Json(await client.GetAsync("/ready"))).GetProperty("status").GetString());
        using var request = new HttpRequestMessage(HttpMethod.Options, "/courses");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        var response = await client.SendAsync(request);
        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(response.Headers.Contains("X-Powered-By"));
    }

    [Fact]
    public async Task OversizedBodyIsRejected()
    {
        using var teacher = Client(1, "TEACHER");
        var response = await teacher.PostAsJsonAsync("/courses", new { title = "Large", description = new string('x', 11000) });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public void ModelHasNoUnrecordedSchemaChanges()
    {
        using var scope = factory.Services.CreateScope();
        Assert.False(scope.ServiceProvider.GetRequiredService<LmsDbContext>().Database.HasPendingModelChanges());
    }
}
