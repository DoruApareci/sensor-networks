namespace SensorApp.Core.Protocol;

public sealed record DevicePosition(double Latitude, double Longitude, double? AccuracyMetres, DateTimeOffset Timestamp)
{
    public bool IsValid => double.IsFinite(Latitude) && double.IsFinite(Longitude) && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;
    public bool IsFresh(DateTimeOffset now) => IsValid && now - Timestamp >= TimeSpan.FromSeconds(-5) && now - Timestamp <= TimeSpan.FromSeconds(30);
}

public static class GeoGeometry
{
    // North is up; the horizon is radius 1, the zenith is the centre.
    public static (double X, double Y)? ProjectSatellite(SatelliteObservation satellite)
    {
        if (!satellite.HasDirection) return null;
        double radius = (90d - satellite.ElevationDegrees!.Value) / 90d;
        double azimuth = satellite.AzimuthDegrees!.Value * Math.PI / 180d;
        return (radius * Math.Sin(azimuth), -radius * Math.Cos(azimuth));
    }

    public static double DistanceMetres(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        double rad = Math.PI / 180d;
        double dLat = (latitude2 - latitude1) * rad, dLon = (longitude2 - longitude1) * rad;
        double a = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(latitude1 * rad) * Math.Cos(latitude2 * rad) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 6371000 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }
}
