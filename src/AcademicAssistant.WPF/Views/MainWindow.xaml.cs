using System.Windows;
using AcademicAssistant.WPF.ViewModels;

namespace AcademicAssistant.WPF.Views;

public partial class MainWindow : Window
{
    public MainWindow() : this(new MainViewModel())
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
