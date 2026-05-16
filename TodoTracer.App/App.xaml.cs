using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using TodoTracer.App.Hosting;
using TodoTracer.App.Services;

namespace TodoTracer.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private AppHost? _host;
    private MainWindow? _mainWindow;

    public App()
    {
        InitializeComponent();
    }

    public static AppHost CurrentHost => ((App)Current)._host ?? throw new InvalidOperationException("Host not initialized.");

    public static MainWindow? MainWindowInstance => ((App)Current)._mainWindow;

    protected override async void OnLaunched(LaunchActivatedEventArgs e)
    {
        _mutex = new Mutex(true, "TodoTracer_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            Current.Exit();
            return;
        }

        _host = AppHost.Build();
        await _host.InitializeAsync();

        AppNotificationToast.TryEnsureRegistered();

        _mainWindow = new MainWindow(_host);
        _mainWindow.Activate();

        await OpenTimerRecovery.TryShowAsync(_mainWindow);
    }
}
