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
            var directory = desktop.Args is ["--data-directory", var isolated] ? Path.GetFullPath(isolated) :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChequeWorkbench");
            desktop.MainWindow = new WorkbenchWindow(directory);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
