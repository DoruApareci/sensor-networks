using SensorApp.Core.Services;
using Xunit;

namespace SensorApp.Tests;

public class SettingsTests
{
    [Fact]
    public async Task ExistingBleDatabaseAddsProtocolColumnAndRetainsPreferences()
    {
        string file = Path.Combine(Path.GetTempPath(), $"gps-field-legacy-{Guid.NewGuid():N}.db3");
        try
        {
            using (var legacy = new SQLite.SQLiteConnection(file))
            {
                legacy.Execute("CREATE TABLE AppSettings (Id INTEGER PRIMARY KEY, LastDeviceId TEXT, LastDeviceName TEXT, AutoReconnect INTEGER, UpdateIntervalMs INTEGER, SearchTimeoutSeconds INTEGER)");
                legacy.Execute("INSERT INTO AppSettings VALUES (1, 'legacy-ble', 'Old sensor', 1, 500, 120)");
            }
            await using var store = new SettingsStore(file);
            var old = await store.LoadAsync();
            Assert.Equal(0, old.DeviceProtocolVersion);
            Assert.False(old.PhoneLocationEnabled);
            Assert.Equal(500, old.UpdateIntervalMs);
            var transport = new FakeSensorTransport();
            var session = new SensorSession(transport, store);
            await session.ResumeAsync();
            Assert.Null((await store.LoadAsync()).LastDeviceId);
            Assert.Equal(120, session.Preferences.SearchTimeoutSeconds);
            Assert.Equal(0, transport.ConnectionCount);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task SqlitePersistsDeviceAndPreferencesAcrossConnections()
    {
        string file = Path.Combine(Path.GetTempPath(), $"gps-field-test-{Guid.NewGuid():N}.db3");
        try
        {
            await using (var first = new SettingsStore(file))
            {
                Assert.True((await first.LoadAsync()).AutoReconnect);
                await first.SaveAsync(new() { LastDeviceId = "my-id", LastDeviceName = "HC-05", DeviceProtocolVersion = 2, PhoneLocationEnabled = true, AutoReconnect = false, UpdateIntervalMs = 60000, SearchTimeoutSeconds = 0 });
            }
            await using var reopened = new SettingsStore(file);
            var actual = await reopened.LoadAsync();
            Assert.Equal("my-id", actual.LastDeviceId);
            Assert.Equal("HC-05", actual.LastDeviceName);
            Assert.Equal(2, actual.DeviceProtocolVersion);
            Assert.False(actual.AutoReconnect);
            Assert.True(actual.PhoneLocationEnabled);
            Assert.Equal(60000, actual.UpdateIntervalMs);
            Assert.Equal(0, actual.SearchTimeoutSeconds);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reopened.SaveAsync(new() { UpdateIntervalMs = 199 }));
            Assert.Equal(60000, (await reopened.LoadAsync()).UpdateIntervalMs);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task SensorPreferencesPreservePhoneLocationChoice()
    {
        var store = new MemorySettingsStore();
        var session = new SensorSession(new FakeSensorTransport(), store);
        await session.ResumeAsync();
        await session.SetPhoneLocationEnabledAsync(true);
        await session.SavePreferencesAsync(false, 500, 60);
        Assert.True(store.Value.PhoneLocationEnabled);
        await session.SetPhoneLocationEnabledAsync(false);
        Assert.False(store.Value.PhoneLocationEnabled);
        Assert.Equal(500, store.Value.UpdateIntervalMs);
    }
}
