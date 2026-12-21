using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Pengontrol tap maskot terpusat berbasis raycast non-alokasi dan deteksi tap-on-end.
/// Menggantikan polling Update per-maskot agar drag layar, multi-touch zoom, dan UI overlay
/// tidak memicu interaksi maskot secara tidak sengaja.
/// </summary>
public class MascotTapController : MonoBehaviour
{
    private const int MaxRaycastHits = 8;

    [Header("Konfigurasi Raycast & Tap")]
    [SerializeField] private float maxRayDistance = 120f;
    [SerializeField] private float defaultDragThresholdPixels = 28f;

    private readonly RaycastHit[] hitBuffer = new RaycastHit[MaxRaycastHits];
    private readonly List<RaycastResult> uiRaycastBuffer = new List<RaycastResult>();

    private Camera cachedCamera;
    private int mascotLayerMask = -1;
    private int fallbackLayerMask;

    private bool trackingTouch;
    private int activeFingerId = -1;
    private Vector2 touchDownPos;
    private bool touchStartedOverUI;

    private bool trackingMouse;
    private Vector2 mouseDownPos;
    private bool mouseStartedOverUI;

    private void Awake()
    {
        int mascotLayer = LayerMask.NameToLayer("Mascot");
        mascotLayerMask = mascotLayer >= 0 ? (1 << mascotLayer) : -1;
        // Abaikan layer Ignore Raycast (2) dan UI (5)
        fallbackLayerMask = ~((1 << 2) | (1 << 5));
    }

    private void Update()
    {
        HandleTouchInput();
        HandleMouseFallbackInput();
    }

    private float GetDragThresholdSqr()
    {
        float pixels = Screen.dpi > 0f
            ? Mathf.Max(defaultDragThresholdPixels, Screen.dpi * 0.14f)
            : defaultDragThresholdPixels;
        return pixels * pixels;
    }

    private Camera GetActiveCamera()
    {
        if (cachedCamera != null && cachedCamera.isActiveAndEnabled)
        {
            return cachedCamera;
        }

        cachedCamera = Camera.main;
        if (cachedCamera != null)
        {
            return cachedCamera;
        }

        Camera[] cameras = FindObjectsOfType<Camera>();
        for (int i = 0; i < cameras.Length; i++)
        {
            if (cameras[i] != null && cameras[i].isActiveAndEnabled)
            {
                cachedCamera = cameras[i];
                break;
            }
        }

        return cachedCamera;
    }

    private void HandleTouchInput()
    {
        if (Input.touchCount == 0)
        {
            trackingTouch = false;
            activeFingerId = -1;
            return;
        }

        // Batalkan deteksi tap saat multi-touch (misalnya pinch-to-zoom minimap)
        if (Input.touchCount > 1)
        {
            trackingTouch = false;
            activeFingerId = -1;
            return;
        }

        Touch touch = Input.GetTouch(0);
        if (touch.phase == TouchPhase.Began)
        {
            activeFingerId = touch.fingerId;
            touchDownPos = touch.position;
            touchStartedOverUI = IsPointerOverBlockingUI(touch.fingerId, touch.position);
            trackingTouch = !touchStartedOverUI;
            return;
        }

        if (!trackingTouch || touch.fingerId != activeFingerId)
        {
            return;
        }

        if (touch.phase == TouchPhase.Moved)
        {
            if ((touch.position - touchDownPos).sqrMagnitude > GetDragThresholdSqr())
            {
                trackingTouch = false;
            }
        }
        else if (touch.phase == TouchPhase.Canceled)
        {
            trackingTouch = false;
            activeFingerId = -1;
        }
        else if (touch.phase == TouchPhase.Ended)
        {
            bool releasedWithinThreshold = (touch.position - touchDownPos).sqrMagnitude <= GetDragThresholdSqr();
            bool releasedOverUI = IsPointerOverBlockingUI(touch.fingerId, touch.position);
            trackingTouch = false;
            activeFingerId = -1;

            if (releasedWithinThreshold && !touchStartedOverUI && !releasedOverUI)
            {
                TryTriggerMascotAtScreenPoint(touch.position);
            }
        }
    }

    private void HandleMouseFallbackInput()
    {
        if (Input.touchCount > 0)
        {
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            Vector2 pos = Input.mousePosition;
            mouseDownPos = pos;
            mouseStartedOverUI = IsPointerOverBlockingUI(-1, pos);
            trackingMouse = !mouseStartedOverUI;
        }
        else if (trackingMouse && Input.GetMouseButtonUp(0))
        {
            Vector2 pos = Input.mousePosition;
            bool releasedWithinThreshold = (pos - mouseDownPos).sqrMagnitude <= GetDragThresholdSqr();
            bool releasedOverUI = IsPointerOverBlockingUI(-1, pos);
            trackingMouse = false;

            if (releasedWithinThreshold && !mouseStartedOverUI && !releasedOverUI)
            {
                TryTriggerMascotAtScreenPoint(pos);
            }
        }
    }

    private bool IsPointerOverBlockingUI(int pointerId, Vector2 screenPos)
    {
        if (NavigationPickerUI.Instance != null && NavigationPickerUI.Instance.IsModalOpen)
        {
            return true;
        }

        if (OSMMinimapManager.Instance != null && OSMMinimapManager.Instance.IsExpanded)
        {
            return true;
        }

        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            return false;
        }

        if (pointerId >= 0 && eventSystem.IsPointerOverGameObject(pointerId))
        {
            return true;
        }

        if (pointerId < 0 && eventSystem.IsPointerOverGameObject())
        {
            return true;
        }

        PointerEventData pointerData = new PointerEventData(eventSystem)
        {
            position = screenPos
        };
        uiRaycastBuffer.Clear();
        eventSystem.RaycastAll(pointerData, uiRaycastBuffer);
        for (int i = 0; i < uiRaycastBuffer.Count; i++)
        {
            GameObject hitObj = uiRaycastBuffer[i].gameObject;
            if (hitObj != null && hitObj.activeInHierarchy)
            {
                return true;
            }
        }

        return false;
    }

    private void TryTriggerMascotAtScreenPoint(Vector2 screenPoint)
    {
        Camera cam = GetActiveCamera();
        if (cam == null)
        {
            return;
        }

        Ray ray = cam.ScreenPointToRay(screenPoint);
        ObjectInteractable hitInteractable = RaycastNearestMascot(ray);
        if (hitInteractable != null)
        {
            hitInteractable.Interact();
        }
        else if (InfoPanelUI.Instance != null && InfoPanelUI.Instance.IsVisible)
        {
            InfoPanelUI.Instance.HideInfo();
        }
    }

    private ObjectInteractable RaycastNearestMascot(Ray ray)
    {
        ObjectInteractable match = null;
        if (mascotLayerMask > 0)
        {
            match = FindNearestInteractable(ray, mascotLayerMask);
        }

        if (match == null)
        {
            match = FindNearestInteractable(ray, fallbackLayerMask);
        }

        return match;
    }

    private ObjectInteractable FindNearestInteractable(Ray ray, int mask)
    {
        int count = Physics.RaycastNonAlloc(ray, hitBuffer, maxRayDistance, mask, QueryTriggerInteraction.Collide);
        if (count <= 0)
        {
            return null;
        }

        float closestDist = float.MaxValue;
        ObjectInteractable closestInteractable = null;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hitBuffer[i];
            if (hit.collider == null || hit.distance >= closestDist)
            {
                continue;
            }

            ObjectInteractable interactable = hit.collider.GetComponentInParent<ObjectInteractable>();
            if (interactable == null)
            {
                interactable = hit.collider.GetComponentInChildren<ObjectInteractable>();
            }

            if (interactable != null && interactable.isActiveAndEnabled)
            {
                closestDist = hit.distance;
                closestInteractable = interactable;
            }
        }

        return closestInteractable;
    }
}
