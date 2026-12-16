using System.IO;
using Microsoft.Extensions.Logging;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class App : Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(e.Args);
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        var root = Environment.GetEnvironmentVariable("LOCALAPPDATA")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var settings = new SettingsStore(Path.Combine(root, "MonsterCore", "settings.json"));
        settings.LoadWithMigration(Path.Combine(root, "ServerHost", "settings.json"));
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<DiagnosticLog>();
        builder.Services.AddSingleton<ILoggerProvider>(sp => sp.GetRequiredService<DiagnosticLog>());
        builder.Services.AddSingleton<ServiceManager>();
        builder.Services.AddSingleton(ServiceCatalog.Tcp);
        builder.Services.AddSingleton<ServiceCatalog>();
        builder.Services.AddSingleton(sp => new TcpProfiles(settings, sp.GetRequiredService<ServiceManager>(),
            sp.GetRequiredService<DiagnosticLog>().CreateServiceLogger, sp.GetRequiredService<ServiceCatalog>()));
        builder.Services.AddSingleton<MainWindow>();

        _host = builder.Build();
        await _host.StartAsync();

        MainWindow window = _host.Services.GetRequiredService<MainWindow>();
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // WPF cannot await OnExit. Finish host shutdown and flush the log
        // before the dispatcher exits, without requiring UI continuations.
        try
        {
            if (_host is { } host)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await host.Services.GetRequiredService<ServiceManager>().StopAllAsync();
                        await host.StopAsync();
                    }
                    finally { host.Dispose(); }
                }).GetAwaiter().GetResult();
            }
        }
        finally { base.OnExit(e); }
    }
}
