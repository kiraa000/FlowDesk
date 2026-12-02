using System.Security;
using FlowDesk.Core.Focus;
using FlowDesk.Core.Windows;
using Microsoft.Windows.AppNotifications;

namespace FlowDesk.App.Services;

// Random one-session tokens, never executable paths or window handles in activation arguments.
public sealed class FocusNotifications : IDisposable
{
    private readonly AppNotificationManager manager = AppNotificationManager.Default;
    private readonly Action<Action> enqueue;
    private readonly Action<string> error;
    private readonly Func<WindowInfo, Task> allow;
    private readonly Action activate;
    private readonly Func<string, Task>? allowSite;
    private readonly Dictionary<string, WindowInfo> allowances = [];
    private readonly Dictionary<string, string> siteAllowances = [];
    private readonly Dictionary<string, NotificationPrompt> prompts = [];
    private readonly Dictionary<string, Action> snoozes = [];
    private bool registered;
    private bool subscribed;
    internal const string TrayNotice = "FlowDesk is still running in the tray. Use Exit in the tray menu to close it.";
    internal bool Supported { get; private set; }
    internal bool Registered => registered;
    internal string? RegistrationFailure { get; private set; }
    internal string? LastFailure { get; private set; }
    internal uint LastNotificationId { get; private set; }
    internal string? LastSetting { get; private set; }
#if DEBUG
    internal Action<string, uint>? DiagnosticNotification { get; set; }
#endif
    public FocusNotifications(Action<Action> enqueue, Action<string> error, Func<WindowInfo, Task> allow, Action activate,
        Func<string, Task>? allowSite = null)
    { this.enqueue = enqueue; this.error = error; this.allow = allow; this.activate = activate; this.allowSite = allowSite; }
    public void Initialize()
    {
        if (registered) return;
        try
        {
            Supported = AppNotificationManager.IsSupported();
            if (!Supported) { RegistrationFailure = "Unsupported"; error("Windows notifications are unavailable. Focus reminders still appear in FlowDesk."); return; }
            if (!subscribed) { manager.NotificationInvoked += Invoked; subscribed = true; }
            manager.Register(); registered = true; RegistrationFailure = null;
        }
        catch (Exception ex)
        {
            // Keep only type/HRESULT, never machine paths or exception messages in diagnostic evidence.
            RegistrationFailure = Failure(ex);
            error("Windows notifications are unavailable. Focus reminders still appear in FlowDesk.");
        }
    }
    public void ClearSession() { allowances.Clear(); siteAllowances.Clear(); }
    public void Blocked(AppBlockedEvent e)
    {
        string message = $"{e.AppName} was closed for this focus session";
        string actions = "";
        if (e.CanAllowTemporarily)
        {
            // Bound storage for repeated launches during a long session.
            if (allowances.Count >= 128) allowances.Remove(allowances.Keys.First());
            var token = Guid.NewGuid().ToString("N"); allowances[token] = e.Window;
            actions = $"<actions><action content=\"Allow 5 minutes\" arguments=\"allow={token}\" activationType=\"foreground\"/></actions>";
        }
        if (!Show(message, actions)) error(message); // Keep the actual block reason, not only a platform failure.
    }
    public void BlockedSite(SiteBlockedEvent e)
    {
        string message = $"{e.Domain} is blocked during Focus";
        string actions = "";
        if (e.CanAllowTemporarily)
        {
            if (siteAllowances.Count >= 128) siteAllowances.Remove(siteAllowances.Keys.First());
            var token = Guid.NewGuid().ToString("N"); siteAllowances[token] = e.Domain;
            actions = $"<actions><action content=\"Allow 5 minutes\" arguments=\"site={token}\" activationType=\"foreground\"/></actions>";
        }
        if (!Show(message, actions)) error(message);
    }
    public void Complete(bool takeBreak = false) { ClearSession(); Show(takeBreak ? "Focus session complete. Take a 5-minute break." : "Focus session complete"); }

    /// <summary>Short app notification for non-focus state changes (window shortcuts pause toggle).</summary>
    public bool ShowMessage(string message) => Show(message);

    /// <summary>Timer or reminder toast with a Snooze action. The callback runs on the activation queue.</summary>
    public bool ShowTimer(string title, string message, Action? snooze = null)
    {
        string token = "";
        string actions = "";
        if (snooze is not null)
        {
            if (snoozes.Count >= 128) snoozes.Remove(snoozes.Keys.First());
            token = Guid.NewGuid().ToString("N");
            snoozes[token] = snooze;
            actions = $"<actions><action content=\"Snooze 5 min\" arguments=\"snooze={token}\" activationType=\"foreground\"/></actions>";
        }
        if (Show(title, message, actions)) return true;
        if (token.Length > 0) snoozes.Remove(token);
        return false;
    }

    /// <summary>
    /// Toast with one Cancel action. The returned handle is disposed when the caller's opportunity ends; a
    /// click after that does nothing. The cancel callback may run on the notification activation thread.
    /// </summary>
    public NotificationPrompt? ShowPrompt(string message, Action cancelled)
    {
        if (prompts.Count >= 128) prompts.Remove(prompts.Keys.First());
        var token = Guid.NewGuid().ToString("N");
        var prompt = new NotificationPrompt(this, token, cancelled);
        prompts[token] = prompt;
        string actions = $"<actions><action content=\"Cancel\" arguments=\"cancel={token}\" activationType=\"foreground\"/></actions>";
        if (Show(message, actions)) return prompt;
        prompts.Remove(token);
        return null;
    }
    internal void WithdrawPrompt(string token) => prompts.Remove(token);
    private bool TryCancelPrompt(string token)
    {
        if (!prompts.Remove(token, out var prompt)) return false;
        prompt.InvokeCancel();
        return true;
    }
    private bool Show(string message, string actions = "") => Show("FlowDesk", message, actions);
    private bool Show(string title, string message, string actions)
    {
        LastNotificationId = 0; LastFailure = null; LastSetting = null;
        if (!registered) { LastFailure = RegistrationFailure ?? "NotRegistered"; return false; }
        try
        {
            var setting = manager.Setting;
            LastSetting = setting.ToString();
            if (setting != AppNotificationSetting.Enabled) { LastFailure = "NotificationsNotEnabled"; return false; }
            title = new string(title.Where(c => !char.IsControl(c)).ToArray());
            message = new string(message.Where(c => !char.IsControl(c)).ToArray());
            var xml = $"<toast duration=\"long\"><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(title)}</text><text>{SecurityElement.Escape(message)}</text></binding></visual>{actions}</toast>";
            var notification = new AppNotification(xml);
            manager.Show(notification);
            LastNotificationId = notification.Id;
#if DEBUG
            DiagnosticNotification?.Invoke(xml, notification.Id);
#endif
            // Register/Show can silently no-op in unsupported contexts (notably elevation).
            if (notification.Id == 0) { LastFailure = "NoPlatformId"; return false; }
            return true;
        }
        catch (Exception ex)
        {
            LastFailure = Failure(ex);
            error("Windows could not show the notification. Open FlowDesk for focus status.");
            return false;
        }
    }
    private static string Failure(Exception ex) => $"{ex.GetType().Name} (0x{ex.HResult:X8})";
    private void Invoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        var argument = args.Argument;
        enqueue(async () => await HandleActivationAsync(argument));
    }
    // Shared by real Windows activation and the opt-in Debug verification harness.
    internal async Task HandleActivationAsync(string argument)
    {
        if (argument.StartsWith("cancel=", StringComparison.Ordinal))
        {
            TryCancelPrompt(argument[7..]); // an old toast after the opportunity ended changes nothing
            return;
        }
        if (argument.StartsWith("snooze=", StringComparison.Ordinal))
        {
            if (snoozes.Remove(argument[7..], out var snooze)) snooze();
            else error("That timer is no longer available.");
            return;
        }
        activate();
        if (argument.StartsWith("allow=", StringComparison.Ordinal))
        {
            if (allowances.Remove(argument[6..], out var window)) await allow(window);
            else error("That allowance is no longer available.");
        }
        else if (argument.StartsWith("site=", StringComparison.Ordinal))
        {
            if (siteAllowances.Remove(argument[5..], out var domain) && allowSite is not null) await allowSite(domain);
            else error("That allowance is no longer available.");
        }
    }
    public void Dispose()
    {
        if (subscribed) manager.NotificationInvoked -= Invoked;
        subscribed = false;
        try { if (registered) manager.Unregister(); }
        catch (Exception) { /* Notification cleanup must not prevent the rest of application teardown. */ }
        registered = false;
        allowances.Clear();
        siteAllowances.Clear();
        prompts.Clear();
        snoozes.Clear();
    }

    public sealed class NotificationPrompt(FocusNotifications owner, string token, Action cancelled) : IDisposable
    {
        private int finished;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            owner.WithdrawPrompt(token);
        }
        internal void InvokeCancel()
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            cancelled();
        }
    }
}
