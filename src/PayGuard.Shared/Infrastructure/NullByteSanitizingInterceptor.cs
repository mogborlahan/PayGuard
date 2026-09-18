using System.Data.Common;
using System.Text;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PayGuard.Shared.Infrastructure;

/// <summary>
/// P11 real bug A (docs/operations/ERROR_EVENTS_TRIAGE.md): PostgreSQL rejects text containing NUL
/// bytes (0x00) with SQLSTATE 22021 ("invalid byte sequence for encoding UTF8"), and
/// a single such value poisons the whole command. Client-controlled strings (login
/// identifiers, user-agent headers, note fields) can carry NULs, turning user input
/// into a 500 — the 09-05 login incident fired exactly this from
/// AuthService.LoginAsync's FindByEmailAsync parameter.
///
/// This interceptor strips NUL bytes from every string parameter of every EF command
/// across all module contexts, so no single boundary can be forgotten. Legitimate
/// application text never contains NUL — they only arrive from malformed or
/// malicious input, and stripping them (rather than 500-ing) matches how the
/// database itself treats NUL: illegal in text, meaningless as content.
/// </summary>
public sealed class NullByteSanitizingInterceptor : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Sanitize(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Sanitize(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        Sanitize(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Sanitize(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Sanitize(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Sanitize(command);
        return ValueTask.FromResult(result);
    }

    private static void Sanitize(DbCommand command)
    {
        if (command.Parameters.Count == 0)
            return;

        foreach (DbParameter parameter in command.Parameters)
        {
            if (parameter.Value is string value && value.Contains('\0'))
            {
                parameter.Value = value.Replace("\0", string.Empty);
            }
            else if (parameter.Value is object[] array)
            {
                // EF string[] parameters (e.g. PostgreSQL unnest arrays) arrive boxed.
                var changed = false;
                for (var i = 0; i < array.Length; i++)
                {
                    if (array[i] is string s && s.Contains('\0'))
                    {
                        array[i] = s.Replace("\0", string.Empty);
                        changed = true;
                    }
                }
                if (changed)
                    parameter.Value = array;
            }
        }
    }
}

/// <summary>Shared string-boundary guard: strips NUL bytes (and trims) a
/// client-supplied identifier before it is used for lookups or persistence.
/// The interceptor is the safety net; this keeps the domain value itself clean
/// so Redis keys, audit strings and logs never carry NUL either.</summary>
public static class TextInputSanitizer
{
    public static string CleanIdentifier(string value) =>
        string.IsNullOrEmpty(value) ? value : value.Replace("\0", string.Empty).Trim();
}
