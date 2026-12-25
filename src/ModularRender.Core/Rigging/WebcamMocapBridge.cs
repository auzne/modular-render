using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Input source mode for <see cref="WebcamMocapBridge"/>.
/// </summary>
public enum WebcamMocapSourceMode
{
    LiveWebcam = 0,
    VideoFile = 1,
    PoseJsonFile = 2
}

/// <summary>
/// Diagnostic probe result for the optional Python + OpenCV + MediaPipe capture backend.
/// </summary>
public sealed record WebcamMocapEnvironmentStatus(
    bool IsReady,
    string? PythonExecutable,
    string? PythonVersion,
    bool HasOpenCv,
    bool HasMediaPipe,
    string Message);

/// <summary>
/// Progress update emitted by the Python pose-capture helper during webcam or video recording.
/// </summary>
public sealed record WebcamMocapProgress(
    int CapturedFrames,
    int TotalFrames,
    float ElapsedSeconds,
    bool IsFinished,
    string? OutputJsonPath,
    string? StatusMessage);

/// <summary>
/// Request parameters for capturing 3D poses from a webcam or video file and converting them into a <c>.bvh</c> clip.
/// </summary>
public sealed record WebcamMocapCaptureRequest(
    WebcamMocapSourceMode SourceMode,
    string OutputBvhPath,
    string ClipName,
    int CameraIndex = 0,
    string? VideoOrJsonFilePath = null,
    float MaxDurationSeconds = 15f,
    WebcamPoseConversionOptions? ConversionOptions = null,
    string? PythonExecutableOverride = null,
    bool ShowPreviewWindow = true);

/// <summary>
/// Outcome of a webcam/video/JSON pose-to-BVH capture run.
/// </summary>
public sealed record WebcamMocapCaptureResult(
    bool IsSuccess,
    string? OutputBvhPath,
    BvhMotionDocument? Document,
    int CapturedFrames,
    string Message);

/// <summary>
/// Optional Python + OpenCV + MediaPipe process bridge for recording 3D body poses from a live webcam
/// or extracting 3D poses from an existing video file, followed by pure-C# <see cref="WebcamPoseSolver"/>
/// conversion to a portable <c>.bvh</c> motion capture file.
/// </summary>
public static class WebcamMocapBridge
{
    public const string InstallCommandHint = "pip install opencv-python mediapipe";

    /// <summary>
    /// Probes available Python interpreters for <c>cv2</c> (OpenCV) and <c>mediapipe</c>.
    /// </summary>
    public static WebcamMocapEnvironmentStatus ProbeEnvironment(string? pythonOverride = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(pythonOverride))
            candidates.Add(pythonOverride.Trim());

        if (OperatingSystem.IsWindows())
        {
            candidates.Add("python");
            candidates.Add("py");
            candidates.Add("python3");
        }
        else
        {
            candidates.Add("python3");
            candidates.Add("python");
        }

        string? foundPython = null;
        string? foundVersion = null;
        var hasCv2 = false;
        var hasMp = false;

        const string probeCode =
            "import sys, importlib.util; " +
            "print('PYVER:' + '.'.join(map(str, sys.version_info[:3]))); " +
            "print('CV2:' + ('1' if importlib.util.find_spec('cv2') else '0')); " +
            "print('MP:' + ('1' if importlib.util.find_spec('mediapipe') else '0'))";

        foreach (var candidate in candidates)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = candidate,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(probeCode);

                using var proc = Process.Start(psi);
                if (proc is null)
                    continue;

                proc.ErrorDataReceived += (_, _) => { };
                proc.BeginErrorReadLine();

                var stdout = proc.StandardOutput.ReadToEnd();
                if (!proc.WaitForExit(4000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch (Exception) { }
                    continue;
                }

                if (proc.ExitCode != 0)
                    continue;

                foundPython = candidate;
                foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("PYVER:", StringComparison.Ordinal))
                        foundVersion = line["PYVER:".Length..].Trim();
                    else if (line.StartsWith("CV2:", StringComparison.Ordinal))
                        hasCv2 = line["CV2:".Length..].Trim() == "1";
                    else if (line.StartsWith("MP:", StringComparison.Ordinal))
                        hasMp = line["MP:".Length..].Trim() == "1";
                }

                if (hasCv2 && hasMp)
                {
                    return new WebcamMocapEnvironmentStatus(
                        IsReady: true,
                        PythonExecutable: foundPython,
                        PythonVersion: foundVersion,
                        HasOpenCv: true,
                        HasMediaPipe: true,
                        Message: $"Python {foundVersion ?? "?"} ({foundPython}) + OpenCV + MediaPipe ready.");
                }
            }
            catch
            {
                // Try next candidate.
            }
        }

        if (foundPython is not null)
        {
            var missing = new List<string>(2);
            if (!hasCv2) missing.Add("opencv-python");
            if (!hasMp) missing.Add("mediapipe");
            return new WebcamMocapEnvironmentStatus(
                IsReady: false,
                PythonExecutable: foundPython,
                PythonVersion: foundVersion,
                HasOpenCv: hasCv2,
                HasMediaPipe: hasMp,
                Message: $"Python {foundVersion ?? "?"} found, but missing {string.Join(" & ", missing)}. Install with: {InstallCommandHint}");
        }

        return new WebcamMocapEnvironmentStatus(
            IsReady: false,
            PythonExecutable: null,
            PythonVersion: null,
            HasOpenCv: false,
            HasMediaPipe: false,
            Message: $"Python 3 with OpenCV & MediaPipe not found. Install Python 3 and run: {InstallCommandHint} (or import a .mrpose.json directly without Python).");
    }

    /// <summary>
    /// Parses one stdout line emitted by <see cref="BuildCaptureScript"/> into a <see cref="WebcamMocapProgress"/>.
    /// </summary>
    public static bool TryParseProgressLine(string? line, out WebcamMocapProgress progress)
    {
        progress = new WebcamMocapProgress(0, 0, 0f, false, null, null);
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var trimmed = line.Trim();
        if (trimmed.StartsWith("[MR_MOCAP_FRAME]", StringComparison.Ordinal))
        {
            var parts = trimmed["[MR_MOCAP_FRAME]".Length..].Trim()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var frac = parts[0].Split('/');
                if (int.TryParse(frac[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var captured))
                {
                    var total = frac.Length >= 2 &&
                                int.TryParse(frac[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)
                        ? t
                        : 0;
                    _ = float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var elapsed);
                    progress = new WebcamMocapProgress(captured, total, elapsed, false, null, null);
                    return true;
                }
            }
        }
        else if (trimmed.StartsWith("[MR_MOCAP_DONE]", StringComparison.Ordinal))
        {
            var rest = trimmed["[MR_MOCAP_DONE]".Length..].Trim();
            var spaceIdx = rest.IndexOf(' ');
            var countStr = spaceIdx > 0 ? rest[..spaceIdx] : rest;
            var pathStr = spaceIdx > 0 ? rest[(spaceIdx + 1)..].Trim() : null;
            _ = int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count);
            progress = new WebcamMocapProgress(count, count, 0f, true, pathStr, "Pose extraction complete.");
            return true;
        }
        else if (trimmed.StartsWith("[MR_MOCAP_INFO]", StringComparison.Ordinal))
        {
            var msg = trimmed["[MR_MOCAP_INFO]".Length..].Trim();
            progress = new WebcamMocapProgress(0, 0, 0f, false, null, msg);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Converts a <c>.mrpose.json</c> file directly into a <c>.bvh</c> file using pure C# (no Python required).
    /// </summary>
    public static WebcamMocapCaptureResult ConvertPoseJsonToBvhFile(
        string poseJsonPath,
        string outputBvhPath,
        WebcamPoseConversionOptions? options = null,
        string? clipName = null)
    {
        try
        {
            var seq = WebcamPoseSolver.LoadPoseJsonFile(poseJsonPath);
            var doc = WebcamPoseSolver.ConvertToBvh(seq, options, clipName);
            BvhMotionWriter.WriteToFile(doc, outputBvhPath);
            return new WebcamMocapCaptureResult(
                IsSuccess: true,
                OutputBvhPath: Path.GetFullPath(outputBvhPath),
                Document: doc,
                CapturedFrames: doc.FrameCount,
                Message: $"Converted {doc.FrameCount} pose frames ({doc.DurationSeconds:0.00}s) to BVH.");
        }
        catch (Exception ex)
        {
            return new WebcamMocapCaptureResult(
                IsSuccess: false,
                OutputBvhPath: null,
                Document: null,
                CapturedFrames: 0,
                Message: ex.Message);
        }
    }

    /// <summary>
    /// Runs the requested pose capture (Live Webcam, Video File, or direct Pose JSON) asynchronously and writes
    /// a standard <c>.bvh</c> file to <see cref="WebcamMocapCaptureRequest.OutputBvhPath"/>.
    /// </summary>
    public static async Task<WebcamMocapCaptureResult> CaptureToBvhAsync(
        WebcamMocapCaptureRequest request,
        Action<WebcamMocapProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var options = request.ConversionOptions ?? new WebcamPoseConversionOptions();
        if (request.SourceMode == WebcamMocapSourceMode.PoseJsonFile)
        {
            if (string.IsNullOrWhiteSpace(request.VideoOrJsonFilePath))
                return new WebcamMocapCaptureResult(false, null, null, 0, "No pose JSON file selected.");

            return await Task.Run(
                () => ConvertPoseJsonToBvhFile(request.VideoOrJsonFilePath, request.OutputBvhPath, options, request.ClipName),
                cancellationToken);
        }

        if (request.SourceMode == WebcamMocapSourceMode.VideoFile &&
            (string.IsNullOrWhiteSpace(request.VideoOrJsonFilePath) || !File.Exists(request.VideoOrJsonFilePath)))
        {
            return new WebcamMocapCaptureResult(false, null, null, 0, "Video file not found.");
        }

        var env = ProbeEnvironment(request.PythonExecutableOverride);
        if (!env.IsReady || string.IsNullOrWhiteSpace(env.PythonExecutable))
            return new WebcamMocapCaptureResult(false, null, null, 0, env.Message);

        var tempDir = Path.Combine(Path.GetTempPath(), "modular-render-mocap");
        Directory.CreateDirectory(tempDir);
        var runId = Guid.NewGuid().ToString("N")[..8];
        var scriptPath = Path.Combine(tempDir, $"capture_{runId}.py");
        var poseJsonPath = Path.Combine(tempDir, $"pose_{runId}.mrpose.json");
        var stopFlagPath = Path.Combine(tempDir, $"stop_{runId}.flag");

        try
        {
            await File.WriteAllTextAsync(scriptPath, BuildCaptureScript(), Encoding.UTF8, cancellationToken);

            var psi = new ProcessStartInfo
            {
                FileName = env.PythonExecutable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add("--source");
            psi.ArgumentList.Add(request.SourceMode == WebcamMocapSourceMode.LiveWebcam
                ? $"camera:{Math.Max(0, request.CameraIndex)}"
                : $"video:{Path.GetFullPath(request.VideoOrJsonFilePath!)}");
            psi.ArgumentList.Add("--output");
            psi.ArgumentList.Add(poseJsonPath);
            psi.ArgumentList.Add("--stop-flag");
            psi.ArgumentList.Add(stopFlagPath);
            psi.ArgumentList.Add("--fps");
            psi.ArgumentList.Add(Math.Clamp(options.TargetFps, 10f, 60f).ToString("0.##", CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--max-seconds");
            psi.ArgumentList.Add(Math.Clamp(request.MaxDurationSeconds, 1f, 300f).ToString("0.##", CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--name");
            psi.ArgumentList.Add(string.IsNullOrWhiteSpace(request.ClipName) ? "Webcam Mocap" : request.ClipName.Trim());
            if (!request.ShowPreviewWindow || request.SourceMode == WebcamMocapSourceMode.VideoFile)
                psi.ArgumentList.Add("--headless");

            using var proc = Process.Start(psi);
            if (proc is null)
                return new WebcamMocapCaptureResult(false, null, null, 0, "Failed to start Python pose capture process.");

            const int maxStderrChars = 65536;
            var stderrLock = new object();
            var stderrBuffer = new StringBuilder();
            proc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    lock (stderrLock)
                    {
                        if (stderrBuffer.Length < maxStderrChars)
                            stderrBuffer.AppendLine(e.Data);
                    }
                }
            };
            proc.OutputDataReceived += (_, e) =>
            {
                if (TryParseProgressLine(e.Data, out var prog))
                    onProgress?.Invoke(prog);
            };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            using var cancelReg = cancellationToken.Register(() =>
            {
                try
                {
                    // Signal graceful stop first so already-recorded webcam frames are flushed to JSON!
                    File.WriteAllText(stopFlagPath, "stop");
                }
                catch
                {
                    // Ignore write errors on cancellation.
                }
            });

            // Wait for graceful completion (or force-kill 3 seconds after stop flag).
            while (!proc.HasExited)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    var exitedGracefully = await Task.Run(() => proc.WaitForExit(3000));
                    if (!exitedGracefully)
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                    }
                    break;
                }
                await Task.Delay(50);
            }

            if (File.Exists(poseJsonPath))
            {
                var converted = ConvertPoseJsonToBvhFile(poseJsonPath, request.OutputBvhPath, options, request.ClipName);
                return converted;
            }

            string errDetail;
            lock (stderrLock)
                errDetail = stderrBuffer.ToString().Trim();
            if (string.IsNullOrWhiteSpace(errDetail))
                errDetail = $"Pose capture exited with code {proc.ExitCode} without producing any pose frames.";
            return new WebcamMocapCaptureResult(false, null, null, 0, errDetail);
        }
        finally
        {
            TryDeleteFile(scriptPath);
            TryDeleteFile(poseJsonPath);
            TryDeleteFile(stopFlagPath);
        }
    }

    /// <summary>
    /// Builds the self-contained Python 3 OpenCV + MediaPipe capture script for both live webcam and video extraction.
    /// </summary>
    public static string BuildCaptureScript() =>
        """
        #!/usr/bin/env python3
        import argparse
        import json
        import os
        import sys
        import time

        import cv2
        import mediapipe as mp

        LANDMARK_NAMES = {
            0: "nose",
            7: "left_ear",
            8: "right_ear",
            11: "left_shoulder",
            12: "right_shoulder",
            13: "left_elbow",
            14: "right_elbow",
            15: "left_wrist",
            16: "right_wrist",
            19: "left_index",
            20: "right_index",
            23: "left_hip",
            24: "right_hip",
            25: "left_knee",
            26: "right_knee",
            27: "left_ankle",
            28: "right_ankle",
            29: "left_heel",
            30: "right_heel",
            31: "left_foot_index",
            32: "right_foot_index",
        }


        def extract_frame_record(world_landmarks, image_landmarks, timestamp_sec):
            lm_dict = {}
            for idx, name in LANDMARK_NAMES.items():
                if idx < len(world_landmarks):
                    pt = world_landmarks[idx]
                    vis = float(getattr(pt, "visibility", 1.0))
                    lm_dict[name] = {
                        "x": round(float(pt.x), 5),
                        "y": round(float(pt.y), 5),
                        "z": round(float(pt.z), 5),
                        "visibility": round(vis, 4),
                    }

            hip_screen = None
            if image_landmarks is not None and len(image_landmarks) > 24:
                lh = image_landmarks[23]
                rh = image_landmarks[24]
                hip_screen = [
                    round((float(lh.x) + float(rh.x)) * 0.5, 5),
                    round((float(lh.y) + float(rh.y)) * 0.5, 5),
                    round((float(lh.z) + float(rh.z)) * 0.5, 5),
                ]

            return {
                "timeSeconds": round(float(timestamp_sec), 5),
                "landmarks": lm_dict,
                "hipScreenPosition": hip_screen,
            }


        def main():
            parser = argparse.ArgumentParser(description="Modular Render Webcam/Video 3D Pose Capture")
            parser.add_argument("--source", required=True, help="camera:<index> or video:<path>")
            parser.add_argument("--output", required=True, help="Output .mrpose.json path")
            parser.add_argument("--stop-flag", default="", help="Optional stop flag file path")
            parser.add_argument("--fps", type=float, default=30.0)
            parser.add_argument("--max-seconds", type=float, default=15.0)
            parser.add_argument("--name", default="Webcam Mocap")
            parser.add_argument("--headless", action="store_true")
            args = parser.parse_args()

            is_camera = args.source.startswith("camera:")
            if is_camera:
                cam_idx = int(args.source.split(":", 1)[1])
                cap = cv2.VideoCapture(cam_idx)
                cap.set(cv2.CAP_PROP_FPS, args.fps)
                total_frames = 0
                source_fps = args.fps
                print(f"[MR_MOCAP_INFO] Opening camera {cam_idx}...", flush=True)
            else:
                video_path = args.source.split(":", 1)[1]
                cap = cv2.VideoCapture(video_path)
                total_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT) or 0)
                source_fps = float(cap.get(cv2.CAP_PROP_FPS) or args.fps)
                if source_fps <= 1.0 or source_fps > 240.0:
                    source_fps = args.fps
                print(f"[MR_MOCAP_INFO] Extracting poses from video ({total_frames} frames @ {source_fps:.1f} fps)...", flush=True)

            if not cap.isOpened():
                print("ERROR: Unable to open camera or video source.", file=sys.stderr, flush=True)
                return 2

            if not hasattr(mp, "solutions") or not hasattr(mp.solutions, "pose"):
                print("ERROR: Installed mediapipe package does not expose mp.solutions.pose.", file=sys.stderr, flush=True)
                cap.release()
                return 3

            mp_pose = mp.solutions.pose
            mp_drawing = mp.solutions.drawing_utils
            frames = []
            start_wall = time.monotonic()
            frame_idx = 0

            with mp_pose.Pose(
                static_image_mode=False,
                model_complexity=1,
                smooth_landmarks=True,
                enable_segmentation=False,
                min_detection_confidence=0.5,
                min_tracking_confidence=0.5,
            ) as pose:
                while True:
                    if args.stop_flag and os.path.exists(args.stop_flag):
                        break

                    ok, bgr = cap.read()
                    if not ok:
                        break

                    elapsed = (time.monotonic() - start_wall) if is_camera else (frame_idx / source_fps)
                    if is_camera and elapsed >= args.max_seconds:
                        break

                    rgb = cv2.cvtColor(bgr, cv2.COLOR_BGR2RGB)
                    result = pose.process(rgb)

                    if result.pose_world_landmarks is not None:
                        img_lm = result.pose_landmarks.landmark if result.pose_landmarks is not None else None
                        frames.append(
                            extract_frame_record(
                                result.pose_world_landmarks.landmark,
                                img_lm,
                                elapsed,
                            )
                        )

                    frame_idx += 1
                    if frame_idx % 3 == 0 or not is_camera:
                        print(f"[MR_MOCAP_FRAME] {len(frames)}/{total_frames} {elapsed:.2f}", flush=True)

                    if not args.headless and is_camera:
                        preview = bgr.copy()
                        if result.pose_landmarks is not None:
                            mp_drawing.draw_landmarks(preview, result.pose_landmarks, mp_pose.POSE_CONNECTIONS)
                        cv2.putText(
                            preview,
                            f"REC {elapsed:.1f}s / {args.max_seconds:.0f}s  ({len(frames)} frames)  [SPACE/Q to Stop]",
                            (12, 28),
                            cv2.FONT_HERSHEY_SIMPLEX,
                            0.65,
                            (40, 230, 80),
                            2,
                        )
                        cv2.imshow("Modular Render - Webcam Pose Capture", preview)
                        key = cv2.waitKey(1) & 0xFF
                        if key in (27, ord("q"), ord("Q"), 32):
                            break

            cap.release()
            if not args.headless and is_camera:
                try:
                    cv2.destroyAllWindows()
                except Exception:
                    pass

            if not frames:
                print("ERROR: No human pose landmarks were detected in any frame.", file=sys.stderr, flush=True)
                return 4

            out_doc = {
                "schemaVersion": 1,
                "name": args.name,
                "coordinateSpace": "mediapipe_world",
                "fps": round(float(source_fps if not is_camera else args.fps), 3),
                "frames": frames,
            }
            os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
            with open(args.output, "w", encoding="utf-8") as fh:
                json.dump(out_doc, fh)

            print(f"[MR_MOCAP_DONE] {len(frames)} {args.output}", flush=True)
            return 0


        if __name__ == "__main__":
            sys.exit(main())
        """;

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
