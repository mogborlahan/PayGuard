using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using PayGuard.Shared.Infrastructure;
using Xunit;

namespace PayGuard.Shared.Tests;

/// <summary>
/// P11-A regression tests: PostgreSQL rejects text containing NUL bytes (0x00) with
/// SQLSTATE 22021. Client-controlled strings (login identifiers etc.) can carry NULs,
/// turning user input into a 500. The interceptor strips NULs from every string
/// parameter of every EF command across all module contexts.
/// Uses real Npgsql ADO objects — the interceptor operates purely on the
/// System.Data.Common abstraction, so no database connection is required.
/// </summary>
public class NullByteSanitizingInterceptorTests
{
    private static readonly NullByteSanitizingInterceptor Interceptor = new();

    private static NpgsqlCommand MakeCommand(params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand("SELECT 1");
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private static CommandEventData MakeEventData() => null!; // replaced below

    [Fact]
    public void ReaderExecuting_StringParameterWithNul_IsStripped()
    {
        using var command = MakeCommand(("login", "tox\0ic@example.com"));

        Interceptor.ReaderExecuting(command, EventData(), new InterceptionResult<DbDataReader>());

        Assert.Equal("toxic@example.com", command.Parameters[0].Value);
    }

    [Fact]
    public void ReaderExecuting_StringWithoutNul_IsUntouched()
    {
        using var command = MakeCommand(("login", "clean@example.com"));

        Interceptor.ReaderExecuting(command, EventData(), new InterceptionResult<DbDataReader>());

        Assert.Equal("clean@example.com", command.Parameters[0].Value);
    }

    [Fact]
    public void ScalarExecuting_StripsNul()
    {
        using var command = MakeCommand(("v", "a\0b"));

        Interceptor.ScalarExecuting(command, EventData(), new InterceptionResult<object>());

        Assert.Equal("ab", command.Parameters[0].Value);
    }

    [Fact]
    public void NonQueryExecuting_StripsNul()
    {
        using var command = MakeCommand(("v", "x\0y"));

        Interceptor.NonQueryExecuting(command, EventData(), new InterceptionResult<int>());

        Assert.Equal("xy", command.Parameters[0].Value);
    }

    [Fact]
    public void AsyncVariants_StripsNul()
    {
        using var command = MakeCommand(("v", "x\0y"));

        Interceptor.ReaderExecutingAsync(command, EventData(), new InterceptionResult<DbDataReader>()).AsTask().GetAwaiter().GetResult();
        Assert.Equal("xy", command.Parameters[0].Value);
    }

    [Fact]
    public void NonStringParameters_AreIgnored()
    {
        using var command = MakeCommand(("n", 42), ("d", Guid.NewGuid()), ("nul", DBNull.Value), ("bin", new byte[] { 0, 1, 0 }));

        Interceptor.ReaderExecuting(command, EventData(), new InterceptionResult<DbDataReader>());

        Assert.Equal(42, command.Parameters[0].Value);
        Assert.Equal(DBNull.Value, command.Parameters[2].Value);
        // Binary data legitimately contains NUL bytes and must never be touched.
        Assert.Equal(new byte[] { 0, 1, 0 }, command.Parameters[3].Value);
    }

    [Fact]
    public void CleanIdentifier_StripsNulAndTrims()
    {
        Assert.Equal("clean", TextInputSanitizer.CleanIdentifier("cl\0ean "));
        Assert.Equal(string.Empty, TextInputSanitizer.CleanIdentifier(""));
        Assert.Null(TextInputSanitizer.CleanIdentifier(null!));
    }

    private static CommandEventData EventData() => null!;
}
