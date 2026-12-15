using System.IO;
using Microsoft.Extensions.Logging;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MonsterCore.Core.Hosting;
using MonsterCore.Networking.Tcp;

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
        builder.Services.AddSingleton<TcpServer>();
        builder.Services.AddSingleton<ServerManager>();
        builder.Services.AddSingleton<MainWindow>();

        _host = builder.Build();
        await _host.StartAsync();

        MainWindow window = _host.Services.GetRequiredService<MainWindow>();
        window.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            ServerManager? serverManager = _host.Services.GetService<ServerManager>();
            if (serverManager is not null)
                await serverManager.StopAsync();

            await _host.StopAsync();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
