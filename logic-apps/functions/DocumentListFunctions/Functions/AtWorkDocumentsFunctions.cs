using DocumentListFunctions.Domain;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;

namespace DocumentListFunctions.Functions;

/// <summary>
/// Endpoint 4: GET /api/functions/atwork-documents?policyNumber=...
/// Returns AtWork documents for a policy number via the fixture lookup.
/// </summary>
public sealed class AtWorkDocumentsFunctions
{
    private readonly ILogger<AtWorkDocumentsFunctions> _logger;

    public AtWorkDocumentsFunctions(ILogger<AtWorkDocumentsFunctions> logger)
    {
        _logger = logger;
    }

    [Function(nameof(GetAtWorkDocuments))]
    public async Task<HttpResponseData> GetAtWorkDocuments(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "atwork-documents")] HttpRequestData req,
        FunctionContext context)
    {
        var policyNumber = req.Query["policyNumber"];
        if (string.IsNullOrWhiteSpace(policyNumber))
        {
            var bad = req.CreateResponse(HttpStatusCode.BadRequest);
            await bad.WriteStringAsync("policyNumber query parameter is required.").ConfigureAwait(false);
            return bad;
        }

        _logger.LogInformation("AtWork fixture lookup for policy {PolicyNumber}.", policyNumber);

        var documents = AtWorkFixture.GetDocuments(policyNumber);

        var ok = req.CreateResponse(HttpStatusCode.OK);
        await ok.WriteAsJsonAsync(
            documents.Select(d => new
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
}
