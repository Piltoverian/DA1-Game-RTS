using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Entities;

public class CameraScript : MonoBehaviour
{
    [SerializeField] InputAction move;
    [SerializeField, Min(1)] private float panSpeed = 65f;
    [SerializeField, Min(1)] private float fastPanMultiplier = 1.8f;
    [SerializeField, Min(0)] private float boundaryMarginCells = 2;
    private World cameraWorld;
    private EntityQuery grids;
    private bool dragging;
    private Vector2 previousPointer;
    public bool IsDragging => dragging;
    private void OnEnable() { move?.Enable(); dragging = false; }
    private void OnDisable()
    {
        move?.Disable(); dragging = false;
        if (cameraWorld != null && cameraWorld.IsCreated) grids.Dispose();
        cameraWorld = null;
    }
    void Update()
    {
        if (!Application.isFocused || ModernHud.BlocksInput || HudSystemMenu.IsOpen || PlayableSessionController.BlocksInput || GameplayInputGate.IsEditingText)
        { dragging = false; return; }
        var view = Camera.main; if (!view) return;
        var keyboard = Keyboard.current;
        var input = move != null ? move.ReadValue<Vector2>() : Vector2.zero;
        if (keyboard != null)
            input += new Vector2((keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.leftArrowKey.isPressed ? 1 : 0),
                (keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.downArrowKey.isPressed ? 1 : 0));
        input = Vector2.ClampMagnitude(input, 1);
        bool fast = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
        var mouse = Mouse.current;
        Navigate(view, input, fast, mouse != null && mouse.middleButton.wasPressedThisFrame,
            mouse != null && mouse.middleButton.isPressed, mouse != null ? mouse.position.ReadValue() : Vector2.zero, Time.unscaledDeltaTime);
    }
    internal void Navigate(Camera view, Vector2 input, bool fast, bool middlePressed, bool middleHeld, Vector2 pointer, float deltaTime)
    {
        input = Vector2.ClampMagnitude(input, 1);
        Vector3 right = Vector3.ProjectOnPlane(view.transform.right, Vector3.up).normalized;
        Vector3 up = Vector3.ProjectOnPlane(view.transform.up, Vector3.up).normalized;
        float zoomScale = view.orthographic ? Mathf.Clamp(view.orthographicSize / 23f, .4f, 2.5f) : 1;
        transform.position += (right * input.x + up * input.y) * deltaTime * panSpeed * zoomScale * (fast ? fastPanMultiplier : 1);
        // Middle-button capture survives crossing the HUD, independent of selection.
        if (middlePressed) { dragging = true; previousPointer = pointer; }
        if (!middleHeld) dragging = false;
        if (dragging)
        {
            var plane = new Plane(Vector3.up, Vector3.zero);
            var from = view.ScreenPointToRay(previousPointer); var to = view.ScreenPointToRay(pointer);
            if (plane.Raycast(from, out float a) && plane.Raycast(to, out float b)) transform.position += from.GetPoint(a) - to.GetPoint(b);
            previousPointer = pointer;
        }
        ClampToBattlefield(view);
    }
    // Constrain the focus instead of shrinking the navigable area by viewport size.
    public static Vector3 ConstrainFocus(Vector3 focus, GridComponent grid, float marginCells)
    {
        float margin = Mathf.Max(0, marginCells) * grid.cellsize;
        focus.x = Mathf.Clamp(focus.x, grid.origin.x - margin, grid.origin.x + grid.width * grid.cellsize + margin);
        focus.z = Mathf.Clamp(focus.z, grid.origin.z - margin, grid.origin.z + grid.height * grid.cellsize + margin);
        return focus;
    }
    private void ClampToBattlefield(Camera view)
    {
        var current = World.DefaultGameObjectInjectionWorld;
        if (cameraWorld != current)
        {
            if (cameraWorld != null && cameraWorld.IsCreated) grids.Dispose();
            cameraWorld = current;
            if (cameraWorld != null && cameraWorld.IsCreated) grids = cameraWorld.EntityManager.CreateEntityQuery(typeof(GridComponent));
        }
        if (cameraWorld == null || !cameraWorld.IsCreated || grids.CalculateEntityCount() != 1) return;
        var grid = grids.GetSingleton<GridComponent>(); if (!grid.initialized || grid.cellsize <= 0 || grid.width <= 0 || grid.height <= 0) return;
        var ray = view.ViewportPointToRay(new Vector3(.5f, .5f, 0));
        if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance)) return;
        var focus = ray.GetPoint(distance);
        transform.position += ConstrainFocus(focus, grid, boundaryMarginCells) - focus;
    }
}
