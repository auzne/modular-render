"""Modular Render: Probe Blender version and available Cycles GPU backends."""

import json

import bpy

CAPABILITIES_MARKER_PREFIX = "[MR_CYCLES_CAPS]"
SUPPORTED_BACKENDS = ("OPTIX", "CUDA", "HIP", "ONEAPI", "METAL")


def main() -> None:
    result: dict[str, object] = {
        "version": "Blender " + bpy.app.version_string,
        "backends": {},
    }
    backends: dict[str, list[str]] = {}
    try:
        addon = bpy.context.preferences.addons.get("cycles")
        if addon is not None:
            prefs = addon.preferences
            for backend in SUPPORTED_BACKENDS:
                try:
                    prefs.compute_device_type = backend
                    if hasattr(prefs, "refresh_devices"):
                        prefs.refresh_devices()
                    prefs.get_devices()
                    devs = (
                        prefs.get_devices_for_type(backend)
                        if hasattr(prefs, "get_devices_for_type")
                        else prefs.devices
                    )
                    names = [
                        d.name
                        for d in devs
                        if getattr(d, "type", "CPU") == backend
                    ]
                    if not names:
                        names = [
                            d.name
                            for d in prefs.devices
                            if getattr(d, "type", "CPU") == backend
                        ]
                    if names:
                        backends[backend] = names
                except Exception:
                    continue
    except Exception:
        pass

    result["backends"] = backends
    print(f"{CAPABILITIES_MARKER_PREFIX} {json.dumps(result)}", flush=True)


if __name__ == "__main__":
    main()
