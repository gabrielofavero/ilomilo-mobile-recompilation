using Port.Bridge;

namespace Microsoft.Devices.Sensors;

// The original caller uses the Windows Phone Ready value as an IL constant.
public enum SensorState
{
    NotSupported = 0,
    Ready = 1
}

public sealed class AccelerometerReadingEventArgs : EventArgs
{
    internal AccelerometerReadingEventArgs(double x, double y, double z) => (X, Y, Z) = (x, y, z);

    public double X { get; }
    public double Y { get; }
    public double Z { get; }
}

public sealed class Accelerometer : IDisposable
{
    private readonly BridgeSession session = BridgeSession.Current;
    private bool started;
    private bool disposed;

    public SensorState State => session.HasAccelerometer ? SensorState.Ready : SensorState.NotSupported;
    public event EventHandler<AccelerometerReadingEventArgs>? ReadingChanged;

    public void Start()
    {
        session.CheckGameThread();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (State != SensorState.Ready)
            throw Unavailable.Service("Accelerometer.Start", "The host has no motion source.");
        if (started)
            return;
        started = true;
        session.Motion += Publish;
    }

    private void Publish(object? sender, AccelerometerReadingEventArgs reading) =>
        ReadingChanged?.Invoke(this, reading);

    public void Dispose()
    {
        if (disposed)
            return;
        session.CheckGameThread();
        session.Motion -= Publish;
        disposed = true;
    }
}
