using DocumentListFunctions.Domain;
using DocumentListFunctions.Infrastructure.Mongo;
using DocumentListFunctions.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;

namespace DocumentListFunctions.Functions;

/// <summary>
/// Endpoints 1, 2, and 3: CRUD for document-list-requests backed by MongoDB.
///   POST   /api/functions/document-list-requests              → create (endpoint 1)
///   GET    /api/functions/document-list-requests/{requestId} → read status/result (endpoint 2 / D-GDL-7)
///   POST   /api/functions/document-list-requests/{requestId}/complete → mark complete (endpoint 3)
/// </summary>
public sealed class DocumentListRequestFunctions
{
    private readonly IDocumentListRequestRepository _repository;
    private readonly ILogger<DocumentListRequestFunctions> _logger;

    public DocumentListRequestFunctions(
        IDocumentListRequestRepository repository,
        ILogger<DocumentListRequestFunctions> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    [Function(nameof(CreateDocumentListRequest))]
    public async Task<HttpResponseData> CreateDocumentListRequest(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "document-list-requests")] HttpRequestData req,
        FunctionContext context)
    {
        var body = await req.ReadFromJsonAsync<CreateDocumentListRequestBody>().ConfigureAwait(false);
        if (body is null || string.IsNullOrWhiteSpace(body.RequestId) || string.IsNullOrWhiteSpace(body.PolicyNumber))
        {
            var bad = req.CreateResponse(HttpStatusCode.BadRequest);
            await bad.WriteStringAsync("requestId and policyNumber are required.").ConfigureAwait(false);
            return bad;
        }

        _logger.LogInformation("Creating document-list-request {RequestId} for policy {PolicyNumber}.",
            body.RequestId, body.PolicyNumber);

        await _repository.CreateAsync(body.RequestId, body.PolicyNumber, context.CancellationToken).ConfigureAwait(false);

        var ok = req.CreateResponse(HttpStatusCode.Created);
        await ok.WriteAsJsonAsync(new { requestId = body.RequestId, status = "Pending" }, context.CancellationToken).ConfigureAwait(false);
        return ok;
    }

    [Function(nameof(GetDocumentListRequest))]
    public async Task<HttpResponseData> GetDocumentListRequest(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "document-list-requests/{requestId}")] HttpRequestData req,
        string requestId,
        FunctionContext context)
    {
        var record = await _repository.FindAsync(requestId, context.CancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            var notFound = req.CreateResponse(HttpStatusCode.NotFound);
            await notFound.WriteStringAsync($"Request {requestId} not found.").ConfigureAwait(false);
            return notFound;
        }

        var ok = req.CreateResponse(HttpStatusCode.OK);
        await ok.WriteAsJsonAsync(MapToResponse(record), context.CancellationToken).ConfigureAwait(false);
        return ok;
    }

    [Function(nameof(CompleteDocumentListRequest))]
    public async Task<HttpResponseData> CompleteDocumentListRequest(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "document-list-requests/{requestId}/complete")] HttpRequestData req,
        string requestId,
        FunctionContext context)
    {
        var body = await req.ReadFromJsonAsync<CompleteDocumentListRequestBody>().ConfigureAwait(false);
        if (body is null)
        {
            var bad = req.CreateResponse(HttpStatusCode.BadRequest);
            await bad.WriteStringAsync("Request body is required.").ConfigureAwait(false);
            return bad;
        }

        _logger.LogInformation("Completing document-list-request {RequestId}, partialResult={PartialResult}.",
            requestId, body.PartialResult);

        var documents = body.Documents.Select(FromDto).ToList();
        await _repository.CompleteAsync(requestId, documents, body.PartialResult, context.CancellationToken)
            .ConfigureAwait(false);

        var ok = req.CreateResponse(HttpStatusCode.OK);
        await ok.WriteAsJsonAsync(new { requestId, status = body.PartialResult ? "TimedOut" : "Complete" }, context.CancellationToken)
            .ConfigureAwait(false);
        return ok;
    }

    private static object MapToResponse(DocumentListRequestRecord r) => new
    {
        requestId = r.RequestId,
        policyNumber = r.PolicyNumber,
        status = r.Status,
        partialResult = r.PartialResult,
        mqSendInitiated = r.MqSendInitiated,
        documents = r.Documents.Select(d => new
        {
            d.DocumentId,
            d.DocumentKey,
            d.SourceSystem,
            d.DocumentType,
            d.DocumentName,
            d.DocumentDate,
            d.PolicyNumber,
            d.Status
        }),
        createdAt = r.CreatedAt,
        completedAt = r.CompletedAt
    };

    private static DocumentSummary FromDto(DocumentSummaryDto dto) => new()
    {
        DocumentId = dto.DocumentId,
        DocumentKey = dto.DocumentKey,
        SourceSystem = dto.SourceSystem,
        DocumentType = dto.DocumentType,
        DocumentName = dto.DocumentName,
        DocumentDate = dto.DocumentDate,
        PolicyNumber = dto.PolicyNumber,
        Status = dto.Status
    };
}
