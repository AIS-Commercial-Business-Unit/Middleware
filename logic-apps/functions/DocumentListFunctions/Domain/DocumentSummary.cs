namespace DocumentListFunctions.Domain;

/// <summary>Internal domain model for document summaries within this Functions project.</summary>
public sealed class DocumentSummary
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
