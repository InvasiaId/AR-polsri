#if ARPOLSRI_NUNIT_ENABLED
using System.IO;
using NUnit.Framework;

namespace ARPolsri.Tests.EditMode
{
    public class TileCacheAndSecurityTests
    {
        [Test]
        public void OsmTileCacheService_RejectsHttpAndAllowsHttps()
        {
            Assert.IsFalse(OsmTileCacheService.IsSafeHttpsUrl("http://tile.openstreetmap.org/18/1/2.png"));
            Assert.IsFalse(OsmTileCacheService.IsSafeHttpsUrl(""));
            Assert.IsTrue(OsmTileCacheService.IsSafeHttpsUrl("https://tile.openstreetmap.org/18/1/2.png"));
        }

        [Test]
        public void OsmTileCacheService_ValidatesImageMagicBytes()
        {
            byte[] fakeHtml = System.Text.Encoding.ASCII.GetBytes("<html><body>Captive Portal</body></html>");
            Assert.IsFalse(OsmTileCacheService.IsValidImageBytes(fakeHtml));

            byte[] pngHeader = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
            Assert.IsTrue(OsmTileCacheService.IsValidImageBytes(pngHeader));

            byte[] jpegHeader = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0 };
            Assert.IsTrue(OsmTileCacheService.IsValidImageBytes(jpegHeader));
        }

        [Test]
        public void OsmTileCacheService_DisposeCleansCacheWithoutThrow()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ar_polsri_tile_test");
            var cache = new OsmTileCacheService(8, 2, tempDir);
            Assert.AreEqual(0, cache.RamTileCount);
            cache.Dispose();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
#endif
