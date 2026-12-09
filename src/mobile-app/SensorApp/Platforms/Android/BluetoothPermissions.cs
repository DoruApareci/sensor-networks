using Android;

namespace SensorApp;

public sealed class BluetoothPermissions : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        OperatingSystem.IsAndroidVersionAtLeast(31)
            // InTheHand also reads BluetoothAdapter.ScanMode when checking the radio.
            ? [(Manifest.Permission.BluetoothConnect, true), (Manifest.Permission.BluetoothScan, true)]
            : [(Manifest.Permission.Bluetooth, false), (Manifest.Permission.BluetoothAdmin, false)];
}
