namespace PayGuard.Shared.DTOs;

public record ConsentContractResponse(
    string Title,
    string Version,
    string EffectiveDate,
    int FaceMatchMinimumPercent,
    IReadOnlyList<ConsentSectionResponse> Sections);

public record ConsentSectionResponse(string Heading, string Body);
