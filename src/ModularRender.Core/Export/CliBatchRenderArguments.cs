using System;
using System.Collections.Generic;

namespace ModularRender.Core.Export;

/// <summary>
/// Parsed configuration for Headless CLI Multi-Shot / Batch Render Queue mode
/// (<c>--render-batch &lt;queue.mrbatch.json&gt; [--stop-on-error] [--ffmpeg &lt;path&gt;] [--blender &lt;path&gt;]</c>).
/// </summary>
public sealed record CliBatchRenderRequest
{
    public required string QueueFilePath { get; init; }
    public bool? StopOnErrorOverride { get; init; }
    public string? FfmpegExecutablePath { get; init; }
    public string? BlenderExecutablePath { get; init; }
}

/// <summary>
/// Result of parsing command-line arguments for <c>--render-batch</c>.
/// </summary>
public sealed record CliBatchRenderParseResult
{
    public bool IsBatchRenderCommand { get; init; }
    public CliBatchRenderRequest? Request { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsValid => IsBatchRenderCommand && Request is not null && Errors.Count == 0;
}

/// <summary>
/// Engine-agnostic parser for <c>--render-batch</c> headless batch queue CLI invocations.
/// </summary>
public static class CliBatchRenderArguments
{
    public static CliBatchRenderParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var hasFlag = false;
        string? queuePath = null;
        bool? stopOnError = null;
        string? ffmpegPath = null;
        string? blenderPath = null;
        var errors = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (string.IsNullOrWhiteSpace(token))
                continue;

            string key;
            string? inlineValue = null;
            var eqIdx = token.IndexOf('=');
            if (eqIdx > 0 && token.StartsWith("--", StringComparison.Ordinal))
            {
                key = token[..eqIdx].ToLowerInvariant();
                inlineValue = token[(eqIdx + 1)..];
            }
            else
            {
                key = token.ToLowerInvariant();
            }

            bool TryReadValue(out string val)
            {
                if (inlineValue is not null)
                {
                    val = inlineValue;
                    return true;
                }

                if (i + 1 < args.Count)
                {
                    val = args[++i];
                    return true;
                }

                val = string.Empty;
                errors.Add($"Missing value after '{key}'.");
                return false;
            }

            switch (key)
            {
                case "--render-batch":
                    hasFlag = true;
                    if (TryReadValue(out var q))
                        queuePath = q;
                    break;
                case "--stop-on-error":
                    stopOnError = true;
                    break;
                case "--continue-on-error":
                    stopOnError = false;
                    break;
                case "--ffmpeg":
                    if (TryReadValue(out var ff))
                        ffmpegPath = ff;
                    break;
                case "--blender":
                    if (TryReadValue(out var bl))
                        blenderPath = bl;
                    break;
            }
        }

        if (!hasFlag)
            return new CliBatchRenderParseResult { IsBatchRenderCommand = false };

        if (string.IsNullOrWhiteSpace(queuePath))
            errors.Add("--render-batch requires a path to a .mrbatch.json queue file.");

        if (errors.Count > 0)
        {
            return new CliBatchRenderParseResult
            {
                IsBatchRenderCommand = true,
                Errors = errors
            };
        }

        return new CliBatchRenderParseResult
        {
            IsBatchRenderCommand = true,
            Request = new CliBatchRenderRequest
            {
                QueueFilePath = queuePath!,
                StopOnErrorOverride = stopOnError,
                FfmpegExecutablePath = ffmpegPath,
                BlenderExecutablePath = blenderPath
            }
        };
    }
}
