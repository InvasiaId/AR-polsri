using System;

// Standalone regression checks; uses the same production math/filter without Unity or mocked algorithms.
internal static class NavigationChecks
{
    private static int count;
    private static readonly GeoCoordinate Campus = new GeoCoordinate(-2.9821667047894245, 104.73431916433186);

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        count++;
        Console.WriteLine("PASS: " + name);
    }

    private static GeoCoordinate East(double meters) => new GeoCoordinate(Campus.Latitude,
        Campus.Longitude + meters / (111319.49 * Math.Cos(Campus.Latitude * Math.PI / 180)));

    public static int Main()
    {
        try
        {
            Check(!GeoNavigation.IsValid(new GeoCoordinate(double.NaN, 104)), "Reject NaN coordinate");
            Check(!GeoNavigation.IsValid(new GeoCoordinate(91, 104)), "Reject out-of-range latitude");
            Check(GeoNavigation.Distance(Campus, Campus) == 0, "Distance to identical point");
            Check(Math.Abs(GeoNavigation.Distance(Campus, East(5)) - 5) < 0.02, "Metric distance at campus");

            MapTileCoordinate origin = GeoNavigation.ToTile(Campus.Latitude, Campus.Longitude, 19);
            MapTileCoordinate next = GeoNavigation.ToTile(East(0.5).Latitude, East(0.5).Longitude, 19);
            double metersPerTile = 40075016.686 * Math.Cos(Campus.Latitude * Math.PI / 180) / (1 << 19);
            Check(Math.Abs((next.x - origin.x) * metersPerTile - 0.5) < 0.001, "Sub-meter tile precision");
            float oldOffset = (float)((origin.x - Math.Floor(origin.x) - 0.5) * 256);
            float newOffset = (float)((next.x - Math.Floor(origin.x) - 0.5) * 256);
            Check(newOffset > oldOffset, "Sub-meter movement survives conversion to local float");
            double boundary = Math.Floor(origin.x) + 1;
            double before = (boundary - 0.0001 - (boundary - 1) - 0.5) * 256;
            double afterRebase = (boundary - 0.0001 - boundary - 0.5) * 256;
            Check(Math.Abs(before - 256 - afterRebase) < 1e-8, "Continuous position after tile rebase");

            var filter = new GpsPositionFilter();
            Check(!filter.TryAccept(Campus, 80, 1000, 1000), "Reject inaccurate first fix");
            Check(!filter.TryAccept(Campus, 5, 980, 1000), "Reject stale first fix");
            Check(!filter.TryAccept(Campus, 5, 1005, 1000), "Reject future fix");
            Check(filter.TryAccept(Campus, 5, 1000, 1000), "Accept fresh accurate first fix");
            Check(!filter.TryAccept(East(2), 5, 1000, 1001), "Do not process the same fix twice");
            Check(filter.TryAccept(East(1), 5, 1001, 1001), "Accept stationary sample");
            Check(GeoNavigation.Distance(filter.Position, Campus) < 0.001, "Stationary drift does not move pin");
            Check(!filter.TryAccept(East(200), 5, 1002, 1002), "Reject implausible teleport");
            Check(filter.TryAccept(East(4), 5, 1003, 1003), "Accept real walking movement");
            Check(GeoNavigation.Distance(filter.Position, Campus) > 1, "Walking moves filtered position");
            Check(!filter.IsFresh(1014), "Expire fix when accepted samples stop");
            Check(filter.TryAccept(East(200), 5, 1015, 1015), "Reacquire after prolonged loss of fix");
            Check(!filter.TryAccept(Campus, -1, 1016, 1016), "Reject invalid accuracy");
            Check(!filter.TryAccept(Campus, 5, 1014, 1016), "Reject out-of-order samples");

            Check(GeoNavigation.IsReasonableRoute(100, 130, 4, 6, 25, 3, 30), "Keep reasonable pedestrian detour");
            Check(!GeoNavigation.IsReasonableRoute(121.4, 678.7, 35.9, 77.6, 25, 3, 30), "Reject audited Kimia Bengkel route");
            Check(!GeoNavigation.IsReasonableRoute(289.2, 1674.7, 35.9, 70.5, 25, 3, 30), "Reject audited Sipil Lab route");
            Check(!GeoNavigation.IsReasonableRoute(100, 500, 1, 1, 25, 3, 30), "Reject excessive detour even with close snaps");
            Check(!GeoNavigation.IsReasonableRoute(100, 110, 40, 1, 25, 3, 30), "Reject distant start snap");
            Check(!GeoNavigation.IsReasonableRoute(100, 0, 1, 1, 25, 3, 30), "Reject collapsed off-road route");
            Check(!GeoNavigation.IsReasonableRoute(100, double.NaN, 1, 1, 25, 3, 30), "Reject invalid route distance");
            Check(!GeoNavigation.IsReasonableRoute(double.PositiveInfinity, 100, 1, 1, 25, 3, 30), "Reject invalid direct distance");

            var points = GeoNavigation.DecodePolylineCoordinates("_p~iF~ps|U_ulLnnqC_mqNvxq`@", 5);
            Check(points.Count == 3 && Math.Abs(points[0].Latitude - 38.5) < 1e-8
                && Math.Abs(points[2].Longitude + 126.453) < 1e-8, "Decode standard polyline fixture");
            var campusRoute = GeoNavigation.DecodePolylineCoordinates("fr_uDaznwfEvAF~Nj@", 6);
            Check(campusRoute.Count == 3 && Math.Abs(campusRoute[0].Latitude + 2.982196) < 1e-8
                && Math.Abs(campusRoute[0].Longitude - 104.734641) < 1e-8
                && Math.Abs(campusRoute[2].Latitude + 2.982496) < 1e-8,
                "Decode precision-6 fixture returned by the pedestrian server");
            bool malformed = false;
            try { GeoNavigation.DecodePolylineCoordinates("_", 6); }
            catch (FormatException) { malformed = true; }
            Check(malformed, "Reject incomplete polyline instead of drawing garbage");
            Console.WriteLine($"All {count} navigation checks passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
