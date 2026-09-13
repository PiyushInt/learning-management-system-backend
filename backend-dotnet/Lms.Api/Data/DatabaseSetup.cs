using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Lms.Api.Data;

public static class DatabaseSetup
{
    public static async Task Run(LmsDbContext db, bool baseline)
    {
        await db.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        // Explicit commands only: serving requests never modifies database structure.
        await using var command = new NpgsqlCommand("SELECT to_regclass('public.\"User\"') IS NOT NULL", connection);
        var exists = (bool)(await command.ExecuteScalarAsync())!;
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        if (!baseline)
        {
            if (exists && applied.Length == 0)
                throw new InvalidOperationException("Existing LMS tables found. Back up and inspect this database, then run --baseline before --migrate.");
            await db.Database.MigrateAsync();
            // The initial migration creates native enums through SQL to retain Prisma's order.
            // Refresh Npgsql's type cache before any context reuses this data source.
            await connection.ReloadTypesAsync();
            Console.WriteLine("Database migrations applied.");
            return;
        }
        if (!exists) throw new InvalidOperationException("No existing LMS database found. Use --migrate to initialize a fresh database.");
        var initialMigration = db.Database.GetMigrations().First();
        if (applied.Contains(initialMigration)) { Console.WriteLine("Database already adopted by EF Core."); return; }
        if (applied.Length != 0) throw new InvalidOperationException("Unexpected EF migration history; inspect the database before adoption.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        // Prevent writes/DDL while validating the schema and recording its baseline.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE \"User\", \"Course\", \"Enrollment\", \"Assignment\", \"Submission\" IN SHARE ROW EXCLUSIVE MODE");
        using var stream = typeof(DatabaseSetup).Assembly.GetManifestResourceStream("Lms.Api.Data.ValidateBaseline.sql")!;
        using var reader = new StreamReader(stream);
        await db.Database.ExecuteSqlRawAsync(await reader.ReadToEndAsync());
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript());
        await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(initialMigration, ProductInfo.GetVersion())));
        await transaction.CommitAsync();
        Console.WriteLine("Existing database verified and adopted. No LMS rows or columns were changed. EF Core now owns future migrations.");
    }
}
