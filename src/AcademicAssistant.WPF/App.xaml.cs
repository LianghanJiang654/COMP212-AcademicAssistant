using System;
using System.Net.Http;
using System.Windows;
using AcademicAssistant.Agent;
using AcademicAssistant.Core.Services;
using AcademicAssistant.Infrastructure;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.WPF.Services;
using AcademicAssistant.WPF.ViewModels;
using AcademicAssistant.WPF.Views;

namespace AcademicAssistant.WPF;

public partial class App : Application
{
    private AssistantServiceBundle? _productionServices;
    private OllamaChatClient? _agentChatClient;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var options = AssistantIntegrationOptions.Load();
            MainViewModel viewModel;

            if (options.IsProduction)
            {
                _productionServices = AssistantServiceFactory.CreateProduction(options);

                IAnswerService answerService = _productionServices.AnswerService;

                if (options.Chat.Provider.Equals(
                    "Ollama",
                    StringComparison.OrdinalIgnoreCase))
                {
                    _agentChatClient = new OllamaChatClient(
                        new OllamaOptions
                        {
                            BaseUrl = options.Chat.BaseUrl,
                            ChatModel = options.Chat.Model
                        },
                        new HttpClient
                        {
                            Timeout = TimeSpan.FromSeconds(
                                options.Chat.TimeoutSeconds)
                        });

                    var trace = new ToolTrace();

                    var tools = new AcademicAgentTools(
                        _productionServices.SearchService,
                        new GradeCalculator(),
                        new LearningResourceService(
                            new InMemoryLearningResourceRepository()),
                        trace);

                    var agent = AcademicAgentFactory.Create(
                        _agentChatClient,
                        tools);

                    answerService = new AgentAnswerService(
                        _productionServices.AnswerService,
                        (prompt, cancellationToken) =>
                            AcademicAgentFactory.RunAsync(
                                agent,
                                prompt,
                                cancellationToken),
                        trace);
                }

                var status =
                    $"Production mode configured | SQL Server 2025 VECTOR | " +
                    $"{options.Embeddings.Provider} embeddings | " +
                    $"{options.Chat.Provider} chat. " +
                    (options.Chat.Provider.Equals(
                        "Ollama",
                        StringComparison.OrdinalIgnoreCase)
                        ? "Agent Framework enabled."
                        : "Using standard production answer service.");

                viewModel = new MainViewModel(
                    _productionServices.SearchService,
                    answerService,
                    "Production",
                    status);
            }
            else
            {
                viewModel = new MainViewModel(
                    new DemoCourseSearchService(),
                    new DemoAnswerService(),
                    "Demo",
                    "Local demo workspace ready | sample course records only.");
            }

            var window = new MainWindow(viewModel);
            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                exception.Message,
                "Academic Assistant configuration error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _agentChatClient?.Dispose();
        _productionServices?.Dispose();

        base.OnExit(e);
    }
}
