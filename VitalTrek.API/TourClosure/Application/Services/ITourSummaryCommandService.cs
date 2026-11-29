using System.Threading.Tasks;
using VitalTrek.API.TourClosure.Application.Model;
using VitalTrek.API.TourClosure.Domain.Model.Aggregates;
using VitalTrek.API.TourClosure.Domain.Model.Commands;

namespace VitalTrek.API.TourClosure.Application.Services
{
    public interface ITourSummaryCommandService
    {
        Task<CloseTourResult> CloseAsync(CloseTourCommand command, CancellationToken cancellationToken = default);
        Task<TourSummary?> Handle(CloseTourCommand command);
        Task<TourSummary?> Handle(PublishTourSummaryCommand command);
    }
}
