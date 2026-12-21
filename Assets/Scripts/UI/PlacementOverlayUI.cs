using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Panel uGUI responsif pengganti OnGUI() untuk kontrol lantai/mode indoor,
/// status deteksi lantai AR, dan tombol aksi penempatan maskot di atas FootBar.
/// </summary>
public class PlacementOverlayUI : MonoBehaviour
{
    public event Action PlaceRequested;
    public event Action RepositionRequested;
    public event Action CancelRequested;
    public event Action FloorDecreaseRequested;
    public event Action FloorIncreaseRequested;
    public event Action<bool> IndoorToggled;

    private GameObject rootPanel;
    private Image backgroundImage;
    private Outline panelOutline;
    private Text statusText;
    private Text floorText;
    private Toggle indoorToggle;
    private Image indoorCheckmark;
    private GameObject controlsRow;
    private GameObject actionRow;
    private Button placeButton;
    private Button repositionButton;
    private Button cancelButton;

    private Sprite roundedPanelSprite;
    private Sprite roundedButtonSprite;
    private Font cachedFont;
    private bool isInitialized;
    private bool suppressToggleCallback;

    private string lastStatusMessage;
    private bool lastCanPlace;
    private bool lastIsPlaced;
    private int lastFloor = -1;
    private bool lastIndoor;
    private Color lastAccentColor;

    public void InitializeIfNeeded()
    {
        if (isInitialized)
        {
            return;
        }

        Canvas targetCanvas = FindTargetCanvas();
        if (targetCanvas == null)
        {
            return;
        }

        Transform parentTransform = FindSafeAreaParent(targetCanvas.transform);
        cachedFont = LoadRuntimeFont();
        roundedPanelSprite = CreateRoundedRectSprite(64, 64, 18);
        roundedButtonSprite = CreateRoundedRectSprite(48, 48, 12);

        rootPanel = new GameObject("PlacementOverlayPanel", typeof(RectTransform), typeof(Image));
        rootPanel.layer = 5;
        rootPanel.transform.SetParent(parentTransform, false);

        RectTransform panelRect = rootPanel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.04f, 0f);
        panelRect.anchorMax = new Vector2(0.96f, 0f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.anchoredPosition = new Vector2(0f, 185f);
        panelRect.sizeDelta = new Vector2(0f, 196f);

        backgroundImage = rootPanel.GetComponent<Image>();
        backgroundImage.sprite = roundedPanelSprite;
        backgroundImage.type = Image.Type.Sliced;
        backgroundImage.color = new Color(0.06f, 0.09f, 0.16f, 0.92f);

        panelOutline = rootPanel.AddComponent<Outline>();
        panelOutline.effectColor = new Color(0.2f, 0.65f, 0.95f, 0.45f);
        panelOutline.effectDistance = new Vector2(2f, -2f);

        VerticalLayoutGroup layout = rootPanel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(20, 20, 12, 12);
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        BuildControlsRow(rootPanel.transform);

        GameObject textObj = new GameObject("StatusLabel", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        textObj.layer = 5;
        textObj.transform.SetParent(rootPanel.transform, false);

        statusText = textObj.GetComponent<Text>();
        statusText.font = cachedFont;
        statusText.fontSize = 22;
        statusText.alignment = TextAnchor.MiddleCenter;
        statusText.color = new Color(0.95f, 0.97f, 1f, 1f);
        statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
        statusText.verticalOverflow = VerticalWrapMode.Truncate;
        statusText.raycastTarget = false;

        LayoutElement textLayout = textObj.GetComponent<LayoutElement>();
        textLayout.preferredHeight = 52f;

        actionRow = new GameObject("ActionButtonsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        actionRow.layer = 5;
        actionRow.transform.SetParent(rootPanel.transform, false);

        HorizontalLayoutGroup rowLayout = actionRow.GetComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 10f;
        rowLayout.childAlignment = TextAnchor.MiddleCenter;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = true;
        rowLayout.childForceExpandHeight = true;

        LayoutElement rowElement = actionRow.GetComponent<LayoutElement>();
        rowElement.preferredHeight = 52f;

        placeButton = CreateActionButton(
            actionRow.transform,
            "PlaceButton",
            "Tempatkan di Lantai",
            new Color(0.06f, 0.72f, 0.51f, 1f),
            () => PlaceRequested?.Invoke());

        repositionButton = CreateActionButton(
            actionRow.transform,
            "RepositionButton",
            "Posisikan Ulang",
            new Color(0.15f, 0.51f, 0.89f, 1f),
            () => RepositionRequested?.Invoke());

        cancelButton = CreateActionButton(
            actionRow.transform,
            "CancelButton",
            "Tutup",
            new Color(0.32f, 0.37f, 0.45f, 1f),
            () => CancelRequested?.Invoke());

        rootPanel.SetActive(false);
        isInitialized = true;
    }

    public void UpdateView(
        bool visible,
        string statusMessage,
        bool canPlace,
        bool isPlaced,
        int floorNumber,
        bool isIndoor,
        Color accentColor)
    {
        if (!visible)
        {
            if (rootPanel != null && rootPanel.activeSelf)
            {
                rootPanel.SetActive(false);
            }
            return;
        }

        bool modalBlocking =
            (NavigationPickerUI.Instance != null && NavigationPickerUI.Instance.IsModalOpen) ||
            (OSMMinimapManager.Instance != null && OSMMinimapManager.Instance.IsExpanded);

        if (modalBlocking)
        {
            if (rootPanel != null && rootPanel.activeSelf)
            {
                rootPanel.SetActive(false);
            }
            return;
        }

        InitializeIfNeeded();
        if (rootPanel == null)
        {
            return;
        }

        if (!rootPanel.activeSelf)
        {
            rootPanel.SetActive(true);
        }

        if (floorNumber != lastFloor && floorText != null)
        {
            floorText.text = $"Lantai {floorNumber}";
            lastFloor = floorNumber;
        }

        if (isIndoor != lastIndoor)
        {
            lastIndoor = isIndoor;
            if (indoorToggle != null)
            {
                suppressToggleCallback = true;
                indoorToggle.isOn = isIndoor;
                suppressToggleCallback = false;
            }
            if (indoorCheckmark != null)
            {
                indoorCheckmark.color = isIndoor
                    ? new Color(0.06f, 0.72f, 0.51f, 1f)
                    : new Color(0.24f, 0.29f, 0.38f, 1f);
            }
        }

        string safeMsg = statusMessage ?? string.Empty;
        if (safeMsg != lastStatusMessage && statusText != null)
        {
            statusText.text = safeMsg;
            lastStatusMessage = safeMsg;
        }

        if (canPlace != lastCanPlace && placeButton != null)
        {
            placeButton.gameObject.SetActive(canPlace);
            lastCanPlace = canPlace;
        }

        if (isPlaced != lastIsPlaced)
        {
            if (repositionButton != null)
            {
                repositionButton.gameObject.SetActive(isPlaced);
            }
            if (cancelButton != null)
            {
                cancelButton.gameObject.SetActive(isPlaced);
            }
            lastIsPlaced = isPlaced;
        }

        if (actionRow != null)
        {
            bool showButtons = canPlace || isPlaced;
            if (actionRow.activeSelf != showButtons)
            {
                actionRow.SetActive(showButtons);
            }
        }

        if (accentColor != lastAccentColor && panelOutline != null)
        {
            panelOutline.effectColor = accentColor;
            lastAccentColor = accentColor;
        }
    }

    private void BuildControlsRow(Transform parent)
    {
        controlsRow = new GameObject("FloorAndIndoorRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        controlsRow.layer = 5;
        controlsRow.transform.SetParent(parent, false);

        HorizontalLayoutGroup rowLayout = controlsRow.GetComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 8f;
        rowLayout.childAlignment = TextAnchor.MiddleCenter;
        rowLayout.childControlWidth = true;
        rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = false;
        rowLayout.childForceExpandHeight = true;

        LayoutElement rowElem = controlsRow.GetComponent<LayoutElement>();
        rowElem.preferredHeight = 44f;

        GameObject toggleObj = new GameObject("IndoorToggle", typeof(RectTransform), typeof(Image), typeof(Toggle), typeof(LayoutElement));
        toggleObj.layer = 5;
        toggleObj.transform.SetParent(controlsRow.transform, false);

        Image toggleBg = toggleObj.GetComponent<Image>();
        toggleBg.sprite = roundedButtonSprite;
        toggleBg.type = Image.Type.Sliced;
        toggleBg.color = new Color(0.14f, 0.19f, 0.29f, 1f);

        LayoutElement toggleLayout = toggleObj.GetComponent<LayoutElement>();
        toggleLayout.flexibleWidth = 1f;
        toggleLayout.minWidth = 220f;

        GameObject badgeObj = new GameObject("Badge", typeof(RectTransform), typeof(Image));
        badgeObj.layer = 5;
        badgeObj.transform.SetParent(toggleObj.transform, false);
        RectTransform badgeRect = badgeObj.GetComponent<RectTransform>();
        badgeRect.anchorMin = new Vector2(0f, 0.5f);
        badgeRect.anchorMax = new Vector2(0f, 0.5f);
        badgeRect.pivot = new Vector2(0f, 0.5f);
        badgeRect.anchoredPosition = new Vector2(12f, 0f);
        badgeRect.sizeDelta = new Vector2(24f, 24f);
        indoorCheckmark = badgeObj.GetComponent<Image>();
        indoorCheckmark.sprite = roundedButtonSprite;
        indoorCheckmark.type = Image.Type.Sliced;
        indoorCheckmark.color = new Color(0.24f, 0.29f, 0.38f, 1f);

        GameObject toggleLblObj = new GameObject("Label", typeof(RectTransform), typeof(Text));
        toggleLblObj.layer = 5;
        toggleLblObj.transform.SetParent(toggleObj.transform, false);
        RectTransform lblRect = toggleLblObj.GetComponent<RectTransform>();
        lblRect.anchorMin = Vector2.zero;
        lblRect.anchorMax = Vector2.one;
        lblRect.offsetMin = new Vector2(44f, 2f);
        lblRect.offsetMax = new Vector2(-10f, -2f);

        Text toggleLbl = toggleLblObj.GetComponent<Text>();
        toggleLbl.font = cachedFont;
        toggleLbl.fontSize = 20;
        toggleLbl.alignment = TextAnchor.MiddleLeft;
        toggleLbl.color = new Color(0.88f, 0.93f, 1f, 1f);
        toggleLbl.text = "Mode Indoor";
        toggleLbl.raycastTarget = false;

        indoorToggle = toggleObj.GetComponent<Toggle>();
        indoorToggle.targetGraphic = toggleBg;
        indoorToggle.graphic = null;
        indoorToggle.onValueChanged.AddListener(value =>
        {
            if (!suppressToggleCallback)
            {
                IndoorToggled?.Invoke(value);
            }
        });

        Button decBtn = CreateActionButton(
            controlsRow.transform,
            "FloorDecButton",
            "-",
            new Color(0.19f, 0.25f, 0.36f, 1f),
            () => FloorDecreaseRequested?.Invoke());
        LayoutElement decLayout = decBtn.gameObject.AddComponent<LayoutElement>();
        decLayout.preferredWidth = 54f;

        GameObject floorLabelObj = new GameObject("FloorLabel", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        floorLabelObj.layer = 5;
        floorLabelObj.transform.SetParent(controlsRow.transform, false);
        floorText = floorLabelObj.GetComponent<Text>();
        floorText.font = cachedFont;
        floorText.fontSize = 20;
        floorText.fontStyle = FontStyle.Bold;
        floorText.alignment = TextAnchor.MiddleCenter;
        floorText.color = Color.white;
        floorText.text = "Lantai 1";
        floorText.raycastTarget = false;
        LayoutElement floorLayout = floorLabelObj.GetComponent<LayoutElement>();
        floorLayout.preferredWidth = 108f;

        Button incBtn = CreateActionButton(
            controlsRow.transform,
            "FloorIncButton",
            "+",
            new Color(0.19f, 0.25f, 0.36f, 1f),
            () => FloorIncreaseRequested?.Invoke());
        LayoutElement incLayout = incBtn.gameObject.AddComponent<LayoutElement>();
        incLayout.preferredWidth = 54f;
    }

    private Button CreateActionButton(
        Transform parent,
        string name,
        string label,
        Color fillColor,
        Action onClick)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        obj.layer = 5;
        obj.transform.SetParent(parent, false);

        Image img = obj.GetComponent<Image>();
        img.sprite = roundedButtonSprite;
        img.type = Image.Type.Sliced;
        img.color = fillColor;

        Button btn = obj.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(() => onClick?.Invoke());

        GameObject txtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        txtObj.layer = 5;
        txtObj.transform.SetParent(obj.transform, false);

        RectTransform txtRect = txtObj.GetComponent<RectTransform>();
        txtRect.anchorMin = Vector2.zero;
        txtRect.anchorMax = Vector2.one;
        txtRect.offsetMin = new Vector2(8f, 2f);
        txtRect.offsetMax = new Vector2(-8f, -2f);

        Text txt = txtObj.GetComponent<Text>();
        txt.font = cachedFont;
        txt.fontSize = 21;
        txt.fontStyle = FontStyle.Bold;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color = Color.white;
        txt.text = label;
        txt.raycastTarget = false;

        return btn;
    }

    private static Canvas FindTargetCanvas()
    {
        Canvas[] canvases = FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
        {
            if (canvases[i] != null && canvases[i].renderMode == RenderMode.ScreenSpaceOverlay && canvases[i].isActiveAndEnabled)
            {
                return canvases[i];
            }
        }

        for (int i = 0; i < canvases.Length; i++)
        {
            if (canvases[i] != null && canvases[i].renderMode != RenderMode.WorldSpace)
            {
                return canvases[i];
            }
        }

        return null;
    }

    private static Transform FindSafeAreaParent(Transform canvasTransform)
    {
        Transform safeArea = canvasTransform.Find("SafeArea");
        if (safeArea != null)
        {
            return safeArea;
        }

        SafeArea safeComp = canvasTransform.GetComponentInChildren<SafeArea>(true);
        return safeComp != null ? safeComp.transform : canvasTransform;
    }

    private static Font LoadRuntimeFont()
    {
        try
        {
            Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f != null)
            {
                return f;
            }
        }
        catch
        {
        }

        try
        {
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }
        catch
        {
            return null;
        }
    }

    private static Sprite CreateRoundedRectSprite(int width, int height, int radius)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "PlacementOverlayRoundedTex",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int clampedX = Mathf.Clamp(x, radius, width - 1 - radius);
                int clampedY = Mathf.Clamp(y, radius, height - 1 - radius);
                float dx = x - clampedX;
                float dy = y - clampedY;
                float alpha = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * width + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false, true);

        return Sprite.Create(
            tex,
            new Rect(0f, 0f, width, height),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(radius, radius, radius, radius));
    }

    private void OnDestroy()
    {
        if (rootPanel != null)
        {
            Destroy(rootPanel);
            rootPanel = null;
        }

        DestroySpriteAndTexture(roundedPanelSprite);
        roundedPanelSprite = null;

        DestroySpriteAndTexture(roundedButtonSprite);
        roundedButtonSprite = null;
    }

    private static void DestroySpriteAndTexture(Sprite sprite)
    {
        if (sprite == null)
        {
            return;
        }

        Texture2D tex = sprite.texture;
        Destroy(sprite);
        if (tex != null)
        {
            Destroy(tex);
        }
    }
}
