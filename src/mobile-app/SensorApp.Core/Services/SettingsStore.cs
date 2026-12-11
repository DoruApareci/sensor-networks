using SQLite;

namespace SensorApp.Core.Services;

public sealed class AppSettings
{
    [PrimaryKey]
    public int Id { get; set; } = 1;
    public string? LastDeviceId { get; set; }
    public string? LastDeviceName { get; set; }
    public int DeviceProtocolVersion { get; set; }
    public bool PhoneLocationEnabled { get; set; }
    public bool AutoReconnect { get; set; } = true;
    public int UpdateIntervalMs { get; set; } = 1000;
    public int SearchTimeoutSeconds { get; set; } = 300;

    public void Validate()
    {
        if (UpdateIntervalMs is < 200 or > 60000)
            throw new ArgumentOutOfRangeException(null, "Interval: 200–60000 ms.");
        if (SearchTimeoutSeconds is < 0 or > 65535)
            throw new ArgumentOutOfRangeException(null, "Căutare: 0–65535 secunde (0 = fără limită).");
    }
}

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync();
    Task SaveAsync(AppSettings settings);
}

public sealed class SettingsStore(string databasePath) : ISettingsStore, IAsyncDisposable
{
    private readonly SQLiteAsyncConnection database = new(databasePath,
        SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool ready;

    public async Task<AppSettings> LoadAsync()
    {
        await gate.WaitAsync();
        try
        {
            await InitializeAsync();
            var settings = await database.FindAsync<AppSettings>(1) ?? new AppSettings();
            settings.Validate();
            return settings;
        }
        finally { gate.Release(); }
    }

    public async Task SaveAsync(AppSettings settings)
    {
        settings.Validate();
        await gate.WaitAsync();
        try
        {
            await InitializeAsync();
            settings.Id = 1;
            await database.InsertOrReplaceAsync(settings);
        }
        finally { gate.Release(); }
    }

    private async Task InitializeAsync()
    {
        if (ready) return;
        await database.CreateTableAsync<AppSettings>();
        ready = true;
    }

    public async ValueTask DisposeAsync() => await database.CloseAsync();
}
