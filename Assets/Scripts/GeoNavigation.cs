using System;
using System.Collections.Generic;

// Keep geographic and global tile coordinates in double precision until converted to local UI space.
public struct GeoCoordinate
{
    public double Latitude;
    public double Longitude;

    public GeoCoordinate(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }
}

public struct MapTileCoordinate
{
    public double x;
    public double y;

    public MapTileCoordinate(double x, double y)
    {
        this.x = x;
        this.y = y;
    }
}

public static class GeoNavigation
{
    public const double MetersPerDegreeLatitude = 111319.9;

    public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    public static bool IsValid(GeoCoordinate point) => IsFinite(point.Latitude) && IsFinite(point.Longitude)
        && Math.Abs(point.Latitude) <= 90 && Math.Abs(point.Longitude) <= 180
        && (point.Latitude != 0 || point.Longitude != 0);

    public static double Distance(GeoCoordinate from, GeoCoordinate to)
    {
        const double radians = Math.PI / 180;
        double dLat = (to.Latitude - from.Latitude) * radians;
        double dLon = (to.Longitude - from.Longitude) * radians;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(from.Latitude * radians) * Math.Cos(to.Latitude * radians)
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 6371000 * 2 * Math.Asin(Math.Sqrt(Math.Max(0, Math.Min(1, a))));
    }

    public static MapTileCoordinate ToTile(double latitude, double longitude, int zoom)
    {
        int clampedZoom = Math.Max(0, Math.Min(22, zoom));
        double n = Math.Pow(2, clampedZoom);
        double latRad = Math.Max(-85.05112878, Math.Min(85.05112878, latitude)) * Math.PI / 180;
        return new MapTileCoordinate((longitude + 180) / 360 * n,
            (1 - Math.Log(Math.Tan(latRad) + 1 / Math.Cos(latRad)) / Math.PI) / 2 * n);
    }

    public static List<GeoCoordinate> DecodePolylineCoordinates(string encoded, int precision)
    {
        if (precision < 1 || precision > 7) throw new ArgumentOutOfRangeException(nameof(precision));
        List<GeoCoordinate> points = new List<GeoCoordinate>();
        if (string.IsNullOrEmpty(encoded)) return points;
        int index = 0;
        long lat = 0, lon = 0;
        double factor = Math.Pow(10, precision);
        while (index < encoded.Length)
        {
            lat += DecodePolylineValue(encoded, ref index);
            lon += DecodePolylineValue(encoded, ref index);
            points.Add(new GeoCoordinate(lat / factor, lon / factor));
        }
        return points;
    }

    private static long DecodePolylineValue(string encoded, ref int index)
    {
        long value = 0;
        int shift = 0;
        while (index < encoded.Length && shift <= 55)
        {
            int chunk = encoded[index++] - 63;
            if (chunk < 0 || chunk > 63) throw new FormatException("Invalid polyline character.");
            value |= (long)(chunk & 31) << shift;
            if (chunk < 32) return (value & 1) != 0 ? ~(value >> 1) : value >> 1;
            shift += 5;
        }
        throw new FormatException("Incomplete polyline coordinate.");
    }

    public static bool IsReasonableRoute(double directDistance, double routeDistance,
        double startSnap, double endSnap, double maxSnap, double maxRatio, double detourAllowance)
    {
        if (!IsFinite(directDistance) || directDistance < 0
            || !IsFinite(routeDistance) || !IsFinite(startSnap) || !IsFinite(endSnap)
            || routeDistance < 0 || startSnap < 0 || endSnap < 0
            || startSnap > maxSnap || endSnap > maxSnap) return false;
        if (routeDistance <= 1 && directDistance > 5) return false;
        return routeDistance + startSnap + endSnap <= directDistance * maxRatio + detourAllowance;
    }
}

// Processes each fix once. Rendering interpolation must not decide whether a GPS fix is trustworthy.
public sealed class GpsPositionFilter
{
    public double MaxAccuracy = 25;
    public double MaxAge = 10;
    public double StationaryRadius = 2.5;
    public double MaxSpeed = 6;
    public double SmoothingSeconds = 1.2;
    public GeoCoordinate Position { get; private set; }
    public double Accuracy { get; private set; }
    public double AcceptedTimestamp { get; private set; }
    public bool HasFix { get; private set; }
    private double processedTimestamp;

    public void Reset()
    {
        Position = default(GeoCoordinate);
        Accuracy = 0;
        AcceptedTimestamp = 0;
        processedTimestamp = 0;
        HasFix = false;
    }

    public bool IsFresh(double now) => HasFix && now - AcceptedTimestamp <= MaxAge;

    public bool TryAccept(GeoCoordinate point, double accuracy, double timestamp, double now)
    {
        if (!GeoNavigation.IsValid(point) || !GeoNavigation.IsFinite(accuracy) || accuracy <= 0
            || accuracy > MaxAccuracy || !GeoNavigation.IsFinite(timestamp) || timestamp <= 0
            || timestamp <= processedTimestamp || timestamp > now + 2 || now - timestamp > MaxAge) return false;
        processedTimestamp = timestamp;
        if (HasFix && timestamp - AcceptedTimestamp <= MaxAge)
        {
            double elapsed = Math.Max(0.1, timestamp - AcceptedTimestamp);
            double distance = GeoNavigation.Distance(Position, point);
            // Combine previous and current uncertainties (RSS) so an accurate fix after a noisy fix is never falsely dropped.
            double uncertainty = Math.Max(5, Math.Sqrt(accuracy * accuracy + Accuracy * Accuracy));
            if (distance > MaxSpeed * elapsed + uncertainty) return false;
            double deadband = Math.Min(StationaryRadius, Math.Max(1, accuracy * 0.25));
            if (distance > deadband)
            {
                double alpha = 1 - Math.Exp(-elapsed / Math.Max(0.01, SmoothingSeconds));
                Position = new GeoCoordinate(Position.Latitude + (point.Latitude - Position.Latitude) * alpha,
                    Position.Longitude + (point.Longitude - Position.Longitude) * alpha);
            }
        }
        else Position = point; // First fix or reacquisition after the previous fix expired.
        HasFix = true;
        Accuracy = accuracy;
        AcceptedTimestamp = timestamp;
        return true;
    }
}
