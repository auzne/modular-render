using System;
using System.IO;
using System.Text.Json;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Reusable atomic JSON persistence helper for user libraries, settings, marketplace, and plugin stores.
/// Writes via <see cref="AtomicFileWriter"/> so mid-save failures never corrupt existing store files,
/// and records <see cref="LastError"/> for diagnostics instead of silently discarding I/O or JSON errors.
/// </summary>
public sealed class AtomicJsonStore<T>
{
    public static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly JsonSerializerOptions _jsonOptions;
    private readonly Action<string, Exception>? _onError;

    public AtomicJsonStore(
        string filePath,
        JsonSerializerOptions? jsonOptions = null,
        Action<string, Exception>? onError = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
        _jsonOptions = jsonOptions ?? DefaultJsonOptions;
        _onError = onError;
    }

    public string FilePath { get; }

    public Exception? LastError { get; private set; }

    public bool TryLoad(out T? value)
    {
        LastError = null;
        value = default;

        try
        {
            if (!File.Exists(FilePath))
                return false;

            var json = File.ReadAllText(FilePath);
            value = JsonSerializer.Deserialize<T>(json, _jsonOptions);
            return value is not null;
        }
        catch (Exception ex)
        {
            LastError = ex;
            _onError?.Invoke("load", ex);
            return false;
        }
    }

    public bool TrySave(T value)
    {
        LastError = null;

        try
        {
            var json = JsonSerializer.Serialize(value, _jsonOptions);
            AtomicFileWriter.WriteAllText(FilePath, json);
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex;
            _onError?.Invoke("save", ex);
            return false;
        }
    }
}
