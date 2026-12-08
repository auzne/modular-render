using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace ModularRender.Core.Export;

/// <summary>
/// Bounded producer-consumer async export pipeline backed by <see cref="Channel{T}"/>.
/// Allows the render/GPU producer thread to stay ahead of disk I/O or FFmpeg stdin encoding while
/// bounding peak frame memory, propagating worker failures immediately to the producer, and disposing
/// any unconsumed frames on cancellation or error.
/// </summary>
public sealed class AsyncFrameExportQueue<TFrame> : IAsyncDisposable
{
    private readonly Channel<TFrame> _channel;
    private readonly Func<TFrame, CancellationToken, ValueTask> _consumer;
    private readonly Action<TFrame>? _onDiscard;
    private readonly CancellationTokenSource _linkedCts;
    private readonly Task[] _workers;
    private readonly object _errorLock = new();
    private Exception? _firstConsumerError;
    private int _completedCount;
    private bool _writerCompleted;
    private bool _disposed;

    public AsyncFrameExportQueue(
        int capacity,
        int workerCount,
        Func<TFrame, CancellationToken, ValueTask> consumer,
        Action<TFrame>? onDiscard = null,
        Action<int>? onFrameCompleted = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consumer);

        var clampedCapacity = Math.Clamp(capacity, 1, 64);
        var clampedWorkers = Math.Clamp(workerCount, 1, 16);

        _consumer = consumer;
        _onDiscard = onDiscard;
        _linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        _channel = Channel.CreateBounded<TFrame>(new BoundedChannelOptions(clampedCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = clampedWorkers == 1
        });

        _workers = new Task[clampedWorkers];
        for (var i = 0; i < clampedWorkers; i++)
            _workers[i] = Task.Run(() => RunWorkerAsync(onFrameCompleted));
    }

    public int CompletedCount => Volatile.Read(ref _completedCount);

    public async ValueTask EnqueueAsync(TFrame frame, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfConsumerFaulted();

        try
        {
            using var enqueueCts = CancellationTokenSource.CreateLinkedTokenSource(_linkedCts.Token, cancellationToken);
            await _channel.Writer.WriteAsync(frame, enqueueCts.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            _onDiscard?.Invoke(frame);
            ThrowIfConsumerFaulted();
            throw;
        }
    }

    public void CompleteWriter()
    {
        if (_writerCompleted)
            return;

        _writerCompleted = true;
        _channel.Writer.TryComplete();
    }

    public async Task WaitForCompletionAsync()
    {
        CompleteWriter();
        await Task.WhenAll(_workers).ConfigureAwait(false);
        ThrowIfConsumerFaulted();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        CompleteWriter();
        await _linkedCts.CancelAsync().ConfigureAwait(false);

        try
        {
            await Task.WhenAll(_workers).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Swallow worker cancellation exceptions during disposal.
        }

        DrainAndDiscardRemaining();
        _linkedCts.Dispose();
    }

    private async Task RunWorkerAsync(Action<int>? onFrameCompleted)
    {
        try
        {
            var reader = _channel.Reader;
            while (await reader.WaitToReadAsync(_linkedCts.Token).ConfigureAwait(false))
            {
                while (reader.TryRead(out var frame))
                {
                    if (_linkedCts.IsCancellationRequested)
                    {
                        _onDiscard?.Invoke(frame);
                        continue;
                    }

                    await _consumer(frame, _linkedCts.Token).ConfigureAwait(false);
                    var done = Interlocked.Increment(ref _completedCount);
                    onFrameCompleted?.Invoke(done);
                }
            }
        }
        catch (OperationCanceledException) when (_linkedCts.IsCancellationRequested)
        {
            // Normal cancellation path.
        }
        catch (Exception ex)
        {
            lock (_errorLock)
                _firstConsumerError ??= ex;

            // Cancel remaining workers and any blocked producer immediately.
            await _linkedCts.CancelAsync().ConfigureAwait(false);
        }
    }

    private void ThrowIfConsumerFaulted()
    {
        Exception? err;
        lock (_errorLock)
            err = _firstConsumerError;

        if (err is not null)
            throw new AggregateException("Async export worker failed.", err).Flatten().InnerException ?? err;
    }

    private void DrainAndDiscardRemaining()
    {
        if (_onDiscard is null)
            return;

        while (_channel.Reader.TryRead(out var leftover))
        {
            try
            {
                _onDiscard(leftover);
            }
            catch (Exception)
            {
                // Ignore disposal errors during teardown.
            }
        }
    }
}
