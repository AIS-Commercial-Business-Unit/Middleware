namespace DocumentListFunctions.Domain;

/// <summary>
/// Faithful port of the in-process AtWork fixture from dotnet-prs-appraisal.
/// Returns hardcoded document lists keyed by policy number.
/// Unknown policies get a single "Default Appraisal Document" (fixture behaviour, not production).
/// </summary>
public static class AtWorkFixture
{
    private static readonly Dictionary<string, List<DocumentSummary>> Fixture =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["POL-001-TEST"] =
            [
                new DocumentSummary
                {
                    DocumentId = "DOC-AW-001",
                    DocumentKey = "DOC_RiskID_I_TEST001",
                    SourceSystem = "AtWork",
                    DocumentType = "Appraisal",
                    DocumentName = "Insured Full Appraisal",
                    DocumentDate = "2024-02-10",
                    PolicyNumber = "POL-001-TEST",
                    Status = "Available"
                },
                new DocumentSummary
                {
                    DocumentId = "DOC-AW-002",
                    DocumentKey = "DOC_RiskID_A_TEST002",
                    SourceSystem = "AtWork",
                    DocumentType = "Appraisal",
                    DocumentName = "Agent Appraisal Report",
                    DocumentDate = "2024-01-20",
                    PolicyNumber = "POL-001-TEST",
                    Status = "Available"
                }
            ],
            ["POL-002-TEST"] = [],
            ["POL-AW-ONLY"] =
            [
                new DocumentSummary
                {
                    DocumentId = "DOC-AW-010",
                    DocumentKey = "DOC_RiskID_I_AW010",
                    SourceSystem = "AtWork",
                    DocumentType = "Appraisal",
                    DocumentName = "Comprehensive Property Review",
                    DocumentDate = "2024-06-10",
                    PolicyNumber = "POL-AW-ONLY",
                    Status = "Available"
                },
                new DocumentSummary
                {
                    DocumentId = "DOC-AW-011",
                    DocumentKey = "DOC_RiskID_A_AW011",
                    SourceSystem = "AtWork",
                    DocumentType = "Appraisal",
                    DocumentName = "Market Value Assessment",
                    DocumentDate = "2024-06-12",
                    PolicyNumber = "POL-AW-ONLY",
                    Status = "Available"
                }
            ],
            ["POL-MF-ONLY"] = [],
            ["POL-NO-DOCS"] = [],
            ["POL-003-TEST"] =
            [
                new DocumentSummary
                {
                    DocumentId = "DOC-AW-100",
                    DocumentKey = "DOC_RiskID_I_TEST100",
                    SourceSystem = "AtWork",
                    DocumentType = "Reinspection",
                    DocumentName = "Reinspection Report",
                    DocumentDate = "2024-04-05",
                    PolicyNumber = "POL-003-TEST",
                    Status = "Available"
                }
            ]
        };

    /// <summary>
    /// Returns AtWork documents for the given policy number.
    /// Unknown policy numbers return a single default document (fixture behaviour).
    /// </summary>
    public static List<DocumentSummary> GetDocuments(string policyNumber)
    {
        if (Fixture.TryGetValue(policyNumber, out var documents))
        {
            return documents.Select(Clone).ToList();
        }

        return
        [
            new DocumentSummary
            {
                DocumentId = "DOC-AW-DEFAULT",
                DocumentKey = "DOC_RiskID_I_DEFAULT",
                SourceSystem = "AtWork",
                DocumentType = "Appraisal",
                DocumentName = "Default Appraisal Document",
                DocumentDate = "2024-01-01",
                PolicyNumber = policyNumber,
                Status = "Available"
            }
        ];
    }

    private static DocumentSummary Clone(DocumentSummary doc) => new()
    {
        DocumentId = doc.DocumentId,
        DocumentKey = doc.DocumentKey,
        SourceSystem = doc.SourceSystem,
        DocumentType = doc.DocumentType,
        DocumentName = doc.DocumentName,
        DocumentDate = doc.DocumentDate,
        PolicyNumber = doc.PolicyNumber,
        Status = doc.Status
    };
}
