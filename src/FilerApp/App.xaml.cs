using Microsoft.UI.Xaml;
namespace FilerApp;
public partial class App : Application
{
    private Window? window;
    private Services.SingleInstance? instance;
    public App() { Services.StartupTrace.Mark("Application constructor begin"); InitializeComponent(); Services.StartupTrace.Mark("Application resources loaded"); UnhandledException += (_, e) => Services.AppLog.Error(e.Message + " | " + e.Exception.ToString()); AppDomain.CurrentDomain.UnhandledException += (_, e) => Services.AppLog.Error(e.ExceptionObject.ToString() ?? "Fatal error"); }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services.StartupTrace.Mark("OnLaunched begin");
        instance = new(Services.AppLog.DataDirectory);
        Services.StartupTrace.Mark("Single instance checked");
        if (!instance.IsPrimary) { instance.Dispose(); instance = null; Exit(); return; }
        window = new MainWindow();
        Services.StartupTrace.Mark("Window constructor returned");
        instance.Listen(() => window.DispatcherQueue.TryEnqueue(() => Services.SingleInstance.Activate(window)));
        window.Closed += (_, _) => { instance?.Dispose(); instance = null; };
        window.Activate();
        Services.StartupTrace.Mark("Window Activate returned");
    }
}


