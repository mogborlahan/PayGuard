namespace PayGuard.Shared.Consent;

public sealed record ConsentSection(string Heading, string Body);

public static class AcceptanceUsageContract
{
    public const string Title = "Acceptance and Usage Contract";
    public const string Version = "v1.0";
    public const string EffectiveDate = "2026-08-07";
    public const int FaceMatchMinimumPercent = 80;

    public static bool IsCurrentVersion(string? version) =>
        string.Equals(version?.Trim(), Version, StringComparison.Ordinal);

    public static IReadOnlyList<ConsentSection> Sections { get; } =
    [
        new(
            "1. What you are accepting",
            "By continuing, you ask PayGuard to create and maintain an account for your use of its escrow and payment-link features. You agree to provide accurate information, follow applicable law, and use the service only for genuine transactions. This contract applies alongside service-specific instructions shown in the app."),
        new(
            "2. NIN and liveness verification",
            "To establish that you are the person opening this account, PayGuard will collect your National Identification Number (NIN) and submit it to an authorized identity-verification process. We may retrieve identity details returned by that process, including your name and reference photograph. You will also be asked to complete a liveness check. Your liveness result will be cross-referenced against the available identity photograph for face matching, with a minimum match threshold of 80%. A result below 80%, an unclear capture, a mismatch, or suspected manipulation may stop registration or require additional review. Passing the check does not guarantee approval where other risk or compliance checks are unresolved."),
        new(
            "3. How verification data is used",
            "Your NIN, liveness result, face-match result, verification references, and related account details are used to verify identity, prevent impersonation and fraud, protect escrow transactions, satisfy compliance obligations, and support security investigations. Access is limited to authorized PayGuard personnel and verification providers acting for these purposes. Records may be retained for as long as reasonably necessary for those purposes, legal obligations, disputes, and audit requirements."),
        new(
            "4. Your responsibilities",
            "You must use your own NIN and your own face during verification; keep your credentials and device secure; keep account information current; and promptly report suspected compromise or unauthorized activity. Do not register for another person, submit altered documents, misrepresent a transaction, move prohibited goods or funds, or attempt to bypass a verification, payment, risk, or account control."),
        new(
            "5. Acceptable use of PayGuard",
            "Use PayGuard only for lawful personal or business transactions that you are authorized to make. Escrow protects the transaction flow; it does not make an unlawful transaction lawful, guarantee delivery, replace your inspection obligations, or remove the need to resolve disputes honestly. PayGuard may pause, limit, review, or close activity where required for safety, fraud prevention, compliance, system integrity, or a reported dispute."),
        new(
            "6. Communications and records",
            "You agree that PayGuard may contact you through the email address, phone number, voice channel, or in-app notifications linked to your account for verification, security alerts, transaction updates, support, and legally required notices. You are responsible for reviewing important notices and keeping your contact details reachable."),
        new(
            "7. Your agreement",
            "You confirm that you have read and understood this Acceptance and Usage Contract, that the information and identity evidence you provide will be yours and accurate, and that you authorize the NIN, liveness, and face-match checks described above. You understand that you may stop instead of creating an account.")
    ];
}
