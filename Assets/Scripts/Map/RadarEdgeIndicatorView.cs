using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Mengelola kumpulan indikator arah di tepi minimap untuk maskot di luar viewport.
/// Menggunakan pooling objek UI serta sprite chevron prosedural tanpa GetComponent per-frame.
/// </summary>
public class RadarEdgeIndicatorView
{
    private class Slot
    {
        public GameObject root;
        public RectTransform rootRect;
        public RectTransform arrowRect;
        public Image arrowImage;
        public Text labelText;
        public Image pillBackground;
        public RectTransform pillRect;
        public Button button;
        public Action clickCallback;
        public string lastLabel;
        public bool lastHighlighted;
    }

    private readonly RectTransform container;
    private readonly Font labelFont;
    private readonly List<Slot> pool = new List<Slot>();
    private Sprite chevronSprite;
    private Sprite pillSprite;

    public RadarEdgeIndicatorView(RectTransform container, Font labelFont)
    {
        this.container = container;
        this.labelFont = labelFont;
        chevronSprite = CreateChevronSprite(32);
        pillSprite = CreatePillSprite(32, 32, 10);
    }

    public void HideAll()
    {
        for (int i = 0; i < pool.Count; i++)
        {
            if (pool[i].root != null && pool[i].root.activeSelf)
            {
                pool[i].root.SetActive(false);
            }
        }
    }

    public void UpdateSlot(
        int slotIndex,
        Vector2 directionNormalized,
        float halfExtentX,
        float halfExtentY,
        float marginPixels,
        string displayLabel,
        bool isActiveTarget,
        Action onClicked = null)
    {
        if (container == null || directionNormalized.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Slot slot = EnsureSlot(slotIndex);
        if (slot == null || slot.root == null)
        {
            return;
        }

        slot.clickCallback = onClicked;

        if (!slot.root.activeSelf)
        {
            slot.root.SetActive(true);
        }

        // Proyeksikan vektor arah ke batas viewport aktual (lingkaran di minimap kecil / persegi panjang saat expanded)
        float radiusX = Mathf.Max(24f, halfExtentX - marginPixels);
        float radiusY = Mathf.Max(24f, halfExtentY - marginPixels);

        Vector2 dir = directionNormalized.normalized;
        float posX;
        float posY;

        if (Mathf.Abs(radiusX - radiusY) < 8f)
        {
            float r = Mathf.Min(radiusX, radiusY);
            posX = dir.x * r;
            posY = dir.y * r;
        }
        else
        {
            float tx = Mathf.Abs(dir.x) > 0.0001f ? radiusX / Mathf.Abs(dir.x) : float.MaxValue;
            float ty = Mathf.Abs(dir.y) > 0.0001f ? radiusY / Mathf.Abs(dir.y) : float.MaxValue;
            float t = Mathf.Min(tx, ty);
            posX = dir.x * t;
            posY = dir.y * t;
        }

        slot.rootRect.anchoredPosition = new Vector2(posX, posY);

        float angleDeg = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        slot.arrowRect.localEulerAngles = new Vector3(0f, 0f, angleDeg - 90f);
        slot.arrowRect.anchoredPosition = dir * 13f;

        // Posisi label digeser sedikit ke arah dalam viewport agar tidak terpotong tepi minimap
        slot.pillRect.anchoredPosition = -dir * 16f;

        if (slot.lastLabel != displayLabel)
        {
            slot.labelText.text = displayLabel;
            slot.lastLabel = displayLabel;
        }

        if (slot.lastHighlighted != isActiveTarget)
        {
            slot.lastHighlighted = isActiveTarget;
            slot.arrowImage.color = isActiveTarget
                ? new Color(1f, 0.35f, 0.25f, 1f)
                : new Color(0.22f, 0.78f, 0.98f, 0.95f);
            slot.pillBackground.color = isActiveTarget
                ? new Color(0.68f, 0.12f, 0.12f, 0.9f)
                : new Color(0.06f, 0.1f, 0.18f, 0.85f);
        }
    }

    public void TrimUnusedAfter(int activeCount)
    {
        for (int i = activeCount; i < pool.Count; i++)
        {
            if (pool[i].root != null && pool[i].root.activeSelf)
            {
                pool[i].root.SetActive(false);
            }
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < pool.Count; i++)
        {
            if (pool[i].root != null)
            {
                UnityEngine.Object.Destroy(pool[i].root);
            }
        }
        pool.Clear();

        DestroySpriteAndTexture(chevronSprite);
        chevronSprite = null;

        DestroySpriteAndTexture(pillSprite);
        pillSprite = null;
    }

    private Slot EnsureSlot(int index)
    {
        while (pool.Count <= index)
        {
            pool.Add(CreateSlot(pool.Count));
        }

        return pool[index];
    }

    private Slot CreateSlot(int index)
    {
        GameObject root = new GameObject($"EdgeIndicator_{index}", typeof(RectTransform), typeof(Image), typeof(Button));
        root.layer = 5;
        root.transform.SetParent(container, false);
        RectTransform rootRect = root.GetComponent<RectTransform>();
        rootRect.sizeDelta = new Vector2(88f, 44f);
        rootRect.anchorMin = new Vector2(0.5f, 0.5f);
        rootRect.anchorMax = new Vector2(0.5f, 0.5f);
        rootRect.pivot = new Vector2(0.5f, 0.5f);

        Image hitImage = root.GetComponent<Image>();
        hitImage.color = new Color(0f, 0f, 0f, 0.01f);

        Slot slot = new Slot
        {
            root = root,
            rootRect = rootRect,
            button = root.GetComponent<Button>()
        };
        slot.button.targetGraphic = hitImage;
        slot.button.onClick.AddListener(() => slot.clickCallback?.Invoke());

        GameObject arrowObj = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
        arrowObj.layer = 5;
        arrowObj.transform.SetParent(root.transform, false);
        RectTransform arrowRect = arrowObj.GetComponent<RectTransform>();
        arrowRect.sizeDelta = new Vector2(18f, 18f);
        Image arrowImage = arrowObj.GetComponent<Image>();
        arrowImage.sprite = chevronSprite;
        arrowImage.raycastTarget = false;
        arrowImage.color = new Color(0.22f, 0.78f, 0.98f, 0.95f);

        GameObject pillObj = new GameObject("Pill", typeof(RectTransform), typeof(Image));
        pillObj.layer = 5;
        pillObj.transform.SetParent(root.transform, false);
        RectTransform pillRect = pillObj.GetComponent<RectTransform>();
        pillRect.sizeDelta = new Vector2(96f, 22f);
        Image pillBg = pillObj.GetComponent<Image>();
        pillBg.sprite = pillSprite;
        pillBg.type = Image.Type.Sliced;
        pillBg.raycastTarget = false;
        pillBg.color = new Color(0.06f, 0.1f, 0.18f, 0.85f);

        GameObject textObj = new GameObject("Label", typeof(RectTransform), typeof(Text));
        textObj.layer = 5;
        textObj.transform.SetParent(pillObj.transform, false);
        RectTransform textRect = textObj.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(4f, 1f);
        textRect.offsetMax = new Vector2(-4f, -1f);

        Text labelText = textObj.GetComponent<Text>();
        labelText.font = labelFont;
        labelText.fontSize = 11;
        labelText.fontStyle = FontStyle.Bold;
        labelText.alignment = TextAnchor.MiddleCenter;
        labelText.color = Color.white;
        labelText.horizontalOverflow = HorizontalWrapMode.Wrap;
        labelText.verticalOverflow = VerticalWrapMode.Truncate;
        labelText.resizeTextForBestFit = true;
        labelText.resizeTextMinSize = 8;
        labelText.resizeTextMaxSize = 12;
        labelText.raycastTarget = false;

        slot.arrowRect = arrowRect;
        slot.arrowImage = arrowImage;
        slot.labelText = labelText;
        slot.pillBackground = pillBg;
        slot.pillRect = pillRect;
        return slot;
    }

    private static Sprite CreateChevronSprite(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "RadarEdgeChevronTex",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            float ny = (float)y / (size - 1);
            float halfSpan = Mathf.Lerp(0.42f, 0.02f, ny);
            for (int x = 0; x < size; x++)
            {
                float nx = ((float)x / (size - 1)) - 0.5f;
                bool inside = Mathf.Abs(nx) <= halfSpan && ny >= 0.08f && ny <= 0.94f;
                pixels[y * size + x] = inside ? Color.white : new Color(1f, 1f, 1f, 0f);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false, true);

        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private static Sprite CreatePillSprite(int width, int height, int radius)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "RadarEdgePillTex",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int cx = Mathf.Clamp(x, radius, width - 1 - radius);
                int cy = Mathf.Clamp(y, radius, height - 1 - radius);
                float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                float a = Mathf.Clamp01(radius + 0.5f - d);
                pixels[y * width + x] = new Color(1f, 1f, 1f, a);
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

    private static void DestroySpriteAndTexture(Sprite sprite)
    {
        if (sprite == null)
        {
            return;
        }

        Texture2D tex = sprite.texture;
        UnityEngine.Object.Destroy(sprite);
        if (tex != null)
        {
            UnityEngine.Object.Destroy(tex);
        }
    }
}
