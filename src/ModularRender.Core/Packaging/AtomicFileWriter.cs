using System;
using System.IO;
using System.Text;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Writes files atomically via a sibling temporary file followed by <see cref="File.Move(string, string, bool)"/>
/// so partial writes or mid-save I/O failures never corrupt an existing project, pack, or store file.
/// </summary>
public static class AtomicFileWriter
{
    public static void WriteAllText(string destinationPath, string content, Encoding? encoding = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(content);

        var fullDest = Path.GetFullPath(destinationPath);
        var dir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = Path.Combine(
            dir ?? string.Empty,
            $".{Path.GetFileName(fullDest)}.{Guid.NewGuid():N}.tmp");

        try
        {
            if (encoding is null)
                File.WriteAllText(tempPath, content);
            else
                File.WriteAllText(tempPath, content, encoding);

            File.Move(tempPath, fullDest, overwrite: true);
        }
        catch
        {
            TryDeleteTemp(tempPath);
            throw;
        }
    }

    public static T WriteStream<T>(string destinationPath, Func<Stream, T> writeAction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(writeAction);

        var fullDest = Path.GetFullPath(destinationPath);
        var dir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = Path.Combine(
            dir ?? string.Empty,
            $".{Path.GetFileName(fullDest)}.{Guid.NewGuid():N}.tmp");

        try
        {
            T result;
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            {
                result = writeAction(stream);
                stream.Flush();
            }

            File.Move(tempPath, fullDest, overwrite: true);
            return result;
        }
        catch
        {
            TryDeleteTemp(tempPath);
            throw;
        }
    }

    public static void WriteStream(string destinationPath, Action<Stream> writeAction)
    {
        ArgumentNullException.ThrowIfNull(writeAction);
        WriteStream<object?>(destinationPath, stream =>
        {
            writeAction(stream);
            return null;
        });
    }

    private static void TryDeleteTemp(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // Ignore temp cleanup failures.
        }
    }
}
