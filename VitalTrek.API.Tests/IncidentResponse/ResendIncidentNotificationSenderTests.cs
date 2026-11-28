using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VitalTrek.API.IncidentResponse.Application.Internal.OutboundServices.Notifications;
using VitalTrek.API.IncidentResponse.Infrastructure.Notifications;
using Xunit;

namespace VitalTrek.API.Tests.IncidentResponse;

/// <summary>
/// A T5: HTTP client tests for ResendIncidentNotificationSender covering acceptance,
/// 401 unauthorized, timeout, 429 rate limiting and idempotency key propagation.
/// </summary>
public sealed class ResendIncidentNotificationSenderTests
{
    private static ResendIncidentNotificationSender CreateSender(
        HttpMessageHandler handler,
        ResendEmailOptions? options = null)
    {
        var opts = options ?? new ResendEmailOptions
        {
            ApiKey = "re_test_key_123",
            FromAddress = "alerts@vitaltrek.test",
            BaseUrl = "https://api.resend.com/",
            TimeoutSeconds = 15
        };

        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(opts.BaseUrl)
        };

        return new ResendIncidentNotificationSender(
            httpClient,
            Options.Create(opts),
            NullLogger<ResendIncidentNotificationSender>.Instance);
    }

    private static IncidentNotificationMessage SampleMessage(Guid? id = null)
    {
        var notificationId = id ?? Guid.NewGuid();
        return new IncidentNotificationMessage(
            NotificationId: notificationId,
            IdempotencyKey: $"incident-notification-{notificationId:N}",
            RecipientAddress: "ops-team@vitaltrek.test",
            Subject: "Expedition emergency alert",
            Body: "Incident confirmed on route segment 2.");
    }

    [Fact]
    public async Task SendAsync_ReturnsAcceptedWithProviderId_AndNeverMarksDelivered()
    {
        var capturedIdempotencyKeys = new List<string>();
        var handler = new DelegateHttpMessageHandler((request, _) =>
        {
            if (request.Headers.TryGetValues("Idempotency-Key", out var values))
            {
                capturedIdempotencyKeys.AddRange(values);
            }

            var json = "{\"id\":\"re_msg_987654321\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        var sender = CreateSender(handler);
        var message = SampleMessage();

        var firstAttempt = await sender.SendAsync(message, CancellationToken.None);
        var retryAttempt = await sender.SendAsync(message, CancellationToken.None);

        Assert.Equal(IncidentNotificationSendOutcome.Accepted, firstAttempt.Outcome);
        Assert.Equal("re_msg_987654321", firstAttempt.ProviderMessageId);
        Assert.Equal(IncidentNotificationSendOutcome.Accepted, retryAttempt.Outcome);
        Assert.Equal("re_msg_987654321", retryAttempt.ProviderMessageId);
        Assert.Equal(2, capturedIdempotencyKeys.Count);
        Assert.All(capturedIdempotencyKeys, key => Assert.Equal(message.IdempotencyKey, key));
    }

    [Fact]
    public async Task SendAsync_ReturnsNotConfigured_WhenProviderReturns401Unauthorized()
    {
        var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));

        var sender = CreateSender(handler);
        var result = await sender.SendAsync(SampleMessage(), CancellationToken.None);

        Assert.Equal(IncidentNotificationSendOutcome.NotConfigured, result.Outcome);
        Assert.Equal("provider_unauthorized", result.Code);
        Assert.Null(result.ProviderMessageId);
    }

    [Fact]
    public async Task SendAsync_ReturnsUncertain_WhenHttpClientTimesOut()
    {
        var handler = new DelegateHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."));

        var sender = CreateSender(handler);
        var result = await sender.SendAsync(SampleMessage(), CancellationToken.None);

        Assert.Equal(IncidentNotificationSendOutcome.Uncertain, result.Outcome);
        Assert.Equal("provider_timeout", result.Code);
        Assert.Null(result.ProviderMessageId);
    }

    [Fact]
    public async Task SendAsync_ReturnsUncertain_WhenProviderReturns429TooManyRequests()
    {
        var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));

        var sender = CreateSender(handler);
        var result = await sender.SendAsync(SampleMessage(), CancellationToken.None);

        Assert.Equal(IncidentNotificationSendOutcome.Uncertain, result.Outcome);
        Assert.Equal("provider_rate_limited", result.Code);
        Assert.Null(result.ProviderMessageId);
    }

    [Fact]
    public async Task GetDeliveryStatusAsync_DistinguishesAcceptedFromDeliveredAndFailed()
    {
        var currentEvent = "sent";
        var handler = new DelegateHttpMessageHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/emails/re_msg_123", request.RequestUri?.AbsolutePath);
            var json = $"{{\"id\":\"re_msg_123\",\"last_event\":\"{currentEvent}\",\"created_at\":\"2026-11-28T17:00:00Z\"}}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        var sender = CreateSender(handler);

        var acceptedStatus = await sender.GetDeliveryStatusAsync("re_msg_123", CancellationToken.None);
        Assert.Equal(IncidentNotificationDeliveryOutcome.Accepted, acceptedStatus.Outcome);

        currentEvent = "delivered";
        var deliveredStatus = await sender.GetDeliveryStatusAsync("re_msg_123", CancellationToken.None);
        Assert.Equal(IncidentNotificationDeliveryOutcome.Delivered, deliveredStatus.Outcome);
        Assert.NotNull(deliveredStatus.OccurredAt);

        currentEvent = "bounced";
        var failedStatus = await sender.GetDeliveryStatusAsync("re_msg_123", CancellationToken.None);
        Assert.Equal(IncidentNotificationDeliveryOutcome.Failed, failedStatus.Outcome);
        Assert.Equal("provider_bounced", failedStatus.Code);
    }

    [Fact]
    public async Task GetDeliveryStatusAsync_ReturnsUnknown_WhenProviderReturns404()
    {
        var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        var sender = CreateSender(handler);
        var status = await sender.GetDeliveryStatusAsync("re_missing", CancellationToken.None);

        Assert.Equal(IncidentNotificationDeliveryOutcome.Unknown, status.Outcome);
        Assert.Equal("provider_message_not_found", status.Code);
    }

    private sealed class DelegateHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
