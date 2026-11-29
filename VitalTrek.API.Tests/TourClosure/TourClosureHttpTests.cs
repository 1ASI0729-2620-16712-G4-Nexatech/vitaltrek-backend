using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VitalTrek.API.CheckpointSync.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.FieldTracking.Interfaces.ACL;
using VitalTrek.API.IAM.Application.Internal.OutboundServices;
using VitalTrek.API.IAM.Application.Services;
using VitalTrek.API.IAM.Domain.Model.Aggregates;
using VitalTrek.API.IAM.Domain.Model.Commands;
using VitalTrek.API.IAM.Application.Errors;
using VitalTrek.API.IAM.Domain.Model.Queries;
using VitalTrek.API.IAM.Infrastructure.Pipeline.Middleware.Extensions;
using VitalTrek.API.IAM.Infrastructure.Tokens.JWT.Configuration;
using VitalTrek.API.IAM.Infrastructure.Tokens.JWT.Services;
using VitalTrek.API.IAM.Interfaces.ACL;
using VitalTrek.API.IncidentResponse.Interfaces.ACL;
using VitalTrek.API.SafetyMonitoring.Interfaces.ACL;
using VitalTrek.API.Shared.Application.Patterns;
using VitalTrek.API.Shared.Domain.Repositories;
using VitalTrek.API.Shared.Infrastructure.Interfaces.Asp.Configuration;
using VitalTrek.API.Tests.Support;
using VitalTrek.API.TourClosure.Application.Internal.CommandServices;
using VitalTrek.API.TourClosure.Application.Internal.QueryServices;
using VitalTrek.API.TourClosure.Application.Services;
using VitalTrek.API.TourClosure.Domain.Repositories;
using VitalTrek.API.TourClosure.Interfaces.Rest;
using Xunit;

namespace VitalTrek.API.Tests.TourClosure;

public sealed class TourClosureHttpTests : IAsyncLifetime
{
    private const string Secret = "vitaltrek-tc-test-signing-key-only-not-a-production-secret-1234567890";

    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private TourClosureWorkflowData _data = null!;

    public async Task InitializeAsync()
    {
        _data = new TourClosureWorkflowData();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddLocalization();
        builder.Services.AddProblemDetails();
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = "Bearer";
            options.DefaultChallengeScheme = "Bearer";
            options.DefaultForbidScheme = "Bearer";
        }).AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, NoOpAuthHandler>("Bearer", _ => { });
        builder.Services.AddControllers(options => options.Conventions.Add(new KebabCaseRouteNamingConvention()))
            .AddApplicationPart(typeof(TourSummariesController).Assembly);
        builder.Services.Configure<TokenSettings>(settings => settings.Secret = Secret);
        builder.Services.AddSingleton<ITokenService, TokenService>();
        builder.Services.AddSingleton<IHashingService, FakeHashingService>();
        builder.Services.AddSingleton<IUserCommandService>(new FakeUserCommandService());
        builder.Services.AddSingleton<IUserQueryService>(new FakeUserQueryService(_data.Users));
        builder.Services.AddSingleton<IIamContextFacade>(_ => _data.Iam());
        builder.Services.AddSingleton<IExpeditionSetupContextFacade>(_ => _data.ExpeditionSetup());
        builder.Services.AddSingleton<IFieldTrackingContextFacade>(_ => _data.FieldTracking());
        builder.Services.AddSingleton<ICheckpointSyncContextFacade>(_ => _data.CheckpointSync());
        builder.Services.AddSingleton<ISafetyMonitoringContextFacade>(_ => _data.SafetyMonitoring());
        builder.Services.AddSingleton<IIncidentResponseContextFacade>(_ => _data.IncidentResponse());
        builder.Services.AddSingleton<ITourSummaryRepository>(_data.Summaries);
        builder.Services.AddSingleton<IUnitOfWork>(_data.UnitOfWork);
        builder.Services.AddScoped<ITourSummaryCommandService, TourSummaryCommandService>();
        builder.Services.AddScoped<ITourSummaryQueryService, TourSummaryQueryService>();

        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.UseRequestAuthorization();
        _app.UseAuthorization();
        _app.MapControllers();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()), Timeout = TimeSpan.FromSeconds(30) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private async Task<(int Status, JsonElement Body)> Send(string method, string path, int? userId = null, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (userId is not null)
        {
            var token = _app.Services.GetRequiredService<ITokenService>().GenerateToken(_data.Users.Single(u => u.Id == userId));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (body is not null)
            request.Content = JsonContent.Create(body);

        using var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var json = string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        return ((int)response.StatusCode, json);
    }

    [Fact]
    public async Task A01_UnauthenticatedAndForbiddenRequestsAreRejected()
    {
        var unauth = await Send("POST", "/api/v1/tour-summaries", body: new { expeditionGroupId = 101, notes = "Close" });
        Assert.Equal(401, unauth.Status);

        var touristPost = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.Tourist,
            new { expeditionGroupId = 101, notes = "Close" });
        Assert.Equal(403, touristPost.Status);

        var guideBOnGroup201 = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.GuideB, new { expeditionGroupId = 201, notes = "Close" });
        Assert.Equal(404, guideBOnGroup201.Status);
    }

    [Fact]
    public async Task A02_AnActiveAlertMissingConfirmationOrInvalidReturnsPreventClosure()
    {
        _data.HasActiveAlerts = true;
        var alertConflict = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.Admin,
            new { expeditionGroupId = 101, notes = "Blocked by alert" });
        Assert.Equal(409, alertConflict.Status);
        Assert.Equal("TourClosure.OpenAlerts", alertConflict.Body.GetProperty("code").GetString());

        _data.HasActiveAlerts = false;
        _data.HasOpenIncidents = true;
        var incidentConflict = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.Admin,
            new { expeditionGroupId = 101, notes = "Blocked by incident" });
        Assert.Equal(409, incidentConflict.Status);

        _data.HasOpenIncidents = false;
        var pendingConflict = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.Admin,
            new { expeditionGroupId = 101, pendingLocalRecordCount = 3 });
        Assert.Equal(409, pendingConflict.Status);
        Assert.Equal("TourClosure.PendingLocalRecords", pendingConflict.Body.GetProperty("code").GetString());

        _data.RejectReturns = true;
        var wearableConflict = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.Admin,
            new { expeditionGroupId = 101, notes = "Blocked by wearable" });
        Assert.Equal(400, wearableConflict.Status);
        Assert.Equal(0, _data.UnitOfWork.CompleteCallCount);
    }

    [Fact]
    public async Task A03_ClosureStoresWarningsAndReplaysTheSameSummary()
    {
        _data.ParticipantCount = 6;
        _data.AlertsRaisedCount = 3;
        _data.TotalIncidentsCount = 2;
        _data.HasOpenIncidents = true;
        _data.AcknowledgedAlertCount = 1;

        var created = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.GuideA,
            new
            {
                expeditionGroupId = 101, notes = "Confirmed at the end of the route",
                pendingLocalRecordCount = 3, acknowledgeOpenIncidents = true, acknowledgeIncomplete = true
            });
        Assert.Equal(201, created.Status);
        Assert.Equal(101, created.Body.GetProperty("expeditionGroupId").GetInt32());
        Assert.Equal(1, created.Body.GetProperty("agencyId").GetInt32());
        Assert.Equal(6, created.Body.GetProperty("totalParticipants").GetInt32());
        Assert.Equal(2, created.Body.GetProperty("checkpointsReached").GetInt32());
        Assert.Equal(3, created.Body.GetProperty("alertsRaised").GetInt32());
        Assert.Equal(2, created.Body.GetProperty("incidentsReported").GetInt32());
        Assert.Equal("Confirmed at the end of the route", created.Body.GetProperty("notes").GetString());
        Assert.Equal(3, created.Body.GetProperty("pendingLocalRecordCount").GetInt32());
        Assert.Equal(2, created.Body.GetProperty("openIncidentsAtClosure").GetInt32());
        Assert.Equal(1, created.Body.GetProperty("acknowledgedAlertsAtClosure").GetInt32());
        Assert.Equal(TourClosureWorkflowData.GuideA, created.Body.GetProperty("closedByUserId").GetInt32());
        Assert.Equal(new[] { 1, 2 }, created.Body.GetProperty("confirmedCheckpointIds")
            .EnumerateArray().Select(item => item.GetInt32()));
        Assert.Equal("Draft", created.Body.GetProperty("status").GetString());
        Assert.Equal(1, _data.UnitOfWork.CompleteCallCount);

        var duplicate = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.GuideA,
            new { expeditionGroupId = 101, notes = "Duplicate attempt" });
        Assert.Equal(200, duplicate.Status);
        Assert.Equal(created.Body.GetProperty("id").GetInt32(), duplicate.Body.GetProperty("id").GetInt32());
        Assert.Equal(1, _data.UnitOfWork.CompleteCallCount);
        Assert.Equal(1, _data.ExpeditionClosureStages);
    }

    [Fact]
    public async Task A01_TouristsOnlyReadTheSafeSummaryOfTheirOwnGroup()
    {
        var created = await Send("POST", "/api/v1/tour-summaries", TourClosureWorkflowData.GuideA,
            new { expeditionGroupId = 101, notes = "Internal operational note" });
        Assert.Equal(201, created.Status);
        var id = created.Body.GetProperty("id").GetInt32();

        var mine = await Send("GET", "/api/v1/tour-summaries/group/101", TourClosureWorkflowData.Tourist);
        Assert.Equal(200, mine.Status);
        Assert.Equal(id, mine.Body.GetProperty("id").GetInt32());
        Assert.False(mine.Body.TryGetProperty("notes", out _));
        Assert.False(mine.Body.TryGetProperty("closedByUserId", out _));
        Assert.Equal(404, (await Send("GET", "/api/v1/tour-summaries/group/102", TourClosureWorkflowData.Tourist)).Status);
        Assert.Equal(404, (await Send("GET", "/api/v1/tour-summaries/group/101", TourClosureWorkflowData.OtherAgencyAdmin)).Status);
        Assert.Equal(403, (await Send("POST", $"/api/v1/tour-summaries/{id}/publish", TourClosureWorkflowData.Tourist)).Status);
    }

        private sealed class NoOpAuthHandler(
        Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder)
        : Microsoft.AspNetCore.Authentication.AuthenticationHandler<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<Microsoft.AspNetCore.Authentication.AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Microsoft.AspNetCore.Authentication.AuthenticateResult.NoResult());
    }

    private sealed class FakeHashingService : IHashingService
    {
        public string HashPassword(string password) => $"hash:{password}";
        public bool VerifyPassword(string password, string passwordHash) => passwordHash == $"hash:{password}" || passwordHash == "test-hash";
    }

    private sealed class FakeUserCommandService : IUserCommandService
    {
        public Task<Result<User, ECreateUserError>> Handle(CreateUserCommand command, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<Result<(User User, string Token), ESignInError>> Handle(SignInCommand command, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<Result<User, ESignUpError>> Handle(SignUpCommand command, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }

    private sealed class FakeUserQueryService(IReadOnlyList<User> users) : IUserQueryService
    {
        public Task<IEnumerable<User>> Handle(GetAllUsersByAgencyIdQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IEnumerable<User>>(users.Where(u => u.AgencyId == query.AgencyId).ToArray());
        public Task<User?> Handle(GetUserByIdQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(users.FirstOrDefault(u => u.Id == query.Id));
    }
}
