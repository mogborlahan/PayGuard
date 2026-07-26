using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Service for managing break-glass emergency access sessions (§5 — Fallback State Awareness).
/// Break-glass allows designated SuperAdmins to temporarily bypass normal system controls
/// (lockdown, adapter health checks, maker-checker thresholds) in emergencies.
/// All activations are time-limited, audited, and notified to all SuperAdmins.
/// </summary>
public class BreakGlassService
{
    private readonly AdminRepository _repository;
    private readonly ILogger<BreakGlassService> _logger;

    public BreakGlassService(
        AdminRepository repository,
        ILogger<BreakGlassService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <summary>
    /// Activates a new break-glass session for a specific system aspect.
    /// The session is time-limited (default 60 min, max 480 min) and tracked in the audit log.
    /// </summary>
    public async Task<Result<BreakGlassSessionResult>> ActivateAsync(
        ActivateBreakGlassCommand command)
    {
        if (!Enum.TryParse<BreakGlassAspect>(command.Aspect, true, out var aspect))
            return Result.Failure<BreakGlassSessionResult>(
                $"Invalid break-glass aspect '{command.Aspect}'. Valid values: {string.Join(", ", Enum.GetNames<BreakGlassAspect>())}");

        if (string.IsNullOrWhiteSpace(command.Reason))
            return Result.Failure<BreakGlassSessionResult>("A detailed reason is required for break-glass activation.");

        if (command.DurationMinutes < 15 || command.DurationMinutes > 480)
            return Result.Failure<BreakGlassSessionResult>("Duration must be between 15 and 480 minutes.");

        // Check if there's already an active session for this aspect
        if (await _repository.IsBreakGlassActiveForAspectAsync(aspect))
        {
            // Allow multiple sessions for the same aspect — the most recent one governs
            _logger.LogWarning(
                "Break-glass activation overlapping: aspect={Aspect}, actor={AdminId}",
                aspect, command.RequestedBy);
        }

        var session = new BreakGlassAccess(
            command.RequestedBy, aspect, command.Reason,
            command.DurationMinutes, command.IsDrill);

        await _repository.AddBreakGlassSessionAsync(session);

        _logger.LogWarning(
            "BREAK-GLASS ACTIVATED: aspect={Aspect}, actor={AdminId}, expires={ExpiresAt}, drill={IsDrill}, reason={Reason}",
            aspect, command.RequestedBy, session.ExpiresAt, command.IsDrill, command.Reason);

        return Result.Success(MapSession(session, "System"));
    }

    /// <summary>
    /// Revokes an active break-glass session before its natural expiry.
    /// </summary>
    public async Task<Result<BreakGlassSessionResult>> RevokeAsync(
        RevokeBreakGlassCommand command)
    {
        var session = await _repository.GetBreakGlassSessionByIdAsync(command.BreakGlassId);
        if (session is null)
            return Result.Failure<BreakGlassSessionResult>("Break-glass session not found.");

        var result = session.Revoke(command.RevokedBy, command.Reason);
        if (result.IsFailure)
            return Result.Failure<BreakGlassSessionResult>(result.Error!);

        await _repository.UpdateBreakGlassSessionAsync(session);

        _logger.LogWarning(
            "BREAK-GLASS REVOKED: session={SessionId}, aspect={Aspect}, revokedBy={AdminId}, reason={Reason}",
            command.BreakGlassId, session.Aspect, command.RevokedBy, command.Reason);

        return Result.Success(MapSession(session, "System"));
    }

    /// <summary>
    /// Returns all active break-glass sessions.
    /// </summary>
    public async Task<Result<IReadOnlyList<BreakGlassSessionResult>>> GetActiveSessionsAsync()
    {
        // Auto-expire stale sessions first
        await _repository.ExpireStaleBreakGlassSessionsAsync();

        var sessions = await _repository.GetActiveBreakGlassSessionsAsync();
        return Result.Success<IReadOnlyList<BreakGlassSessionResult>>(
            sessions.Select(s => MapSession(s, "System")).ToList());
    }

    /// <summary>
    /// Returns paginated history of all break-glass sessions.
    /// </summary>
    public async Task<Result<IReadOnlyList<BreakGlassSessionResult>>> GetAllSessionsAsync(
        int page = 1, int pageSize = 50)
    {
        var skip = (Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 200);
        var sessions = await _repository.GetAllBreakGlassSessionsAsync(skip, Math.Clamp(pageSize, 1, 200));
        return Result.Success<IReadOnlyList<BreakGlassSessionResult>>(
            sessions.Select(s => MapSession(s, "System")).ToList());
    }

    /// <summary>
    /// Checks if break-glass is currently active for a given aspect.
    /// Used by middleware/controllers to bypass normal controls.
    /// </summary>
    public async Task<bool> IsActiveForAspectAsync(BreakGlassAspect aspect)
    {
        return await _repository.IsBreakGlassActiveForAspectAsync(aspect);
    }

    /// <summary>
    /// Gets the count of active break-glass sessions.
    /// </summary>
    public async Task<int> GetActiveSessionCountAsync()
    {
        await _repository.ExpireStaleBreakGlassSessionsAsync();
        var sessions = await _repository.GetActiveBreakGlassSessionsAsync();
        return sessions.Count;
    }

    private static BreakGlassSessionResult MapSession(BreakGlassAccess s, string actorName) => new(
        s.Id, actorName, s.Aspect.ToString(), s.Reason, s.Status.ToString(),
        s.ExpiresAt, s.CreatedAt, s.IsActive(), s.IsDrill,
        s.RevokedBy, s.RevocationReason, s.ResolvedAt);
}
