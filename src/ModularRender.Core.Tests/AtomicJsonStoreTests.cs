using System;
using System.Collections.Generic;
using System.IO;
using ModularRender.Core.Packaging;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class AtomicJsonStoreTests : IDisposable
{
    private readonly string _tempRoot;

    public AtomicJsonStoreTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mrender_store_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch (Exception)
        {
            // Ignore temp cleanup errors.
        }
    }

    [Fact]
    public void TrySaveAndTryLoad_RoundTripsDataAtomically()
    {
        var path = Path.Combine(_tempRoot, "nested", "items.json");
        var store = new AtomicJsonStore<List<string>>(path);

        Assert.False(store.TryLoad(out _));
        Assert.Null(store.LastError);

        Assert.True(store.TrySave(["alpha", "beta"]));
        Assert.Null(store.LastError);
        Assert.True(File.Exists(path));

        Assert.True(store.TryLoad(out var loaded));
        Assert.Equal(["alpha", "beta"], loaded);
    }

    [Fact]
    public void TryLoad_CorruptJson_RecordsLastErrorAndInvokesCallback()
    {
        var path = Path.Combine(_tempRoot, "corrupt.json");
        File.WriteAllText(path, "{ not valid json");

        string? capturedOp = null;
        var store = new AtomicJsonStore<List<string>>(path, onError: (op, _) => capturedOp = op);

        Assert.False(store.TryLoad(out var loaded));
        Assert.Null(loaded);
        Assert.NotNull(store.LastError);
        Assert.Equal("load", capturedOp);
    }
}
