using System.Text.RegularExpressions;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;

namespace AcademicAssistant.WPF.Services;

/// <summary>
/// Offline sample adapter for UI development and repeatable local checks.
/// This is deliberately a keyword/topic demo, not an embedding or vector-search service.
/// </summary>
public sealed class DemoCourseSearchService : ICourseSearchService
{
    private readonly IReadOnlyList<CourseChunk> _chunks =
    [
        new("COMP212", "Week 6 · LINQ Lecture Notes", "Lecture", 6,
            "LINQ query syntax and method syntax support filtering, projection, ordering and grouping. The Where operator filters a sequence, Select projects each element, and OrderBy sorts the result.", .0, "COMP212-W06-LINQ-001", "Week 6 lecture notes"),
        new("COMP212", "Week 6 · LINQ Lecture Notes", "Lecture", 6,
            "Where filters a list of students by a condition, Select projects each student's values, and OrderBy sorts the resulting collection. These LINQ methods can be chained on an IEnumerable sequence.", .0, "COMP212-W06-LINQ-002", "Week 6 lecture notes"),
        new("COMP212", "Week 6 · LINQ Practice", "Lab", 6,
            "A LINQ query can combine Where filtering, Select projection and OrderBy sorting. GroupBy groups matching elements; Count and Sum calculate aggregate values.", .0, "COMP212-W06-LINQ-003", "Week 6 LINQ practice"),
        new("COMP212", "Week 5 · Object-Oriented Programming Review", "Lecture", 5,
            "Object-oriented programming (OOP) organizes code around classes and objects. Encapsulation bundles data and methods and protects object state; inheritance reuses behavior from a base class; polymorphism allows one interface to have different implementations; abstraction exposes essential behavior while hiding implementation details. In C#, classes, interfaces, access modifiers, virtual and override support these concepts.", .0, "COMP212-W05-OOP-001", "Week 5 OOP review"),
        new("COMP212", "Week 3 · Arrays and Lists", "Lecture", 3,
            "An array has a fixed length after it is created and stores elements of one type. List<T> is a resizable generic collection that can grow or shrink; Add and Remove update its elements. Use an array when the element count is fixed and List<T> when the collection changes.", .0, "COMP212-W03-COLLECTIONS-001", "Week 3 collections notes"),
        new("COMP212", "Week 8 · REST API Integration", "Lab", 8,
            "REST API clients send HTTP requests to endpoints. Common HTTP verbs include GET and POST; requests can contain headers and a body, and responses include a status code and response body. Validate the returned data as well as the HTTP status.", .0, "COMP212-W08-API-001", "Week 8 API integration lab"),
        new("COMP212", "Programming III · Lab 4 Guide", "Lab", 4,
            "Use a separate service layer to keep data access out of WPF code-behind. The MVVM presentation layer communicates with services through interfaces and displays data through observable view models.", .0, "COMP212-W04-LAB-001", "Programming III Lab 4 Guide"),
        new("COMP212", "Assignment 2 · Requirements", "Assignment", 7,
            "The application should separate presentation, business logic and data access responsibilities. Clear interfaces make each layer easier to test and maintain.", .0, "COMP212-A02-REQ-001", "Assignment 2 requirements"),
        new("COMP311", "Week 8 · Postman Notes", "Lecture", 8,
            "Postman collections group API requests and can use variables and test scripts. Collections organize reusable requests, while environments store values such as a base URL.", .0, "COMP311-W08-POSTMAN-001", "Week 8 lecture notes")
    ];

    public Task<IReadOnlyList<CourseChunk>> SearchAsync(
        string query,
        string courseCode,
        int topK,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("Enter a search question.", nameof(query));
        if (topK < 1)
            throw new ArgumentOutOfRangeException(nameof(topK), "Top-K must be at least 1.");

        var groups = BuildQueryGroups(query);
        if (groups.Count == 0)
            return Task.FromResult<IReadOnlyList<CourseChunk>>(Array.Empty<CourseChunk>());

        var requestedCourse = courseCode?.Trim() ?? string.Empty;
        // For a small query, require every detected topic signal. This prevents a mixed
        // supported/unsupported query from passing on only the familiar half of its terms.
        var minimumMatches = groups.Count <= 5
            ? groups.Count
            : Math.Max(3, (int)Math.Ceiling(groups.Count * 0.80));

        var ranked = _chunks
            .Where(chunk => string.IsNullOrWhiteSpace(requestedCourse) ||
                            chunk.CourseCode.Equals(requestedCourse, StringComparison.OrdinalIgnoreCase))
            .Select(chunk =>
            {
                var searchableText = NormalizeForSearch(
                    $"{chunk.CourseCode} {chunk.SourceTitle} {chunk.Category} {chunk.Content}");
                var titleText = NormalizeForSearch(chunk.SourceTitle);
                var matchedGroups = groups.Count(group => group.Terms.Any(term => ContainsTerm(searchableText, term)));
                var titleMatches = groups.Count(group => group.Terms.Any(term => ContainsTerm(titleText, term)));
                var coverage = groups.Count == 0 ? 0 : (double)matchedGroups / groups.Count;
                var relevance = Math.Clamp(0.52 + (coverage * 0.43) + Math.Min(titleMatches, 2) * 0.02, 0, 0.99);
                return new
                {
                    Chunk = chunk,
                    MatchedGroups = matchedGroups,
                    Relevance = Math.Round(relevance, 2)
                };
            })
            .Where(item => item.MatchedGroups >= minimumMatches && item.Relevance >= 0.68)
            .OrderByDescending(item => item.Relevance)
            .ThenByDescending(item => item.MatchedGroups)
            .ThenBy(item => item.Chunk.RecordId, StringComparer.Ordinal)
            .Take(Math.Clamp(topK, 1, 20))
            .Select(item => item.Chunk with { Similarity = item.Relevance })
            .ToList();

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<CourseChunk>>(ranked);
    }

    private static List<QueryGroup> BuildQueryGroups(string query)
    {
        var normalized = NormalizeForSearch(query);
        var groups = new List<QueryGroup>();
        var consumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, params string[] terms)
        {
            groups.Add(new QueryGroup(name, terms));
            foreach (var token in terms.SelectMany(Tokenize))
                consumed.Add(token);
        }

        if (normalized.Contains("object oriented", StringComparison.Ordinal) ||
            ContainsTerm(normalized, "oop"))
        {
            Add("object-oriented programming",
                "object oriented", "oop", "encapsulation", "inheritance", "polymorphism", "abstraction");
            foreach (var word in new[] { "object", "oriented", "programming", "concept", "concepts" })
                consumed.Add(word);
        }

        var weekMatch = Regex.Match(normalized, @"\bweek\s+(\d{1,2})\b");
        if (weekMatch.Success)
        {
            Add("week filter", $"week {weekMatch.Groups[1].Value}");
            consumed.Add("week");
        }

        var hasLinqOperatorContext = ContainsTerm(normalized, "linq") ||
                                     (ContainsTerm(normalized, "where") && ContainsTerm(normalized, "select")) ||
                                     ContainsTerm(normalized, "orderby") ||
                                     normalized.Contains("order by", StringComparison.Ordinal) ||
                                     (ContainsTerm(normalized, "where") &&
                                      (ContainsTerm(normalized, "filter") || ContainsTerm(normalized, "filtering") ||
                                       ContainsTerm(normalized, "student") || ContainsTerm(normalized, "students") ||
                                       ContainsTerm(normalized, "method") || ContainsTerm(normalized, "operator") ||
                                       ContainsTerm(normalized, "sequence") || ContainsTerm(normalized, "syntax"))) ||
                                     (ContainsTerm(normalized, "select") &&
                                      (ContainsTerm(normalized, "projection") || ContainsTerm(normalized, "method") ||
                                       ContainsTerm(normalized, "sequence") || ContainsTerm(normalized, "query")));

        if (hasLinqOperatorContext)
            Add("LINQ", "linq", "language integrated query");

        if (hasLinqOperatorContext && (ContainsTerm(normalized, "where") || ContainsTerm(normalized, "filter") || ContainsTerm(normalized, "filtering")))
            Add("Where filtering", "where", "filter", "filters", "filtering");
        if (hasLinqOperatorContext && (ContainsTerm(normalized, "select") || ContainsTerm(normalized, "projection") || ContainsTerm(normalized, "project")))
            Add("Select projection", "select", "projection", "project", "projects");
        if ((hasLinqOperatorContext && (ContainsTerm(normalized, "orderby") || normalized.Contains("order by", StringComparison.Ordinal))) ||
            ContainsTerm(normalized, "sort") || ContainsTerm(normalized, "sorting"))
            Add("OrderBy sorting", "orderby", "order by", "sort", "sorting", "sorts");
        if (ContainsTerm(normalized, "array") || ContainsTerm(normalized, "arrays"))
            Add("arrays", "array", "arrays", "fixed length", "fixed-size");
        if (ContainsTerm(normalized, "list") || ContainsTerm(normalized, "lists"))
            Add("List collections", "list", "lists", "list<t>", "resizable collection", "generic collection");
        if (ContainsTerm(normalized, "student") || ContainsTerm(normalized, "students"))
            Add("students", "student", "students");
        if (ContainsTerm(normalized, "postman"))
            Add("Postman", "postman");
        if (ContainsTerm(normalized, "collection") || ContainsTerm(normalized, "collections"))
            Add("collections", "collection", "collections");
        if (ContainsTerm(normalized, "api") || ContainsTerm(normalized, "http") ||
            ContainsTerm(normalized, "request") || ContainsTerm(normalized, "requests") ||
            ContainsTerm(normalized, "rest"))
            Add("API requests", "api", "http", "request", "requests", "rest", "endpoint", "endpoints");

        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "about", "after", "again", "also", "an", "and", "are", "as", "at", "be", "because", "between", "by",
            "c", "csharp", "can", "could", "describe", "difference", "did", "do", "does", "doing", "explain", "for", "from", "give", "has", "have",
            "how", "i", "if", "in", "into", "is", "it", "me", "more", "my", "need", "of", "on", "or", "our", "please",
            "show", "simple", "some", "the", "their", "them", "then", "there", "these", "this", "those", "to", "use", "used",
            "using", "we", "what", "when", "where", "which", "who", "why", "will", "with", "would", "you", "your",
            "method", "methods", "select", "orderby", "order", "example", "examples", "detail", "detailed", "key", "topic",
            "topics", "covered", "course", "where", "select", "orderby", "order", "week"
        };

        foreach (var token in Tokenize(normalized).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (token.Length < 3 || stopWords.Contains(token) || consumed.Contains(token))
                continue;
            groups.Add(new QueryGroup(token, [token]));
        }

        return groups
            .GroupBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    private static string NormalizeForSearch(string value) =>
        Regex.Replace(value.ToLowerInvariant().Replace("-", " "), @"\s+", " ").Trim();

    private static IEnumerable<string> Tokenize(string value) =>
        Regex.Matches(value, @"[a-z0-9]+(?:<[a-z0-9]+>)?")
            .Cast<Match>()
            .Select(match => match.Value);

    private static bool ContainsTerm(string text, string term)
    {
        var normalizedTerm = NormalizeForSearch(term);
        if (normalizedTerm.Contains(' '))
            return text.Contains(normalizedTerm, StringComparison.Ordinal);
        return Regex.IsMatch(text, $@"(?<![a-z0-9]){Regex.Escape(normalizedTerm)}(?![a-z0-9])");
    }

    private sealed record QueryGroup(string Name, string[] Terms);
}

/// <summary>
/// Deterministic offline response adapter. It returns useful, topic-specific demo
/// explanations and citations from retrieved chunks, but it is not a live LLM.
/// </summary>
public sealed class DemoAnswerService : IAnswerService
{
    public Task<AnswerResult> AnswerAsync(
        string question,
        bool useRag,
        IReadOnlyList<CourseChunk> evidence,
        IReadOnlyList<ChatMessage>? conversationHistory = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("Enter a question.", nameof(question));

        var history = conversationHistory ?? Array.Empty<ChatMessage>();
        if (!useRag)
        {
            // Deliberately do not inspect or cite retrieved evidence on the non-RAG path.
            return Task.FromResult(new AnswerResult(
                BuildGeneralDemoAnswer(question, history),
                Array.Empty<SourceCitation>(),
                false));
        }

        var relevantEvidence = evidence
            .Where(item => item.Similarity >= 0.68 && !string.IsNullOrWhiteSpace(item.RecordId))
            .OrderByDescending(item => item.Similarity)
            .Take(3)
            .ToArray();

        // Guard against stale or mismatched retrieval payloads: a non-empty result set
        // is not sufficient unless its source text overlaps meaningful query anchors.
        if (relevantEvidence.Length == 0 || !HasQuestionEvidenceOverlap(question, history, relevantEvidence))
        {
            return Task.FromResult(new AnswerResult(
                "I couldn't find sufficient evidence in the selected course materials to answer this reliably. Try a course topic, week number, or a more specific query.",
                Array.Empty<SourceCitation>(),
                false));
        }

        var answer = BuildGroundedDemoAnswer(question, history, relevantEvidence);
        var citations = relevantEvidence.Take(2)
            .Select(item => new SourceCitation(
                item.RecordId,
                item.CourseCode,
                item.SourceTitle,
                item.WeekNumber,
                item.Source))
            .ToArray();

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new AnswerResult(answer, citations, true));
    }

    private static bool HasQuestionEvidenceOverlap(
        string question,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<CourseChunk> evidence)
    {
        var contextualQuestion = BuildContextualQuestion(question, history);
        var checks = new List<Func<CourseChunk, bool>>();

        var isOop = contextualQuestion.Contains("object oriented", StringComparison.Ordinal) ||
                    ContainsWord(contextualQuestion, "oop") ||
                    ContainsWord(contextualQuestion, "encapsulation") ||
                    ContainsWord(contextualQuestion, "inheritance") ||
                    ContainsWord(contextualQuestion, "polymorphism") ||
                    ContainsWord(contextualQuestion, "abstraction");
        if (isOop)
            checks.Add(item => item.RecordId.Contains("OOP", StringComparison.OrdinalIgnoreCase) ||
                               item.Content.Contains("object-oriented programming", StringComparison.OrdinalIgnoreCase));

        var hasLinqOperatorContext = ContainsWord(contextualQuestion, "linq") ||
                                     ContainsWord(contextualQuestion, "orderby") ||
                                     contextualQuestion.Contains("order by", StringComparison.Ordinal) ||
                                     (ContainsWord(contextualQuestion, "where") &&
                                      (ContainsWord(contextualQuestion, "filter") || ContainsWord(contextualQuestion, "filtering") ||
                                       ContainsWord(contextualQuestion, "student") || ContainsWord(contextualQuestion, "students") ||
                                       ContainsWord(contextualQuestion, "method") || ContainsWord(contextualQuestion, "operator") ||
                                       ContainsWord(contextualQuestion, "sequence") || ContainsWord(contextualQuestion, "syntax"))) ||
                                     (ContainsWord(contextualQuestion, "select") &&
                                      (ContainsWord(contextualQuestion, "projection") || ContainsWord(contextualQuestion, "method") ||
                                       ContainsWord(contextualQuestion, "sequence") || ContainsWord(contextualQuestion, "query")));
        var isLinq = hasLinqOperatorContext;
        if (isLinq)
            checks.Add(item => item.RecordId.Contains("LINQ", StringComparison.OrdinalIgnoreCase) ||
                               item.Content.Contains("LINQ", StringComparison.OrdinalIgnoreCase));

        var mentionsStudentList = ContainsWord(contextualQuestion, "student") || ContainsWord(contextualQuestion, "students");
        var isCollections = ContainsWord(contextualQuestion, "array") || ContainsWord(contextualQuestion, "arrays") ||
                            contextualQuestion.Contains("list<t>", StringComparison.Ordinal) ||
                            contextualQuestion.Contains("list in c#", StringComparison.Ordinal) ||
                            (ContainsWord(contextualQuestion, "list") && !mentionsStudentList);
        if (isCollections)
            checks.Add(item => item.RecordId.Contains("COLLECTIONS", StringComparison.OrdinalIgnoreCase) ||
                               (item.Content.Contains("array", StringComparison.OrdinalIgnoreCase) &&
                                item.Content.Contains("List", StringComparison.OrdinalIgnoreCase)));

        var isApi = ContainsWord(contextualQuestion, "api") || ContainsWord(contextualQuestion, "rest") ||
                    ContainsWord(contextualQuestion, "http") || ContainsWord(contextualQuestion, "postman");
        if (isApi)
            checks.Add(item => item.RecordId.Contains("API", StringComparison.OrdinalIgnoreCase) ||
                               item.RecordId.Contains("POSTMAN", StringComparison.OrdinalIgnoreCase) ||
                               item.Content.Contains("REST API", StringComparison.OrdinalIgnoreCase));

        if (ContainsWord(contextualQuestion, "student") || ContainsWord(contextualQuestion, "students"))
            checks.Add(item => item.Content.Contains("student", StringComparison.OrdinalIgnoreCase));

        var weekMatch = Regex.Match(contextualQuestion, @"\bweek\s+(\d{1,2})\b");
        if (weekMatch.Success && int.TryParse(weekMatch.Groups[1].Value, out var weekNumber))
            checks.Add(item => item.WeekNumber == weekNumber);

        if (checks.Count > 0)
        {
            var recognizedTopicWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "linq", "where", "filter", "filters", "filtering", "select", "projection", "project", "projects",
                "orderby", "order", "sort", "sorting", "sorts", "array", "arrays", "list", "lists", "student", "students",
                "oop", "object", "oriented", "programming", "concept", "concepts", "encapsulation", "inheritance",
                "polymorphism", "abstraction", "api", "rest", "http", "postman", "request", "requests", "endpoint", "endpoints",
                "collection", "collections", "generic", "resizable", "fixed", "length", "week", "sequence", "syntax",
                "operator", "operators", "grouping", "group", "count", "sum", "score", "scores", "class", "classes",
                "interface", "interfaces", "method", "methods", "csharp", "c"
            };
            var genericWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "a", "about", "after", "again", "also", "an", "and", "are", "as", "at", "be", "because", "between", "by",
                "can", "could", "describe", "detail", "detailed", "difference", "did", "do", "does", "doing", "example", "examples",
                "explain", "for", "from", "give", "has", "have", "how", "i", "if", "in", "into", "is", "it", "me", "more", "my",
                "need", "of", "on", "or", "our", "please", "practical", "show", "simple", "some", "the", "their", "them", "then",
                "there", "these", "this", "those", "to", "use", "used", "using", "we", "what", "when", "where", "which", "who", "why",
                "will", "with", "would", "you", "your", "topic", "topics", "covered", "course", "materials", "notes"
            };
            var extraAnchors = Regex.Matches(contextualQuestion, @"[a-z0-9]+")
                .Cast<Match>()
                .Select(match => match.Value)
                .Where(token => token.Length >= 3 && !recognizedTopicWords.Contains(token) && !genericWords.Contains(token))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var exactEvidenceText = NormalizeQuestion(string.Join(" ", evidence.Select(item =>
                $"{item.RecordId} {item.CourseCode} {item.SourceTitle} {item.Category} {item.Content}")));
            var allExtraAnchorsArePresent = extraAnchors.All(anchor => ContainsWord(exactEvidenceText, anchor));
            return allExtraAnchorsArePresent && checks.All(check => evidence.Any(check));
        }

        // For topics outside the curated list, require meaningful query-token overlap.
        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "about", "after", "again", "also", "and", "are", "can", "could", "describe", "difference",
            "explain", "example", "examples", "for", "from", "give", "how", "into", "is", "it", "me",
            "method", "methods", "of", "on", "please", "show", "simple", "tell", "the", "them", "this",
            "those", "to", "use", "used", "using", "what", "when", "where", "which", "with", "would"
        };
        var anchors = Regex.Matches(contextualQuestion, @"[a-z0-9]+")
            .Cast<Match>()
            .Select(match => match.Value)
            .Where(token => token.Length >= 3 && !stopWords.Contains(token))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (anchors.Length == 0)
            return false;

        var sourceText = NormalizeQuestion(string.Join(" ", evidence.Select(item =>
            $"{item.RecordId} {item.CourseCode} {item.SourceTitle} {item.Category} week {item.WeekNumber} {item.Content}")));
        var matchingAnchors = anchors.Count(anchor => ContainsWord(sourceText, anchor));
        return matchingAnchors >= Math.Max(1, (int)Math.Ceiling(anchors.Length * 0.5));
    }

    private static bool ContainsWord(string text, string word) =>
        Regex.IsMatch(text, $@"(?<![a-z0-9]){Regex.Escape(word)}(?![a-z0-9])");

    private static string BuildGroundedDemoAnswer(
        string question,
        IReadOnlyList<ChatMessage> history,
        IReadOnlyList<CourseChunk> evidence)
    {
        var combined = BuildContextualQuestion(question, history);
        var content = string.Join(Environment.NewLine + Environment.NewLine, evidence.Select(item => item.Content));

        if (combined.Contains("where") && (combined.Contains("student") || combined.Contains("example")))
        {
            return "The Week 6 material describes Where as the LINQ operator that filters a sequence by a condition. " +
                   "For example, this keeps students whose score is at least 80:\n\n" +
                   "public record Student(string Name, int Score);\n\n" +
                   "var students = new List<Student>\n" +
                   "{\n" +
                   "    new(\"Ava\", 88),\n" +
                   "    new(\"Noah\", 72),\n" +
                   "    new(\"Mia\", 95)\n" +
                   "};\n\n" +
                   "var highScorers = students\n" +
                   "    .Where(student => student.Score >= 80)\n" +
                   "    .ToList();\n\n" +
                   "The result contains Ava and Mia. Where filters the existing sequence; it does not project new values.\n\n" +
                   "Retrieved course evidence: " + content;
        }

        if (combined.Contains("object oriented") || combined.Contains("oop") ||
            evidence.Any(item => item.RecordId.Contains("OOP", StringComparison.OrdinalIgnoreCase)))
        {
            return "The COMP212 Week 5 notes describe four core object-oriented programming concepts:\n\n" +
                   "• Encapsulation — bundle data with the methods that operate on it and control access to state.\n" +
                   "• Inheritance — derive a class from a base class to reuse or extend behavior.\n" +
                   "• Polymorphism — use a common interface or base type while different implementations provide their own behavior.\n" +
                   "• Abstraction — expose essential operations while hiding implementation details.\n\n" +
                   "In C#, classes, interfaces, access modifiers, virtual methods and overrides are common language features used to express these ideas.\n\n" +
                   "Course evidence: " + content;
        }

        if (combined.Contains("array") || combined.Contains("list<t>") || combined.Contains("list in c#") ||
            evidence.Any(item => item.RecordId.Contains("COLLECTIONS", StringComparison.OrdinalIgnoreCase)))
        {
            return "The retrieved COMP212 collections notes distinguish the two structures:\n\n" +
                   "• Array — fixed length after creation.\n" +
                   "• List<T> — resizable generic collection; Add and Remove can change its element count.\n\n" +
                   "Choose an array when the number of elements is fixed, and List<T> when the collection needs to grow or shrink.\n\n" +
                   "Course evidence: " + content;
        }

        if (combined.Contains("linq") || combined.Contains("where") || combined.Contains("select") || combined.Contains("orderby"))
        {
            return "The retrieved COMP212 Week 6 material explains LINQ method syntax:\n\n" +
                   "• Where filters elements by a condition.\n" +
                   "• Select projects each element into a new value.\n" +
                   "• OrderBy sorts the resulting sequence by a key.\n\n" +
                   "These operators can be chained, for example: students.Where(s => s.Score >= 60).Select(s => s.Name).OrderBy(name => name).\n\n" +
                   "Course evidence: " + content;
        }

        return "Based on the retrieved course records:\n\n" + content +
               "\n\nThis local demo response is limited to the retrieved excerpts. Check the cited course material for the full context.";
    }

    private static string BuildGeneralDemoAnswer(string question, IReadOnlyList<ChatMessage> history)
    {
        var combined = BuildContextualQuestion(question, history);
        const string header = "General demo answer — this response does not use course retrieval or cite course records.\n\n";

        if (combined.Contains("array") && combined.Contains("list"))
        {
            return header +
                   "An array has a fixed length after it is created. A List<T> is a resizable collection that supports operations such as Add and Remove. " +
                   "Use an array when the number of elements is fixed; use List<T> when the number of elements may change.\n\n" +
                   "Example: int[] fixedScores = [80, 90];  // fixed length\n" +
                   "var scores = new List<int> { 80, 90 };\n" +
                   "scores.Add(95);  // List<T> can grow";
        }

        if (ContainsWord(combined, "list") && !ContainsWord(combined, "student"))
        {
            return header +
                   "List<T> is a resizable generic collection in C#. It can grow or shrink as items are added or removed. " +
                   "For example: var names = new List<string> { \"Ava\", \"Noah\" }; names.Add(\"Mia\");";
        }

        if (combined.Contains("where") && combined.Contains("student"))
        {
            return header +
                   "Where filters a collection to keep only elements that satisfy a condition. For example:\n\n" +
                   "public record Student(string Name, int Score);\n\n" +
                   "var students = new List<Student> { new(\"Ava\", 88), new(\"Noah\", 72) };\n" +
                   "var passing = students.Where(student => student.Score >= 60).ToList();";
        }

        if (combined.Contains("where") || combined.Contains("linq"))
        {
            return header +
                   "LINQ (Language Integrated Query) lets C# code query collections. Where filters elements that satisfy a condition; Select transforms each element; OrderBy sorts the sequence.\n\n" +
                   "Example:\n" +
                   "var passing = numbers.Where(number => number >= 60).ToList();";
        }

        if (combined.Contains("object oriented") || combined.Contains("oop") ||
            ContainsWord(combined, "encapsulation") || ContainsWord(combined, "inheritance") ||
            ContainsWord(combined, "polymorphism") || ContainsWord(combined, "abstraction"))
        {
            return header +
                   "The four common object-oriented programming concepts are encapsulation (protecting state), inheritance (reusing and extending behavior), " +
                   "polymorphism (different implementations behind a common type), and abstraction (exposing essential behavior while hiding details).";
        }

        if (combined.Contains("api") || combined.Contains("http") || combined.Contains("rest"))
        {
            return header +
                   "A REST API exposes resources through HTTP endpoints. Clients commonly use GET to retrieve data and POST to submit data. " +
                   "Inspect the response status and body, and validate the returned data rather than relying on a successful status alone.";
        }

        return header +
               "The offline demo responder has curated examples for LINQ, object-oriented programming, C# collections and REST APIs. " +
               "For open-ended answers, the team's live LLM provider still needs to be connected.";
    }

    private static string BuildContextualQuestion(string question, IReadOnlyList<ChatMessage> history)
    {
        var normalizedQuestion = NormalizeQuestion(question);
        var isFollowUp = IsFollowUpQuestion(normalizedQuestion);
        if (!isFollowUp || HasExplicitTopic(normalizedQuestion))
            return normalizedQuestion;

        var previousQuestions = history
            .Where(message => message.IsUser &&
                              !message.Content.Equals(question.Trim(), StringComparison.OrdinalIgnoreCase))
            .TakeLast(1)
            .Select(message => NormalizeQuestion(message.Content))
            .Where(content => !string.IsNullOrWhiteSpace(content))
            .ToArray();

        return previousQuestions.Length == 0
            ? normalizedQuestion
            : string.Join(" ", previousQuestions) + " " + normalizedQuestion;
    }

    private static bool HasExplicitTopic(string normalizedQuestion)
    {
        var linqContext = ContainsWord(normalizedQuestion, "linq") ||
                          ContainsWord(normalizedQuestion, "orderby") ||
                          normalizedQuestion.Contains("order by", StringComparison.Ordinal) ||
                          (ContainsWord(normalizedQuestion, "where") &&
                           (ContainsWord(normalizedQuestion, "filter") || ContainsWord(normalizedQuestion, "filtering") ||
                            ContainsWord(normalizedQuestion, "student") || ContainsWord(normalizedQuestion, "students") ||
                            ContainsWord(normalizedQuestion, "method") || ContainsWord(normalizedQuestion, "operator") ||
                            ContainsWord(normalizedQuestion, "sequence") || ContainsWord(normalizedQuestion, "syntax"))) ||
                          (ContainsWord(normalizedQuestion, "select") &&
                           (ContainsWord(normalizedQuestion, "projection") || ContainsWord(normalizedQuestion, "method") ||
                            ContainsWord(normalizedQuestion, "sequence") || ContainsWord(normalizedQuestion, "query")));
        return linqContext || ContainsWord(normalizedQuestion, "array") || ContainsWord(normalizedQuestion, "arrays") ||
               ContainsWord(normalizedQuestion, "list") || ContainsWord(normalizedQuestion, "lists") ||
               normalizedQuestion.Contains("object oriented", StringComparison.Ordinal) ||
               ContainsWord(normalizedQuestion, "oop") || ContainsWord(normalizedQuestion, "api") ||
               ContainsWord(normalizedQuestion, "rest") || ContainsWord(normalizedQuestion, "postman") ||
               ContainsWord(normalizedQuestion, "photosynthesis") || ContainsWord(normalizedQuestion, "calvin");
    }

    private static bool IsFollowUpQuestion(string normalizedQuestion)
    {
        var followUpPhrases = new[]
        {
            "give me an example", "show me", "what about", "explain more", "tell me more",
            "continue", "expand on", "another example", "how does that", "why does that",
            "can you explain", "can you show"
        };
        if (followUpPhrases.Any(phrase => normalizedQuestion.Contains(phrase, StringComparison.Ordinal)))
            return true;

        return Regex.IsMatch(normalizedQuestion, @"\b(example|another|that|those|them|this|it)\b");
    }

    private static string NormalizeQuestion(string value) =>
        Regex.Replace(value.ToLowerInvariant().Replace('-', ' '), @"\s+", " ").Trim();
}
