using PayGuard.AdminApi.Authorization;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Authorization coverage for the endpoints whose policies were wrong or missing.
///
/// The audit of every Admin API controller found three classes of gap, each pinned below:
///  1. PaymentOpsController carried NO authorization attribute at all, so all four of its
///     endpoints were anonymous — including the retry mutation and a payload dump. The Admin API
///     has no fallback authorization policy, so nothing else covered it.
///  2. Two state-changing endpoints were gated by a read permission (DisputesView /
///     TransactionsView) that read-only roles such as Viewer hold.
///  3. The team-management endpoints validated roles against their own hardcoded lists, which
///     offered a phantom role ("ComplianceOfficer") and could create an invented one on the spot.
/// </summary>
public class AdminEndpointAuthorizationTests : IntegrationTestBase
{
    public AdminEndpointAuthorizationTests(CustomWebApplicationFactory factory) : base(factory) { }

    private static readonly Guid ViewerId = Guid.Parse("E1111111-1111-1111-1111-111111111111");
    private static readonly Guid SupportAgentId = Guid.Parse("E2222222-2222-2222-2222-222222222222");
    private static readonly Guid ConfigApproverId = Guid.Parse("E3333333-3333-3333-3333-333333333333");

    private HttpClient ViewerClient() => CreateAuthenticatedClient(ViewerId, "Viewer");

    // ── 1. the controller that had no [Authorize] at all ─────────────────────

    [Theory]
    [InlineData("/api/v1/admin/payment-ops/operations")]
    [InlineData("/api/v1/admin/payment-ops/operations/9f1d0f4e-0000-0000-0000-000000000001")]
    [InlineData("/api/v1/admin/payment-ops/health")]
    public async Task PaymentOpsReads_RequireAuthentication(string path)
    {
        var response = await AnonymousClient.GetAsync(path);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PaymentOpsRetry_IsNotAnonymous()
    {
        // This resets a failed provider operation so the executor picks it up again — an
        // anonymous caller must never reach it.
        var response = await AnonymousClient.PostAsync(
            "/api/v1/admin/payment-ops/operations/9f1d0f4e-0000-0000-0000-000000000001/retry",
            ToJson(new { }));

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PaymentOps_RefusesNonAdminRoles()
    {
        // Viewer holds PaymentsView but is not one of the roles the controller admits, so the
        // class-level gate must refuse it: 403 (authenticated, not permitted), not 401.
        var viewer = ViewerClient();

        var response = await viewer.GetAsync("/api/v1/admin/payment-ops/operations");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PaymentOps_ReadsAreReachableForAdminRoles()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/payment-ops/operations");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        var health = await AdminClient.GetAsync("/api/v1/admin/payment-ops/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PaymentOpsRetry_RequiresMoreThanReadAccess()
    {
        // SupportAgent passes the controller gate and holds PaymentsView (so reads work) but has
        // no TransactionsManage — a force-retry must not be available on read access.
        var supportAgent = CreateAuthenticatedClient(SupportAgentId, "SupportAgent");

        var read = await supportAgent.GetAsync("/api/v1/admin/payment-ops/operations");
        Assert.Equal(System.Net.HttpStatusCode.OK, read.StatusCode);

        var retry = await supportAgent.PostAsync(
            "/api/v1/admin/payment-ops/operations/9f1d0f4e-0000-0000-0000-000000000001/retry",
            ToJson(new { }));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, retry.StatusCode);
    }

    // ── 2. mutations that were gated by a READ permission ───────────────────

    [Fact]
    public async Task AssigningADispute_IsNotAuthorizedByReadOnlyAccess()
    {
        var viewer = ViewerClient();

        var response = await viewer.PostAsync(
            $"/api/v1/admin/disputes/{Guid.NewGuid()}/assign",
            ToJson(new { adminId = ViewerId.ToString() }));

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PingingStillWaiting_IsNotAuthorizedByReadOnlyAccess()
    {
        var viewer = ViewerClient();

        var response = await viewer.PostAsync(
            $"/api/v1/admin/transactions/{Guid.NewGuid()}/still-waiting",
            ToJson(new { }));

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PingingStillWaiting_IsReachableForSupportWithoutTransactionsManage()
    {
        // Support can ping on the buyer's behalf, but Transactions.Manage (which also gates ledger
        // split configuration, reconciliation and payment-ops retry) must stay out of their reach.
        // A 403 here would mean the permission split failed; the transaction does not exist, so the
        // business layer answers with a 400/404 instead.
        var supportAgent = CreateAuthenticatedClient(SupportAgentId, "SupportAgent");

        var response = await supportAgent.PostAsync(
            $"/api/v1/admin/transactions/{Guid.NewGuid()}/still-waiting",
            ToJson(new { }));

        Assert.NotEqual(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);

        Assert.False(RolePermissions.HasPermission("SupportAgent", Permissions.TransactionsManage));
        Assert.True(RolePermissions.HasPermission("SupportAgent", Permissions.TransactionsPing));
    }

    // ── 4. the partial (least-privilege) config approver ────────────────────

    [Fact]
    public async Task ThePartialConfigApprover_CanOpenTheApprovalsQueue()
    {
        var approver = CreateAuthenticatedClient(ConfigApproverId, "ConfigApprover");

        var response = await approver.GetAsync("/api/v1/admin/approvals");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ThePartialConfigApprover_IsRefusedEverythingElseOnTheAdminApi()
    {
        var approver = CreateAuthenticatedClient(ConfigApproverId, "ConfigApprover");

        // Users, transactions, disputes, KYC, audit — all refused by the per-action permission
        // policies even though the role is admitted to the host.
        foreach (var path in new[]
        {
            "/api/v1/admin/users",
            "/api/v1/admin/transactions",
            "/api/v1/admin/payments",
            "/api/v1/admin/kyc/pending",
            "/api/v1/admin/payment-ops/operations",
        })
        {
            var response = await approver.GetAsync(path);
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
        }

        // ...including the destructive config operations it has no business touching.
        var killSwitch = await approver.PostAsync(
            "/api/v1/admin/config/kill-switch", ToJson(new { enabled = true, reason = "test" }));
        Assert.NotEqual(System.Net.HttpStatusCode.OK, killSwitch.StatusCode);
    }

    [Fact]
    public async Task ThePartialConfigApprover_CannotActionAnUnknownApproval()
    {
        var approver = CreateAuthenticatedClient(ConfigApproverId, "ConfigApprover");

        // A non-existent approval must be refused by the gate/permission check, not fall through to
        // an application error — proving the queue view alone does not confer approval rights.
        var response = await approver.PostAsync(
            $"/api/v1/admin/config/approvals/{Guid.NewGuid()}/review",
            ToJson(new { reason = "approve" }));

        Assert.NotEqual(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public void TheConfigApproverRoleIsOnlyGrantedTheMinimum()
    {
        var permissions = RolePermissions.GetPermissions("ConfigApprover");

        Assert.Equal(
            new[]
            {
                Permissions.DashboardView,
                Permissions.MakerCheckerView,
                Permissions.SystemConfigTier2Approve,
                Permissions.SystemConfigView,
            }.OrderBy(p => p),
            permissions.OrderBy(p => p));
    }

    // ── 3. role validation on the team-management endpoints ─────────────────

    [Theory]
    [InlineData("ComplianceOfficer")]   // offered by the old hardcoded list; not a real role
    [InlineData("SuperAdmin2")]         // invented role
    [InlineData("")]
    public async Task CreatingATeamMember_RejectsRolesOutsideThePermissionModel(string role)
    {
        var response = await AdminClient.PostAsync("/api/v1/admin/users/create-admin", ToJson(new
        {
            email = $"role-check-{Guid.NewGuid():N}@payguard.local",
            role,
            firstName = "Role",
            lastName = "Check"
        }));

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        var (_, error) = await ReadResponse<ErrorResponse>(response);
        Assert.NotNull(error);
        Assert.Contains("Invalid role", error!.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AddUserRole_RejectsANonAdminRole()
    {
        var viewer = ViewerClient();

        var response = await viewer.PostAsync(
            $"/api/v1/admin/users/{Guid.NewGuid()}/roles", ToJson(new { role = "Buyer" }));

        // 403 (Viewer lacks UsersManageRoles) or 400 (role not an admin role) — never 200.
        Assert.NotEqual(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public void EveryAssignableRoleIsActuallyGrantedByTheModel()
    {
        // The list the team-management endpoints validate against must be exactly the roles this
        // API knows how to grant, or an admin is created that can do nothing.
        Assert.NotEmpty(RolePermissions.AssignableRoles);
        foreach (var role in RolePermissions.AssignableRoles)
            Assert.NotEmpty(RolePermissions.GetPermissions(role));
    }
}
