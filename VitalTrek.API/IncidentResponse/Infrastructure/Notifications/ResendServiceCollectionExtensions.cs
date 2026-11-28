using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalTrek.API.IncidentResponse.Application.Internal.OutboundServices.Notifications;

namespace VitalTrek.API.IncidentResponse.Infrastructure.Notifications;

/// <summary>
/// Dependency injection extensions for the Resend notification provider.
/// </summary>
public static class ResendServiceCollectionExtensions
{
    public static IServiceCollection AddResendIncidentNotifications(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<ResendEmailOptions>(
            configuration.GetSection(ResendEmailOptions.SectionName));

        services.PostConfigure<ResendEmailOptions>(options =>
        {
            var apiKey = Environment.GetEnvironmentVariable(ResendEmailOptions.ApiKeyEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                options.ApiKey = apiKey.Trim();
            }

            var fromAddress = Environment.GetEnvironmentVariable(ResendEmailOptions.FromAddressEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromAddress))
            {
                options.FromAddress = fromAddress.Trim();
            }
        });

        services.AddHttpClient<IIncidentNotificationSender, ResendIncidentNotificationSender>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<ResendEmailOptions>>().Value;
            var baseUrl = string.IsNullOrWhiteSpace(options.BaseUrl)
                ? "https://api.resend.com/"
                : options.BaseUrl.TrimEnd("/".ToCharArray()) + "/";
            client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds > 0 ? options.TimeoutSeconds : 15);
        });

        return services;
    }
}
