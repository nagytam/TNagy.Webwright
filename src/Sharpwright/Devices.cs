namespace Sharpwright;

/// <summary>Generic Sensor API types that can be overridden with <see cref="DeviceEmulation.SetSensorReadingAsync"/>.</summary>
public enum SensorType
{
    AbsoluteOrientation,
    RelativeOrientation,
    Accelerometer,
    LinearAcceleration,
    Gyroscope,
    Magnetometer,
    AmbientLight,
    Proximity,
}

/// <summary>
/// Emulates device APIs for the page: geolocation, device orientation, Generic Sensor readings and the Bluetooth adapter.
/// Chrome's protocol has no domain for WebUSB or Web MIDI device emulation, so those are not covered here.
/// Geolocation and sensors also need the matching permission, granted with <see cref="BrowserContext.GrantPermissionsAsync"/>.
/// </summary>
public sealed class DeviceEmulation
{
    private readonly Page _page;

    internal DeviceEmulation(Page page)
    {
        _page = page;
    }

    /// <summary>Makes <c>navigator.geolocation</c> report this position.</summary>
    public Task SetGeolocationAsync(double latitude, double longitude, double accuracy = 1, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(latitude, -90);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(latitude, 90);
        ArgumentOutOfRangeException.ThrowIfLessThan(longitude, -180);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(longitude, 180);
        ArgumentOutOfRangeException.ThrowIfNegative(accuracy);

        return _page.Session.SendAsync(
            "Emulation.setGeolocationOverride",
            new { latitude, longitude, accuracy },
            cancellationToken);
    }

    /// <summary>Stops the geolocation override.</summary>
    public Task ClearGeolocationAsync(CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("Emulation.clearGeolocationOverride", null, cancellationToken);

    /// <summary>Fires <c>deviceorientation</c> events with these Euler angles, in degrees.</summary>
    public Task SetDeviceOrientationAsync(double alpha, double beta, double gamma, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync(
            "DeviceOrientation.setDeviceOrientationOverride",
            new { alpha, beta, gamma },
            cancellationToken);

    /// <summary>Stops the device orientation override.</summary>
    public Task ClearDeviceOrientationAsync(CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("DeviceOrientation.clearDeviceOrientationOverride", null, cancellationToken);

    /// <summary>
    /// Makes a sensor available to the page and sets its readings. Chrome then delivers
    /// these values through the Generic Sensor API (for example <c>new Accelerometer()</c>).
    /// Call <see cref="SetSensorReadingAsync"/> after this to publish values.
    /// </summary>
    public async Task EnableSensorAsync(SensorType type, double minimumFrequency = 1, double maximumFrequency = 60, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumFrequency, 0.1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumFrequency, minimumFrequency);

        await _page.Session.SendAsync(
            "Emulation.setSensorOverrideEnabled",
            new
            {
                enabled = true,
                type = SensorName(type),
                metadata = new { available = true, minimumFrequency, maximumFrequency },
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops overriding a sensor; the page sees it as unavailable again.</summary>
    public Task DisableSensorAsync(SensorType type, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync(
            "Emulation.setSensorOverrideEnabled",
            new { enabled = false, type = SensorName(type) },
            cancellationToken);

    /// <summary>
    /// Publishes one reading. Each sensor takes a different shape: orientation sensors take a quaternion
    /// (x, y, z, w), ambient light and proximity take one value, and the others take three values (x, y, z).
    /// Pass the components in that order.
    /// </summary>
    public Task SetSensorReadingAsync(SensorType type, params double[] values) =>
        SetSensorReadingAsync(type, values, CancellationToken.None);

    /// <summary>See <see cref="SetSensorReadingAsync(SensorType, double[])"/>.</summary>
    public Task SetSensorReadingAsync(SensorType type, double[] values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        var expected = ComponentCount(type);
        if (values.Length != expected)
        {
            throw new ArgumentException($"{type} takes {expected} value(s), got {values.Length}.", nameof(values));
        }

        object reading = type switch
        {
            SensorType.AbsoluteOrientation or SensorType.RelativeOrientation =>
                new { quaternion = new { x = values[0], y = values[1], z = values[2], w = values[3] } },
            SensorType.AmbientLight or SensorType.Proximity =>
                new { single = new { value = values[0] } },
            _ => new { xyz = new { x = values[0], y = values[1], z = values[2] } },
        };

        return _page.Session.SendAsync(
            "Emulation.setSensorOverrideReadings",
            new { type = SensorName(type), reading },
            cancellationToken);
    }

    /// <summary>Turns the Bluetooth adapter on or off for the page. A powered-on adapter reports itself as available to <c>navigator.bluetooth</c>.</summary>
    public async Task SetBluetoothAdapterAsync(bool powered, bool lowEnergy = true, CancellationToken cancellationToken = default)
    {
        await _page.Session.SendAsync(
            "BluetoothEmulation.enable",
            new { state = powered ? "powered-on" : "powered-off", leSupported = lowEnergy },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes the Bluetooth emulation.</summary>
    public Task DisableBluetoothAsync(CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("BluetoothEmulation.disable", null, cancellationToken);

    private static int ComponentCount(SensorType type) => type switch
    {
        SensorType.AbsoluteOrientation or SensorType.RelativeOrientation => 4,
        SensorType.AmbientLight or SensorType.Proximity => 1,
        _ => 3,
    };

    private static string SensorName(SensorType type) => type switch
    {
        SensorType.AbsoluteOrientation => "absolute-orientation",
        SensorType.RelativeOrientation => "relative-orientation",
        SensorType.Accelerometer => "accelerometer",
        SensorType.LinearAcceleration => "linear-acceleration",
        SensorType.Gyroscope => "gyroscope",
        SensorType.Magnetometer => "magnetometer",
        SensorType.AmbientLight => "ambient-light",
        SensorType.Proximity => "proximity",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}
