using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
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
    private readonly UserManager<ApplicationUser> _userManager;

    public DashboardService(
        EscrowDbContext escrowDb,
        DisputeDbContext disputeDb,
        KYCDbContext kycDb,
        PaymentDbContext paymentDb,
        UserManager<ApplicationUser> userManager)
    {
        _escrowDb = escrowDb;
        _disputeDb = disputeDb;
        _kycDb = kycDb;
        _paymentDb = paymentDb;
        _userManager = userManager;
    }

    public async Task<DashboardMetricsResult> GetMetricsAsync()
    {
        var totalUsers = await _userManager.Users.CountAsync();
        var activeUsers = await _userManager.Users.CountAsync(u =>
            !u.LockoutEnabled || u.LockoutEnd == null || u.LockoutEnd <= DateTimeOffset.UtcNow);

        var transactions = _escrowDb.Transactions;
        var totalTransactions = await transactions.CountAsync();
        var completedTransactions = await transactions.CountAsync(t => t.Status == TransactionStatus.Released);
        var totalEscrowVolume = await transactions.SumAsync(t => t.Amount);
        var completedEscrowVolume = await transactions
            .Where(t => t.Status == TransactionStatus.Released)
            .SumAsync(t => t.Amount);

        var activeDisputes = await _disputeDb.Disputes.CountAsync(d =>
            d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview);

        var pendingKyc = await _kycDb.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Pending);

        var payments = _paymentDb.Payments;
        var totalPayments = await payments.CountAsync();
        var successfulPayments = await payments.CountAsync(p => p.Status == PaymentStatus.Success);

        var platformRevenue = await payments
            .Where(p => p.Status == PaymentStatus.Success)
            .SumAsync(p => p.Amount * 0.02m);

        return new DashboardMetricsResult(
            totalUsers, activeUsers, totalTransactions, completedTransactions,
            activeDisputes, pendingKyc, totalPayments, successfulPayments,
            totalEscrowVolume, completedEscrowVolume, platformRevenue, DateTime.UtcNow);
    }

    public async Task<IReadOnlyList<DashboardTrendResult>> GetTrendsAsync(int days = 30)
    {
        var startDate = DateTime.UtcNow.AddDays(-days);

        var daily = await _escrowDb.Transactions
            .Where(t => t.CreatedAt >= startDate)
            .GroupBy(t => t.CreatedAt.Date)
            .Select(g => new DashboardTrendPoint(
                g.Key, g.Count(), g.Sum(t => t.Amount), 0, 0))
            .OrderBy(p => p.Date)
            .ToListAsync();

        var disputesByDay = await _disputeDb.Disputes
            .Where(d => d.CreatedAt >= startDate)
            .GroupBy(d => d.CreatedAt.Date)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);

        var usersByDay = await _userManager.Users
            .Where(u => u.CreatedAt >= startDate)
            .GroupBy(u => u.CreatedAt.Date)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);

        var enriched = daily.Select(p => new DashboardTrendPoint(
            p.Date, p.Transactions, p.Volume,
            usersByDay.GetValueOrDefault(p.Date, 0),
            disputesByDay.GetValueOrDefault(p.Date, 0))).ToList();

        var weeklyPoints = enriched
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
            new("daily", enriched),
            new("weekly", weeklyPoints),
            new("monthly", [new(
                startDate,
                enriched.Sum(p => p.Transactions),
                enriched.Sum(p => p.Volume),
                enriched.Sum(p => p.NewUsers),
                enriched.Sum(p => p.Disputes))])
        ];
    }

    public async Task<SlaStatusResult> GetSlaStatusAsync()
    {
        var kycPendingCount = await _kycDb.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Pending);
        var kycBreached = await _kycDb.KYCDocuments
            .CountAsync(d => d.Status == KYCStatus.Pending && d.CreatedAt <= DateTime.UtcNow.AddHours(-24));
        var kycTotal = await _kycDb.KYCDocuments.CountAsync(d => d.Status != KYCStatus.Pending);
        var kycCompliance = kycTotal + kycPendingCount > 0
            ? (double)(kycTotal - kycBreached) / (kycTotal + kycPendingCount) * 100
            : 100.0;

        var disputeOpenCount = await _disputeDb.Disputes.CountAsync(d =>
            d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview);
        var disputeBreached = await _disputeDb.Disputes
            .CountAsync(d => (d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview)
                && d.CreatedAt <= DateTime.UtcNow.AddHours(-48));
        var disputeTotal = await _disputeDb.Disputes.CountAsync(d =>
            d.Status == DisputeStatus.Resolved || d.Status == DisputeStatus.Dismissed);
        var disputeCompliance = disputeTotal + disputeOpenCount > 0
            ? (double)(disputeTotal - disputeBreached) / (disputeTotal + disputeOpenCount) * 100
            : 100.0;

        return new SlaStatusResult(
            kycPendingCount, kycBreached, disputeOpenCount, disputeBreached,
            new SlaConfigResult(24, kycBreached, Math.Round(kycCompliance, 1)),
            new SlaConfigResult(48, disputeBreached, Math.Round(disputeCompliance, 1)));
    }

    public async Task<SidebarCountsResult> GetSidebarCountsAsync()
    {
        return new SidebarCountsResult(
            await _userManager.Users.CountAsync(),
            await _escrowDb.Transactions.CountAsync(),
            await _escrowDb.Transactions.CountAsync(t =>
                t.Status != TransactionStatus.Released
                && t.Status != TransactionStatus.Refunded
                && t.Status != TransactionStatus.Cancelled),
            await _paymentDb.PaymentLinks.CountAsync(),
            await _disputeDb.Disputes.CountAsync(d =>
                d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview),
            await _kycDb.KYCDocuments.CountAsync(d => d.Status == KYCStatus.Pending),
            await _escrowDb.Transactions.CountAsync());
    }
}
