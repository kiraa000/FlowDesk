using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.UI.Dispatching;
using FlowDesk.App.Services;
using FlowDesk.Core.Platform;
using System.Runtime.InteropServices;

namespace FlowDesk.App;
public partial class App : Application
{
    public static ViewModels.AppViewModels ViewModels { get; internal set; } = null!;
    private MainWindow? window;
    private AppInstance? instance;
    private ActivationRouter? activation;
    private SingleInstanceLock? sessionLock;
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
        try
        {
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            activation = new ActivationRouter(action => dispatcher.TryEnqueue(() => action()));
            instance = AppInstance.GetCurrent();
            // Subscribe before registering the key: another process can redirect immediately after
            // FindOrRegister returns, before our MainWindow exists. The router retains that request.
            instance.Activated += Instance_Activated;
            var owner = AppInstance.FindOrRegisterForKey("FlowDesk");
            if (!owner.IsCurrent)
            {
                instance.Activated -= Instance_Activated;
                activation.Dispose();
                try
                {
                    // The user-started secondary owns foreground permission; transfer it before
                    // the background primary reveals/restores its (possibly tray-hidden) window.
                    AllowSetForegroundWindow((uint)owner.ProcessId);
                    var activationArgs = instance.GetActivatedEventArgs()
                        ?? throw new InvalidOperationException("Unsupported activation kind");
                    await owner.RedirectActivationToAsync(activationArgs);
                }
                catch (Exception ex) { crashLog.TryWrite(CrashSource.Activation, ex); }
                finally { Exit(); }
                return; // never create a duplicate window or initialize app services in a secondary process
            }
            // The AppInstance key is per exe identity, so a copy started from another folder is its own primary.
            // One session lock across folders keeps those copies from writing the same data files.
            sessionLock = SingleInstanceGuard.TryEnter();
            if (SingleInstanceGuard.Decide(appInstancePrimary: true, folderLockHeld: sessionLock is not null) == LaunchDecision.Duplicate)
            {
                MessageBoxW(IntPtr.Zero, "FlowDesk is already running from another folder. Close it first.", "FlowDesk", 0x00000040);
                instance.Activated -= Instance_Activated;
                activation.Dispose();
                Exit();
                return;
            }
            window = new MainWindow();
            window.Closed += (_, _) =>
            {
                sessionLock?.Dispose();
                sessionLock = null;
                activation.Dispose();
                instance.Activated -= Instance_Activated;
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
        }
        catch (Exception ex)
        {
            crashLog.TryWrite(CrashSource.Launch, ex, terminating: true);
            sessionLock?.Dispose();
            sessionLock = null;
            activation?.Dispose();
            if (instance is not null) instance.Activated -= Instance_Activated;
            Exit();
        }
    }

    private void Instance_Activated(object? sender, AppActivationArguments args)
    {
        try { activation?.Request(); }
        catch (Exception ex) { crashLog.TryWrite(CrashSource.Activation, ex); }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);

    // MB_OK | MB_ICONINFORMATION: plain, single-line notice before the process exits.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
