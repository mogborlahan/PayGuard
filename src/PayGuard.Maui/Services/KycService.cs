using System.Net.Http.Json;
using PayGuard.Maui.Models;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public record KycStatusResult(string Status, IReadOnlyList<KycDocumentResult> Documents);

public interface IKycService
{
    Task<IReadOnlyList<KycDocumentResult>> GetDocumentsAsync();
    Task<KycStatusResult?> GetStatusAsync();
    Task<KycDocumentResult?> SubmitAsync(SubmitDocumentRequest request);
    Task<KycDocumentResult?> ResubmitAsync(Guid documentId, SubmitDocumentRequest request);
    Task<KycDocumentResult?> UploadAsync(string documentType, Stream fileStream, string fileName);
}

public class KycService : IKycService
{
    private readonly ApiClient _api;
    private readonly HttpClient _http;
    public KycService(ApiClient api, HttpClient http) { _api = api; _http = http; }

    public async Task<IReadOnlyList<KycDocumentResult>> GetDocumentsAsync()
        => await _api.GetAsync<List<KycDocumentResult>>("api/v1/kyc/documents") ?? [];

    public async Task<KycStatusResult?> GetStatusAsync()
        => await _api.GetAsync<KycStatusResult>("api/v1/kyc/status");

    public async Task<KycDocumentResult?> SubmitAsync(SubmitDocumentRequest request)
        => await _api.PostAsync<KycDocumentResult>("api/v1/kyc/documents", request);

    public async Task<KycDocumentResult?> ResubmitAsync(Guid documentId, SubmitDocumentRequest request)
        => await _api.PostAsync<KycDocumentResult>($"api/v1/kyc/documents/{documentId}/resubmit", request);

    public async Task<KycDocumentResult?> UploadAsync(string documentType, Stream fileStream, string fileName)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new StringContent(documentType), "DocumentType");
        content.Add(new StreamContent(fileStream), "File", fileName);
        return await _api.UploadAsync<KycDocumentResult>("api/v1/kyc/documents/upload", content);
    }
}
