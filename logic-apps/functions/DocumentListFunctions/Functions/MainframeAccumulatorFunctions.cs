using DocumentListFunctions.Domain;
using DocumentListFunctions.Infrastructure.Accumulator;
using DocumentListFunctions.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;

namespace DocumentListFunctions.Functions;

/// <summary>
/// Endpoints 7 and 8: mainframe accumulator.
///
/// Endpoint 7 — POST /api/functions/mainframe/accumulator/part
///   Receives one mainframe reply part (called by DocumentListArtemisReplyListener).
///   Stores the part via CreateListPartAsync, then attempts TryCompleteListAsync (won-gate).
///   The won-gate is: atomically set CompletedAt WHERE CompletedAt IS NULL — exactly one concurrent
///   caller wins, all others are no-ops. This is the same semantics as the original AccumulatorRepository.
///
/// Endpoint 8 — GET /api/functions/mainframe/accumulator/status/{requestId}
///   Returns pending/complete/partial status + accumulated documents.
///   Called by the wf-mainframe-document-accumulator polling loop every 2 seconds.
/// </summary>
public sealed class MainframeAccumulatorFunctions
{
    private readonly IAccumulatorRepository _accumulatorRepository;
    private readonly ILogger<MainframeAccumulatorFunctions> _logger;

    public MainframeAccumulatorFunctions(
        IAccumulatorRepository accumulatorRepository,
        ILogger<MainframeAccumulatorFunctions> logger)
    {
        _accumulatorRepository = accumulatorRepository;
        _logger = logger;
    }

    [Function(nameof(RecordAccumulatorPart))]
    public async Task<HttpResponseData> RecordAccumulatorPart(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "mainframe/accumulator/part")] HttpRequestData req,
        FunctionContext context)
    {
        var body = await req.ReadFromJsonAsync<AccumulatorPartBody>().ConfigureAwait(false);
        if (body is null || string.IsNullOrWhiteSpace(body.RequestId))
        {
            var bad = req.CreateResponse(HttpStatusCode.BadRequest);
            await bad.WriteStringAsync("requestId is required.").ConfigureAwait(false);
            return bad;
        }

        var document = new DocumentSummary
        {
            DocumentId = body.Document.DocumentId,
            DocumentKey = body.Document.DocumentKey,
            SourceSystem = body.Document.SourceSystem,
            DocumentType = body.Document.DocumentType,
            DocumentName = body.Document.DocumentName,
            DocumentDate = body.Document.DocumentDate,
            PolicyNumber = body.Document.PolicyNumber,
            Status = body.Document.Status
        };

        _logger.LogInformation(
            "Accumulator received part {Seq}/{Total} for {RequestId}.",
            body.SequenceNumber, body.TotalExpected, body.RequestId);

        await _accumulatorRepository.CreateListPartAsync(
            body.RequestId, body.SequenceNumber, body.TotalExpected, document, context.CancellationToken)
            .ConfigureAwait(false);

        var (won, completedDocuments) = await _accumulatorRepository.TryCompleteListAsync(body.RequestId, context.CancellationToken)
            .ConfigureAwait(false);

        if (won)
        {
            _logger.LogInformation(
                "Accumulator won-gate fired for {RequestId}: {Count} parts complete.",
                body.RequestId, completedDocuments.Count);
        }

        var ok = req.CreateResponse(HttpStatusCode.OK);
        await ok.WriteAsJsonAsync(new
        {
            requestId = body.RequestId,
            sequenceNumber = body.SequenceNumber,
            complete = won,
            documentCount = won ? completedDocuments.Count : (int?)null
        }, context.CancellationToken).ConfigureAwait(false);
        return ok;
    }

    [Function(nameof(GetAccumulatorStatus))]
    public async Task<HttpResponseData> GetAccumulatorStatus(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "mainframe/accumulator/status/{requestId}")] HttpRequestData req,
        string requestId,
        FunctionContext context)
    {
        var (totalExpected, receivedCount, isComplete) = await _accumulatorRepository
            .GetListStatusAsync(requestId, context.CancellationToken).ConfigureAwait(false);

        if (totalExpected == 0 && receivedCount == 0)
        {
            // No header row yet — request hasn't been seen by the accumulator yet.
            var pending = req.CreateResponse(HttpStatusCode.OK);
            await pending.WriteAsJsonAsync(new
            {
                requestId,
                status = "pending",
                receivedCount = 0,
                totalExpected = 0,
                documents = Array.Empty<object>()
            }, context.CancellationToken).ConfigureAwait(false);
            return pending;
        }

        if (isComplete)
        {
            var documents = await _accumulatorRepository.GetListDocumentsAsync(requestId, context.CancellationToken)
                .ConfigureAwait(false);
            var complete = req.CreateResponse(HttpStatusCode.OK);
            await complete.WriteAsJsonAsync(new
            {
                requestId,
                status = "complete",
                receivedCount,
                totalExpected,
                documents = documents.Select(d => new
                {
                    d.DocumentId,
                    d.DocumentKey,
                    d.SourceSystem,
                    d.DocumentType,
                    d.DocumentName,
                    d.DocumentDate,
                    d.PolicyNumber,
                    d.Status
                })
            }, context.CancellationToken).ConfigureAwait(false);
            return complete;
        }

        // Partial: still accumulating.
        var partialResponse = req.CreateResponse(HttpStatusCode.OK);
        await partialResponse.WriteAsJsonAsync(new
        {
            requestId,
            status = "pending",
            receivedCount,
            totalExpected,
            documents = Array.Empty<object>()
        }, context.CancellationToken).ConfigureAwait(false);
        return partialResponse;
    }
}
