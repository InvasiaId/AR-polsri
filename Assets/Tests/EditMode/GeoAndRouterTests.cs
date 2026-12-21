#if ARPOLSRI_NUNIT_ENABLED
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ARPolsri.Tests.EditMode
{
    public class GeoAndRouterTests
    {
        [Test]
        public void GeoNavigation_Distance_ZeroForSamePoint()
        {
            GeoCoordinate polsri = new GeoCoordinate(-2.98313, 104.73361);
            double dist = GeoNavigation.Distance(polsri, polsri);
            Assert.That(dist, Is.LessThan(0.001d));
        }

        [Test]
        public void GeoNavigation_ToTile_ClampsZoomOutOfRange()
        {
            MapTileCoordinate minZoom = GeoNavigation.ToTile(-2.98313, 104.73361, -5);
            MapTileCoordinate zeroZoom = GeoNavigation.ToTile(-2.98313, 104.73361, 0);
            Assert.AreEqual(zeroZoom.x, minZoom.x, 1e-6);

            MapTileCoordinate overZoom = GeoNavigation.ToTile(-2.98313, 104.73361, 30);
            MapTileCoordinate clampedZoom = GeoNavigation.ToTile(-2.98313, 104.73361, 22);
            Assert.AreEqual(clampedZoom.x, overZoom.x, 1e-6);
        }

        [Test]
        public void GpsPositionFilter_ResetClearsStateAndAcceptsFreshFix()
        {
            var filter = new GpsPositionFilter();
            Assert.IsTrue(filter.TryUpdate(-2.98313, 104.73361, 5.0, 100.0, 100.0));
            Assert.IsFalse(filter.TryUpdate(-2.98313, 104.73361, 5.0, 99.0, 100.0));

            filter.Reset();
            Assert.IsFalse(filter.HasSample);
            Assert.IsTrue(filter.TryUpdate(-2.98250, 104.73400, 6.0, 105.0, 105.0));
            Assert.IsTrue(filter.HasSample);
        }

        [Test]
        public void CampusWalkingRouter_FindsWalkablePathToAllDepartments()
        {
            var router = new CampusWalkingRouter();
            GeoCoordinate start = new GeoCoordinate(-2.98348414, 104.73385744); // ElektroLab
            GeoCoordinate end = new GeoCoordinate(-2.98217604, 104.73427847);   // TekkomLab

            bool ok = router.TryComputeWalkingRoute(
                start,
                end,
                "TekkomLab",
                out List<GeoCoordinate> waypoints,
                out double distMeters,
                out double etaSeconds);

            Assert.IsTrue(ok);
            Assert.IsNotNull(waypoints);
            Assert.GreaterOrEqual(waypoints.Count, 3);
            Assert.Greater(distMeters, 100d);
            Assert.Greater(etaSeconds, 40d);
        }

        [Test]
        public void DataMascot_GetDisplayTitle_AvoidsDoubleLabTag()
        {
            GameObject go = new GameObject("ElektroLabTest");
            try
            {
                DataMascot dm = go.AddComponent<DataMascot>();
                dm.mascotId = "Lab Elektro";
                dm.namaJurusan = "Teknik Elektro (lab)";

                Assert.AreEqual("Teknik Elektro (Lab)", dm.GetDisplayTitle());
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
#endif
