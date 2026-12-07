using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using System;
using System.IO;

namespace ChequeWorkbench.Avalonia;

public partial class App : Application
{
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
