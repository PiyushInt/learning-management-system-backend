using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;

namespace Lms.Api.Infrastructure;

public sealed record Settings(string ConnectionString, string JwtSecret, TimeSpan TokenLifetime, string[] CorsOrigins, int LoginLimit, int RegisterLimit)
{
    public static Settings Read(IConfiguration config, IHostEnvironment environment)
    {
        var connection = config.GetConnectionString("Lms") ?? config["DATABASE_URL"]
            ?? throw new InvalidOperationException("Set DATABASE_URL or ConnectionStrings__Lms.");
        if (connection.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || connection.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(connection);
            var credentials = uri.UserInfo.Split(':', 2);
            var cs = new NpgsqlConnectionStringBuilder {
                Host = uri.Host, Port = uri.IsDefaultPort ? 5432 : uri.Port,
                Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
                Username = Uri.UnescapeDataString(credentials[0]),
                Password = credentials.Length == 2 ? Uri.UnescapeDataString(credentials[1]) : ""
            };
            foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                var key = Uri.UnescapeDataString(parts[0]);
                var value = parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : "";
                if (key == "schema") { if (value != "public") throw new InvalidOperationException("Only the public LMS schema is supported."); }
                else if (key == "sslmode") cs.SslMode = Enum.Parse<SslMode>(value, true);
                else throw new InvalidOperationException($"Unsupported DATABASE_URL option: {key}. Use ConnectionStrings__Lms for Npgsql options.");
            }
            connection = cs.ConnectionString;
        }
        var secret = config["JWT_SECRET"] ?? throw new InvalidOperationException("Set JWT_SECRET.");
        if (Encoding.UTF8.GetByteCount(secret) < 32)
            throw new InvalidOperationException("JWT_SECRET must contain at least 32 UTF-8 bytes.");
        var cors = (config["CORS_ORIGIN"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (environment.IsProduction() && cors.Length == 0)
            throw new InvalidOperationException("CORS_ORIGIN is required in production.");
        return new(connection, secret, Lifetime(config["JWT_EXPIRES_IN"] ?? "1d"), cors,
            Positive(config["RATE_LIMIT_LOGIN_MAX"], 5), Positive(config["RATE_LIMIT_REGISTER_MAX"], 10));
    }

    private static int Positive(string? value, int fallback) => value is null ? fallback :
        int.TryParse(value, out var number) && number > 0 ? number : throw new InvalidOperationException("Rate limits must be positive integers.");

    private static TimeSpan Lifetime(string value)
    {
        var match = Regex.Match(value, @"^(\d+(?:\.\d+)?)\s*(ms|s|m|h|d|w)?$");
        if (!match.Success) throw new InvalidOperationException("JWT_EXPIRES_IN must be a duration such as 1d or 12h.");
        var multiplier = match.Groups[2].Value switch { "s" => 1d, "m" => 60d, "h" => 3600d, "d" => 86400d, "w" => 604800d, _ => .001d };
        var seconds = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * multiplier;
        if (seconds < 1 || seconds > TimeSpan.MaxValue.TotalSeconds) throw new InvalidOperationException("JWT_EXPIRES_IN must be at least one second.");
        return TimeSpan.FromSeconds(seconds);
    }
}
