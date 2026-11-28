using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.IAM.Domain.Model.ValueObjects;
using VitalTrek.API.IAM.Infrastructure.Pipeline.Middleware.Attributes;
using VitalTrek.API.IAM.Infrastructure.Pipeline.Middleware.Extensions;
using VitalTrek.API.IAM.Interfaces.ACL.Resources;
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
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> CloseTour([FromBody] CloseTourResource resource)
        {
            if (resource is null || resource.ExpeditionGroupId <= 0)
                return BadRequest();

            if (!await _expeditionSetupFacade.CanAccessExpeditionGroup(Actor, resource.ExpeditionGroupId))
                return Forbid();

            var command = new CloseTourCommand(
                resource.ExpeditionGroupId,
                Actor.AgencyId,
                resource.Notes ?? string.Empty,
                resource.TrackingSessionId
            );

            var result = await _commandService.Handle(command);
            if (result == null) return BadRequest();

            var response = TourSummaryResourceFromEntityAssembler.ToResourceFromEntity(result);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, response);
        }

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
        [Authorize(Role.OperationsAdministrator, Role.FieldGuide)]
        [ProducesResponseType(typeof(TourSummaryResource), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetByGroupId(int groupId)
        {
            if (!await _expeditionSetupFacade.CanAccessExpeditionGroup(Actor, groupId))
                return Forbid();

            var result = await _queryService.Handle(new GetTourSummaryByGroupIdQuery(groupId));
            if (result == null || result.AgencyId != Actor.AgencyId)
                return NotFound();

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
                return Forbid();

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