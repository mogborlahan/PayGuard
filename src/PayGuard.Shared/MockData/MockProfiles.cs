namespace PayGuard.Shared.MockData;

/// <summary>
/// Centralised mock test profiles for development/testing. Every mock adapter
/// (identity, bank, IVR, mock flow controller) and the seed-data script draw from
/// these profiles so that the same name appears for NIN, BVN, account number,
/// email, phone, and username — eliminating name-mismatch errors during testing.
///
/// Profiles are selected by the last digit of the identifier (NIN/BVN/account).
/// The 5 profiles cover a realistic Nigerian demographic spread.
/// </summary>
public static class MockProfiles
{
    public record MockProfile(
        string FirstName,
        string LastName,
        string DateOfBirth,
        string Nin,          // 11-digit NIN (last digit selects profile)
        string Bvn,          // 11-digit BVN (last digit selects profile)
        string Phone,        // e.g. "08011111111"
        string Email,        // e.g. "adebayo.okafor@test.com"
        string Username,     // e.g. "adebayo.okafor"
        string BankAccount,  // e.g. "0123456789"
        string BankCode,     // e.g. "044" (GTBank)
        string BankName,     // e.g. "GTBank"
        string PhotoUrl
    );

    // Profile 0 → last digit 0 or 5, profile 1 → 1 or 6, etc.
    // NINs and BVNs are 11 digits; the last digit must match the profile index.
    public static readonly MockProfile[] Profiles =
    [
        new("Adebayo",  "Okafor",  "1990-05-15", "12345678910", "22345678910", "08011111111", "adebayo.okafor@test.com",  "adebayo_okafor",  "0123456780", "058", "GTBank",                                    "https://mock-storage.payguard.local/photos/user-1.jpg"),
        new("Chiamaka", "Eze",     "1988-11-22", "12345678921", "22345678921", "08022222222", "chiamaka.eze@test.com",    "chiamaka_eze",    "0234567891", "044", "Access Bank",                                "https://mock-storage.payguard.local/photos/user-2.jpg"),
        new("Emeka",    "Okonkwo", "1995-03-08", "12345678932", "22345678932", "08033333333", "emeka.okonkwo@test.com",   "emeka_okonkwo",   "0345678922", "033", "United Bank for Africa (UBA)",               "https://mock-storage.payguard.local/photos/user-3.jpg"),
        new("Funmilayo","Balogun", "1992-07-30", "12345678943", "22345678943", "08044444444", "funmilayo.balogun@test.com","funmilayo_balogun","0456789033", "035", "Wema Bank",                                  "https://mock-storage.payguard.local/photos/user-4.jpg"),
        new("Ibrahim",  "Musa",    "1987-12-01", "12345678954", "22345678954", "08055555555", "ibrahim.musa@test.com",    "ibrahim_musa",    "0567890144", "214", "First City Monument Bank (FCMB)",            "https://mock-storage.payguard.local/photos/user-5.jpg"),
    ];

    /// <summary>
    /// Selects a profile based on the last digit of the given identifier
    /// (NIN, BVN, account number, phone number, etc.).
    /// </summary>
    public static MockProfile ProfileFor(string? identifier)
    {
        var digit = 0;
        if (!string.IsNullOrEmpty(identifier))
        {
            var last = identifier[^1];
            if (char.IsDigit(last))
                digit = (last - '0') % Profiles.Length;
        }
        return Profiles[digit];
    }

    /// <summary>Full name: "First Last"</summary>
    public static string FullName(this MockProfile p) => $"{p.FirstName} {p.LastName}";
}
