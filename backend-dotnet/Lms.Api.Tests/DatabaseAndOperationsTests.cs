using System.Net;
using System.Net.Http.Json;
using Lms.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Lms.Api.Tests;

public class LegacyApiFactory : ApiFactory { public override bool LegacySchema => true; }

public class DatabaseAdoptionTests(LegacyApiFactory factory) : IClassFixture<LegacyApiFactory>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await factory.Reset();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LmsDbContext>().Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"__EFMigrationsHistory\"");
    }
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AdoptsRealPrismaMigrationsWithoutChangingAccountsOrData()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSetup.Run(db, baseline: false));
        await DatabaseSetup.Run(db, baseline: true);
        Assert.Single(await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(4, await db.Users.CountAsync());
        Assert.Equal(ApiFactory.LegacyHash, (await db.Users.FindAsync(1))!.PasswordHash);
        await DatabaseSetup.Run(db, baseline: true); // idempotent
        await DatabaseSetup.Run(db, baseline: false);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/auth/login", new { email = "ta@test.com", password = "LegacyPassword123!" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        response = await client.PostAsJsonAsync("/auth/register", new { name = "After migration", email = "migrated@test.com", password = "Password123", role = "STUDENT" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(5, await db.Users.CountAsync());
    }

    [Fact]
    public async Task AdoptionRejectsKnownForeignKeyDriftWithoutRecordingHistory()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Submission\" DROP CONSTRAINT \"Submission_student_id_fkey\"; ALTER TABLE \"Submission\" ADD CONSTRAINT \"Submission_student_id_fkey\" FOREIGN KEY (student_id) REFERENCES \"User\"(id) ON UPDATE CASCADE ON DELETE CASCADE");
        try
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => DatabaseSetup.Run(db, baseline: true));
            Assert.Contains("baseline key mismatch", error.MessageText);
            Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(4, await db.Users.CountAsync());
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Submission\" DROP CONSTRAINT \"Submission_student_id_fkey\"; ALTER TABLE \"Submission\" ADD CONSTRAINT \"Submission_student_id_fkey\" FOREIGN KEY (student_id) REFERENCES \"User\"(id) ON UPDATE CASCADE ON DELETE RESTRICT");
        }
    }
}

public class OperationsTests
{
    [Fact]
    public async Task RateLimitsLoginAndRegistrationSeparately()
    {
        var factory = new ApiFactory { LoginLimit = 2, RegisterLimit = 2 };
        await factory.InitializeAsync();
        try
        {
            using var client = factory.CreateClient();
            for (var i = 0; i < 2; i++)
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/auth/login", new { email = "missing@test.com", password = "password" })).StatusCode);
            var limited = await client.PostAsJsonAsync("/auth/login", new { email = "missing@test.com", password = "password" });
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Contains("TOO_MANY_REQUESTS", await limited.Content.ReadAsStringAsync());
            Assert.True(limited.Headers.Contains("Retry-After"));
            for (var i = 0; i < 2; i++)
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/auth/register", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/auth/register", new { })).StatusCode);
        }
        finally { await ((IAsyncLifetime)factory).DisposeAsync(); }
    }

    private sealed class UnreachableFactory : ApiFactory
    {
        public override string ConnectionString => new NpgsqlConnectionStringBuilder(base.ConnectionString) { Port = 1, Timeout = 1 }.ConnectionString;
    }

    [Fact]
    public async Task LivenessSurvivesDatabaseOutageWhileReadinessFails()
    {
        await using var factory = new UnreachableFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        var response = await client.GetAsync("/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("UNAVAILABLE", await response.Content.ReadAsStringAsync());
    }
}
