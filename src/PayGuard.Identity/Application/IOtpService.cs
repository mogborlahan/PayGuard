namespace PayGuard.Identity.Application;

public interface IOtpService
{
    Task<string> GenerateOtpAsync(string key, TimeSpan expiry);
    Task<bool> ValidateOtpAsync(string key, string otp);
}
