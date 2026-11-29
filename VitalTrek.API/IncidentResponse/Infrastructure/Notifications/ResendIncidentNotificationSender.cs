using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalTrek.API.IncidentResponse.Application.Internal.OutboundServices.Notifications;

namespace VitalTrek.API.IncidentResponse.Infrastructure.Notifications;

/// <summary>
/// Typed HTTP adapter that delivers incident notifications through Resend.
/// </summary>
public sealed class ResendIncidentNotificationSender(
    HttpClient httpClient,
    IOptions<ResendEmailOptions> options,
    ILogger<ResendIncidentNotificationSender> logger)
    : IIncidentNotificationSender
{
    private readonly ResendEmailOptions _options = options.Value;

    public async Task<IncidentNotificationSendResult> SendAsync(
        IncidentNotificationMessage message,
        CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            logger.LogWarning("Resend provider is not configured; notification {NotificationId} remains pending.", message.NotificationId);
            return IncidentNotificationSendResult.NotConfigured();
        }

        var payload = new ResendSendEmailRequest(
            _options.FromAddress,
            [message.RecipientAddress],
            message.Subject,
            message.Body);

        using var request = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", message.IdempotencyKey);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadFromJsonAsync<ResendSendEmailResponse>(cancellationToken: cancellationToken);
                if (!string.IsNullOrWhiteSpace(body?.Id))
                {
                    return IncidentNotificationSendResult.Accepted(body.Id);
                }

                logger.LogWarning("Resend returned 2xx without message id for notification {NotificationId}.", message.NotificationId);
                return IncidentNotificationSendResult.Uncertain("provider_invalid_response");
            }

            var statusCode = (int)response.StatusCode;
            logger.LogWarning("Resend rejected or failed send for notification {NotificationId} with HTTP {StatusCode}.", message.NotificationId, statusCode);

            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    IncidentNotificationSendResult.NotConfigured("provider_unauthorized"),
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                    IncidentNotificationSendResult.Rejected($"provider_rejected_{statusCode}"),
                HttpStatusCode.TooManyRequests =>
                    IncidentNotificationSendResult.Uncertain("provider_rate_limited"),
                _ =>
                    IncidentNotificationSendResult.Uncertain($"provider_http_{statusCode}")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Resend send timed out for notification {NotificationId}.", message.NotificationId);
            return IncidentNotificationSendResult.Uncertain("provider_timeout");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Network error calling Resend for notification {NotificationId}.", message.NotificationId);
            return IncidentNotificationSendResult.Uncertain("provider_network_error");
        }
        catch (JsonException)
        {
            return IncidentNotificationSendResult.Uncertain("provider_invalid_response");
        }
    }

    public async Task<IncidentNotificationDeliveryStatus> GetDeliveryStatusAsync(
        string providerMessageId,
        CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown, "provider_not_configured");
        }

        if (string.IsNullOrWhiteSpace(providerMessageId))
        {
            return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown, "missing_provider_message_id");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"emails/{Uri.EscapeDataString(providerMessageId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var code = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "provider_unauthorized",
                    HttpStatusCode.NotFound => "provider_message_not_found",
                    HttpStatusCode.TooManyRequests => "provider_rate_limited",
                    _ => $"provider_http_{(int)response.StatusCode}"
                };
                return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown, code);
            }

            var body = await response.Content.ReadFromJsonAsync<ResendRetrieveEmailResponse>(cancellationToken: cancellationToken);
            if (!string.Equals(body?.Id, providerMessageId, StringComparison.Ordinal))
                return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown,
                    "provider_invalid_response");

            // Resend reports when the message was created, but this endpoint does not timestamp the last event.
            var normalizedEvent = body?.LastEvent?.Trim().ToLowerInvariant();
            return normalizedEvent switch
            {
                "delivered" or "opened" or "clicked" =>
                    new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Delivered),
                "bounced" or "failed" or "complained" or "canceled" or "suppressed" =>
                    new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Failed, $"provider_{normalizedEvent}"),
                "sent" or "queued" or "delivery_delayed" or "scheduled" =>
                    new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Accepted),
                _ =>
                    new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown, "provider_unknown_event")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown, "provider_timeout");
        }
        catch (HttpRequestException)
        {
            return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown, "provider_network_error");
        }
        catch (JsonException)
        {
            return new IncidentNotificationDeliveryStatus(IncidentNotificationDeliveryOutcome.Unknown,
                "provider_invalid_response");
        }
    }
}
