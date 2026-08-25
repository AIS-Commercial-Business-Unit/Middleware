namespace DocumentListFunctions.Models;

public sealed class DocumentSummaryDto
{
    public string DocumentId { get; set; } = string.Empty;
    public string DocumentKey { get; set; } = string.Empty;
    public string SourceSystem { get; set; } = string.Empty;
    public string DocumentType { get; set; } = string.Empty;
    public string DocumentName { get; set; } = string.Empty;
    public string DocumentDate { get; set; } = string.Empty;
    public string PolicyNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}

public sealed class CreateDocumentListRequestBody
{
    public string RequestId { get; set; } = string.Empty;
    public string PolicyNumber { get; set; } = string.Empty;
}

public sealed class CompleteDocumentListRequestBody
{
    public List<DocumentSummaryDto> Documents { get; set; } = [];
    public bool PartialResult { get; set; }
}

public sealed class MergeDocumentsRequestBody
{
    public List<DocumentSummaryDto> AtWorkDocuments { get; set; } = [];
    public List<DocumentSummaryDto> MainframeDocuments { get; set; } = [];
}

public sealed class SendListRequestBody
{
    public string RequestId { get; set; } = string.Empty;
    public string PolicyNumber { get; set; } = string.Empty;
}

public sealed class AccumulatorPartBody
{
    public string RequestId { get; set; } = string.Empty;
    public int SequenceNumber { get; set; }
    public int TotalExpected { get; set; }
    public DocumentSummaryDto Document { get; set; } = new();
}
