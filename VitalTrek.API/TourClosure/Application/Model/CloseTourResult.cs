using VitalTrek.API.TourClosure.Domain.Model.Aggregates;

namespace VitalTrek.API.TourClosure.Application.Model;

public enum CloseTourStatus
{
    Closed,
    AlreadyClosed,
    Forbidden,
    TrackingSessionNotFound,
    GroupNotActive,
    OpenAlertsExist,
    OpenIncidentsExist,
    LocalRecordsPending,
    ReasonRequired,
    InvalidReturns,
    ConcurrentChange
}

public sealed record CloseTourResult(
    CloseTourStatus Status,
    TourSummary? Summary = null)
{
    public bool IsSuccess => (Status is CloseTourStatus.Closed or CloseTourStatus.AlreadyClosed) && Summary is not null;
}
