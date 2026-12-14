using Microsoft.UI.Xaml;
using FlowDesk.Core.Storage;
using Microsoft.UI.Dispatching;
using FlowDesk.App.Services;

namespace FlowDesk.App;
public partial class App : Application
{
    public static ViewModels.AppViewModels ViewModels { get; internal set; } = null!;
    private MainWindow? window;
    internal Window? MainWindowInstance => window;
    // Retain the lock until process exit, including while the window closes.
    private SingleInstance? instance;
    private ActivationRouter? activation;
    private readonly CrashLog crashLog = new();

    public App()
    {
        // Install before XAML initialization. Logging never marks an unhandled exception as handled
        // and never writes its Message/Data (which can name other apps, documents or credentials).
        UnhandledException += (_, e) => crashLog.TryWrite(CrashSource.UiThread, e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => crashLog.TryWrite(CrashSource.UnobservedTask, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            crashLog.TryWrite(CrashSource.AppDomain, e.ExceptionObject as Exception, e.IsTerminating);
        InitializeComponent();
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Opt-in self check before any window or single-instance work.
        if (FocusReadTest.TryRun(Environment.GetCommandLineArgs())) return;
        try
        {
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            activation = new ActivationRouter(action => dispatcher.TryEnqueue(() => action()));
            string folder = new JsonStore().Folder;
            instance = SingleInstance.TryOwn(folder, activation.Request);
            if (instance is null)
            {
                bool handedOver = true;
                try { handedOver = SingleInstance.ActivateOwner(folder); }
                catch (Exception ex) { crashLog.TryWrite(CrashSource.Activation, ex); }
                // The running copy is closing and ignored the request: wait for it to exit, then start normally.
                if (!handedOver) instance = SingleInstance.TryOwnAfterOwnerExits(folder, activation.Request, TimeSpan.FromSeconds(10));
                if (instance is null)
                {
                    Exit();
                    return;
                }
            }

            window = new MainWindow();
            window.Closed += (_, _) =>
            {
                // Keep the data-folder lock until exit, but let a new launch know this copy will not show again.
                instance?.StopAcceptingActivations();
                activation.Dispose();
                window = null;
            };
            activation.SetTarget(window.BringForward); // Show + Restore + Activate, including a tray-hidden window
            StartupRegistration.UpgradeLegacyCommand();
            bool hiddenStart = StartupRegistration.LaunchHidden(Environment.GetCommandLineArgs().Skip(1));
            if (!hiddenStart) window.Activate();
            await window.InitializeAsync();
            // InitializeAsync reports failures inline (including an unavailable tray). Never strand a
            // sign-in launch with no usable entry point; important startup warnings deserve visibility too.
            if (hiddenStart && ViewModels.StatusOpen && ViewModels.StatusKind is
                FlowDesk.App.ViewModels.StatusKind.Warning or FlowDesk.App.ViewModels.StatusKind.Error)
                window.BringForward();
            if (hiddenStart) _ = OpenDelayedStartupAppsAsync();
        }
        catch (Exception ex)
        {
            crashLog.TryWrite(CrashSource.Launch, ex, terminating: true);
            activation?.Dispose();
            instance?.Dispose();
            Exit();
        }
    }

    /// <summary>Sign-in launch only: open the startup apps set to "Start 1 minute later", then forget
    /// entries that were removed or turned back on in Windows. Continues on the UI thread.</summary>
    private static async Task OpenDelayedStartupAppsAsync()
    {
        try
        {
            var services = ViewModels.Services;
            var stale = await FlowDesk.App.Services.StartupDelayHost.RunAsync(services.Settings.DelayedStartup.ToArray(),
                message => System.Diagnostics.Debug.WriteLine(message));
            if (stale.Count == 0) return;
            services.Settings.DelayedStartup.RemoveAll(stale.Contains);
            services.Changed();
            ViewModels.Calm.RefreshDelayedStartup();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Delayed startup failed: " + ex.Message); }
    }
}
