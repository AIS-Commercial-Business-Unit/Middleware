using DocumentListFunctions.Infrastructure.Artemis;
using DocumentListFunctions.Infrastructure.Mongo;
using DocumentListFunctions.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;

namespace DocumentListFunctions.Functions;

/// <summary>
/// Endpoint 6: POST /api/functions/mainframe/send-list-request
/// Wraps the Artemis MQ send with the C1 dedup guard.
/// Before sending, checks whether MqSendInitiated is already true in the request-store.
/// If already true → no-op, return 200 (idempotent).
/// If false → atomically set it to true, then call ArtemisAdapter.SendListRequest.
/// Non-fatal Artemis failures are logged but do not fail the endpoint (timeout path will handle it).
/// </summary>
public sealed class MainframeSendListRequestFunction
{
    private readonly IDocumentListRequestRepository _requestRepository;
    private readonly IArtemisAdapter _artemisAdapter;
    private readonly ILogger<MainframeSendListRequestFunction> _logger;

    public MainframeSendListRequestFunction(
        IDocumentListRequestRepository requestRepository,
        IArtemisAdapter artemisAdapter,
        ILogger<MainframeSendListRequestFunction> logger)
    {
        _requestRepository = requestRepository;
        _artemisAdapter = artemisAdapter;
        _logger = logger;
    }

    [Function(nameof(SendListRequest))]
    public async Task<HttpResponseData> SendListRequest(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "mainframe/send-list-request")] HttpRequestData req,
        FunctionContext context)
    {
        var body = await req.ReadFromJsonAsync<SendListRequestBody>().ConfigureAwait(false);
        if (body is null || string.IsNullOrWhiteSpace(body.RequestId) || string.IsNullOrWhiteSpace(body.PolicyNumber))
        {
            var bad = req.CreateResponse(HttpStatusCode.BadRequest);
            await bad.WriteStringAsync("requestId and policyNumber are required.").ConfigureAwait(false);
            return bad;
        }

        // C1 dedup fix: atomically claim the send slot. Returns false if another call already claimed it.
        var won = await _requestRepository.TrySetMqSendInitiatedAsync(body.RequestId, context.CancellationToken)
            .ConfigureAwait(false);

        if (!won)
        {
            _logger.LogWarning(
                "Duplicate send-list-request for {RequestId} — MqSendInitiated already true. Skipping MQ send.",
                body.RequestId);
            var noOp = req.CreateResponse(HttpStatusCode.OK);
            await noOp.WriteAsJsonAsync(new { requestId = body.RequestId, sent = false, reason = "duplicate" }, context.CancellationToken)
                .ConfigureAwait(false);
            return noOp;
        }

        try
        {
            _logger.LogInformation(
                "EDA_FLOW MqListRequest MainframeListAggregator -> Mainframe [EDA_IssuanceId={RequestId}, EDA_Event=EDA_FLOW, EDA_Stack=dotnet, EDA_Topic=APPRAISAL.LIST.REQUEST, EDA_Direction=published]",
                body.RequestId);

            _artemisAdapter.SendListRequest(body.RequestId, body.PolicyNumber);

            var ok = req.CreateResponse(HttpStatusCode.OK);
            await ok.WriteAsJsonAsync(new { requestId = body.RequestId, sent = true }, context.CancellationToken)
                .ConfigureAwait(false);
            return ok;
        }
        catch (Exception ex)
        {
            // Non-fatal: log and return success. The accumulator timeout path will handle empty mainframe results.
            _logger.LogError(ex,
                "Failed to send Artemis list request for {RequestId}. Timeout path will publish partial or empty results.",
                body.RequestId);

            var ok = req.CreateResponse(HttpStatusCode.OK);
            await ok.WriteAsJsonAsync(new { requestId = body.RequestId, sent = false, reason = "artemis_error" }, context.CancellationToken)
                .ConfigureAwait(false);
            return ok;
        }
    }
}
