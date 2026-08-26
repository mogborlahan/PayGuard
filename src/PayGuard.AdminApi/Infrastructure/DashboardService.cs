using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Admin.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.AdminApi.Infrastructure;

public class DashboardService
{
    private readonly EscrowDbContext _escrowDb;
    private readonly DisputeDbContext _disputeDb;
    private readonly KYCDbContext _kycDb;
    private readonly PaymentDbContext _paymentDb;
    private readonly IdentityDbContext _identityDb;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<DashboardService> _logger;

    public DashboardService(
        EscrowDbContext escrowDb,
        DisputeDbContext disputeDb,
        KYCDbContext kycDb,
        PaymentDbContext paymentDb,
        IdentityDbContext identityDb,
        UserManager<ApplicationUser> userManager,
        ILogger<DashboardService> logger)
    {
        _escrowDb = escrowDb;
        _disputeDb = disputeDb;
        _kycDb = kycDb;
        _paymentDb = paymentDb;
        _identityDb = identityDb;
        _userManager = userManager;
        _logger = logger;
    }

    public async Task<DashboardMetricsResult> GetMetricsAsync()
    {
        // Gracefully handle missing tables — return zero/defaults instead of crashing
        async Task<T> SafeQuery<T>(Func<Task<T>> query, T defaultValue)
        {
            try { return await query(); }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
            {
                _logger.LogWarning(ex, "Table not found during metrics query; returning default");
                return defaultValue;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Metrics query failed; returning default");
                return defaultValue;
            }
        }

        // Exclude admin (Backend) users from all user-facing counts
        // Active sessions — a live count of sessions that would pass the per-request
        // session check (Status = Active). Deliberately counts ALL user types
        // (admin-portal sessions included): it is an ops/security metric, so a rogue
        // admin session should be just as visible as a user's. Click-through goes to
        // the Sessions view, which lists every session regardless of type.
        var activeSessions = await SafeQuery(
            () => _identityDb.UserSessions.LongCountAsync(s => s.Status == "Active"), 0L);

        var totalUsers = await SafeQuery(() => _userManager.Users
            .LongCountAsync(u => u.UserType != UserType.Backend), 0L);
        var activeUsers = await SafeQuery(() => _userManager.Users
            .LongCountAsync(u => u.UserType != UserType.Backend
                && (!u.LockoutEnabled || u.LockoutEnd == null || u.LockoutEnd <= DateTimeOffset.UtcNow)), 0L);

        var transactions = _escrowDb.Transactions;
        var totalTransactions = await SafeQuery(() => transactions.LongCountAsync(), 0L);
        var completedTransactions = await SafeQuery(
            () => transactions.LongCountAsync(t => t.Status == TransactionStatus.Released), 0L);
        // Escrow Volume = funds actually held in escrow (funded or later) — never
        // pre-funding statuses. Mirrors the user-facing "Active Escrow Value" metric.
        // A transaction's money is in escrow from Funded until the money leaves escrow
        // (release/dispute-resolution), so Funded/InProgress/Delivered/Disputed count.
        // NOTE: UnderReview money is genuinely still held but is deliberately excluded
        // from both held and pending — it is a transitional post-dispute state awaiting
        // admin resolution (resolves to either Released or Refunded).
        var fundedStatuses = new[]
        {
            TransactionStatus.Funded, TransactionStatus.InProgress,
            TransactionStatus.Delivered, TransactionStatus.Disputed,
        };
        var totalEscrowVolume = await SafeQuery(
            () => transactions.Where(t => fundedStatuses.Contains(t.Status)).SumAsync(t => t.Amount), 0m);

        // Pending Escrow = the value of created-but-unfunded escrows (created + awaiting funding).
        var pendingEscrowVolume = await SafeQuery(
            () => transactions.Where(t =>
                t.Status == TransactionStatus.Created || t.Status == TransactionStatus.AwaitingFunding)
                .SumAsync(t => t.Amount), 0m);

        var completedEscrowVolume = await SafeQuery(
            () => transactions.Where(t => t.Status == TransactionStatus.Released).SumAsync(t => t.Amount), 0m);

        var activeDisputes = await SafeQuery(
            () => _disputeDb.Disputes.LongCountAsync(d =>
                d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview), 0L);

        // Exclude admin users' KYC documents — admins don't need KYC
        var adminUserIds = await SafeQuery(async () =>
            await _userManager.Users
                .Where(u => u.UserType == UserType.Backend)
                .Select(u => u.Id)
                .ToListAsync(), new List<Guid>());
        // Only count BusinessRegistration documents for pending KYC — individual
        // identity docs (NIN, BVN, face match) are auto-verified via Prembly
        // and do not require manual admin review (matching GetPendingReviewsAsync logic).
        var pendingKyc = await SafeQuery(
            () => _kycDb.KYCDocuments.LongCountAsync(d =>
                d.Status == KYCStatus.Pending
                && d.DocumentType == DocumentType.BusinessRegistration
                && !adminUserIds.Contains(d.UserId)), 0L);

        // Debug: log pending KYC document IDs to diagnose phantom count issues
        if (pendingKyc > 0)
        {
            try
            {
                var pendingDocs = await _kycDb.KYCDocuments
                    .Where(d => d.Status == KYCStatus.Pending)
                    .Select(d => new { d.Id, d.UserId, d.DocumentType })
                    .ToListAsync();
                _logger.LogDebug(
                    "Dashboard KYC count = {Count}. Pending documents: {Docs}",
                    pendingKyc, string.Join("; ", pendingDocs.Select(d => $"{d.Id}:{d.UserId}:{d.DocumentType}")));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to log pending KYC document details");
            }
        }

        var payments = _paymentDb.Payments;
        var totalPayments = await SafeQuery(() => payments.LongCountAsync(), 0L);
        var successfulPayments = await SafeQuery(
            () => payments.LongCountAsync(p => p.Status == PaymentStatus.Success), 0L);

        var platformRevenue = await SafeQuery(
            () => payments.Where(p => p.Status == PaymentStatus.Success).SumAsync(p => p.Amount * 0.02m), 0m);

        // Pending payouts: transfers initiated but not yet settled (PayoutInitiated).
        // These represent funds in flight that ops may need to chase, so we surface
        // both the count and the total volume awaiting settlement.
        var pendingPayouts = await SafeQuery(
            () => transactions.LongCountAsync(t => t.Status == TransactionStatus.PayoutInitiated), 0L);
        var pendingPayoutVolume = await SafeQuery(
            () => transactions.Where(t => t.Status == TransactionStatus.PayoutInitiated).SumAsync(t => t.Amount), 0m);

        // Settlement velocity: average hours from release to settlement (CreatedAt → PayoutSettled)
        // Queries data first in-memory then computes average (avoid EF anonymous type issues)
        var settlementVelocityHours = 0.0;
        try
        {
            var settledTxns = await transactions
                .Where(t => t.Status == TransactionStatus.PayoutSettled)
                .Select(t => new { t.CreatedAt, t.UpdatedAt })
                .ToListAsync();
            if (settledTxns.Count > 0)
            {
                settlementVelocityHours = settledTxns
                    .Average(t => (t.UpdatedAt - t.CreatedAt).TotalHours);
            }
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
        {
            _logger.LogWarning(ex, "Table not found during settlement velocity query");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Settlement velocity query failed");
        }

        // Telephony cost metrics — filtered to last 365 days to prevent unbounded query growth
        var totalTelephonyCost = 0m;
        var monthlyTelephonyCost = 0m;
        var totalTelephonyCalls = 0;
        var averageCostPerCall = 0m;
        try
        {
            var yearAgo = DateTime.UtcNow.AddDays(-365);
            var monthStart = DateTime.UtcNow.AddDays(-30);

            // Materialize raw columns first (EF can't translate computed property EffectiveCost)
            var allCostLogs = await _escrowDb.TelephonyCostLogs
                .Where(c => c.CreatedAt >= yearAgo)
                .Select(c => new { c.EstimatedCost, c.ActualCost, c.CreatedAt })
                .ToListAsync();

            // Compute effective cost in-memory: use actual if available, otherwise estimated
            totalTelephonyCalls = allCostLogs.Count;
            totalTelephonyCost = allCostLogs.Sum(c => c.ActualCost ?? c.EstimatedCost);

            var monthlyCosts = allCostLogs.Where(c => c.CreatedAt >= monthStart).ToList();
            monthlyTelephonyCost = monthlyCosts.Sum(c => c.ActualCost ?? c.EstimatedCost);

            averageCostPerCall = totalTelephonyCalls > 0
                ? Math.Round(totalTelephonyCost / totalTelephonyCalls, 2)
                : 0m;
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
        {
            _logger.LogWarning(ex, "Telephony cost log table not found; returning zero");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Telephony cost query failed; returning zero");
        }

        return new DashboardMetricsResult(
            totalUsers, activeUsers, totalTransactions, completedTransactions,
            activeDisputes, pendingKyc, totalPayments, successfulPayments,
            totalEscrowVolume, completedEscrowVolume, platformRevenue, DateTime.UtcNow,
            AverageSettlementVelocityHours: Math.Round(settlementVelocityHours, 1),
            TotalTelephonyCost: totalTelephonyCost,
            MonthlyTelephonyCost: monthlyTelephonyCost,
            TotalTelephonyCalls: totalTelephonyCalls,
            AverageCostPerCall: averageCostPerCall,
            PendingPayouts: pendingPayouts,
            PendingPayoutVolume: pendingPayoutVolume,
            PendingEscrowVolume: pendingEscrowVolume,
            ActiveSessions: activeSessions);
    }

    public async Task<IReadOnlyList<DashboardTrendResult>> GetTrendsAsync(int days = 30)
    {
        var startDate = DateTime.UtcNow.AddDays(-days);

        // Step 1: Fetch raw transaction data grouped by date (anonymous type for EF translation)
        var rawDaily = await _escrowDb.Transactions
            .Where(t => t.CreatedAt >= startDate)
            .GroupBy(t => t.CreatedAt.Date)
            .Select(g => new { Date = g.Key, Count = g.LongCount(), Volume = g.Sum(t => t.Amount) })
            .OrderBy(p => p.Date)
            .ToListAsync();

        // Step 2: Fetch dispute and user counts (anonymous types for EF translation)
        var disputesByDay = await _disputeDb.Disputes
            .Where(d => d.CreatedAt >= startDate)
            .GroupBy(d => d.CreatedAt.Date)
            .Select(g => new { g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);

        var usersByDay = await _userManager.Users
            .Where(u => u.CreatedAt >= startDate)
            .GroupBy(u => u.CreatedAt.Date)
            .Select(g => new { g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);

        // Step 3: Client-side projection to DashboardTrendPoint (EF can't translate record ctors)
        var daily = rawDaily.Select(p => new DashboardTrendPoint(
            p.Date, p.Count, p.Volume,
            usersByDay.GetValueOrDefault(p.Date, 0),
            disputesByDay.GetValueOrDefault(p.Date, 0))).ToList();

        var weeklyPoints = daily
            .GroupBy(p => System.Globalization.CultureInfo.CurrentCulture.Calendar.GetWeekOfYear(
                p.Date, System.Globalization.CalendarWeekRule.FirstDay, DayOfWeek.Monday))
            .Select(g => new DashboardTrendPoint(
                g.First().Date,
                g.Sum(p => p.Transactions),
                g.Sum(p => p.Volume),
                g.Sum(p => p.NewUsers),
                g.Sum(p => p.Disputes)))
            .ToList();

        return
        [
            new("daily", daily),
            new("weekly", weeklyPoints),
            new("monthly", [new(
                startDate,
                daily.Sum(p => p.Transactions),
                daily.Sum(p => p.Volume),
                daily.Sum(p => p.NewUsers),
                daily.Sum(p => p.Disputes))])
        ];
    }

    public async Task<SlaStatusResult> GetSlaStatusAsync()
    {
        async Task<long> Sq(Func<Task<long>> query)
        {
            try { return await query(); }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
            {
                _logger.LogWarning(ex, "SLA table not found; returning zero");
                return 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SLA query failed; returning zero");
                return 0;
            }
        }

        // Only count BusinessRegistration documents for KYC compliance —
        // individual identity docs are auto-verified via Prembly and don't need manual admin review.
        var kycPendingCount = await Sq(() => _kycDb.KYCDocuments.LongCountAsync(d =>
            d.Status == KYCStatus.Pending && d.DocumentType == DocumentType.BusinessRegistration));
        var kycBreached = await Sq(() => _kycDb.KYCDocuments
            .LongCountAsync(d => d.Status == KYCStatus.Pending
                && d.DocumentType == DocumentType.BusinessRegistration
                && d.CreatedAt <= DateTime.UtcNow.AddHours(-24)));
        var kycTotal = await Sq(() => _kycDb.KYCDocuments.LongCountAsync(d =>
            d.Status != KYCStatus.Pending));
        var kycCompliance = kycTotal + kycPendingCount > 0
            ? (double)(kycTotal - kycBreached) / (kycTotal + kycPendingCount) * 100
            : 100.0;

        var disputeOpenCount = await Sq(() => _disputeDb.Disputes.LongCountAsync(d =>
            d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview));
        var disputeBreached = await Sq(() => _disputeDb.Disputes.LongCountAsync(d =>
            (d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview)
            && d.CreatedAt <= DateTime.UtcNow.AddHours(-48)));
        var disputeTotal = await Sq(() => _disputeDb.Disputes.LongCountAsync(d =>
            d.Status == DisputeStatus.Resolved || d.Status == DisputeStatus.Dismissed));
        var disputeCompliance = disputeTotal + disputeOpenCount > 0
            ? (double)(disputeTotal - disputeBreached) / (disputeTotal + disputeOpenCount) * 100
            : 100.0;

        return new SlaStatusResult(
            kycPendingCount, kycBreached, disputeOpenCount, disputeBreached,
            new SlaConfigResult(24, (int)kycBreached, Math.Round(kycCompliance, 1)),
            new SlaConfigResult(48, (int)disputeBreached, Math.Round(disputeCompliance, 1)));
    }

    public async Task<SidebarCountsResult> GetSidebarCountsAsync()
    {
        async Task<long> Sq(Func<Task<long>> query)
        {
            try { return await query(); }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
            {
                _logger.LogWarning(ex, "Sidebar table not found; returning zero");
                return 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Sidebar query failed; returning zero");
                return 0;
            }
        }

        // Count sellers who have hit the ₦20M monthly threshold without KYB
        var thresholdSellers = await GetKybThresholdSellersAsync();

        return new SidebarCountsResult(
            await Sq(() => _userManager.Users.LongCountAsync()),
            await Sq(() => _escrowDb.Transactions.LongCountAsync()),
            await Sq(() => _escrowDb.Transactions.LongCountAsync(t =>
                t.Status != TransactionStatus.Released
                && t.Status != TransactionStatus.Refunded
                && t.Status != TransactionStatus.Cancelled)),
            await Sq(() => _paymentDb.PaymentLinks.LongCountAsync()),
            await Sq(() => _disputeDb.Disputes.LongCountAsync(d =>
                d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview)),
            await Sq(() => _kycDb.KYCDocuments.LongCountAsync(d =>
                d.Status == KYCStatus.Pending && d.DocumentType == DocumentType.BusinessRegistration)),
            await Sq(() => _escrowDb.Transactions.LongCountAsync()),
            KybThreshold: thresholdSellers.Count);
    }

    /// <summary>
    /// Returns delivery and return tracking stats for the admin dashboard.
    /// Gracefully handles missing tables (e.g., before migrations are applied).
    /// </summary>
    public async Task<DeliveryStatsResult> GetDeliveryStatsAsync()
    {
        try
        {
            // "Active" = delivery is in the dispatch pipeline: seller submitted details
            // (IVR split-code issued / call in progress / rider confirmed / in transit).
            // DispatchSubmitted is the deprecated legacy PIN-flow state, kept for back-compat
            // so older records already in transit still count.
            var activeDeliveries = await _escrowDb.DeliveryRecords
                .CountAsync(d => d.Status == DeliveryStatus.DispatchPinIssued
                    || d.Status == DeliveryStatus.DispatchCallInProgress
                    || d.Status == DeliveryStatus.DispatchConfirmed
                    || d.Status == DeliveryStatus.InTransit
                    || d.Status == DeliveryStatus.DispatchSubmitted);
            var flaggedDeliveries = await _escrowDb.DeliveryRecords
                .CountAsync(d => d.FlaggedForReview);
            var overdueDeliveries = await _escrowDb.DeliveryRecords
                .CountAsync(d => d.Status == DeliveryStatus.DeliveryOverdue);
            var activeReturns = await _escrowDb.ReturnRecords
                .CountAsync(r => r.Status == ReturnStatus.ReturnRequired || r.Status == ReturnStatus.ReturnDispatchSubmitted);
            var overdueReturns = await _escrowDb.ReturnRecords
                .CountAsync(r => r.Status == ReturnStatus.ReturnOverdue);
            var totalRiders = await _escrowDb.RiderReputations.CountAsync();

            return new DeliveryStatsResult(
                activeDeliveries, flaggedDeliveries, overdueDeliveries,
                activeReturns, overdueReturns, totalRiders,
                HasData: activeDeliveries > 0 || flaggedDeliveries > 0 || overdueDeliveries > 0
                         || activeReturns > 0 || overdueReturns > 0 || totalRiders > 0);
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == "42P01")
        {
            // Table doesn't exist yet — return empty stats so the dashboard doesn't crash
            _logger.LogWarning(ex, "Delivery/return tables not found; returning empty stats");
            return new DeliveryStatsResult(0, 0, 0, 0, 0, 0, HasData: false);
        }
    }

    /// <summary>
    /// Returns KYC verification optimization stats — how many users used the
    /// combined NIN+Face / BVN+Face endpoints vs. separate API calls.
    /// Helps admins track adoption of the performance-improved endpoints.
    /// </summary>
    public async Task<KycOptimizationStatsResult> GetKycOptimizationStatsAsync()
    {
        var users = _userManager.Users;
        var totalNinVerified = await users.CountAsync(u => u.NinVerified);
        var totalBvnVerified = await users.CountAsync(u => u.BvnVerified);
        var totalFaceMatched = await users.CountAsync(u => u.FaceMatched);

        var ninOptimized = await users.CountAsync(u => u.NinVerifiedOptimized);
        var bvnOptimized = await users.CountAsync(u => u.BvnVerifiedOptimized);

        return new KycOptimizationStatsResult(
            TotalNinVerified: totalNinVerified,
            NinOptimizedCount: ninOptimized,
            NinOptimizedPercent: totalNinVerified > 0
                ? Math.Round((double)ninOptimized / totalNinVerified * 100, 1)
                : 0,
            TotalBvnVerified: totalBvnVerified,
            BvnOptimizedCount: bvnOptimized,
            BvnOptimizedPercent: totalBvnVerified > 0
                ? Math.Round((double)bvnOptimized / totalBvnVerified * 100, 1)
                : 0,
            TotalFaceMatched: totalFaceMatched,
            HasData: totalNinVerified > 0 || totalBvnVerified > 0);
    }

    // Lightweight cache for KYB threshold count to avoid expensive queries on sidebar renders
    private static IReadOnlyList<KybThresholdSellerResult>? _cachedThresholdSellers;
    private static DateTime _cacheExpiry = DateTime.MinValue;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);
    private static readonly object CacheLock = new();

    /// <summary>
    /// Returns sellers who have hit the 20M monthly volume threshold without completing KYB.
    /// These sellers need admin intervention to complete business verification.
    /// The result is cached for 1 minute since it's called on every sidebar render.
    /// </summary>
    public async Task<IReadOnlyList<KybThresholdSellerResult>> GetKybThresholdSellersAsync()
    {
        // Check cache first
        if (_cachedThresholdSellers is not null && DateTime.UtcNow < _cacheExpiry)
            return _cachedThresholdSellers;

        var cutoff = DateTime.UtcNow.AddMonths(-1);

        // Get all sellers (users with Seller role) who are not KYB verified
        var allUsers = await _userManager.Users
            .Where(u => !u.KybVerified)
            .OrderByDescending(u => u.CreatedAt)
            .ToListAsync();

        // Filter to only users with Seller role
        var sellers = new List<ApplicationUser>();
        foreach (var user in allUsers)
        {
            var roles = await _userManager.GetRolesAsync(user);
            if (roles.Any(r => r.Equals("Seller", StringComparison.OrdinalIgnoreCase)))
            {
                sellers.Add(user);
            }
        }

        // Get all funded transactions for these sellers within the last month
        var sellerIds = sellers.Select(s => s.Id).ToList();
        var fundedStatuses = new[] { TransactionStatus.Funded, TransactionStatus.Released,
            TransactionStatus.PayoutInitiated, TransactionStatus.PayoutSettled };

        var transactions = await _escrowDb.Transactions
            .Where(t => sellerIds.Contains(t.SellerId)
                && t.CreatedAt >= cutoff
                && fundedStatuses.Contains(t.Status))
            .ToListAsync();

        // Group by seller and calculate volumes
        var sellerVolumes = transactions
            .GroupBy(t => t.SellerId)
            .ToDictionary(g => g.Key, g => new
            {
                MonthlyVolume = g.Sum(t => t.Amount),
                TransactionCount = g.Count(),
                LastTransactionDate = g.Max(t => t.CreatedAt)
            });

        var result = new List<KybThresholdSellerResult>();
        foreach (var seller in sellers)
        {
            if (sellerVolumes.TryGetValue(seller.Id, out var volume) && volume.MonthlyVolume >= 20_000_000)
            {
                result.Add(new KybThresholdSellerResult(
                    seller.Id,
                    seller.FirstName ?? "",
                    seller.LastName ?? "",
                    seller.Email ?? "",
                    volume.MonthlyVolume,
                    volume.TransactionCount,
                    volume.LastTransactionDate));
            }
        }

        result = result.OrderByDescending(r => r.MonthlyVolume).ToList();

        // Update cache
        lock (CacheLock)
        {
            _cachedThresholdSellers = result;
            _cacheExpiry = DateTime.UtcNow.Add(CacheDuration);
        }

        return result;
    }
}
