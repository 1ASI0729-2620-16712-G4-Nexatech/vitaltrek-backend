using VitalTrek.API.TourClosure.Domain.Model.Aggregates;

namespace VitalTrek.API.TourClosure.Application.Model;

public enum CloseTourStatus
{
    Closed,
    TourAlreadyClosed,
    TrackingSessionNotFound,
    OpenAlertsExist,
    OpenIncidentsExist,
    WearablesNotReturned
}

public sealed record CloseTourResult(
    CloseTourStatus Status,
    TourSummary? Summary = null)
{
    public bool IsSuccess => Status == CloseTourStatus.Closed && Summary is not null;
}