using PayGuard.Maui.Models;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public interface IDisputeService
{
    Task<DisputeResult?> OpenAsync(Guid transactionId, OpenDisputeRequest request);
    Task<IReadOnlyList<DisputeResult>> ListAsync();
    Task<DisputeResult?> GetAsync(Guid id);
    Task<DisputeEvidenceResult?> AddEvidenceAsync(Guid id, AddEvidenceRequest request);
    Task<DisputeEvidenceResult?> UploadEvidenceAsync(Guid id, Stream fileStream, string fileName, string? description);
    Task<DisputeMessageResult?> AddMessageAsync(Guid id, AddDisputeMessageRequest request);
    Task<IReadOnlyList<DisputeMessageResult>> GetMessagesAsync(Guid id);
}

public class DisputeService : IDisputeService
{
    private readonly ApiClient _api;
    public DisputeService(ApiClient api) => _api = api;

    public async Task<DisputeResult?> OpenAsync(Guid transactionId, OpenDisputeRequest request)
        => await _api.PostAsync<DisputeResult>($"api/v1/dispute/{transactionId}", request);

    public async Task<IReadOnlyList<DisputeResult>> ListAsync()
        => await _api.GetAsync<List<DisputeResult>>("api/v1/dispute") ?? [];

    public async Task<DisputeResult?> GetAsync(Guid id)
        => await _api.GetAsync<DisputeResult>($"api/v1/dispute/{id}");

    public async Task<DisputeEvidenceResult?> AddEvidenceAsync(Guid id, AddEvidenceRequest request)
        => await _api.PostAsync<DisputeEvidenceResult>($"api/v1/dispute/{id}/evidence", request);

    public async Task<DisputeEvidenceResult?> UploadEvidenceAsync(Guid id, Stream fileStream, string fileName, string? description)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new StreamContent(fileStream), "File", fileName);
        if (!string.IsNullOrEmpty(description))
            content.Add(new StringContent(description), "Description");
        return await _api.UploadAsync<DisputeEvidenceResult>($"api/v1/dispute/{id}/evidence/upload", content);
    }

    public async Task<DisputeMessageResult?> AddMessageAsync(Guid id, AddDisputeMessageRequest request)
        => await _api.PostAsync<DisputeMessageResult>($"api/v1/dispute/{id}/messages", request);

    public async Task<IReadOnlyList<DisputeMessageResult>> GetMessagesAsync(Guid id)
        => await _api.GetAsync<List<DisputeMessageResult>>($"api/v1/dispute/{id}/messages") ?? [];
}
