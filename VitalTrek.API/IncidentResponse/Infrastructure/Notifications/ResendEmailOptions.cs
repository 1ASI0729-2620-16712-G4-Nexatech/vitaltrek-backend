namespace VitalTrek.API.IncidentResponse.Infrastructure.Notifications;

/// <summary>
/// Configuration options for the Resend external email provider.
/// </summary>
public sealed class ResendEmailOptions
{
    public const string SectionName = "Resend";
    public const string ApiKeyEnvironmentVariable = "RESEND_API_KEY";
    public const string FromAddressEnvironmentVariable = "NOTIFICATION_FROM";

    public string ApiKey { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.resend.com/";
    public int TimeoutSeconds { get; set; } = 15;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(FromAddress);
}
