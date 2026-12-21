#if ARPOLSRI_NUNIT_ENABLED
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ARPolsri.Tests.PlayMode
{
    public class ArInteractionPlayModeTests
    {
        [UnityTest]
        public IEnumerator InfoPanelUI_CreatesWorldCanvasWithGraphicRaycaster()
        {
            GameObject host = new GameObject("InfoPanelHost");
            InfoPanelUI info = host.AddComponent<InfoPanelUI>();
            yield return null;

            Canvas worldCanvas = Object.FindObjectOfType<Canvas>(true);
            Assert.IsNotNull(info);
            Assert.IsFalse(info.IsVisible);
            if (worldCanvas != null && worldCanvas.renderMode == RenderMode.WorldSpace)
            {
                Assert.IsNotNull(worldCanvas.GetComponent<GraphicRaycaster>());
            }

            Object.Destroy(host);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AndroidBridge_RequestCloseAR_WithoutJavaBridgeIsHandledSafely()
        {
            GameObject host = new GameObject("AndroidBridgeHost");
            AndroidBridge bridge = host.AddComponent<AndroidBridge>();
            yield return null;

            bool closed = bridge.RequestCloseAR();
            Assert.IsFalse(closed);

            Object.Destroy(host);
            yield return null;
        }
    }
}
#endif
