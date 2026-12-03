using Godot;

namespace ModularRender.App.Viewport;

/// <summary>
/// Interactive orbit, pan, and zoom camera controller for the 3D scene viewport.
/// Right-mouse or middle-mouse drag orbits; Shift + drag pans; scroll wheel zooms; F resets view.
/// </summary>
public sealed class OrbitCameraRig
{
    private readonly Camera3D _camera;
    private Vector3 _target = new(0f, 1.0f, 0f);
    private float _yawRadians = 0.25f;
    private float _pitchRadians = 0.22f;
    private float _distance = 3.8f;
    private bool _dragging;
    private bool _panning;

    public OrbitCameraRig(Camera3D camera)
    {
        _camera = camera;
        ApplyTransform();
    }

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
        _target = focusTarget ?? new Vector3(0f, 1.0f, 0f);
        _yawRadians = 0.25f;
        _pitchRadians = 0.22f;
        _distance = 3.8f;
        ApplyTransform();
    }

    public void HandleViewportGuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton mouseButton:
                HandleMouseButton(mouseButton);
                break;

            case InputEventMouseMotion mouseMotion when _dragging:
                HandleMouseMotion(mouseMotion);
                break;

            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.F }:
                ResetView();
                break;
        }
    }

    private void HandleMouseButton(InputEventMouseButton mouseButton)
    {
        if (mouseButton.ButtonIndex is MouseButton.Right or MouseButton.Middle)
        {
            _dragging = mouseButton.Pressed;
            _panning = mouseButton.ShiftPressed;
            return;
        }

        if (!mouseButton.Pressed)
            return;

        if (mouseButton.ButtonIndex == MouseButton.WheelUp)
        {
            _distance = Mathf.Clamp(_distance * 0.9f, 1.2f, 18.0f);
            ApplyTransform();
        }
        else if (mouseButton.ButtonIndex == MouseButton.WheelDown)
        {
            _distance = Mathf.Clamp(_distance * 1.11f, 1.2f, 18.0f);
            ApplyTransform();
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion mouseMotion)
    {
        var rel = mouseMotion.Relative;
        if (_panning || mouseMotion.ShiftPressed)
        {
            var panScale = _distance * 0.0022f;
            var right = _camera.GlobalBasis.X;
            var up = _camera.GlobalBasis.Y;
            _target += (-right * rel.X + up * rel.Y) * panScale;
        }
        else
        {
            _yawRadians -= rel.X * 0.007f;
            _pitchRadians = Mathf.Clamp(_pitchRadians + rel.Y * 0.007f, -0.35f, 1.35f);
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
