using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.AdminApi.Controllers;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Shared.Enums;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Tests the admin evidence-integrity verify endpoint (G13): content re-hash against the
/// recorded SHA-256 and, once ruled, the merkle-root anchor check.
/// </summary>
public class DisputesEvidenceVerifyTests : IDisposable
{
    private readonly DisputeDbContext _db;
    private readonly DisputeRepository _repository;
    private readonly DisputesController _controller;
    private readonly StubHandler _handler;

    private static readonly byte[] OriginalContent = Encoding.UTF8.GetBytes("original evidence bytes");
    private static readonly byte[] TamperedContent = Encoding.UTF8.GetBytes("tampered evidence bytes");
    private static readonly string OriginalHash = Convert.ToHexString(SHA256.HashData(OriginalContent)).ToLowerInvariant();
    private readonly Guid _buyer = Guid.NewGuid();

    public DisputesEvidenceVerifyTests()
    {
        var options = new DbContextOptionsBuilder<DisputeDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _db = new DisputeDbContext(options);
        _repository = new DisputeRepository(_db);

        _handler = new StubHandler(OriginalContent);
        _controller = new DisputesController(
            disputeService: null!,
            disputeRepository: _repository,
            escrowService: null!,
            adminService: null!,
            userManager: null!,
            configuration: null!,
            logger: Mock.Of<ILogger<DisputesController>>(),
            httpClient: new HttpClient(_handler));
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Seeds an open dispute with one evidence item whose hash matches OriginalContent.</summary>
    private async Task<Guid> SeedOpenDisputeAsync()
    {
        var dispute = new DisputeEntity(Guid.NewGuid(), _buyer, "Item not as described");
        await _repository.AddAsync(dispute);

        dispute.AddEvidence(_buyer, $"http://minio.local/evidence/disputes/{dispute.Id:N}/{OriginalHash}_proof.jpg",
            "proof photo", OriginalHash);
        await _repository.UpdateAsync(dispute);
        return dispute.Id;
    }

    /// <summary>Resolves the dispute so EvidenceMerkleRoot is anchored over current records.</summary>
    private static async Task ResolveWithAnchorAsync(DisputeRepository repository, DisputeDbContext db, DisputeEntity dispute, Guid adminId)
    {
        var notes = "Final ruling in favor of the seller with full release of the escrow";
        var root = DisputeResolutionService.ComputeEvidenceRoot(dispute, 0, 10000, notes);
        dispute.Resolve(adminId, notes, DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault,
            notes, DisputeResolutionType.SellerFull, 0, 10000, root);
        await repository.UpdateAsync(dispute);
        db.ChangeTracker.Clear();
    }

    private static T? ReadValue<T>(IActionResult result) =>
        ((result as OkObjectResult)?.Value) is T value ? value : default;

    [Fact]
    public async Task VerifyEvidence_IntactFile_Unanchored_ReportsVerified()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var dispute = await _repository.GetByIdAsync(disputeId);
        var evidenceId = dispute!.Evidence.Single().Id;

        var result = await _controller.VerifyEvidence(disputeId, evidenceId);
        var value = ReadValue<AdminEvidenceVerifyResult>(result);

        Assert.NotNull(value);
        Assert.False(value.Anchored);
        Assert.True(value.AnchorOk);
        Assert.True(value.ContentOk);
        Assert.True(value.Verified);
        Assert.Equal(OriginalHash, value.RecordedHash);
        Assert.Equal(OriginalHash, value.ComputedHash);
        Assert.Equal(OriginalContent.LongLength, value.FetchedBytes);
    }

    [Fact]
    public async Task VerifyEvidence_TamperedStoredFile_ReportsMismatch()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var dispute = await _repository.GetByIdAsync(disputeId);
        var evidenceId = dispute!.Evidence.Single().Id;

        // Simulate the stored object having been replaced with different bytes.
        _handler.Body = TamperedContent;

        var result = await _controller.VerifyEvidence(disputeId, evidenceId);
        var value = ReadValue<AdminEvidenceVerifyResult>(result);

        Assert.NotNull(value);
        Assert.True(value.Anchored == false);
        Assert.False(value.ContentOk);
        Assert.False(value.Verified);
        Assert.NotEqual(value.RecordedHash, value.ComputedHash);
        Assert.Contains("does not match", value.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VerifyEvidence_AnchoredRecordTampered_ReportsAnchorMismatch()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var dispute = await _repository.GetByIdAsync(disputeId)!;
        await ResolveWithAnchorAsync(_repository, _db, dispute!, Guid.NewGuid());
        dispute = await _repository.GetByIdAsync(disputeId);
        var evidenceId = dispute!.Evidence.Single().Id;

        // Tamper the resolution text AFTER anchoring (the anchored root no longer matches).
        _db.Attach(dispute);
        _db.Entry(dispute).Property(nameof(DisputeEntity.Resolution)).CurrentValue =
            "Final ruling in favor of the seller with full release of the escrow — tampered";
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var result = await _controller.VerifyEvidence(disputeId, evidenceId);
        var value = ReadValue<AdminEvidenceVerifyResult>(result);

        Assert.NotNull(value);
        Assert.True(value.Anchored);
        Assert.False(value.AnchorOk);
        Assert.True(value.ContentOk); // file itself is intact
        Assert.False(value.Verified); // but the anchored record has changed
        Assert.NotEqual(value.StoredRoot, value.RecomputedRoot);
    }

    [Fact]
    public async Task VerifyEvidence_UnknownDisputeOrEvidence_ReturnsNotFound()
    {
        var disputeId = await SeedOpenDisputeAsync();

        Assert.IsType<NotFoundObjectResult>(await _controller.VerifyEvidence(Guid.NewGuid(), Guid.NewGuid()));
        Assert.IsType<NotFoundObjectResult>(await _controller.VerifyEvidence(disputeId, Guid.NewGuid()));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public byte[] Body { get; set; }

        public StubHandler(byte[] body) => Body = body;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Body)
            });
    }
}
