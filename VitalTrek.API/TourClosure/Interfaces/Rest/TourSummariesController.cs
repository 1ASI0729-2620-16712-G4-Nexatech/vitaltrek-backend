using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL.Resources;
using VitalTrek.API.IAM.Domain.Model.ValueObjects;
using VitalTrek.API.IAM.Infrastructure.Pipeline.Middleware.Attributes;
using VitalTrek.API.IAM.Infrastructure.Pipeline.Middleware.Extensions;
using VitalTrek.API.IAM.Interfaces.ACL.Resources;
using VitalTrek.API.TourClosure.Application.Model;
using VitalTrek.API.TourClosure.Application.Services;
using VitalTrek.API.TourClosure.Domain.Model.Commands;
using VitalTrek.API.TourClosure.Domain.Model.Queries;
using VitalTrek.API.TourClosure.Interfaces.Rest.Resources;
using VitalTrek.API.TourClosure.Interfaces.Rest.Transform;

namespace VitalTrek.API.TourClosure.Interfaces.Rest
{
    [ApiController]
    [Authorize]
    [Route("api/v1/tour-summaries")]
    [Produces(MediaTypeNames.Application.Json)]
    public class TourSummariesController : ControllerBase
    {
        private readonly ITourSummaryCommandService _commandService;
        private readonly ITourSummaryQueryService _queryService;
        private readonly IExpeditionSetupContextFacade _expeditionSetupFacade;

        private AuthenticatedActor Actor => HttpContext.GetAuthenticatedActor()!;

        public TourSummariesController(
            ITourSummaryCommandService commandService,
            ITourSummaryQueryService queryService,
            IExpeditionSetupContextFacade expeditionSetupFacade)
        {
            _commandService = commandService;
            _queryService = queryService;
            _expeditionSetupFacade = expeditionSetupFacade;
        }

        [HttpPost]
        [Authorize(Role.OperationsAdministrator, Role.FieldGuide)]
        [ProducesResponseType(typeof(TourSummaryResource), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(TourSummaryResource), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> CloseTour([FromBody] CloseTourResource resource, CancellationToken cancellationToken)
        {
            if (resource is null || resource.ExpeditionGroupId <= 0)
                return BadRequest();

            if (resource.Returns?.Any(item => item is null) == true) return BadRequest();

            var command = new CloseTourCommand(
                Actor,
                resource.ExpeditionGroupId,
                resource.Notes ?? string.Empty,
                resource.Returns?.Select(item => new ExpeditionWearableReturn(item.WearableId, item.Condition))
                    .ToArray() ?? [],
                resource.PendingLocalRecordCount,
                resource.AcknowledgeOpenIncidents,
                resource.AcknowledgeIncomplete,
                resource.TrackingSessionId
            );

            var result = await _commandService.CloseAsync(command, cancellationToken);
            if (!result.IsSuccess || result.Summary is null)
                return MapCloseError(result.Status);

            var response = TourSummaryResourceFromEntityAssembler.ToResourceFromEntity(result.Summary);
            if (result.Status == CloseTourStatus.AlreadyClosed) return Ok(response);
            return CreatedAtAction(nameof(GetById), new { id = result.Summary.Id }, response);
        }

        private IActionResult MapCloseError(CloseTourStatus status) => status switch
        {
            CloseTourStatus.Forbidden => NotFound(),
            CloseTourStatus.TrackingSessionNotFound => ClosureProblem(409, "TourClosure.CurrentSessionRequired",
                "Close the expedition using its current tracking session."),
            CloseTourStatus.GroupNotActive => ClosureProblem(409, "TourClosure.GroupNotActive",
                "Only an active expedition can be closed."),
            CloseTourStatus.OpenAlertsExist => ClosureProblem(409, "TourClosure.OpenAlerts",
                "Acknowledge or resolve active safety alerts before closing the expedition."),
            CloseTourStatus.OpenIncidentsExist => ClosureProblem(409, "TourClosure.OpenIncidents",
                "Review and confirm the outstanding incidents before closing the expedition."),
            CloseTourStatus.LocalRecordsPending => ClosureProblem(409, "TourClosure.PendingLocalRecords",
                "Synchronize or acknowledge the records pending on this device."),
            CloseTourStatus.ReasonRequired => ClosureProblem(400, "TourClosure.ReasonRequired",
                "Record a reason for closing with warnings."),
            CloseTourStatus.InvalidReturns => ClosureProblem(400, "TourClosure.InvalidReturns",
                "Report the condition of each outstanding assigned wearable exactly once."),
            CloseTourStatus.ConcurrentChange => ClosureProblem(409, "TourClosure.ConcurrentChange",
                "Refresh the expedition and retry closing it."),
            _ => BadRequest()
        };

        private ObjectResult ClosureProblem(int status, string code, string detail) =>
            Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });

        [HttpPost("{id:int}/publish")]
        [Authorize(Role.OperationsAdministrator, Role.FieldGuide)]
        [ProducesResponseType(typeof(TourSummaryResource), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> PublishTour(int id)
        {
            var existing = await _queryService.Handle(new GetTourSummaryByIdQuery(id));
            if (existing == null || existing.AgencyId != Actor.AgencyId)
                return NotFound();

            if (!await _expeditionSetupFacade.CanAccessExpeditionGroup(Actor, existing.ExpeditionGroupId))
                return Forbid();

            var result = await _commandService.Handle(new PublishTourSummaryCommand(id));
            if (result == null) return NotFound();

            var response = TourSummaryResourceFromEntityAssembler.ToResourceFromEntity(result);
            return Ok(response);
        }

        [HttpGet("{id:int}")]
        [Authorize(Role.OperationsAdministrator, Role.FieldGuide)]
        [ProducesResponseType(typeof(TourSummaryResource), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetById(int id)
        {
            var result = await _queryService.Handle(new GetTourSummaryByIdQuery(id));
            if (result == null || result.AgencyId != Actor.AgencyId)
                return NotFound();

            if (!await _expeditionSetupFacade.CanAccessExpeditionGroup(Actor, result.ExpeditionGroupId))
                return Forbid();

            return Ok(TourSummaryResourceFromEntityAssembler.ToResourceFromEntity(result));
        }

        [HttpGet("group/{groupId:int}")]
        [Authorize(Role.OperationsAdministrator, Role.FieldGuide, Role.AdventureTourist)]
        [ProducesResponseType(typeof(TourSummaryResource), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetByGroupId(int groupId)
        {
            if (!await _expeditionSetupFacade.CanAccessExpeditionGroup(Actor, groupId))
                return NotFound();

            var result = await _queryService.Handle(new GetTourSummaryByGroupIdQuery(Actor.AgencyId, groupId));
            if (result == null)
                return NotFound();

            if (Actor.RoleCode == Role.AdventureTourist.ToCode())
                return Ok(TourSummaryResourceFromEntityAssembler.ToTouristResource(result));
            return Ok(TourSummaryResourceFromEntityAssembler.ToResourceFromEntity(result));
        }

        [HttpGet("agency/{agencyId:int}")]
        [Authorize(Role.OperationsAdministrator, Role.FieldGuide)]
        [ProducesResponseType(typeof(IEnumerable<TourSummaryResource>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<IEnumerable<TourSummaryResource>>> GetByAgencyId(int agencyId)
        {
            if (agencyId != Actor.AgencyId)
                return NotFound();

            var results = await _queryService.Handle(new GetAllTourSummariesByAgencyIdQuery(Actor.AgencyId));
            if (Actor.RoleCode != Role.OperationsAdministrator.ToCode())
            {
                var allowedGroups = await _expeditionSetupFacade.FindAccessibleExpeditionGroupIds(Actor);
                results = results.Where(summary => allowedGroups.Contains(summary.ExpeditionGroupId));
            }

            var resources = results.Select(TourSummaryResourceFromEntityAssembler.ToResourceFromEntity);
            return Ok(resources);
        }
    }
}
