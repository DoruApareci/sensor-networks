using Android;

namespace SensorApp;

public sealed class BluetoothPermissions : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        OperatingSystem.IsAndroidVersionAtLeast(31)
            ? [(Manifest.Permission.BluetoothScan, true), (Manifest.Permission.BluetoothConnect, true)]
            : [(Manifest.Permission.Bluetooth, false), (Manifest.Permission.BluetoothAdmin, false),
                (Manifest.Permission.AccessFineLocation, true)];
}
