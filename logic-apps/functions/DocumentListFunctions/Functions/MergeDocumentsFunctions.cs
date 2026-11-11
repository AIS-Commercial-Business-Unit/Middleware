using DocumentListFunctions.Domain;
using DocumentListFunctions.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;

namespace DocumentListFunctions.Functions;

/// <summary>
/// Endpoint 5: POST /api/functions/merge-documents
/// Accepts AtWork + Mainframe document arrays, returns the merged/deduped/sorted result.
/// Merge rules are preserved exactly from DocumentListSaga.MergeDocuments():
///   - AtWork first (AtWork wins on duplicate DocumentKey)
///   - Group by DocumentKey case-insensitive, take First()
///   - Order by DocumentDate ascending
/// </summary>
public sealed class MergeDocumentsFunctions
{
    private readonly ILogger<MergeDocumentsFunctions> _logger;

    public MergeDocumentsFunctions(ILogger<MergeDocumentsFunctions> logger)
    {
        _logger = logger;
    }

    [Function(nameof(MergeDocuments))]
    public async Task<HttpResponseData> MergeDocuments(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "merge-documents")] HttpRequestData req,
        FunctionContext context)
    {
        var body = await req.ReadFromJsonAsync<MergeDocumentsRequestBody>().ConfigureAwait(false);
        if (body is null)
        {
            var bad = req.CreateResponse(HttpStatusCode.BadRequest);
            await bad.WriteStringAsync("Request body is required.").ConfigureAwait(false);
            return bad;
        }

        var atWork = body.AtWorkDocuments.Select(FromDto).ToList();
        var mainframe = body.MainframeDocuments.Select(FromDto).ToList();

        _logger.LogInformation(
            "Merging {AtWorkCount} AtWork + {MainframeCount} Mainframe documents.",
            atWork.Count, mainframe.Count);

        var merged = DocumentMerger.Merge(atWork, mainframe);

        var ok = req.CreateResponse(HttpStatusCode.OK);
        await ok.WriteAsJsonAsync(
            merged.Select(d => new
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
            context.CancellationToken).ConfigureAwait(false);
        return ok;
    }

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
