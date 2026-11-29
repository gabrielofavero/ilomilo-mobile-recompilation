using Android.Hardware;

namespace Port.AndroidPlayer;

internal sealed class AndroidAccelerometer(SensorManager manager, Sensor sensor)
    : Java.Lang.Object, ISensorEventListener
{
    private bool active;
    private (double X, double Y, double Z)? reading;

    public void SetActive(bool enabled)
    {
        if (active == enabled)
            return;

        if (enabled)
            active = manager.RegisterListener(this, sensor, SensorDelay.Game);
        else
        {
            active = false;
            manager.UnregisterListener(this, sensor);
            reading = null;
        }
    }

    public void OnSensorChanged(SensorEvent? sensorEvent)
    {
        if (!active || sensorEvent?.Values is not { Count: >= 3 } values)
            return;

        // Android reports support acceleration in m/s². The phone game expects gravity in g.
        const double scale = -1.0 / SensorManager.GravityEarth;
        reading = (values[0] * scale, values[1] * scale, values[2] * scale);
    }

    public (double X, double Y, double Z)? Read()
    {
        var sample = reading;
        reading = null;
        return sample;
    }

    public void OnAccuracyChanged(Sensor? source, SensorStatus accuracy) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            SetActive(false);
        base.Dispose(disposing);
    }
}
