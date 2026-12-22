using System;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Interactive orbit, pan, and zoom camera controller for the 3D scene viewport,
/// also supporting deterministic Timeline / Director Assist camera evaluation with seamless
/// handoff when the user manually orbits in the viewport.
/// </summary>
public sealed class OrbitCameraRig
{
    private readonly Camera3D _camera;
    private Vector3 _target = new(0f, 1.0f, 0f);
    private float _yawRadians = 0.25f;
    private float _pitchRadians = 0.22f;
    private float _distance = 3.8f;
    private float _orbitSensitivity = 1.0f;
    private bool _dragging;
    private bool _panning;
    private bool _rmbPressPending;
    private bool _rmbMovedBeyondThreshold;
    private Vector2 _rmbPressPosition;

    private const float MinOrbitDistance = 0.25f;
    private const float MaxOrbitDistance = 300.0f;
    private const float RmbDragThresholdPx = 5.0f;

    public OrbitCameraRig(Camera3D camera)
    {
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        if (_camera.Far < 4000f)
            _camera.Far = 4000f;
        ApplyTransform();
    }

    public event Action? ManualInteractionStarted;

    /// <summary>
    /// Fired when the user performs a clean right-click (press + release without orbiting/dragging)
    /// inside the 3D viewport, passing the local viewport cursor coordinates.
    /// </summary>
    public event Action<Vector2>? RightClicked;

    public Camera3D Camera => _camera;

    public float OrbitSensitivity
    {
        get => _orbitSensitivity;
        set => _orbitSensitivity = float.IsFinite(value) ? Math.Clamp(value, 0.25f, 3.0f) : 1.0f;
    }

    public bool InvertOrbitY { get; set; }

    public Vector3 Target
    {
        get => _target;
        set
        {
            _target = value;
            ApplyTransform();
        }
    }

    public void ResetView(Vector3? focusTarget = null)
    {
        _dragging = false;
        _panning = false;
        _rmbPressPending = false;
        _rmbMovedBeyondThreshold = false;
        _target = focusTarget ?? new Vector3(0f, 1.0f, 0f);
        _yawRadians = 0.25f;
        _pitchRadians = 0.22f;
        _distance = 3.8f;
        _camera.Fov = 50f;
        ApplyTransform();
    }

    /// <summary>
    /// Applies an evaluated Timeline / Director Assist camera pose directly to the <see cref="Camera3D"/>.
    /// </summary>
    public void ApplyEvaluatedCamera(EvaluatedCameraState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var pos = new Vector3(state.Position.X, state.Position.Y, state.Position.Z);
        var target = new Vector3(state.LookAtTarget.X, state.LookAtTarget.Y, state.LookAtTarget.Z);
        if ((target - pos).LengthSquared() < 1e-6f)
            target = pos + new Vector3(0f, 0f, -1f);

        _target = target;
        _camera.Fov = Mathf.Clamp(state.FovDegrees, 10f, 140f);
        _camera.LookAtFromPosition(pos, target, Vector3.Up);

        if (MathF.Abs(state.RollDegrees) > 0.001f)
            _camera.RotateObjectLocal(Vector3.Forward, Mathf.DegToRad(state.RollDegrees));
    }

    /// <summary>
    /// Synchronizes orbit spherical coordinates from the camera's current transform so switching
    /// from Timeline Camera to Free Orbit has zero visual jump.
    /// </summary>
    public void SyncFromCamera(Vector3? focusTarget = null)
    {
        var camPos = _camera.GlobalPosition;
        var pivot = focusTarget ?? _target;
        var offset = camPos - pivot;
        var dist = offset.Length();

        if (dist < 0.35f)
        {
            pivot = camPos + (-_camera.GlobalBasis.Z * 3.0f);
            offset = camPos - pivot;
            dist = offset.Length();
        }

        _target = pivot;
        _distance = Mathf.Clamp(dist, MinOrbitDistance, MaxOrbitDistance);
        _pitchRadians = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(offset.Y / Mathf.Max(0.001f, dist), -0.99f, 0.99f)), -0.45f, 1.35f);
        _yawRadians = Mathf.Atan2(offset.X, offset.Z);
    }

    public Func<ModularRender.Core.Settings.KeyboardShortcutMap>? ShortcutMapProvider { get; set; }

    public void HandleViewportGuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton mouseButton:
                HandleMouseButton(mouseButton);
                break;

            case InputEventMouseMotion mouseMotion when _dragging || _rmbPressPending:
                if (!_dragging && _rmbPressPending)
                {
                    if (mouseMotion.Position.DistanceTo(_rmbPressPosition) < RmbDragThresholdPx)
                        return;

                    _rmbMovedBeyondThreshold = true;
                    _dragging = true;
                    ManualInteractionStarted?.Invoke();
                }

                HandleMouseMotion(mouseMotion);
                break;

            case InputEventKey { Pressed: true, Echo: false } keyEvent:
                if (ModularRender.App.UI.GodotKeyBindingHelper.TryFromKeyEvent(keyEvent, out var chord))
                {
                    var shortcuts = ShortcutMapProvider?.Invoke() ?? ModularRender.Core.Settings.KeyboardShortcutMap.Default;
                    if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.ViewportResetOrbit, chord))
                    {
                        ManualInteractionStarted?.Invoke();
                        ResetView();
                    }
                }
                break;
        }
    }

    private void HandleMouseButton(InputEventMouseButton mouseButton)
    {
        if (mouseButton.ButtonIndex == MouseButton.Middle)
        {
            if (mouseButton.Pressed && !_dragging)
                ManualInteractionStarted?.Invoke();

            _dragging = mouseButton.Pressed;
            _panning = mouseButton.ShiftPressed;
            return;
        }

        if (mouseButton.ButtonIndex == MouseButton.Right)
        {
            if (mouseButton.Pressed)
            {
                _rmbPressPending = true;
                _rmbMovedBeyondThreshold = false;
                _rmbPressPosition = mouseButton.Position;
                _panning = mouseButton.ShiftPressed;
                _dragging = false;
            }
            else
            {
                var wasCleanClick = _rmbPressPending && !_rmbMovedBeyondThreshold;
                _rmbPressPending = false;
                _rmbMovedBeyondThreshold = false;
                _dragging = false;
                _panning = false;

                if (wasCleanClick)
                    RightClicked?.Invoke(mouseButton.Position);
            }

            return;
        }

        if (!mouseButton.Pressed)
            return;

        if (mouseButton.ButtonIndex == MouseButton.WheelUp)
        {
            ManualInteractionStarted?.Invoke();
            _distance = Mathf.Clamp(_distance * 0.88f, MinOrbitDistance, MaxOrbitDistance);
            ApplyTransform();
        }
        else if (mouseButton.ButtonIndex == MouseButton.WheelDown)
        {
            ManualInteractionStarted?.Invoke();
            _distance = Mathf.Clamp(_distance * 1.14f, MinOrbitDistance, MaxOrbitDistance);
            ApplyTransform();
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion mouseMotion)
    {
        var rel = mouseMotion.Relative;
        var sens = _orbitSensitivity;
        if (_panning || mouseMotion.ShiftPressed)
        {
            var panScale = _distance * 0.0022f * sens;
            var right = _camera.GlobalBasis.X;
            var up = _camera.GlobalBasis.Y;
            _target += (-right * rel.X + up * rel.Y) * panScale;
        }
        else
        {
            var ySign = InvertOrbitY ? -1f : 1f;
            _yawRadians -= rel.X * 0.007f * sens;
            _pitchRadians = Mathf.Clamp(_pitchRadians + (rel.Y * 0.007f * sens * ySign), -0.45f, 1.35f);
        }

        ApplyTransform();
    }

    private void ApplyTransform()
    {
        var cosPitch = Mathf.Cos(_pitchRadians);
        var offset = new Vector3(
            Mathf.Sin(_yawRadians) * cosPitch,
            Mathf.Sin(_pitchRadians),
            Mathf.Cos(_yawRadians) * cosPitch) * _distance;

        _camera.LookAtFromPosition(_target + offset, _target, Vector3.Up);
    }
}
