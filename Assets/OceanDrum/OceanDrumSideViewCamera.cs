using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

internal sealed class OceanDrumSideViewCamera : MonoBehaviour
{
    private Vector3 originalPosition;
    private Quaternion originalRotation;
    private Vector3 pivot;
    private Vector2 previousPointer;
    private bool wasDragging;
    private float originalDistance;
    private float distance;
    private float yaw;
    private float pitch;
    private OceanDrumProjectionMapper mapper;
    private CursorLockMode previousLock;
    private bool previousCursorVisible;
    private float flightSpeed = 7f;
    [System.Serializable]
    private sealed class SavedView
    {
        public Vector3 position;
        public float yaw, pitch, distance;
    }

    private string viewKey;
    private bool viewChanged;
    private float saveAfter;
    internal bool IsFlying { get; private set; }

    private void Start() => mapper = GetComponent<OceanDrumProjectionMapper>();

    internal void Initialize(float waterHeight)
    {
        originalPosition = transform.position;
        originalRotation = transform.rotation;
        var plane = new Plane(Vector3.up, new Vector3(0f, waterHeight, 0f));
        var ray = new Ray(originalPosition, transform.forward);
        originalDistance = plane.Raycast(ray, out float hit) && hit <= 80f ? hit : 24f;
        viewKey = "OceanDrum.View.v1." + gameObject.scene.name +
            (OceanDrumProjectionMapper.RightWallOnly ? ".Right" : ".Main");
        RestoreOriginal();
        if (!PlayerPrefs.HasKey(viewKey)) return;
        SavedView view;
        try { view = JsonUtility.FromJson<SavedView>(PlayerPrefs.GetString(viewKey)); }
        catch (System.ArgumentException) { return; }
        if (view == null || !float.IsFinite(view.position.sqrMagnitude) ||
            !float.IsFinite(view.yaw) || !float.IsFinite(view.pitch) ||
            !float.IsFinite(view.distance) || view.distance <= 0f || view.distance > 80f) return;
        yaw = view.yaw;
        pitch = view.pitch;
        distance = view.distance;
        transform.SetPositionAndRotation(view.position, Quaternion.Euler(pitch, yaw, 0f));
        pivot = transform.position + transform.forward * distance;
    }

    private void MarkChanged()
    {
        viewChanged = true;
        saveAfter = Time.unscaledTime + .5f;
    }

    private void SaveView()
    {
        if (!viewChanged) return;
        var view = new SavedView { position = transform.position, yaw = yaw, pitch = pitch, distance = distance };
        PlayerPrefs.SetString(viewKey, JsonUtility.ToJson(view));
        PlayerPrefs.Save();
        viewChanged = false;
    }

    private void Update()
    {
        if (viewChanged && Time.unscaledTime >= saveAfter) SaveView();
        if (mapper && mapper.IsCalibrating)
        {
            StopFlying();
            wasDragging = false;
            return;
        }
#if ENABLE_INPUT_SYSTEM
        var key = Keyboard.current;
        if (key?.rKey.wasPressedThisFrame == true) ResetView();
        if (key?.fKey.wasPressedThisFrame == true) ToggleFlight();
        var mouse = Mouse.current;
        if (mouse == null) return;
        float scroll = mouse.scroll.ReadValue().y;
        if (IsFlying && key != null)
        {
            Fly(mouse.delta.ReadValue(), scroll, new Vector3(Axis(key.dKey.isPressed, key.aKey.isPressed),
                Axis(key.spaceKey.isPressed, key.shiftKey.isPressed), Axis(key.wKey.isPressed, key.sKey.isPressed)), key.ctrlKey.isPressed);
        }
        else MoveView(mouse.position.ReadValue(), mouse.rightButton.isPressed, scroll);
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.R)) ResetView();
        if (Input.GetKeyDown(KeyCode.F)) ToggleFlight();
        if (IsFlying)
        {
            var look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
            bool down = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool fast = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            Fly(look, Input.mouseScrollDelta.y, new Vector3(Axis(Input.GetKey(KeyCode.D), Input.GetKey(KeyCode.A)),
                Axis(Input.GetKey(KeyCode.Space), down), Axis(Input.GetKey(KeyCode.W), Input.GetKey(KeyCode.S))), fast);
        }
        else MoveView(Input.mousePosition, Input.GetMouseButton(1), Input.mouseScrollDelta.y);
#endif
    }

    private static float Axis(bool positive, bool negative) => (positive ? 1f : 0f) - (negative ? 1f : 0f);

    private void Fly(Vector2 look, float scroll, Vector3 move, bool fast)
    {
        yaw = Mathf.Repeat(yaw + look.x * .16f, 360f);
        pitch = Mathf.Clamp(pitch - look.y * .16f, -89f, 89f);
        if (!Mathf.Approximately(scroll, 0f))
            flightSpeed = Mathf.Clamp(flightSpeed * (scroll > 0f ? 1.2f : 1f / 1.2f), 1f, 30f);
        Vector3 delta = Quaternion.Euler(0f, yaw, 0f) * Vector3.ClampMagnitude(move, 1f);
        delta *= flightSpeed * (fast ? 2.5f : 1f) * Mathf.Min(.05f, Time.unscaledDeltaTime);
        transform.SetPositionAndRotation(transform.position + delta, Quaternion.Euler(pitch, yaw, 0f));
        if (look != Vector2.zero || delta != Vector3.zero) MarkChanged();
    }

    private void ToggleFlight()
    {
        if (IsFlying)
        {
            StopFlying();
            return;
        }
        previousLock = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        IsFlying = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    internal void StopFlying()
    {
        if (!IsFlying) return;
        IsFlying = false;
        Cursor.lockState = previousLock;
        Cursor.visible = previousCursorVisible;
        pivot = transform.position + transform.forward * distance;
        wasDragging = false;
    }

    private void OnDisable()
    {
        StopFlying();
        SaveView();
    }

    private void OnApplicationQuit() => SaveView();

    private void OnApplicationFocus(bool focused)
    {
        if (!focused)
        {
            StopFlying();
            SaveView();
        }
    }

    private void MoveView(Vector2 pointer, bool dragging, float scroll)
    {
        Vector2 drag = dragging && wasDragging ? pointer - previousPointer : Vector2.zero;
        previousPointer = pointer;
        wasDragging = dragging;
        if (drag == Vector2.zero && Mathf.Approximately(scroll, 0f)) return;

        yaw = Mathf.Repeat(yaw + drag.x * .18f, 360f);
        pitch = Mathf.Clamp(pitch + drag.y * .18f, 4f, 85f);
        if (!Mathf.Approximately(scroll, 0f))
            distance = Mathf.Clamp(distance * (scroll > 0f ? .9f : 1f / .9f), 7f, 55f);

        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(pivot - rotation * Vector3.forward * distance, rotation);
        MarkChanged();
    }

    private void ResetView()
    {
        RestoreOriginal();
        viewChanged = false;
        PlayerPrefs.DeleteKey(viewKey);
        PlayerPrefs.Save();
    }

    private void RestoreOriginal()
    {
        StopFlying();
        var originalAngles = originalRotation.eulerAngles;
        pitch = originalAngles.x;
        yaw = originalAngles.y;
        distance = originalDistance;
        pivot = originalPosition + originalRotation * Vector3.forward * distance;
        wasDragging = false;
        transform.SetPositionAndRotation(originalPosition, originalRotation);
    }
}
