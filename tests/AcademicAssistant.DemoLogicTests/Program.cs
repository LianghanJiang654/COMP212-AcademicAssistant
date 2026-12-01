using AcademicAssistant.Core.Models;
using AcademicAssistant.WPF.Services;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var search = new DemoCourseSearchService();
var answerService = new DemoAnswerService();

var linqQuery = "Explain LINQ Where Select OrderBy";
var linq = await search.SearchAsync(linqQuery, "COMP212", 5);
Assert(linq.Count >= 2, "LINQ query should retrieve multiple matching COMP212 records.");
Assert(linq.All(item => item.CourseCode == "COMP212" &&
                        item.WeekNumber == 6 &&
                        item.RecordId.Contains("LINQ", StringComparison.OrdinalIgnoreCase)),
    "LINQ query must not return unrelated records.");
Assert(linq.All(item => item.Similarity is >= 0 and <= 1), "Demo relevance values must be normalized to 0..1.");
Console.WriteLine("PASS: LINQ relevance, course scope and score bounds");

var topThree = await search.SearchAsync(linqQuery, "COMP212", 3);
Assert(topThree.Count == 3, "Top-K=3 must return three records when at least three matches exist.");
Assert(topThree.Select(item => item.Similarity).SequenceEqual(topThree.Select(item => item.Similarity).OrderByDescending(value => value)),
    "Search results must be sorted by demo relevance descending.");
Assert(topThree.Select(item => item.RecordId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == topThree.Count,
    "Top-K results must not contain duplicate record IDs.");
Console.WriteLine("PASS: Top-K count, unique IDs and descending ranking");

var oop = await search.SearchAsync("Explain object-oriented programming concepts in C#.", "COMP212", 5);
Assert(oop.Count == 1 && oop[0].RecordId.Contains("OOP", StringComparison.OrdinalIgnoreCase),
    "Hyphenated OOP queries must retrieve the OOP chunk rather than LINQ records.");
Assert(!oop.Any(item => linq.Any(old => old.RecordId == item.RecordId)),
    "Changing the query from LINQ to OOP must produce a different result set.");
Console.WriteLine("PASS: query change returns fresh, topic-specific results");

var allApi = await search.SearchAsync("REST API requests", string.Empty, 10);
var comp212Api = await search.SearchAsync("REST API requests", "COMP212", 10);
Assert(allApi.Any(item => item.CourseCode == "COMP311") && allApi.Any(item => item.CourseCode == "COMP212"),
    "Unfiltered API search must contain samples from both courses.");
Assert(comp212Api.Count > 0 && comp212Api.All(item => item.CourseCode == "COMP212"),
    "Course filtering must return positive COMP212 results and no COMP311 leakage.");
Console.WriteLine("PASS: positive-result course filtering without cross-course leakage");

var ambiguousWhere = await search.SearchAsync("Where is the exam?", "COMP212", 5);
Assert(ambiguousWhere.Count == 0,
    "Natural-language 'where is ...' questions must not be mistaken for the LINQ Where operator.");
Console.WriteLine("PASS: ordinary 'where' language is not misclassified as LINQ");

const string unsupportedQuestion = "Explain photosynthesis and the Calvin cycle.";
var unsupportedEvidence = await search.SearchAsync(unsupportedQuestion, "COMP212", 5);
var unsupportedAnswer = await answerService.AnswerAsync(unsupportedQuestion, true, unsupportedEvidence);
Assert(unsupportedEvidence.Count == 0 && !unsupportedAnswer.HasSufficientEvidence && unsupportedAnswer.Citations.Count == 0,
    "Unsupported topics must return no evidence and no citations.");
var staleEvidenceAnswer = await answerService.AnswerAsync(unsupportedQuestion, true, linq);
Assert(!staleEvidenceAnswer.HasSufficientEvidence && staleEvidenceAnswer.Citations.Count == 0,
    "Unrelated non-empty LINQ evidence must not be cited for a photosynthesis question.");
var staleWhereAnswer = await answerService.AnswerAsync("Where is the exam?", true, linq);
Assert(!staleWhereAnswer.HasSufficientEvidence && staleWhereAnswer.Citations.Count == 0,
    "An ambiguous natural-language where question must not be answered from stale LINQ evidence.");
const string mixedSupportedUnsupported = "Explain LINQ Where and photosynthesis";
var mixedEvidence = await search.SearchAsync(mixedSupportedUnsupported, "COMP212", 5);
var mixedAnswer = await answerService.AnswerAsync(mixedSupportedUnsupported, true, linq);
Assert(mixedEvidence.Count == 0 && !mixedAnswer.HasSufficientEvidence && mixedAnswer.Citations.Count == 0,
    "A mixed supported/unsupported query must not be answered using only the supported part.");
Console.WriteLine("PASS: abstention and stale/mixed-topic evidence rejection");

var citationAnswer = await answerService.AnswerAsync("Explain LINQ Where Select", true, linq);
var evidenceIds = linq.Select(item => item.RecordId).ToHashSet(StringComparer.OrdinalIgnoreCase);
Assert(citationAnswer.HasSufficientEvidence && citationAnswer.Citations.Count > 0,
    "Grounded answers must contain citations.");
Assert(citationAnswer.Citations.All(citation => evidenceIds.Contains(citation.RecordId) &&
                                               citation.IsTraceable &&
                                               citation.DisplayText.Contains(citation.RecordId, StringComparison.Ordinal) &&
                                               linq.Any(item => item.RecordId == citation.RecordId &&
                                                                item.CourseCode == citation.CourseCode &&
                                                                item.SourceTitle == citation.SourceTitle &&
                                                                item.WeekNumber == citation.WeekNumber &&
                                                                item.Source == citation.Source)),
    "Every citation must map to the exact retrieved record and preserve all source metadata.");
Assert(citationAnswer.Citations.Select(citation => citation.RecordId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == citationAnswer.Citations.Count,
    "Citation list must not repeat the same record ID.");
Console.WriteLine("PASS: source citations resolve to exact, unique retrieved chunks");

// The second user turn is intentionally vague; it must rely on the first turn for topic context.
var firstQuestion = "How does LINQ Where filter a list of students?";
var followUp = "Can you give me a simple example?";
var now = DateTime.Now;
var history = new[]
{
    new ChatMessage("You", firstQuestion, now),
    new ChatMessage("Assistant", "Where filters a sequence by a condition.", now),
    new ChatMessage("You", followUp, now)
};
var studentEvidence = await search.SearchAsync(firstQuestion + " " + followUp, "COMP212", 5);
var contextualAnswer = await answerService.AnswerAsync(followUp, true, studentEvidence, history);
Assert(!followUp.Contains("LINQ", StringComparison.OrdinalIgnoreCase) &&
       contextualAnswer.Answer.Contains("List<Student>", StringComparison.Ordinal) &&
       contextualAnswer.Answer.Contains(".Where(", StringComparison.Ordinal) &&
       contextualAnswer.Answer.Contains("Ava", StringComparison.Ordinal) &&
       contextualAnswer.Answer.Contains("Mia", StringComparison.Ordinal),
    "A vague follow-up must use prior conversation context to generate the relevant student List/Where example.");
Assert(contextualAnswer.HasSufficientEvidence && contextualAnswer.Citations.Count > 0 &&
       contextualAnswer.Citations.All(citation => studentEvidence.Any(item => item.RecordId == citation.RecordId)),
    "Multi-turn grounded answers must cite only the evidence retrieved for the contextual query.");
Console.WriteLine("PASS: context-dependent multi-turn follow-up and traceable citations");

// A new explicit topic must take precedence over an older conversation topic.
var topicChangeHistory = new[]
{
    new ChatMessage("You", firstQuestion, now),
    new ChatMessage("Assistant", "Where filters students.", now),
    new ChatMessage("You", "What about List?", now)
};
var listEvidence = await search.SearchAsync("What about List?", "COMP212", 5);
var listAnswer = await answerService.AnswerAsync("What about List?", true, listEvidence, topicChangeHistory);
Assert(listEvidence.Any(item => item.RecordId.Contains("COLLECTIONS", StringComparison.OrdinalIgnoreCase)) &&
       listAnswer.HasSufficientEvidence && listAnswer.Answer.Contains("resizable", StringComparison.OrdinalIgnoreCase),
    "An explicit new List topic must not be polluted by the prior LINQ topic.");
Console.WriteLine("PASS: explicit topic changes override stale chat context");

var singleListPrompt = await search.SearchAsync("What about List?", "COMP212", 5);
Assert(singleListPrompt.Count > 0 && singleListPrompt[0].RecordId.Contains("COLLECTIONS", StringComparison.OrdinalIgnoreCase),
    "Conversational filler around an explicit topic must rank the dedicated List/array record first.");
Console.WriteLine("PASS: natural-language filler does not suppress explicit topic retrieval");

var nonRag = await answerService.AnswerAsync(
    "Explain the difference between an array and a List in C#.", false, linq, history);
Assert(nonRag.Citations.Count == 0 && !nonRag.HasSufficientEvidence &&
       nonRag.Answer.Contains("fixed length", StringComparison.OrdinalIgnoreCase) &&
       nonRag.Answer.Contains("resizable", StringComparison.OrdinalIgnoreCase),
    "Non-RAG mode must provide a useful general answer without inspecting or citing retrieved evidence.");
Console.WriteLine("PASS: non-RAG answer is isolated from course evidence");

var nonRagOop = await answerService.AnswerAsync(
    "Explain object-oriented programming concepts in C#.", false, Array.Empty<CourseChunk>());
Assert(nonRagOop.Answer.Contains("encapsulation", StringComparison.OrdinalIgnoreCase) &&
       nonRagOop.Answer.Contains("polymorphism", StringComparison.OrdinalIgnoreCase),
    "Hyphenated non-RAG OOP questions must receive the OOP explanation.");
Console.WriteLine("PASS: non-RAG OOP normalization");

var collectionsQuestion = "Explain the difference between an array and a List in C#.";
var collectionsEvidence = await search.SearchAsync(collectionsQuestion, "COMP212", 5);
var rag = await answerService.AnswerAsync(collectionsQuestion, true, collectionsEvidence);
var plain = await answerService.AnswerAsync(collectionsQuestion, false, Array.Empty<CourseChunk>());
Assert(rag.HasSufficientEvidence && rag.Citations.Count > 0 && rag.Answer.Contains("fixed length", StringComparison.OrdinalIgnoreCase),
    "RAG array/List answer must be grounded in the collections record.");
Assert(!string.Equals(rag.Answer, plain.Answer, StringComparison.Ordinal),
    "RAG and non-RAG answers must use separate response paths.");
Console.WriteLine("PASS: RAG and non-RAG paths are distinct");

Console.WriteLine("All demo logic checks passed.");
