using SensorApp.Core.Services;
using Xunit;

namespace SensorApp.Tests;

public class SettingsTests
{
    [Fact]
    public async Task SqlitePersistsDeviceAndPreferencesAcrossConnections()
    {
        string file = Path.Combine(Path.GetTempPath(), $"gps-field-test-{Guid.NewGuid():N}.db3");
        try
        {
            await using (var first = new SettingsStore(file))
            {
                Assert.True((await first.LoadAsync()).AutoReconnect);
                await first.SaveAsync(new() { LastDeviceId = "my-id", LastDeviceName = "GPS-Sensor-1234", AutoReconnect = false, UpdateIntervalMs = 60000, SearchTimeoutSeconds = 0 });
            }
            await using var reopened = new SettingsStore(file);
            var actual = await reopened.LoadAsync();
            Assert.Equal("my-id", actual.LastDeviceId);
            Assert.Equal("GPS-Sensor-1234", actual.LastDeviceName);
            Assert.False(actual.AutoReconnect);
            Assert.Equal(60000, actual.UpdateIntervalMs);
            Assert.Equal(0, actual.SearchTimeoutSeconds);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reopened.SaveAsync(new() { UpdateIntervalMs = 199 }));
            Assert.Equal(60000, (await reopened.LoadAsync()).UpdateIntervalMs);
        }
        finally { File.Delete(file); }
    }
}
