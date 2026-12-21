using UnityEngine;
using System;

[Serializable]
public class MapBoundPoint
{
    [Tooltip("Objek 3D/Empty GameObject pembatas ujung kampus di Unity")]
    public Transform pointTransform;
    [Tooltip("GPS Latitude asli di dunia nyata")]
    public double latitude;
    [Tooltip("GPS Longitude asli di dunia nyata")]
    public double longitude;
}

[ExecuteAlways]
public class CampusMapManager : MonoBehaviour
{
    public static CampusMapManager Instance { get; private set; }

    [Header("Titik Pusat & Radius Kampus POLSRI")]
    [Tooltip("Latitude titik tengah kampus POLSRI")]
    public double campusCenterLatitude = -2.9828;
    [Tooltip("Longitude titik tengah kampus POLSRI")]
    public double campusCenterLongitude = 104.7329;
    [Tooltip("Radius maksimal batas fisik kampus POLSRI (meter)")]
    public float campusRadiusMeters = 450f;

    [Header("4 Titik Batas Area Kampus")]
    public MapBoundPoint topLeft;
    public MapBoundPoint topRight;
    public MapBoundPoint bottomLeft;
    public MapBoundPoint bottomRight;

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else if (Instance != this && Application.isPlaying)
            Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Memeriksa apakah suatu koordinat GPS berada di dalam lingkungan kampus POLSRI.
    /// Jika 4 sudut kampus valid, memakai bounding box seluruh 4 sudut + margin; jika tidak, fallback ke radius pusat.
    /// </summary>
    public bool IsInsideCampus(double lat, double lon, float marginMeters = 60f)
    {
        GeoCoordinate point = new GeoCoordinate(lat, lon);
        if (!GeoNavigation.IsValid(point) || Math.Abs(lat) < 0.001 || Math.Abs(lon) < 0.001)
        {
            return false;
        }

        if (TryGetCampusBounds(out double minLat, out double maxLat, out double minLon, out double maxLon))
        {
            double marginLat = marginMeters / GeoNavigation.MetersPerDegreeLatitude;
            double cosLat = Math.Max(0.01, Math.Cos(lat * Math.PI / 180.0));
            double marginLon = marginMeters / (GeoNavigation.MetersPerDegreeLatitude * cosLat);

            return lat >= minLat - marginLat && lat <= maxLat + marginLat
                && lon >= minLon - marginLon && lon <= maxLon + marginLon;
        }

        double distToCenter = GeoNavigation.Distance(point, new GeoCoordinate(campusCenterLatitude, campusCenterLongitude));
        return distToCenter <= (campusRadiusMeters + marginMeters);
    }

    private bool TryGetCampusBounds(out double minLat, out double maxLat, out double minLon, out double maxLon)
    {
        minLat = double.MaxValue;
        maxLat = double.MinValue;
        minLon = double.MaxValue;
        maxLon = double.MinValue;

        int validCount = 0;
        MapBoundPoint[] corners = { topLeft, topRight, bottomLeft, bottomRight };
        for (int i = 0; i < corners.Length; i++)
        {
            MapBoundPoint corner = corners[i];
            if (corner == null) continue;
            GeoCoordinate c = new GeoCoordinate(corner.latitude, corner.longitude);
            if (!GeoNavigation.IsValid(c) || Math.Abs(c.Latitude) < 0.001 || Math.Abs(c.Longitude) < 0.001) continue;

            if (c.Latitude < minLat) minLat = c.Latitude;
            if (c.Latitude > maxLat) maxLat = c.Latitude;
            if (c.Longitude < minLon) minLon = c.Longitude;
            if (c.Longitude > maxLon) maxLon = c.Longitude;
            validCount++;
        }

        return validCount >= 2;
    }

    public void CalculateMascotGPS(DataMascot mascot)
    {
        if (mascot == null || topLeft == null || topRight == null || bottomLeft == null || bottomRight == null)
            return;
        if (topLeft.pointTransform == null || topRight.pointTransform == null ||
            bottomLeft.pointTransform == null || bottomRight.pointTransform == null)
            return;

        Vector3 pos = mascot.transform.position;

        float u = GetPercentageUnclamped(topLeft.pointTransform.position.x, topRight.pointTransform.position.x, pos.x);
        float v = GetPercentageUnclamped(bottomLeft.pointTransform.position.z, topLeft.pointTransform.position.z, pos.z);

        double latAtTop = LerpDouble(topLeft.latitude, topRight.latitude, u);
        double latAtBottom = LerpDouble(bottomLeft.latitude, bottomRight.latitude, u);
        mascot.latitude = LerpDouble(latAtBottom, latAtTop, v);

        double lonAtTop = LerpDouble(topLeft.longitude, topRight.longitude, u);
        double lonAtBottom = LerpDouble(bottomLeft.longitude, bottomRight.longitude, u);
        mascot.longitude = LerpDouble(lonAtBottom, lonAtTop, v);
    }

    private float GetPercentageUnclamped(float min, float max, float value)
    {
        if (Mathf.Abs(max - min) > 0.0001f)
            return (value - min) / (max - min);
        return 0f;
    }

    private double LerpDouble(double min, double max, float t)
    {
        return min + (max - min) * t;
    }
}
