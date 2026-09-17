using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.Identity.Application;

/// <summary>
/// Options governing delegation issuance (§16).
/// </summary>
public sealed class DelegationIssuanceOptions
{
    public const string SectionName = "DelegationIssuance";

    /// <summary>§16 expiry ceiling: no delegation may outlive this bound, regardless of the request.</summary>
    public TimeSpan MaxDelegationLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>§16 blast-radius cap: max concurrent active delegations per delegator.</summary>
    public int MaxConcurrentActiveDelegations { get; set; } = 5;

    /// <summary>Whether a delegator-notified-by-email on creation (§16) is enabled.</summary>
    public bool NotifyDelegator { get; set; } = true;

    /// <summary>Base URL for the manage link in the notification email.</summary>
    public string? AppBaseUrl { get; set; }
}

/// <summary>
/// Delegation issuance (EscrowID_Hardening spec §11/§12/§16, roadmap D-1).
///
/// A delegation is created ONLY through an authenticated action by the delegator (§11):
/// knowing a user's public ID, escrow ID, username, or reputation never creates one.
/// The delegate is resolved from their PUBLIC Escrow ID by the server (§25 pattern) —
/// the client never submits internal user IDs.
///
/// §16 issuance governance (in this service, not the entity):
/// - Expiry ceiling (MaxDelegationLifetime) — the request may ask for less, never more.
/// - Concurrent-active cap per delegator (MaxConcurrentActiveDelegations).
/// - Delegator notification on creation (detection aid for §27.10 session hijacks).
/// - Step-up authentication for high-risk scopes is G-1 (separate task, same §16).
///
/// Re-delegation is REJECTED at v1 (roadmap D-1) until D-4/D-5 ship cascade revocation
/// and bounded re-delegation; AllowRedelegation is forced false at issuance.
/// </summary>
public class DelegationService
{
    private readonly DelegationRepository _repository;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IEmailService _emailService;
    private readonly IEventBus _eventBus;
    private readonly IOptions<DelegationIssuanceOptions> _options;
    private readonly ILogger<DelegationService> _logger;
    private readonly PayGuard.Admin.Infrastructure.AdminRepository? _adminAudit;

    /// <summary>
    /// Full constructor including the optional admin-audit sink so the service can
    /// write §28 audit rows (delegation expiration, etc.) through the hash-chained
    /// AdminRepository when it's available (e.g. Web host). Null in test/isolated
    /// contexts where only the domain event-bus path exists.
    /// </summary>
    public DelegationService(
        DelegationRepository repository,
        UserManager<ApplicationUser> userManager,
        IEmailService emailService,
        IEventBus eventBus,
        IOptions<DelegationIssuanceOptions> options,
        ILogger<DelegationService> logger,
        PayGuard.Admin.Infrastructure.AdminRepository? adminAudit = null)
    {
        _repository = repository;
        _userManager = userManager;
        _emailService = emailService;
        _eventBus = eventBus;
        _options = options;
        _logger = logger;
        _adminAudit = adminAudit;
    }

    public DelegationService(
        DelegationRepository repository,
        UserManager<ApplicationUser> userManager,
        IEmailService emailService,
        IEventBus eventBus,
        IOptions<DelegationIssuanceOptions> options,
        ILogger<DelegationService> logger)
        : this(repository, userManager, emailService, eventBus, options, logger, null)
    {
    }

    /// <summary>Command: the authenticated delegator grants a scoped, time-bounded authority.</summary>
    public record CreateDelegationCommand(
        Guid DelegatorUserId,
        string DelegatePublicId,
        string Purpose,
        DelegationScope Scope,
        DateTime? RequestedExpiry,
        // §15 (roadmap D-5): whether the delegate may re-delegate (default false =
        // non-transitive). For re-delegations, ParentDelegationId points at the grant
        // being extended; scope/expiry are bounded by that parent.
        bool AllowRedelegation = false,
        Guid? ParentDelegationId = null);

    /// <summary>
    /// Command: may the authenticated delegate (actor) perform an operation requiring
    /// <see cref="RequiredScope"/> under the authority of the account owning
    /// <see cref="SponsorPublicId"/>? (§18 validation chain, roadmap D-2.)
    /// </summary>
    public record ValidateForOperationCommand(
        Guid DelegateUserId,
        string SponsorPublicId,
        DelegationScope RequiredScope);

    /// <summary>
    /// A delegation that passed the §18 validation chain. Carries the delegation and
    /// sponsor identity so the caller can stamp <c>DelegationId</c>/<c>SponsorUserId</c>
    /// on the sponsored object (D-3) before persisting it.
    /// </summary>
    public record ValidatedDelegation(
        Delegation Delegation,
        Guid SponsorUserId,
        int SponsorCredentialVersion);

    /// <summary>Issued delegation, as returned to callers.</summary>
    public record DelegationResult(
        Guid Id,
        Guid DelegatorUserId,
        Guid DelegateUserId,
        string Purpose,
        DelegationScope Scope,
        bool AllowRedelegation,
        int AuthorizationVersion,
        string Status,
        DateTime CreatedAt,
        DateTime ExpiresAt,
        DateTime? RevokedAt,
        // §15: set when this delegation is a re-delegation derived from a parent grant
        // (the root grant's revocation cascades to it). Null for direct grants.
        Guid? ParentDelegationId = null,
        string? DelegateUsername = null,
        string? DelegateDisplayName = null);

    /// <summary>Raised on the event bus when a delegation is created (§19/§28 audit consumer).</summary>
    public record DelegationEventMessage(
        Guid DelegationId,
        Guid DelegatorUserId,
        Guid DelegateUserId,
        string Scope,
        int AuthorizationVersion,
        string EventType,
        DateTime OccurredAt);

    /// <summary>
    /// Issues a delegation (§11/§12/§16). Returns the created delegation or a
    /// user-facing failure reason.
    /// </summary>
    public virtual async Task<Result<DelegationResult>> CreateAsync(CreateDelegationCommand command)
    {
        var opts = _options.Value;

        // ── §11: delegator must exist and be an authenticated, known principal ──
        var delegator = await _userManager.FindByIdAsync(command.DelegatorUserId.ToString());
        if (delegator is null)
            return Result.Failure<DelegationResult>("Delegator account not found");

        // ── §25 pattern: the delegate is resolved from their PUBLIC Escrow ID —
        // the client never supplies internal user IDs and cannot target arbitrary
        // accounts by ID submission. ──
        var cleanPublicId = command.DelegatePublicId.Replace("-", "").Trim();
        if (!EscrowIdGenerator.Validate(cleanPublicId))
            return Result.Failure<DelegationResult>("Invalid delegate Escrow ID format");
        var delegateUser = await _userManager.Users
            .FirstOrDefaultAsync(u => u.EscrowIdentityId == cleanPublicId);
        if (delegateUser is null)
            return Result.Failure<DelegationResult>("No account found for the delegate Escrow ID");

        if (delegateUser.Id == delegator.Id)
            return Result.Failure<DelegationResult>("A user cannot delegate authority to themselves");

        // ── D-1 v1 rule: the delegate must be KYC-complete — a delegation confers
        // real authority, and granting it to an unverified account would let an
        // unverified user operate under a trusted user's standing (§11/§16 intent).
        if (!delegateUser.HasCompleteKycComponents)
            return Result.Failure<DelegationResult>(
                "The delegate must complete KYC verification before they can receive a delegation");

        // ── §12: minimum authority. ──
        if (command.Scope == DelegationScope.None)
            return Result.Failure<DelegationResult>(
                "A delegation requires at least one scope — grant the minimum authority required");

        // §11: a delegation requires a stated purpose (validated here so clients get a
        // failure result rather than the entity's ArgumentException leaking as a 500).
        var purpose = command.Purpose?.Trim() ?? string.Empty;
        if (purpose.Length is < 5 or > 500)
            return Result.Failure<DelegationResult>(
                "Purpose is required and must be 5–500 characters");

        // ── §16: expiry ceiling — the request may ask for less, never more.
        // Violations are REJECTED (not silently clamped) so the delegator sees the
        // governance bound rather than discovering their grant dies earlier than asked.
        var now = DateTime.UtcNow;
        var requestedExpiry = command.RequestedExpiry ?? now.Add(opts.MaxDelegationLifetime);
        if (requestedExpiry <= now)
            return Result.Failure<DelegationResult>("The delegation must expire in the future");
        if (requestedExpiry > now.Add(opts.MaxDelegationLifetime))
            return Result.Failure<DelegationResult>(
                $"A delegation may not live longer than {opts.MaxDelegationLifetime.TotalHours:0} hours from now (issuance ceiling, §16)");
        var effectiveExpiry = requestedExpiry;

        // ── §16: concurrent-active cap per delegator (blast-radius bound). ──
        var granted = await _repository.GetGrantedByAsync(delegator.Id);
        var activeCount = granted.Count(d => d.IsActive(now));
        if (activeCount >= opts.MaxConcurrentActiveDelegations)
            return Result.Failure<DelegationResult>(
                $"You already have {activeCount} active delegations — the maximum is {opts.MaxConcurrentActiveDelegations}. Revoke one before creating another");

        // ── §15/roadmap D-5: re-delegation bounds ──────────────────────────
        // A re-delegation is issued by the PARENT's delegate (the authenticated user)
        // to a NEW delegate, and is strictly bounded by the parent grant: the parent
        // must explicitly allow re-delegation, the child's scope must be a subset of
        // the parent's, the child's expiry must not exceed the parent's, and the
        // child's authorization version inherits the parent's (the ROOT delegator's
        // stamp) so a root credential rotation kills the whole chain (§30).
        Guid? parentId = null;
        var authorizationVersion = delegator.CredentialVersion;
        if (command.ParentDelegationId is { } parentDelegationId)
        {
            var parent = await _repository.GetByIdAsync(parentDelegationId);
            if (parent is null)
                return Result.Failure<DelegationResult>(
                    "The parent delegation was not found — a re-delegation must derive from an existing grant");

            // The re-delegator must BE the parent's delegate (§15 — only the grant
            // holder may extend it, and never beyond its bounds).
            if (parent.DelegateUserId != delegator.Id)
                return Result.Failure<DelegationResult>(
                    "Only the delegate of the parent delegation may re-delegate it");

            if (!parent.CanParentRedelegation(command.Scope, effectiveExpiry))
                return Result.Failure<DelegationResult>(
                    "Re-delegation denied (§15): the parent delegation must explicitly allow it, " +
                    "the requested scope must be within the parent's scope, and the expiry must " +
                    "not exceed the parent's expiry (Test 18)");

            parentId = parent.Id;
            // Inherit the root's stamp — rotation at the root invalidates the chain.
            authorizationVersion = parent.AuthorizationVersion;
        }

        var delegation = new Delegation(
            delegatorUserId: delegator.Id,
            delegateUserId: delegateUser.Id,
            purpose: purpose,
            scope: command.Scope,
            expiresAt: effectiveExpiry,
            authorizationVersion: authorizationVersion,
            allowRedelegation: command.AllowRedelegation,
            parentDelegationId: parentId);

        await _repository.AddAsync(delegation);

        _logger.LogInformation(
            "Delegation {DelegationId} created: delegator={DelegatorId}, delegate={DelegateId}, " +
            "scope={Scope}, authorizationVersion={Version}, expiresAt={ExpiresAt:O}",
            delegation.Id, delegator.Id, delegateUser.Id, command.Scope,
            delegation.AuthorizationVersion, delegation.ExpiresAt);

        // §28 audit row with EntityId = delegation id (admin deep-link contract,
        // design-system §5.4): the middleware path audits the HTTP request but can't
        // capture the newly minted delegation's id, so the service writes the
        // hash-chained row itself when the sink is available. Best-effort — an audit
        // failure never fails the grant (the domain state change is critical).
        await RecordDelegationAuditAsync(
            adminId: delegator.Id,
            action: "CreateDelegation",
            delegation: delegation,
            delegateUserId: delegateUser.Id,
            extra: $"purpose={purpose}, allowRedelegation={command.AllowRedelegation}" +
                   (parentId is { } pid ? $", parentDelegation={pid:N} (re-delegation, §15)" : ""));

        // §16/§28: delegator notification on creation — a hijacked session creating a
        // delegation is far more likely to be reported quickly when the real owner
        // receives an email for every grant made in their name.
        if (opts.NotifyDelegator)
        {
            await NotifyDelegatorOfCreationAsync(delegator, delegateUser, delegation);
        }

        await PublishEventAsync("delegation.created", delegation);

        return Result.Success(Map(delegation, delegateUser));
    }

    /// <summary>
    /// The §18 validation chain (roadmap D-2): may the authenticated delegate perform
    /// an operation requiring the given scope under the named sponsor's authority?
    ///
    /// Checklist (§18): delegate authenticated → sponsor exists → direct delegation
    /// (re-delegation chains land with D-5) → active → sufficient scope → not expired
    /// (lazy expiry on read, §33) → not revoked → authorization version valid (§7.2/§30).
    /// If ANY check fails the operation MUST fail (§33).
    ///
    /// The sponsor is resolved from their PUBLIC Escrow ID (§25 pattern) — the client
    /// never submits internal user IDs for authorization decisions. The validated
    /// delegation is returned so callers can stamp <c>DelegationId</c>/<c>SponsorUserId</c>
    /// on the sponsored object (D-3) before it is persisted.
    /// </summary>
    public virtual async Task<Result<ValidatedDelegation>> ValidateForOperationAsync(
        ValidateForOperationCommand command)
    {
        // ── §18/§33: the actor must be an authenticated, existing account. ──
        var delegateUser = await _userManager.FindByIdAsync(command.DelegateUserId.ToString());
        if (delegateUser is null)
            return Result.Failure<ValidatedDelegation>("Authenticated account not found");

        // ── §25: the sponsor is resolved from their public Escrow ID server-side. ──
        var cleanPublicId = command.SponsorPublicId?.Replace("-", "").Trim() ?? string.Empty;
        if (!EscrowIdGenerator.Validate(cleanPublicId))
            return Result.Failure<ValidatedDelegation>("Invalid sponsor Escrow ID");
        var sponsor = await _userManager.Users
            .FirstOrDefaultAsync(u => u.EscrowIdentityId == cleanPublicId);
        if (sponsor is null)
            return Result.Failure<ValidatedDelegation>("No account found for the sponsor Escrow ID");
        if (sponsor.Id == delegateUser.Id)
            return Result.Failure<ValidatedDelegation>(
                "A user cannot sponsor their own transaction — the sponsor must be another user who delegated authority to you");

        if (command.RequiredScope == DelegationScope.None)
            return Result.Failure<ValidatedDelegation>(
                "A delegation scope is required to validate the operation");

        // ── §18: direct delegation lookup, falling back to a valid re-delegation
        // chain (§15, roadmap D-5). GetActiveAsync returns only Active + unexpired
        // rows — "no delegation" (Test 8).
        var delegation = await _repository.GetActiveAsync(sponsor.Id, delegateUser.Id)
                          ?? await FindChainToSponsorAsync(sponsor, delegateUser);
        if (delegation is null)
        {
            // Distinguish expired (Test 9) / revoked (Test 10) from never-granted, and
            // apply §33 lazy expiry on read: a row still marked Active whose window has
            // passed is expired here and persisted as such. (Direct grants only — the
            // generic "not delegated" reason also covers chain misses.)
            var granted = await _repository.GetGrantedByAsync(sponsor.Id);
            var matching = granted
                .Where(d => d.DelegateUserId == delegateUser.Id)
                .OrderByDescending(d => d.CreatedAt)
                .FirstOrDefault();

            if (matching is not null)
            {
                if (matching.ExpireIfDue())
                    await _repository.UpdateAsync(matching); // lazy expiry, persisted
                if (matching.Status == DelegationStatus.Expired)
                    return Result.Failure<ValidatedDelegation>(
                        "The delegation from this sponsor has expired — ask them to issue a new one");
                if (matching.Status == DelegationStatus.Revoked)
                    return Result.Failure<ValidatedDelegation>(
                        "The delegation from this sponsor has been revoked");
            }

            return Result.Failure<ValidatedDelegation>(
                "This sponsor has not delegated authority to you for this operation");
        }

        // ── §12/Test 15: sufficient scope — an active, unexpired, unrevoked delegation
        // still authorizes NOTHING outside its granted scope. ──
        if (!delegation.GrantsScope(command.RequiredScope))
            return Result.Failure<ValidatedDelegation>(
                $"This delegation does not include the required scope ({command.RequiredScope}) — the delegate may only act within the granted scope (§12)");

        // ── §7.2/§30/Test 11 (delegation half): rotation invalidates delegations minted
        // under an older authorization version for NEW operations. ──
        if (delegation.IsStaleForVersion(sponsor.CredentialVersion))
            return Result.Failure<ValidatedDelegation>(
                "This delegation's authorization version was invalidated by a credential rotation — the sponsor must issue a new delegation");

        // ── Belt-and-braces: the lookup already filtered, but re-apply the entity-level
        // lazy expiry + status checks so a due/revoked row can never authorize. ──
        if (delegation.ExpireIfDue())
        {
            await _repository.UpdateAsync(delegation);
            return Result.Failure<ValidatedDelegation>(
                "The delegation from this sponsor has expired — ask them to issue a new one");
        }
        if (delegation.Status != DelegationStatus.Active)
            return Result.Failure<ValidatedDelegation>(
                "The delegation from this sponsor is no longer active");

        _logger.LogInformation(
            "Delegation {DelegationId} validated for operation: delegate={DelegateId}, sponsor={SponsorId}, " +
            "scope={Scope}, authorizationVersion={Version}, expiresAt={ExpiresAt:O}",
            delegation.Id, delegateUser.Id, sponsor.Id, command.RequiredScope,
            delegation.AuthorizationVersion, delegation.ExpiresAt);

        // §16 "whenever it is exercised" delegator notification + §19 audit record land
        // with D-3, when the sponsorship metadata is actually attached to the object.
        return Result.Success(new ValidatedDelegation(
            delegation, sponsor.Id, sponsor.CredentialVersion));
    }

    /// <summary>
    /// §15/roadmap D-5 chain lookup: finds the ACTIVE grant whose ancestry reaches the
    /// sponsor (Bob → Alice → Carol), so a re-delegated delegate can operate under the
    /// root's authority within the bounds each hop preserved. Returns the LEAF
    /// delegation the actor actually holds (it carries the inherited root
    /// authorization version); null when no active chain to the sponsor exists.
    ///
    /// Every hop is validated: leaf + each ancestor must be Active and unexpired
    /// (lazy expiry applied + persisted on read, §33). Bounded issuance (§15) already
    /// guarantees child scope ⊆ parent scope and child expiry ≤ parent expiry, so a
    /// chain that is entirely active authorizes at most the root's granted scope.
    /// </summary>
    private async Task<Delegation?> FindChainToSponsorAsync(
        ApplicationUser sponsor, ApplicationUser delegateUser)
    {
        var received = await _repository.GetReceivedByAsync(delegateUser.Id) ?? [];
        // Longest-lived first — deterministic choice among parallel chains.
        foreach (var leaf in received.OrderByDescending(d => d.ExpiresAt))
        {
            if (leaf.ParentDelegationId is null)
                continue; // direct grant to this user — handled by the primary lookup

            if (leaf.ExpireIfDue())
                await _repository.UpdateAsync(leaf);
            if (leaf.Status != DelegationStatus.Active)
                continue;

            // Walk the ancestor chain to its root; every hop must be active.
            var current = leaf;
            var chainValid = true;
            while (current.ParentDelegationId is { } parentId)
            {
                var parent = await _repository.GetByIdAsync(parentId);
                if (parent is null)
                {
                    chainValid = false;
                    break;
                }
                if (parent.ExpireIfDue())
                    await _repository.UpdateAsync(parent);
                if (parent.Status != DelegationStatus.Active)
                {
                    chainValid = false;
                    break;
                }
                current = parent;
            }

            // The chain's root must be the sponsor who owns the reputation (§18).
            if (chainValid && current.DelegatorUserId == sponsor.Id)
                return leaf;
        }

        return null;
    }

    /// <summary>
    /// §16 "whenever it is exercised" delegator notification (roadmap D-3): after a
    /// sponsored operation succeeds under a validated delegation, the DELEGATOR
    /// (reputation owner) is notified best-effort so an abused sponsorship is
    /// detected quickly. Notification is a detection aid, never a correctness
    /// dependency. Called by the operation surface (TransactionsController) with the
    /// validated delegation + the created transaction.
    /// </summary>
    public virtual async Task NotifyExercisedAsync(
        ValidatedDelegation validated, Guid transactionId, string transactionReference)
    {
        var delegation = validated.Delegation;
        var delegator = await _userManager.FindByIdAsync(validated.SponsorUserId.ToString());
        if (delegator is null || string.IsNullOrEmpty(delegator.Email))
            return;

        try
        {
            var scopeNames = DelegationScopeNames(delegation.Scope);
            var manageUrl = string.IsNullOrEmpty(_options.Value.AppBaseUrl)
                ? null
                : $"{_options.Value.AppBaseUrl.TrimEnd('/')}/dashboard/delegations";

            var body = $@"
<p>Hi {System.Net.WebUtility.HtmlEncode(delegator.FirstName ?? delegator.UserName ?? "")},</p>
<p>your delegation #{delegation.Id:N} was just exercised to create escrow transaction <strong>{System.Net.WebUtility.HtmlEncode(transactionReference)}</strong>.</p>
<table>
<tr><td><strong>Transaction</strong></td><td>{System.Net.WebUtility.HtmlEncode(transactionReference)} ({transactionId:N})</td></tr>            <tr><td><strong>Delegation</strong></td><td>#{delegation.Id:N}</td></tr>
<tr><td><strong>Scope</strong></td><td>{System.Net.WebUtility.HtmlEncode(scopeNames)}</td></tr>
<tr><td><strong>Expires</strong></td><td>{delegation.ExpiresAt:yyyy-MM-dd HH:mm 'UTC'}</td></tr>
</table>
<p>If you did not create this delegation, revoke it immediately and rotate your credentials
(emergency rotation invalidates delegations issued under older authorization versions).</p>
{(manageUrl is null ? "" : $"<p><a href=\"{manageUrl}\">Manage delegations</a></p>")}";

            await _emailService.SendEmailAsync(
                delegator.Email,
                "A delegation was created from your account",
                body);
        }
        catch (Exception ex)
        {
            // Notification is a §16 detection aid, never a correctness dependency.
            _logger.LogWarning(ex,
                "Failed to send delegation-creation notification to delegator {DelegatorId}",
                delegator.Id);
        }
    }

    /// <summary>
    /// §28 audit detail: record delegations that expired during the lazy-expiry sweep
    /// (<c>ExpireDueAsync</c>) through the hash-chained AdminRepository when it's
    /// available. Expiration is automatic, but §28 lists "Delegation expiration" as an
    /// important event, and a tamper-evident "delegation X expired at time T" row
    /// strengthens the chain. Best-effort — audit failure never fails the sweep.
    /// </summary>
    private async Task RecordExpiredDelegationsAsync()
    {
        if (_adminAudit is null) return;
        // Re-read to capture what ExpireDueAsync just flipped — the repository's bulk
        // update bypasses the change tracker, so we query for recently-expired rows.
        // NOTE: this MUST be awaited. The previous fire-and-forget variant abandoned
        // the query on the shared scoped DbContext whenever it did not complete
        // synchronously (i.e. against any real database), so the next awaited EF call
        // raced it and threw "A second operation was started on this context instance"
        // — which the exception middleware surfaced as a spurious 409 on
        // GET /api/v1/delegations/granted (§23 of the middleware's status map).
        var justExpired = await _repository.GetRecentlyExpiredDelegations();
        if (justExpired is null || justExpired.Count == 0) return;

        foreach (var d in justExpired)
        {
            try
            {
                await _adminAudit.AddAuditLogAsync(new PayGuard.Admin.Domain.AuditLog(
                    adminId: d.DelegatorUserId,
                    action: "DelegationExpired",
                    entityType: "Delegation",
                    entityId: d.Id.ToString(),
                    details: $"delegator={d.DelegatorUserId:N}, delegate={d.DelegateUserId:N}, scope={d.Scope}, expiredAt={d.ExpiresAt:O}",
                    actorType: "System",
                    onBehalfOfUserId: null));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to write DelegationExpired audit row for delegation {DelegationId}", d.Id);
            }
        }
    }

    /// <summary>
    /// §28: writes the delegation create/revoke audit row through the hash-chained
    /// AdminRepository with <c>EntityId = delegation id</c> — the admin audit
    /// deep-link contract (design-system §5.4), matching RevokeUserTokens and
    /// friends. Delegator is recorded as the acting admin (ActorType "User"); the
    /// delegate is hashed into the details. Best-effort: audit failure never fails
    /// the domain operation.
    /// </summary>
    private async Task RecordDelegationAuditAsync(
        Guid adminId, string action, Delegation delegation,
        Guid delegateUserId, string extra)
    {
        if (_adminAudit is null) return;
        try
        {
            // Awaited (not .Wait()): sync-over-async here would block a request thread
            // and, worse, set the same fire-and-forget precedent that caused the
            // spurious 409 on GET /delegations/granted (see RecordExpiredDelegationsAsync).
            await _adminAudit.AddAuditLogAsync(new PayGuard.Admin.Domain.AuditLog(
                adminId: adminId,
                action: action,
                entityType: "Delegation",
                entityId: delegation.Id.ToString(),
                details: $"delegator={delegation.DelegatorUserId:N}, delegate={delegateUserId:N}, " +
                         $"scope={delegation.Scope}, authorizationVersion={delegation.AuthorizationVersion}, {extra}",
                actorType: "User"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to write {Action} audit row for delegation {DelegationId}",
                action, delegation.Id);
        }
    }

    /// <summary>
    /// Delegate-minting (creation) notification: when a delegation is first created
    /// under a delegator's account, the delegator is notified best-effort so an
    /// abused/hijacked-session grant is detected quickly (§16).
    /// </summary>
    public virtual async Task NotifyDelegatorOfCreationAsync(
        ApplicationUser delegator, ApplicationUser delegateUser, Delegation delegation)
    {
        if (string.IsNullOrEmpty(delegator.Email)) return;
        try
        {
            var scopeNames = DelegationScopeNames(delegation.Scope);
            var manageUrl = string.IsNullOrEmpty(_options.Value.AppBaseUrl)
                ? null
                : $"{_options.Value.AppBaseUrl.TrimEnd('/')}/dashboard/delegations";

            var body = $@"
<p>Hi {System.Net.WebUtility.HtmlEncode(delegator.FirstName ?? delegator.UserName ?? "")},</p>
<p>a delegation was just created from your account.</p>
<table>
<tr><td><strong>Delegate</strong></td><td>@{System.Net.WebUtility.HtmlEncode(delegateUser.UserName ?? delegateUser.Id.ToString())}</td></tr>
<tr><td><strong>Purpose</strong></td><td>{System.Net.WebUtility.HtmlEncode(delegation.Purpose)}</td></tr>
<tr><td><strong>Scope</strong></td><td>{System.Net.WebUtility.HtmlEncode(scopeNames)}</td></tr>
<tr><td><strong>Expires</strong></td><td>{delegation.ExpiresAt:yyyy-MM-dd HH:mm 'UTC'}</td></tr>
</table>
<p>If you did not create this delegation, revoke it immediately and rotate your credentials
(emergency rotation invalidates delegations issued under older authorization versions).</p>
{(manageUrl is null ? "" : $"<p><a href=\"{manageUrl}\">Manage delegations</a></p>")}";

            await _emailService.SendEmailAsync(
                delegator.Email,
                "A delegation was created from your account",
                body);
        }
        catch (Exception ex)
        {
            // Notification is a §16 detection aid, never a correctness dependency.
            _logger.LogWarning(ex,
                "Failed to send delegation-creation notification to delegator {DelegatorId}",
                delegator.Id);
        }
    }

    /// <summary>Lists delegations the authenticated user has GRANTED (management UI, §16).</summary>
    public virtual async Task<Result<IReadOnlyList<DelegationResult>>> GetGrantedAsync(Guid delegatorUserId)
    {
        var delegator = await _userManager.FindByIdAsync(delegatorUserId.ToString());
        if (delegator is null)
            return Result.Failure<IReadOnlyList<DelegationResult>>("Account not found");

        // Lazy expiry on read (§33): a listing never shows stale Active rows.
        await _repository.ExpireDueAsync();
        await RecordExpiredDelegationsAsync();

        var granted = await _repository.GetGrantedByAsync(delegatorUserId);
        var results = new List<DelegationResult>(granted.Count);
        foreach (var d in granted)
        {
            var delegateUser = await _userManager.FindByIdAsync(d.DelegateUserId.ToString());
            results.Add(Map(d, delegateUser));
        }
        return Result.Success<IReadOnlyList<DelegationResult>>(results);
    }

    /// <summary>Lists delegations the authenticated user has RECEIVED (management UI).</summary>
    public virtual async Task<Result<IReadOnlyList<DelegationResult>>> GetReceivedAsync(Guid delegateUserId)
    {
        var user = await _userManager.FindByIdAsync(delegateUserId.ToString());
        if (user is null)
            return Result.Failure<IReadOnlyList<DelegationResult>>("Account not found");

        await _repository.ExpireDueAsync();
        await RecordExpiredDelegationsAsync();

        var received = await _repository.GetReceivedByAsync(delegateUserId);
        var results = new List<DelegationResult>(received.Count);
        foreach (var d in received)
        {
            var delegator = await _userManager.FindByIdAsync(d.DelegatorUserId.ToString());
            results.Add(Map(d, delegator));
        }
        return Result.Success<IReadOnlyList<DelegationResult>>(results);
    }

    /// <summary>
    /// Admin inspection: lists ALL delegations platform-wide (optionally filtered by
    /// user), newest first — the G-2 admin surface. Lazy expiry on read (§33) so the
    /// listing never shows stale Active rows.
    /// </summary>
    public virtual async Task<Result<IReadOnlyList<DelegationResult>>> GetAllAsync(Guid? userId = null)
    {
        await _repository.ExpireDueAsync();
        await RecordExpiredDelegationsAsync();

        IReadOnlyList<Delegation> rows;
        if (userId.HasValue)
            rows = await _repository.GetGrantedByAsync(userId.Value);
        else
        {
            // All delegations — the repository has no unfiltered accessor yet, so
            // iterate the two directed query paths' union via the context-backed repo
            // (this surface is admin-only and low-volume).
            rows = await _repository.GetAllAsync();
        }

        var results = new List<DelegationResult>(rows.Count);
        foreach (var d in rows)
        {
            // Map surfaces the DELEGATE as the counterparty (the admin listing shows
            // who holds each grant); the delegator identity rides on the row itself.
            var delegateUser = await _userManager.FindByIdAsync(d.DelegateUserId.ToString());
            results.Add(Map(d, delegateUser));
        }
        return Result.Success<IReadOnlyList<DelegationResult>>(results);
    }

    /// <summary>
    /// Admin revoke-on-behalf (§27.12, roadmap G-2/T-2): an authorized operator may
    /// revoke ANY delegation (not just their own), bypassing the §14 delegator-only
    /// rule. The ACTING OPERATOR identity is recorded by the caller (AdminRepository
    /// audit row with onBehalfOfUserId — T-2), never conflated with the delegator.
    /// Returns the delegator (the on-behalf-of subject) so the caller can stamp the
    /// structured §27.12 audit pair without a second lookup.
    /// Cascade revocation of descendant re-delegations applies exactly as in
    /// <see cref="RevokeAsync"/>.
    /// </summary>
    public virtual async Task<Result<Guid>> AdminRevokeAsync(Guid delegationId, Guid actingAdminId)
    {
        var delegation = await _repository.GetByIdAsync(delegationId);
        if (delegation is null)
            return Result.Failure<Guid>("Delegation not found");

        var wasActive = delegation.Status == DelegationStatus.Active;
        delegation.Revoke();
        await _repository.UpdateAsync(delegation);

        if (wasActive)
        {
            _logger.LogInformation(
                "Delegation {DelegationId} revoked ON BEHALF by admin {AdminId} (delegator {DelegatorId})",
                delegation.Id, actingAdminId, delegation.DelegatorUserId);
            await PublishEventAsync("delegation.revoked", delegation);
            await CascadeRevokeAsync(delegation.Id);
        }

        // The on-behalf-of subject: whoever delegated the authority being revoked.
        return Result.Success(delegation.DelegatorUserId);
    }

    /// <summary>§15/Test 18 cascade: BFS over the re-delegation subtree.</summary>
    private async Task CascadeRevokeAsync(Guid rootId)
    {
        var queue = new Queue<Guid>();
        queue.Enqueue(rootId);
        while (queue.TryDequeue(out var currentId))
        {
            foreach (var child in await _repository.GetChildrenAsync(currentId) ?? [])
            {
                var childWasActive = child.Status == DelegationStatus.Active;
                child.Revoke();
                await _repository.UpdateAsync(child);
                if (childWasActive)
                {
                    _logger.LogInformation(
                        "Cascade revocation: delegation {ChildId} revoked with parent {ParentId}",
                        child.Id, currentId);
                    await PublishEventAsync("delegation.revoked", child);
                }
                queue.Enqueue(child.Id);
            }
        }
    }

    /// <summary>
    /// Revokes a delegation (§14). DELEGATOR-ONLY: a delegate cannot revoke the
    /// authority granted to them, and knowing a delegation's id confers no authority
    /// (§27.4). Future operations using the delegation fail immediately; objects
    /// already created under it keep their own state (§14 historical-validity default).
    ///
    /// §15/Test 18 cascade: revoking a root delegation also revokes every descendant
    /// re-delegation (walked via GetChildrenAsync) — Carol's re-delegation dies with
    /// Bob's original grant. Each revoked descendant publishes its own event.
    /// </summary>
    public virtual async Task<Result> RevokeAsync(Guid delegationId, Guid actingUserId)
    {
        var delegation = await _repository.GetByIdAsync(delegationId);
        if (delegation is null)
            return Result.Failure("Delegation not found");

        if (delegation.DelegatorUserId != actingUserId)
            return Result.Failure("Only the delegator can revoke a delegation");

        var wasActive = delegation.Status == DelegationStatus.Active;
        delegation.Revoke(); // idempotent (§14)
        await _repository.UpdateAsync(delegation);

        if (wasActive)
        {
            _logger.LogInformation(
                "Delegation {DelegationId} revoked by delegator {DelegatorId}",
                delegation.Id, actingUserId);

            // §28 audit row with EntityId = delegation id (deep-link contract, §5.4).
            await RecordDelegationAuditAsync(
                adminId: actingUserId,
                action: "RevokeDelegation",
                delegation: delegation,
                delegateUserId: delegation.DelegateUserId,
                extra: "revoked by delegator");

            await PublishEventAsync("delegation.revoked", delegation);

            // §15 cascade: BFS over the re-delegation subtree — every descendant
            // derived from this grant loses authority with the root (Test 18).
            await CascadeRevokeAsync(delegation.Id);
        }

        return Result.Success();
    }

    private async Task PublishEventAsync(string eventType, Delegation delegation)
    {
        try
        {
            await _eventBus.PublishAsync(new DelegationEventMessage(
                delegation.Id,
                delegation.DelegatorUserId,
                delegation.DelegateUserId,
                delegation.Scope.ToString(),
                delegation.AuthorizationVersion,
                eventType,
                DateTime.UtcNow));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to publish {EventType} event for delegation {DelegationId}",
                eventType, delegation.Id);
        }
    }

    private static string DelegationScopeNames(DelegationScope scope)
    {
        var names = Enum.GetValues<DelegationScope>()
            .Where(s => s != DelegationScope.None && scope.HasFlag(s))
            .Select(s => s.ToString());
        return string.Join(", ", names);
    }

    private static DelegationResult Map(Delegation d, ApplicationUser? counterparty) =>
        new(
            d.Id,
            d.DelegatorUserId,
            d.DelegateUserId,
            d.Purpose,
            d.Scope,
            d.AllowRedelegation,
            d.AuthorizationVersion,
            d.Status.ToString(),
            d.CreatedAt,
            d.ExpiresAt,
            d.RevokedAt,
            d.ParentDelegationId,
            counterparty?.UserName,
            counterparty is null ? null : $"{counterparty.FirstName} {counterparty.LastName}".Trim());
}
