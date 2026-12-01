using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Input;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;
using AcademicAssistant.WPF.Infrastructure;
using AcademicAssistant.WPF.Models;
using AcademicAssistant.WPF.Services;

namespace AcademicAssistant.WPF.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly ICourseSearchService _searchService;
    private readonly IAnswerService _answerService;
    private readonly GradeCalculator _gradeCalculator = new();

    private string _selectedSection = "Overview";
    private string _query = "What topics are covered in Week 6?";
    private string _courseCode = "COMP212";
    private string _status = "Demo workspace ready · sample records only";
    private bool _isBusy;
    private bool _ragEnabled = true;
    private string _chatInput = string.Empty;
    private string _midterm = "82";
    private string _midtermWeight = "30";
    private string _assignment = "90";
    private string _assignmentWeight = "20";
    private string _remainingWeight = "50";
    private string _targetGrade = "85";
    private string _requiredScoreDisplay = "—";
    private string _gradeResultState = "Ready when you are";
    private string _gradeScoreCaption = "Required average on remaining coursework";
    private string _gradeExplanation = "Add completed assessment scores and weights, then calculate the score needed on your remaining coursework.";
    private string _ragAnswer = "Run a comparison to see the answer grounded in retrieved course records.";
    private string _nonRagAnswer = "Run a comparison to see how the same question is answered without course retrieval.";
    private string _comparisonEvidence = "No comparison run yet";
    private string _comparisonRagStatus = "No comparison run yet";
    private int _selectedTopK = 5;
    private CourseChunk? _selectedResult;
    private bool _isSourceDetailsOpen;
    private string _evaluationSummary = "Run the evaluation to execute eight quality checks against the current local demo services.";
    private string _evaluationDuration = "Not run yet";
    private bool _hasEvaluationRun;
    private CancellationTokenSource? _activeSearchCancellation;
    private long _searchRequestVersion;
    private readonly string _integrationMode;

    public ObservableCollection<NavigationItem> NavigationItems { get; } =
    [
        new("Overview", "Overview", "⌂"),
        new("Search", "Course search", "⌕"),
        new("Compare", "RAG comparison", "◫"),
        new("Chat", "Agent chat", "✧"),
        new("Grades", "Grade calculator", "▦"),
        new("Evaluation", "Evaluation", "◎")
    ];

    public ObservableCollection<CourseChunk> Results { get; } = new();
    public ObservableCollection<ChatMessage> Messages { get; } = new();
    public ObservableCollection<EvaluationCheck> EvaluationChecks { get; } = new();
    public IReadOnlyList<int> TopKOptions { get; } = [3, 5, 10];

    public ICommand NavigateCommand { get; }
    public ICommand SearchCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand SendChatCommand { get; }
    public ICommand CalculateGradeCommand { get; }
    public ICommand UseExampleQueryCommand { get; }
    public ICommand OpenSourceDetailsCommand { get; }
    public ICommand CloseSourceDetailsCommand { get; }
    public ICommand RunEvaluationCommand { get; }

    public MainViewModel() : this(new DemoCourseSearchService(), new DemoAnswerService(), "Demo", "Local demo workspace ready · sample course records only.")
    {
    }

    public MainViewModel(ICourseSearchService searchService, IAnswerService answerService)
        : this(searchService, answerService, "Demo", "Local demo workspace ready · sample course records only.")
    {
    }

    public MainViewModel(ICourseSearchService searchService, IAnswerService answerService, string integrationMode, string? initialStatus = null)
    {
        _searchService = searchService;
        _answerService = answerService;
        _integrationMode = integrationMode.Equals("Production", StringComparison.OrdinalIgnoreCase) ? "Production" : "Demo";
        if (!string.IsNullOrWhiteSpace(initialStatus)) _status = initialStatus;
        _evaluationSummary = IsProductionMode
            ? "Run the evaluation against the configured SQL Server and AI providers."
            : "Run the evaluation to execute eight quality checks against the current local demo services.";

        NavigateCommand = new RelayCommand(parameter =>
        {
            if (parameter is string section && NavigationItems.Any(item => item.Section == section))
                SelectedSection = section;
        });
        SearchCommand = new RelayCommand(async () => await SearchAsync(), () => !IsBusy && !string.IsNullOrWhiteSpace(Query));
        CompareCommand = new RelayCommand(async () => await CompareAsync(), () => !IsBusy && !string.IsNullOrWhiteSpace(Query));
        SendChatCommand = new RelayCommand(async () => await SendChatAsync(), () => !IsBusy && !string.IsNullOrWhiteSpace(ChatInput));
        CalculateGradeCommand = new RelayCommand(CalculateGrade);
        OpenSourceDetailsCommand = new RelayCommand(parameter =>
        {
            if (parameter is CourseChunk chunk)
            {
                SelectedResult = chunk;
                IsSourceDetailsOpen = true;
            }
        });
        CloseSourceDetailsCommand = new RelayCommand(() => IsSourceDetailsOpen = false);
        RunEvaluationCommand = new RelayCommand(async () => await RunEvaluationAsync(), () => !IsBusy);
        UseExampleQueryCommand = new RelayCommand(parameter =>
        {
            if (parameter is string example)
            {
                Query = example;
                SelectedSection = "Search";
            }
        });

        Messages.Add(new ChatMessage(
            "Assistant",
            "Hi Lianghan! I'm your academic assistant workspace. Ask me about course topics, assignment instructions or study plans. This build currently uses clearly labelled sample data.",
            DateTime.Now));
    }

    public string SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (!Set(ref _selectedSection, value)) return;
            OnChanged(nameof(PageTitle));
            OnChanged(nameof(PageSubtitle));
        }
    }

    public string PageTitle => SelectedSection switch
    {
        "Overview" => "Your academic workspace",
        "Search" => "Course knowledge search",
        "Compare" => "Grounded answer comparison",
        "Chat" => "Ask your academic assistant",
        "Grades" => "Plan your target grade",
        "Evaluation" => "Retrieval quality evaluation",
        _ => "Academic Assistant"
    };

    public string PageSubtitle => SelectedSection switch
    {
        "Overview" => "A calmer way to find course knowledge, explore answers and stay on top of grades.",
        "Search" => "Search lecture notes, syllabi and lab guides with source-level context.",
        "Compare" => "See how retrieved course evidence changes the answer to the same question.",
        "Chat" => "A single place to ask questions and work through multi-step academic requests.",
        "Grades" => "Understand what score you need on the coursework that remains.",
        "Evaluation" => "Run repeatable checks for retrieval relevance, filtering, citations and evidence handling.",
        _ => "Intelligent Student Academic Assistant"
    };

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (!Set(ref _isBusy, value)) return;
            (SearchCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SendChatCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (RunEvaluationCommand as RelayCommand)?.RaiseCanExecuteChanged();
            OnChanged(nameof(BusyLabel));
        }
    }

    public string BusyLabel => IsBusy ? "Working…" : "Ready";
    public bool IsProductionMode => _integrationMode == "Production";
    public string ModeBadgeText => IsProductionMode ? "LIVE PROVIDERS CONFIGURED" : "LOCAL DEMO MODE";
    public string SidebarModeDescription => IsProductionMode
        ? "Production adapters are configured. SQL Server, embeddings and chat connectivity are checked when a request runs."
        : "Your workspace is running with sample course records. Configure SQL Server and AI providers for live integration.";
    public string ProjectStatusTitle => IsProductionMode ? "Production adapters configured" : "Local demo workspace";
    public string ProjectStatusDescription => IsProductionMode
        ? "Course search is configured for SQL Server VECTOR_DISTANCE and generated embeddings. Agent answers use the selected chat provider after connectivity is confirmed."
        : "The WPF interface runs on curated sample services. SQL Server vector search and live AI remain in demo mode.";
    public string ProjectStatusBadge => IsProductionMode ? "SQL + AI PROVIDERS CONFIGURED" : "DEMO DATA · NOT LIVE";
    public string ChatProviderDescription => IsProductionMode ? "Live chat provider · RAG context is optional" : "Demo responder · integration pending";
    public string SearchScoreHeading => IsProductionMode ? "POSITIVE COSINE RELEVANCE" : "DEMO RELEVANCE SCORE";
    public string SearchScoreFootnote => IsProductionMode
        ? "Positive cosine relevance derived from SQL Server VECTOR_DISTANCE; higher is closer."
        : "Demo relevance score only; no embedding or vector-distance calculation is active.";
    public string SearchIndexBadge => IsProductionMode ? "SQL SERVER VECTOR" : "SAMPLE INDEX";
    public string SearchScoreDescription => IsProductionMode
        ? "SQL Server 2025 vector search · positive cosine relevance on a 0–1 display scale, not probabilities."
        : "Demo relevance score · not a vector similarity";
    public string SearchResultFooter => IsProductionMode
        ? "Results retrieved from the configured SQL Server vector table. Scores are normalized cosine relevance."
        : "Sample records returned. Similarity values are illustrative demo relevance, not measured vector scores.";
    public string ComparisonFooter => IsProductionMode
        ? "Both answers use the configured chat model; only the RAG path receives retrieved course evidence."
        : "Local demo responses only. The screen is ready for the live SQL and AI adapters.";
    public string EvaluationScopeTitle => IsProductionMode ? "LIVE INTEGRATION QUALITY RUN" : "LOCAL DEMO QUALITY RUN";
    public string EvaluationScopeDescription => IsProductionMode
        ? "Execute eight checks against the configured SQL Server vector search and chat provider. Results reflect the connected corpus and live model responses."
        : "Execute eight checks against the local search and answer adapters, including positive and negative cases. This is not a live SQL or LLM benchmark.";
    public string EvaluationScopeDetail => IsProductionMode
        ? "This run uses the configured production adapters. Results depend on corpus coverage, embedding model consistency and provider availability."
        : "This run uses local sample course chunks and deterministic demo responses. It verifies local behaviour, not live SQL Server retrieval or LLM quality.";

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value)) return;
            (SearchCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (CompareCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public string CourseCode { get => _courseCode; set => Set(ref _courseCode, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public bool RagEnabled { get => _ragEnabled; set => Set(ref _ragEnabled, value); }

    public string ChatInput
    {
        get => _chatInput;
        set
        {
            if (!Set(ref _chatInput, value)) return;
            (SendChatCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    public string Midterm { get => _midterm; set => Set(ref _midterm, value); }
    public string MidtermWeight { get => _midtermWeight; set => Set(ref _midtermWeight, value); }
    public string Assignment { get => _assignment; set => Set(ref _assignment, value); }
    public string AssignmentWeight { get => _assignmentWeight; set => Set(ref _assignmentWeight, value); }
    public string RemainingWeight { get => _remainingWeight; set => Set(ref _remainingWeight, value); }
    public string TargetGrade { get => _targetGrade; set => Set(ref _targetGrade, value); }
    public string RequiredScoreDisplay { get => _requiredScoreDisplay; private set => Set(ref _requiredScoreDisplay, value); }
    public string GradeResultState { get => _gradeResultState; private set => Set(ref _gradeResultState, value); }
    public string GradeScoreCaption { get => _gradeScoreCaption; private set => Set(ref _gradeScoreCaption, value); }
    public string GradeExplanation { get => _gradeExplanation; private set => Set(ref _gradeExplanation, value); }
    public string RagAnswer { get => _ragAnswer; private set => Set(ref _ragAnswer, value); }
    public string NonRagAnswer { get => _nonRagAnswer; private set => Set(ref _nonRagAnswer, value); }
    public string ComparisonEvidence { get => _comparisonEvidence; private set => Set(ref _comparisonEvidence, value); }
    public string ComparisonRagStatus { get => _comparisonRagStatus; private set => Set(ref _comparisonRagStatus, value); }
    public string ResultsCountLabel => Results.Count == 1 ? "1 result" : $"{Results.Count} results";
    public int SelectedTopK
    {
        get => _selectedTopK;
        set
        {
            if (TopKOptions.Contains(value))
                Set(ref _selectedTopK, value);
        }
    }
    public CourseChunk? SelectedResult { get => _selectedResult; private set => Set(ref _selectedResult, value); }
    public bool IsSourceDetailsOpen { get => _isSourceDetailsOpen; set => Set(ref _isSourceDetailsOpen, value); }
    public string EvaluationSummary { get => _evaluationSummary; private set => Set(ref _evaluationSummary, value); }
    public string EvaluationDuration { get => _evaluationDuration; private set => Set(ref _evaluationDuration, value); }
    public bool HasEvaluationRun { get => _hasEvaluationRun; private set => Set(ref _hasEvaluationRun, value); }
    public int EvaluationPassedCount => EvaluationChecks.Count(check => check.IsPassed);
    public int EvaluationFailedCount => EvaluationChecks.Count(check => !check.IsPassed);
    public string EvaluationResultCount => $"{EvaluationChecks.Count} checks executed";

    private async Task RunEvaluationAsync()
    {
        var timer = Stopwatch.StartNew();
        try
        {
            IsBusy = true;
            HasEvaluationRun = false;
            EvaluationChecks.Clear();
            OnChanged(nameof(EvaluationPassedCount));
            OnChanged(nameof(EvaluationFailedCount));
            OnChanged(nameof(EvaluationResultCount));
            EvaluationSummary = IsProductionMode
                ? "Running eight checks against SQL Server and the configured AI provider…"
                : "Running eight checks against the local demo adapters…";
            EvaluationDuration = "Running…";
            Status = IsProductionMode
                ? "Executing live integration evaluation."
                : "Executing local demo evaluation. This does not call a live vector database or LLM.";

            async Task AddCheck(string name, Func<Task<(bool Passed, string Detail)>> test)
            {
                try
                {
                    var outcome = await test();
                    EvaluationChecks.Add(new EvaluationCheck(name, outcome.Detail, outcome.Passed));
                }
                catch (Exception ex)
                {
                    EvaluationChecks.Add(new EvaluationCheck(name, $"Execution error: {ex.Message}", false));
                }
                OnChanged(nameof(EvaluationPassedCount));
                OnChanged(nameof(EvaluationFailedCount));
                OnChanged(nameof(EvaluationResultCount));
            }

            await AddCheck("Retrieval relevance", async () =>
            {
                var results = await _searchService.SearchAsync("Explain LINQ Where Select OrderBy", "COMP212", 5);
                var hasRelevantContent = results.Any(item =>
                    Regex.IsMatch(item.Content, @"\b(LINQ|Where|Select|OrderBy)\b", RegexOptions.IgnoreCase));
                var validMetadata = results.All(item =>
                    item.CourseCode.Equals("COMP212", StringComparison.OrdinalIgnoreCase) &&
                    item.WeekNumber >= 0 && !string.IsNullOrWhiteSpace(item.RecordId) &&
                    !string.IsNullOrWhiteSpace(item.SourceTitle) && !string.IsNullOrWhiteSpace(item.Source));
                var validScores = results.All(item => double.IsFinite(item.Similarity) && item.Similarity is >= 0 and <= 1);
                var valid = results.Count > 0 && hasRelevantContent && validMetadata && validScores;
                return (valid, $"Retrieved {results.Count} COMP212 record(s); query-topic evidence present: {hasRelevantContent}; complete source metadata: {validMetadata}; relevance scores in [0,1]: {validScores}.");
            });

            await AddCheck("Course filtering", async () =>
            {
                const string query = "object-oriented programming encapsulation inheritance";
                var unfiltered = await _searchService.SearchAsync(query, string.Empty, 10);
                var filtered = await _searchService.SearchAsync(query, "COMP212", 10);
                var filteredHasPositiveMatch = filtered.Count > 0;
                var filteredHasOnlyRequestedCourse = filtered.All(item =>
                    item.CourseCode.Equals("COMP212", StringComparison.OrdinalIgnoreCase));
                var filteredIdsBelongToUnfiltered = filtered.All(item =>
                    unfiltered.Any(candidate => candidate.RecordId.Equals(item.RecordId, StringComparison.OrdinalIgnoreCase)));
                var relevantContent = filtered.Any(item =>
                    Regex.IsMatch(item.Content, @"object[ -]oriented|encapsulation|inheritance|polymorphism|abstraction", RegexOptions.IgnoreCase));
                var valid = unfiltered.Count > 0 && filteredHasPositiveMatch && filteredHasOnlyRequestedCourse &&
                            filteredIdsBelongToUnfiltered && relevantContent;
                return (valid, $"Unfiltered: {unfiltered.Count}; COMP212-filtered: {filtered.Count}; positive filtered match: {filteredHasPositiveMatch}; all filtered rows are COMP212: {filteredHasOnlyRequestedCourse}; IDs are a subset of unfiltered results: {filteredIdsBelongToUnfiltered}; OOP content present: {relevantContent}.");
            });

            await AddCheck("Top-K count and ranking", async () =>
            {
                const int topK = 3;
                var results = await _searchService.SearchAsync("LINQ Where Select OrderBy", "COMP212", topK);
                var scores = results.Select(item => item.Similarity).ToArray();
                var ordered = scores.SequenceEqual(scores.OrderByDescending(score => score));
                var uniqueIds = results.Select(item => item.RecordId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == results.Count;
                var withinLimit = results.Count is > 0 and <= topK;
                var valid = withinLimit && ordered && uniqueIds;
                return (valid, $"Requested Top {topK}; received {results.Count} (must be 1..{topK}); descending relevance: {ordered}; unique record IDs: {uniqueIds}.");
            });

            await AddCheck("Insufficient-evidence abstention", async () =>
            {
                const string unsupportedQuestion = "Explain photosynthesis and the Calvin cycle";
                var evidence = await _searchService.SearchAsync(unsupportedQuestion, "COMP212", 5);
                var answer = await _answerService.AnswerAsync(unsupportedQuestion, true, evidence);
                var valid = evidence.Count == 0 && !answer.HasSufficientEvidence && answer.Citations.Count == 0 &&
                            answer.Answer.Contains("sufficient", StringComparison.OrdinalIgnoreCase);
                return (valid, $"Unsupported query returned {evidence.Count} record(s); assistant abstained: {!answer.HasSufficientEvidence}; citations returned: {answer.Citations.Count}.");
            });

            await AddCheck("Source citations", async () =>
            {
                var evidence = await _searchService.SearchAsync("Explain LINQ Where Select", "COMP212", 5);
                var answer = await _answerService.AnswerAsync("Explain LINQ filtering", true, evidence);
                var evidenceById = evidence.ToDictionary(item => item.RecordId, StringComparer.OrdinalIgnoreCase);
                var citationIds = answer.Citations.Select(item => item.RecordId).ToArray();
                var allCitationsExistInEvidence = citationIds.All(evidenceById.ContainsKey);
                var completeMetadata = answer.Citations.All(item => item.IsTraceable);
                var metadataMatchesExactChunk = answer.Citations.All(citation => evidenceById.TryGetValue(citation.RecordId, out var item) &&
                    item.CourseCode.Equals(citation.CourseCode, StringComparison.OrdinalIgnoreCase) &&
                    item.SourceTitle.Equals(citation.SourceTitle, StringComparison.Ordinal) &&
                    item.WeekNumber == citation.WeekNumber &&
                    item.Source.Equals(citation.Source, StringComparison.Ordinal));
                var uniqueCitations = citationIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() == citationIds.Length;
                var valid = evidence.Count > 0 && answer.HasSufficientEvidence && citationIds.Length > 0 &&
                            allCitationsExistInEvidence && completeMetadata && metadataMatchesExactChunk && uniqueCitations;
                return (valid, $"Evidence: {evidence.Count}; citations: {citationIds.Length}; IDs belong to retrieved evidence: {allCitationsExistInEvidence}; metadata matches exact chunks: {metadataMatchesExactChunk}; complete metadata: {completeMetadata}; unique IDs: {uniqueCitations}.");
            });

            await AddCheck("RAG / non-RAG isolation", async () =>
            {
                const string question = "Explain LINQ Where filtering in C#";
                var evidence = await _searchService.SearchAsync(question, "COMP212", 5);
                var rag = await _answerService.AnswerAsync(question, true, evidence);
                var plain = await _answerService.AnswerAsync(question, false, Array.Empty<CourseChunk>());
                var ragCitationsAreGrounded = rag.Citations.Count > 0 && rag.Citations.All(citation =>
                    evidence.Any(item => item.RecordId.Equals(citation.RecordId, StringComparison.OrdinalIgnoreCase)));
                var plainIsUncited = plain.Citations.Count == 0 && !plain.HasSufficientEvidence;
                var plainIsUseful = !string.IsNullOrWhiteSpace(plain.Answer) &&
                                    !evidence.Any(item => plain.Answer.Contains(item.RecordId, StringComparison.OrdinalIgnoreCase));
                var distinctAnswers = !string.Equals(rag.Answer, plain.Answer, StringComparison.Ordinal);
                var valid = evidence.Count > 0 && rag.HasSufficientEvidence && ragCitationsAreGrounded &&
                            plainIsUncited && plainIsUseful && distinctAnswers;
                return (valid, $"RAG grounded: {rag.HasSufficientEvidence}; RAG citations resolve to retrieved chunks: {ragCitationsAreGrounded}; non-RAG has no citations/evidence flag: {plainIsUncited}; non-RAG does not echo source IDs: {plainIsUseful}; answer paths differ: {distinctAnswers}.");
            });

            await AddCheck("Search query refresh", async () =>
            {
                var linq = await _searchService.SearchAsync("Explain LINQ Where Select OrderBy", "COMP212", 5);
                var oop = await _searchService.SearchAsync("Explain object-oriented programming concepts in C#", "COMP212", 5);
                var unsupported = await _searchService.SearchAsync("Explain photosynthesis and the Calvin cycle", "COMP212", 5);
                var linqIds = linq.Select(item => item.RecordId).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var oopIsRelevant = oop.Count > 0 && oop.Any(item =>
                    Regex.IsMatch(item.Content, @"object[ -]oriented|encapsulation|inheritance|polymorphism|abstraction", RegexOptions.IgnoreCase));
                var resultSetsDiffer = oop.All(item => !linqIds.Contains(item.RecordId));
                var unsupportedClearsResults = unsupported.Count == 0;
                var valid = linq.Count > 0 && oop.Count > 0 && oopIsRelevant && resultSetsDiffer && unsupportedClearsResults;
                return (valid, $"LINQ: {linq.Count}; OOP: {oop.Count}; OOP content present: {oopIsRelevant}; no stale LINQ IDs: {resultSetsDiffer}; unsupported query returned {unsupported.Count}: {unsupportedClearsResults}.");
            });

            await AddCheck("Agent multi-turn follow-up", async () =>
            {
                const string firstQuestion = "How does LINQ Where filter a list of students?";
                const string followUp = "Can you give me a simple example?";
                var history = new[]
                {
                    new ChatMessage("You", firstQuestion, DateTime.Now),
                    new ChatMessage("Assistant", "Where filters a sequence to keep matching students.", DateTime.Now),
                    new ChatMessage("You", followUp, DateTime.Now)
                };
                var contextualQuery = firstQuestion + " " + followUp;
                var evidence = await _searchService.SearchAsync(contextualQuery, "COMP212", 5);
                var answer = await _answerService.AnswerAsync(followUp, true, evidence, history);
                var followUpNeedsContext = !Regex.IsMatch(followUp, @"\b(linq|where|student|students)\b", RegexOptions.IgnoreCase);
                var containsWhereExample = Regex.IsMatch(answer.Answer, @"\.Where\s*\(", RegexOptions.IgnoreCase) &&
                                           answer.Answer.Contains("student", StringComparison.OrdinalIgnoreCase);
                var citationsMatch = answer.Citations.Count > 0 && answer.Citations.All(citation =>
                    evidence.Any(item => item.RecordId.Equals(citation.RecordId, StringComparison.OrdinalIgnoreCase)));
                var valid = evidence.Count > 0 && followUpNeedsContext && answer.HasSufficientEvidence &&
                            containsWhereExample && citationsMatch;
                return (valid, $"Follow-up requires prior context: {followUpNeedsContext}; returned a student .Where(...) example: {containsWhereExample}; citations resolve to this turn's evidence: {citationsMatch}.");
            });

            timer.Stop();
            EvaluationDuration = $"Completed in {timer.Elapsed.TotalSeconds:F2}s";
            HasEvaluationRun = true;
            EvaluationSummary = $"{EvaluationPassedCount} passed · {EvaluationFailedCount} failed · {EvaluationChecks.Count} total";
            Status = IsProductionMode
                ? $"Live evaluation finished: {EvaluationPassedCount}/{EvaluationChecks.Count} checks passed against configured SQL/AI providers. Review each diagnostic before treating it as a benchmark."
                : $"Evaluation finished: {EvaluationPassedCount}/{EvaluationChecks.Count} checks passed. Local demo adapters only; live SQL/LLM integration is not included.";
        }
        catch (Exception exception)
        {
            timer.Stop();
            EvaluationDuration = $"Stopped after {timer.Elapsed.TotalSeconds:F2}s";
            EvaluationSummary = $"Evaluation could not complete: {exception.Message}";
            Status = EvaluationSummary;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SearchAsync()
    {
        var query = Query.Trim();
        var courseCode = CourseCode.Trim();
        if (query.Length == 0)
        {
            Interlocked.Increment(ref _searchRequestVersion);
            _activeSearchCancellation?.Cancel();
            _activeSearchCancellation?.Dispose();
            _activeSearchCancellation = null;
            Results.Clear();
            SelectedResult = null;
            IsSourceDetailsOpen = false;
            OnChanged(nameof(ResultsCountLabel));
            Status = "Enter a search question. Previous results were cleared.";
            IsBusy = false;
            return;
        }

        var selectedTopK = SelectedTopK;
        var requestVersion = Interlocked.Increment(ref _searchRequestVersion);
        _activeSearchCancellation?.Cancel();
        _activeSearchCancellation?.Dispose();
        _activeSearchCancellation = new CancellationTokenSource();
        var cancellationToken = _activeSearchCancellation.Token;

        try
        {
            IsBusy = true;
            Results.Clear();
            SelectedResult = null;
            IsSourceDetailsOpen = false;
            OnChanged(nameof(ResultsCountLabel));
            Status = IsProductionMode ? "Generating query embedding and searching SQL Server 2025…" : "Searching the local demo course index…";

            var items = await _searchService.SearchAsync(query, courseCode, selectedTopK, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (requestVersion != Interlocked.Read(ref _searchRequestVersion)) return;
            if (!query.Equals(Query.Trim(), StringComparison.Ordinal) ||
                !courseCode.Equals(CourseCode.Trim(), StringComparison.OrdinalIgnoreCase) ||
                selectedTopK != SelectedTopK)
            {
                Results.Clear();
                SelectedResult = null;
                IsSourceDetailsOpen = false;
                OnChanged(nameof(ResultsCountLabel));
                Status = "Search inputs changed while the request was running. Run Search again.";
                return;
            }

            foreach (var item in items)
                Results.Add(item);
            OnChanged(nameof(ResultsCountLabel));

            Status = items.Count == 0
                ? $"No records met the relevance threshold for ‘{query}’. No unrelated source was returned."
                : IsProductionMode
                    ? $"{items.Count} SQL Server vector result(s) returned · normalized cosine relevance."
                    : $"{items.Count} relevant sample record(s) returned. Demo relevance values are not vector similarity.";
        }
        catch (OperationCanceledException)
        {
            if (requestVersion == Interlocked.Read(ref _searchRequestVersion))
                Status = "Search was cancelled.";
        }
        catch (Exception exception)
        {
            if (requestVersion == Interlocked.Read(ref _searchRequestVersion))
            {
                Results.Clear();
                OnChanged(nameof(ResultsCountLabel));
                Status = $"Search couldn't be completed: {exception.Message}";
            }
        }
        finally
        {
            if (requestVersion == Interlocked.Read(ref _searchRequestVersion))
            {
                _activeSearchCancellation?.Dispose();
                _activeSearchCancellation = null;
                IsBusy = false;
            }
        }
    }

    private async Task CompareAsync()
    {
        var question = Query.Trim();
        if (question.Length == 0)
        {
            ClearComparisonResults("Enter a question before comparing answers.");
            return;
        }

        var courseCode = CourseCode.Trim();
        var selectedTopK = SelectedTopK;

        try
        {
            IsBusy = true;
            RagAnswer = "Retrieving course evidence…";
            NonRagAnswer = "Preparing the answer without course retrieval…";
            ComparisonEvidence = "No source citation available yet.";
            ComparisonRagStatus = "Retrieval in progress…";
            Results.Clear();
            SelectedResult = null;
            IsSourceDetailsOpen = false;
            OnChanged(nameof(ResultsCountLabel));
            Status = "Preparing the two answer paths…";

            var evidence = await _searchService.SearchAsync(question, courseCode, selectedTopK);
            if (!question.Equals(Query.Trim(), StringComparison.Ordinal) ||
                !courseCode.Equals(CourseCode.Trim(), StringComparison.OrdinalIgnoreCase) ||
                selectedTopK != SelectedTopK)
            {
                ClearComparisonResults("Comparison inputs changed while the request was running. Run Compare again.");
                return;
            }

            foreach (var item in evidence) Results.Add(item);
            OnChanged(nameof(ResultsCountLabel));

            var rag = await _answerService.AnswerAsync(question, true, evidence);
            // Pass no evidence to the non-RAG provider: isolation is enforced at the call boundary.
            var plain = await _answerService.AnswerAsync(question, false, Array.Empty<CourseChunk>());
            if (!question.Equals(Query.Trim(), StringComparison.Ordinal) ||
                !courseCode.Equals(CourseCode.Trim(), StringComparison.OrdinalIgnoreCase) ||
                selectedTopK != SelectedTopK)
            {
                ClearComparisonResults("Comparison inputs changed while the request was running. Run Compare again.");
                return;
            }

            RagAnswer = rag.Answer;
            NonRagAnswer = plain.Answer;
            ComparisonEvidence = rag.Citations.Count == 0
                ? "No source citation available — the RAG path abstained."
                : string.Join("  ·  ", rag.Citations.Select(citation => citation.DisplayText));
            ComparisonRagStatus = rag.HasSufficientEvidence
                ? (IsProductionMode ? "Evidence retrieved from SQL Server" : "Evidence found in local sample records")
                : "No sufficient course evidence";
            Status = IsProductionMode
                ? "Comparison complete · configured live chat provider."
                : "Comparison complete · local demo response service, not a live LLM.";
        }
        catch (Exception exception)
        {
            ClearComparisonResults($"Comparison couldn't be completed: {exception.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearComparisonResults(string status)
    {
        RagAnswer = "No comparison result available.";
        NonRagAnswer = "No comparison result available.";
        ComparisonEvidence = "No source citation available.";
        ComparisonRagStatus = "Comparison unavailable";
        Results.Clear();
        SelectedResult = null;
        IsSourceDetailsOpen = false;
        OnChanged(nameof(ResultsCountLabel));
        Status = status;
    }

    private async Task SendChatAsync()
    {
        var prompt = ChatInput.Trim();
        if (prompt.Length == 0) return;

        ChatInput = string.Empty;
        Messages.Add(new ChatMessage("You", prompt, DateTime.Now));
        var conversationHistory = Messages.ToArray();
        var useRag = RagEnabled;
        var courseCode = CourseCode.Trim();
        var selectedTopK = SelectedTopK;

        try
        {
            IsBusy = true;
            IReadOnlyList<CourseChunk> evidence = Array.Empty<CourseChunk>();
            if (useRag)
            {
                var searchQuery = BuildContextualSearchQuery(prompt, conversationHistory);
                evidence = await _searchService.SearchAsync(searchQuery, courseCode, selectedTopK);
            }

            var answer = await _answerService.AnswerAsync(prompt, useRag, evidence, conversationHistory);
            var body = answer.Answer;
            if (answer.Citations.Count > 0)
                body += Environment.NewLine + Environment.NewLine + "Sources: " +
                        string.Join("; ", answer.Citations.Select(citation => citation.DisplayText));
            Messages.Add(new ChatMessage("Assistant", body, DateTime.Now, useRag && answer.HasSufficientEvidence));
            Status = useRag
                ? answer.HasSufficientEvidence
                    ? (IsProductionMode ? "Live model response grounded in retrieved SQL Server course records." : "Local demo response grounded in sample course records; not a live LLM.")
                    : "No sufficient course evidence. The assistant abstained."
                : (IsProductionMode ? "Live general-knowledge response · no course retrieval used." : "Local general-knowledge demo response · no course retrieval used · not a live LLM.");
        }
        catch (Exception exception)
        {
            Messages.Add(new ChatMessage("Assistant", $"The request couldn't be completed: {exception.Message}", DateTime.Now));
            Status = "Chat request failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string BuildContextualSearchQuery(string prompt, IReadOnlyList<ChatMessage> history)
    {
        var trimmed = prompt.Trim();
        var normalized = trimmed.ToLowerInvariant().Replace('-', ' ');
        var hasLinqContext = normalized.Contains("linq", StringComparison.Ordinal) ||
                             normalized.Contains("orderby", StringComparison.Ordinal) ||
                             normalized.Contains("order by", StringComparison.Ordinal) ||
                             (Regex.IsMatch(normalized, @"\bwhere\b") &&
                              Regex.IsMatch(normalized, @"\b(filter|filtering|student|students|method|operator|sequence|syntax)\b")) ||
                             (Regex.IsMatch(normalized, @"\bselect\b") &&
                              Regex.IsMatch(normalized, @"\b(projection|method|sequence|query)\b"));
        var hasExplicitTopic = hasLinqContext ||
                               Regex.IsMatch(normalized, @"\b(array|arrays|list|lists|oop|api|rest|postman|photosynthesis|calvin)\b") ||
                               normalized.Contains("object oriented", StringComparison.Ordinal);
        if (hasExplicitTopic) return trimmed;

        var needsContext = Regex.IsMatch(trimmed, @"\b(example|another|that|those|them|this|it)\b", RegexOptions.IgnoreCase) ||
                           trimmed.Contains("show me", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.Contains("explain more", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.Contains("tell me more", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.Contains("continue", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.Contains("expand on", StringComparison.OrdinalIgnoreCase) ||
                           trimmed.Contains("what about", StringComparison.OrdinalIgnoreCase);
        if (!needsContext) return trimmed;

        var previousQuestions = history
            .Where(message => message.IsUser && !message.Content.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
            .TakeLast(1)
            .Select(message => message.Content)
            .ToArray();
        return previousQuestions.Length == 0
            ? trimmed
            : string.Join(" ", previousQuestions) + " " + trimmed;
    }

    private void CalculateGrade()
    {
        try
        {
            var completed = new[]
            {
                new AssessmentItem
                {
                    Name = "Midterm",
                    Score = ParsePercentage(Midterm, "Midterm score"),
                    Weight = ParsePercentage(MidtermWeight, "Midterm weight")
                },
                new AssessmentItem
                {
                    Name = "Assignments",
                    Score = ParsePercentage(Assignment, "Assignment score"),
                    Weight = ParsePercentage(AssignmentWeight, "Assignment weight")
                }
            };

            var result = _gradeCalculator.CalculateGrade(
                completed,
                ParsePercentage(RemainingWeight, "Remaining weight"),
                ParsePercentage(TargetGrade, "Target grade"));

            RequiredScoreDisplay = result.RequiredRemainingScore.HasValue
                ? result.RequiredRemainingScore.Value.ToString("F2", CultureInfo.InvariantCulture) + "%"
                : "N/A";
            GradeScoreCaption = result.RequiredRemainingScore is null
                ? "No remaining coursework"
                : "Required average on remaining coursework";
            GradeResultState = result.RequiredRemainingScore is null
                ? result.IsTargetAchievable
                    ? "Target achieved · no remaining coursework"
                    : "Target cannot be reached · final grade fixed"
                : result.IsTargetAchievable
                    ? "Target is mathematically achievable"
                    : "Target is above the remaining maximum";
            GradeExplanation = result.Explanation + Environment.NewLine +
                               $"Current average on completed work: {result.CurrentWeightedAverage:F2}% · " +
                               $"Course contribution so far: {result.CurrentCourseContribution:F2}%";
            Status = "Grade calculation completed locally.";
        }
        catch (Exception exception)
        {
            RequiredScoreDisplay = "Check inputs";
            GradeScoreCaption = "Required average on remaining coursework";
            GradeResultState = "Calculation needs attention";
            GradeExplanation = exception.Message;
            Status = "Please review the grade calculator inputs.";
        }
    }

    private static double ParsePercentage(string value, string label)
    {
        if (!double.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            throw new ArgumentException($"{label} must be a valid number.");
        return number;
    }
}
