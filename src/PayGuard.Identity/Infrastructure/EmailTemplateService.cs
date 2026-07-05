using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Provides template rendering for transactional emails and SMS messages.
/// Templates use {{Placeholder}} syntax for substitution.
/// In production, templates can be stored in SystemConfiguration or a database.
/// </summary>
public class EmailTemplateService
{
    private readonly ILogger<EmailTemplateService> _logger;
    private static readonly IReadOnlyDictionary<string, TemplateDefinition> Templates = new Dictionary<string, TemplateDefinition>
    {
        ["otp-email"] = new(
            Subject: "Your PayGuard Verification Code",
            Body: """
                <!DOCTYPE html>
                <html>
                <head><meta charset="utf-8"></head>
                <body style="font-family: Arial, sans-serif; max-width: 480px; margin: 0 auto; padding: 24px;">
                    <div style="text-align: center; margin-bottom: 24px;">
                        <h1 style="color: #1a1a2e;">PayGuard</h1>
                        <p style="color: #666;">Secure Transaction Platform</p>
                    </div>
                    <div style="background: #f8f9fa; border-radius: 8px; padding: 24px; text-align: center;">
                        <h2 style="color: #1a1a2e; margin-top: 0;">Your Verification Code</h2>
                        <div style="font-size: 36px; font-weight: bold; letter-spacing: 8px; color: #e94560; margin: 24px 0;">
                            {{OTP}}
                        </div>
                        <p style="color: #666; font-size: 14px;">
                            This code expires in <strong>{{EXPIRY_MINUTES}} minutes</strong>.
                            If you didn't request this, please ignore this email.
                        </p>
                    </div>
                    <p style="color: #999; font-size: 12px; text-align: center; margin-top: 24px;">
                        &copy; 2026 PayGuard. All rights reserved.
                    </p>
                </body>
                </html>
                """
        ),
        ["otp-sms"] = new(
            Subject: null,
            Body: "Your PayGuard verification code is: {{OTP}}. Expires in {{EXPIRY_MINUTES}} minutes."
        ),
        ["password-reset"] = new(
            Subject: "Reset Your PayGuard Password",
            Body: """
                <!DOCTYPE html>
                <html>
                <head><meta charset="utf-8"></head>
                <body style="font-family: Arial, sans-serif; max-width: 480px; margin: 0 auto; padding: 24px;">
                    <div style="text-align: center; margin-bottom: 24px;">
                        <h1 style="color: #1a1a2e;">PayGuard</h1>
                        <p style="color: #666;">Secure Transaction Platform</p>
                    </div>
                    <div style="background: #f8f9fa; border-radius: 8px; padding: 24px;">
                        <h2 style="color: #1a1a2e; margin-top: 0;">Password Reset Request</h2>
                        <p style="color: #333;">Hi {{USER_NAME}},</p>
                        <p style="color: #666;">
                            We received a request to reset your PayGuard password.
                            Use the code below to reset it:
                        </p>
                        <div style="font-size: 28px; font-weight: bold; letter-spacing: 6px; color: #e94560; text-align: center; margin: 24px 0;">
                            {{RESET_CODE}}
                        </div>
                        <p style="color: #666; font-size: 14px;">
                            This code expires in <strong>{{EXPIRY_MINUTES}} minutes</strong>.
                            If you didn't request a password reset, please ignore this email.
                        </p>
                    </div>
                    <p style="color: #999; font-size: 12px; text-align: center; margin-top: 24px;">
                        &copy; 2026 PayGuard. All rights reserved.
                    </p>
                </body>
                </html>
                """
        ),
        ["password-reset-sms"] = new(
            Subject: null,
            Body: "PayGuard password reset code: {{RESET_CODE}}. Expires in {{EXPIRY_MINUTES}} minutes. If you didn't request this, ignore."
        ),
        ["step-up-otp"] = new(
            Subject: "PayGuard — Confirm High-Risk Action",
            Body: """
                <!DOCTYPE html>
                <html>
                <head><meta charset="utf-8"></head>
                <body style="font-family: Arial, sans-serif; max-width: 480px; margin: 0 auto; padding: 24px;">
                    <div style="text-align: center; margin-bottom: 24px;">
                        <h1 style="color: #1a1a2e;">PayGuard</h1>
                        <p style="color: #666;">Secure Transaction Platform</p>
                    </div>
                    <div style="background: #fff3e0; border-radius: 8px; padding: 24px; text-align: center;">
                        <h2 style="color: #e65100; margin-top: 0;">⚠️ Confirm High-Risk Action</h2>
                        <p style="color: #333; font-size: 14px;">
                            A high-risk action requires your confirmation.
                            Use the code below to verify your identity:
                        </p>
                        <div style="font-size: 36px; font-weight: bold; letter-spacing: 8px; color: #e65100; margin: 24px 0;">
                            {{OTP}}
                        </div>
                        <p style="color: #666; font-size: 14px;">
                            This code expires in <strong>{{EXPIRY_MINUTES}} minutes</strong>.
                            If you didn't request this, please contact support immediately.
                        </p>
                    </div>
                    <p style="color: #999; font-size: 12px; text-align: center; margin-top: 24px;">
                        &copy; 2026 PayGuard. All rights reserved.
                    </p>
                </body>
                </html>
                """
        ),
        ["step-up-otp-sms"] = new(
            Subject: null,
            Body: "PayGuard: Your step-up verification code is {{OTP}}. Expires in {{EXPIRY_MINUTES}} minutes. Do not share this code."
        )
    };

    public EmailTemplateService(ILogger<EmailTemplateService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Renders an email template by replacing placeholders with the provided values.
    /// Returns (subject, htmlBody) or null if template not found.
    /// </summary>
    public (string subject, string body)? RenderEmailTemplate(string templateName, IReadOnlyDictionary<string, string> parameters)
    {
        if (!Templates.TryGetValue(templateName, out var template) || template.Subject is null)
        {
            _logger.LogWarning("Email template '{TemplateName}' not found or has no subject", templateName);
            return null;
        }

        return (Substitute(template.Subject, parameters), Substitute(template.Body, parameters));
    }

    /// <summary>
    /// Renders an SMS template by replacing placeholders with the provided values.
    /// Returns the message body or null if template not found.
    /// </summary>
    public string? RenderSmsTemplate(string templateName, IReadOnlyDictionary<string, string> parameters)
    {
        if (!Templates.TryGetValue(templateName, out var template))
        {
            _logger.LogWarning("SMS template '{TemplateName}' not found", templateName);
            return null;
        }

        return Substitute(template.Body, parameters);
    }

    private static string Substitute(string text, IReadOnlyDictionary<string, string> parameters)
    {
        return parameters.Aggregate(text, (current, kv) =>
            current.Replace($"{{{{{kv.Key}}}}}", kv.Value));
    }

    private sealed record TemplateDefinition(string? Subject, string Body);
}
