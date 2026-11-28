using Port.Bridge;

namespace Microsoft.Phone.Shell;

public enum StartupMode
{
    Launch,
    Activate
}

public sealed class LaunchingEventArgs : EventArgs;
public sealed class ActivatedEventArgs : EventArgs;
public sealed class DeactivatedEventArgs : EventArgs;
public sealed class ClosingEventArgs : EventArgs;

public sealed class PhoneApplicationService
{
    private LifecycleEvent? state;

    internal PhoneApplicationService(StartupMode startupMode) => StartupMode = startupMode;

    public static PhoneApplicationService Current => BridgeSession.Current.ApplicationService;
    public StartupMode StartupMode { get; }
    public IDictionary<string, object> State { get; } = new Dictionary<string, object>();
    public event EventHandler<LaunchingEventArgs>? Launching;
    public event EventHandler<ActivatedEventArgs>? Activated;
    public event EventHandler<DeactivatedEventArgs>? Deactivated;
    public event EventHandler<ClosingEventArgs>? Closing;

    internal bool IsActive => state is LifecycleEvent.Launch or LifecycleEvent.Activate;

    internal void Dispatch(LifecycleEvent change)
    {
        switch (change)
        {
            case LifecycleEvent.Launch when state is null && StartupMode == StartupMode.Launch:
                state = change;
                Launching?.Invoke(this, new LaunchingEventArgs());
                break;
            case LifecycleEvent.Activate when state is LifecycleEvent.Deactivate ||
                (state is null && StartupMode == StartupMode.Activate):
                state = change;
                Activated?.Invoke(this, new ActivatedEventArgs());
                break;
            case LifecycleEvent.Deactivate when IsActive:
                state = change;
                Deactivated?.Invoke(this, new DeactivatedEventArgs());
                break;
            case LifecycleEvent.Close when state is not (null or LifecycleEvent.Close):
                state = change;
                Closing?.Invoke(this, new ClosingEventArgs());
                break;
        }
    }
}
