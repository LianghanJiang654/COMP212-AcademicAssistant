using System.Windows;
using AcademicAssistant.Infrastructure;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.WPF.Services;
using AcademicAssistant.WPF.ViewModels;
using AcademicAssistant.WPF.Views;

namespace AcademicAssistant.WPF;

public partial class App : Application
{
    private AssistantServiceBundle? _productionServices;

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
                var status = $"Production mode configured · SQL Server 2025 VECTOR · {options.Embeddings.Provider} embeddings · {options.Chat.Provider} chat. First request will verify live connectivity.";
                viewModel = new MainViewModel(
                    _productionServices.SearchService,
                    _productionServices.AnswerService,
                    "Production",
                    status);
            }
            else
            {
                viewModel = new MainViewModel(
                    new DemoCourseSearchService(),
                    new DemoAnswerService(),
                    "Demo",
                    "Local demo workspace ready · sample course records only.");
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
        _productionServices?.Dispose();
        base.OnExit(e);
    }
}
