using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using System;
using System.IO;

namespace ChequeWorkbench.Avalonia;

public partial class App : Application
{
    internal const string DisplayName = "印支票";
    internal const string EnglishName = "Checkbook";
    internal const string Repository = "eric2100/checkbook";
    internal const string RepositoryUrl = "https://github.com/" + Repository;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var directory = desktop.Args is ["--data-directory", var supplied]
                ? supplied : Environment.GetEnvironmentVariable("CHEQUEWORKBENCH_DATA_DIRECTORY");
            desktop.MainWindow = string.IsNullOrWhiteSpace(directory)
                ? new WorkbenchWindow(Path.Combine(AppContext.BaseDirectory, "data"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChequeWorkbench"))
                : new WorkbenchWindow(Path.GetFullPath(directory));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
