namespace AcademicAssistant.Infrastructure.Ingestion;

public sealed record CourseChunkDocument(
    string RecordId,
    string CourseCode,
    string SourceTitle,
    string Category,
    int WeekNumber,
    string Source,
    string Content)
{
    public string ToEmbeddingText()
        => $"Course: {CourseCode}\nTitle: {SourceTitle}\nCategory: {Category}\nWeek: {WeekNumber}\nSource: {Source}\nContent: {Content}";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(RecordId) || RecordId.Length > 128)
            throw new InvalidDataException("RecordId is required and must be at most 128 characters.");
        if (string.IsNullOrWhiteSpace(CourseCode) || CourseCode.Length > 32)
            throw new InvalidDataException($"Record {RecordId}: CourseCode is required and must be at most 32 characters.");
        if (string.IsNullOrWhiteSpace(SourceTitle) || SourceTitle.Length > 256)
            throw new InvalidDataException($"Record {RecordId}: SourceTitle is required and must be at most 256 characters.");
        if (string.IsNullOrWhiteSpace(Category) || Category.Length > 64)
            throw new InvalidDataException($"Record {RecordId}: Category is required and must be at most 64 characters.");
        if (WeekNumber is < 0 or > 60)
            throw new InvalidDataException($"Record {RecordId}: WeekNumber must be between 0 and 60 (use 0 when the source has no week).");
        if (string.IsNullOrWhiteSpace(Source) || Source.Length > 1024)
            throw new InvalidDataException($"Record {RecordId}: Source is required and must be at most 1024 characters.");
        if (string.IsNullOrWhiteSpace(Content) || Content.Length > 20000)
            throw new InvalidDataException($"Record {RecordId}: Content is required and must be at most 20000 characters.");
        if (Content.Contains("Replace this example with an actual", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Record {RecordId}: the bundled JSONL file is a template placeholder, not real course evidence. Replace it with a source-reviewed chunk before ingestion.");
    }
}
