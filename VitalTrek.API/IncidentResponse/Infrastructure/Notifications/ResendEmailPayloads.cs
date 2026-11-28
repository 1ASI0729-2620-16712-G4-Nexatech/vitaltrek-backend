using System.Text.Json.Serialization;

namespace VitalTrek.API.IncidentResponse.Infrastructure.Notifications;

internal sealed record ResendSendEmailRequest(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("to")] IReadOnlyList<string> To,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("text")] string Text);

internal sealed record ResendSendEmailResponse(
    [property: JsonPropertyName("id")] string? Id);

internal sealed record ResendRetrieveEmailResponse(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("last_event")] string? LastEvent,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt);
