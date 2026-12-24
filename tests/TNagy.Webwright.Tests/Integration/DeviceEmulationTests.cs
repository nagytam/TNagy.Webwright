using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class GeolocationEmulationTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/geo", "<!doctype html><title>geo</title>");
        await Page.GotoAsync(Server.Url("/geo"));
        await Context.GrantPermissionsAsync(new[] { "geolocation" }, Server.Url("/").TrimEnd('/'));
    }

    [TestMethod]
    public async Task Position_ReportsTheEmulatedCoordinates()
    {
        await Page.Devices.SetGeolocationAsync(48.8566, 2.3522, accuracy: 5);
        var position = await Page.EvaluateAsync<Dictionary<string, double>>(
            """
            new Promise((resolve, reject) => navigator.geolocation.getCurrentPosition(
              p => resolve({ lat: p.coords.latitude, lon: p.coords.longitude, acc: p.coords.accuracy }),
              e => reject(new Error(e.message)), { timeout: 5000 }))
            """);

        Assert.AreEqual(48.8566, position!["lat"], 0.0001);
        Assert.AreEqual(2.3522, position["lon"], 0.0001);
        Assert.AreEqual(5, position["acc"], 0.0001);
    }

    [TestMethod]
    public async Task OutOfRangeCoordinates_AreRejectedBeforeSending()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Page.Devices.SetGeolocationAsync(91, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Page.Devices.SetGeolocationAsync(0, 181));
    }

    [TestMethod]
    public async Task Clear_StopsTheOverride()
    {
        await Page.Devices.SetGeolocationAsync(10, 20);
        await Page.Devices.ClearGeolocationAsync();
        // Clearing is accepted; the page then falls back to the real (here unavailable) location.
    }
}

[TestClass]
public class DeviceOrientationEmulationTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/orientation", "<!doctype html><title>orientation</title>");
        await Page.GotoAsync(Server.Url("/orientation"));
        await Page.EvaluateAsync<bool>(
            "window.seen = null; window.addEventListener('deviceorientation', e => window.seen = { a: e.alpha, b: e.beta, g: e.gamma }); true");
    }

    [TestMethod]
    public async Task Orientation_FiresEventsWithTheEmulatedAngles()
    {
        await Page.Devices.SetDeviceOrientationAsync(90, 45, -10);
        Assert.IsTrue(await WaitForOrientationAsync());
    }

    [TestMethod]
    public async Task Clear_StopsTheOverride()
    {
        await Page.Devices.SetDeviceOrientationAsync(1, 2, 3);
        await Page.Devices.ClearDeviceOrientationAsync();
    }

    private async Task<bool> WaitForOrientationAsync()
    {
        for (var i = 0; i < 50; i++)
        {
            var ok = await Page.EvaluateAsync<bool>("window.seen !== null && window.seen.a === 90 && window.seen.b === 45 && window.seen.g === -10");
            if (ok)
            {
                return true;
            }

            await Task.Delay(100);
        }

        return false;
    }
}

[TestClass]
public class SensorEmulationTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/sensors", "<!doctype html><title>sensors</title>");
        await Page.GotoAsync(Server.Url("/sensors"));
        await Context.GrantPermissionsAsync(new[] { "sensors" }, Server.Url("/").TrimEnd('/'));
    }

    [TestMethod]
    public async Task Accelerometer_ReceivesThePublishedReading()
    {
        await Page.Devices.EnableSensorAsync(SensorType.Accelerometer);
        await Page.EvaluateAsync<bool>(
            """
            window.reading = null;
            window.sensor = new Accelerometer({ frequency: 60 });
            window.sensor.addEventListener('reading', () => window.reading = { x: window.sensor.x, y: window.sensor.y, z: window.sensor.z });
            window.sensor.addEventListener('error', e => window.sensorError = e.error.name);
            window.sensor.start();
            true
            """);

        await Page.Devices.SetSensorReadingAsync(SensorType.Accelerometer, 0.5, -1.25, 9.8);

        var reading = await WaitForReadingAsync();
        Assert.IsNotNull(reading);
        // Chrome quantizes sensor values (-1.25 arrives as -1.3), so allow 0.1 of rounding.
        Assert.IsTrue(Math.Abs(reading["x"] - 0.5) < 0.1 && Math.Abs(reading["y"] + 1.25) < 0.1 && Math.Abs(reading["z"] - 9.8) < 0.1, $"x={reading["x"]} y={reading["y"]} z={reading["z"]}");
    }

    [TestMethod]
    public async Task AmbientLight_TakesOneValue()
    {
        await Page.Devices.EnableSensorAsync(SensorType.AmbientLight);
        await Page.Devices.SetSensorReadingAsync(SensorType.AmbientLight, 320);
        await Page.Devices.DisableSensorAsync(SensorType.AmbientLight);
    }

    [TestMethod]
    public async Task WrongComponentCount_IsRejected()
    {
        var ex = Assert.Throws<ArgumentException>(() => Page.Devices.SetSensorReadingAsync(SensorType.Accelerometer, 1, 2));
        StringAssert.Contains(ex.Message, "takes 3 value(s)");
    }

    [TestMethod]
    public async Task Orientation_TakesAQuaternion()
    {
        Assert.Throws<ArgumentException>(() => Page.Devices.SetSensorReadingAsync(SensorType.AbsoluteOrientation, 0, 0, 0));
        await Page.Devices.EnableSensorAsync(SensorType.AbsoluteOrientation);
        await Page.Devices.SetSensorReadingAsync(SensorType.AbsoluteOrientation, 0, 0, 0, 1);
    }

    [TestMethod]
    public async Task InvertedFrequencyRange_IsRejected()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Page.Devices.EnableSensorAsync(SensorType.Gyroscope, minimumFrequency: 50, maximumFrequency: 10));
    }

    private async Task<Dictionary<string, double>?> WaitForReadingAsync()
    {
        for (var i = 0; i < 80; i++)
        {
            var reading = await Page.EvaluateAsync<Dictionary<string, double>>("window.reading");
            if (reading is not null)
            {
                return reading;
            }

            await Task.Delay(100);
        }

        var error = await Page.EvaluateAsync<string>("window.sensorError");
        Assert.Fail($"no sensor reading arrived; sensor error: {error ?? "none"}");
        return null;
    }
}

[TestClass]
public class BluetoothEmulationTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/bt", "<!doctype html><title>bt</title>");
        await Page.GotoAsync(Server.Url("/bt"));

        // Some Chrome builds do not ship the BluetoothEmulation domain; report that instead of failing.
        try
        {
            await Page.Devices.DisableBluetoothAsync();
        }
        catch (CdpException ex) when (ex.Message.Contains("wasn't found", StringComparison.Ordinal))
        {
            Assert.Inconclusive("This Chrome build does not provide the BluetoothEmulation domain.");
        }
    }

    [TestMethod]
    public async Task PoweredOnAdapter_IsReportedAsAvailable()
    {
        await Page.Devices.SetBluetoothAdapterAsync(powered: true);
        var available = await Page.EvaluateAsync<bool>("navigator.bluetooth.getAvailability()");
        Assert.IsTrue(available);
    }

    [TestMethod]
    public async Task PoweredOffAdapter_IsReportedAsUnavailable()
    {
        await Page.Devices.SetBluetoothAdapterAsync(powered: false);
        var available = await Page.EvaluateAsync<bool>("navigator.bluetooth.getAvailability()");
        Assert.IsFalse(available);
    }

    [TestMethod]
    public async Task Disable_RemovesTheEmulation()
    {
        await Page.Devices.SetBluetoothAdapterAsync(powered: true);
        await Page.Devices.DisableBluetoothAsync();
    }
}
