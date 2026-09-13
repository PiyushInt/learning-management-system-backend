using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Lms.Api.Contracts;
using Lms.Api.Data;
using Lms.Api.Infrastructure;
using Lms.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Lms.Api.Services;

public sealed class AuthService(LmsDbContext db, Settings settings)
{
    public async Task<object> Register(RegisterRequest request, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(x => x.Email == request.Email, ct))
            throw new ApiException(409, "EMAIL_ALREADY_EXISTS", "Email already in use.");
        var user = new User { Name = request.Name, Email = request.Email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12), Role = Enum.Parse<Role>(request.Role) };
        db.Users.Add(user);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { throw new ApiException(409, "EMAIL_ALREADY_EXISTS", "Email already in use."); }
        return new { message = "User registered successfully", token = Token(user), user = Responses.User(user) };
    }

    public async Task<object> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Email == request.Email, ct);
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            throw new ApiException(401, "INVALID_CREDENTIALS", "Invalid email or password.");
        return new { message = "Login successful", token = Token(user), user = Responses.User(user) };
    }

    private string Token(User user)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(claims: [new Claim("id", user.Id.ToString(), ClaimValueTypes.Integer32),
            new Claim("role", user.Role.ToString()), new Claim("iat", new DateTimeOffset(now).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)],
            expires: now.Add(settings.TokenLifetime),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.JwtSecret)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
