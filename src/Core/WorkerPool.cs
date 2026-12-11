namespace Bulwark.Core;

using System;
using System.Threading;

/// <summary>A job split into index ranges; each range runs on one thread. Must only write per-index state.</summary>
public interface IParallelRange
{
    void Execute(int start, int end);
}

/// <summary>
/// Persistent worker threads for data-parallel sim phases (ARCHITECTURE §4.2: parallelise once profiling justifies
/// it). <see cref="Run"/> splits [0, count) into contiguous ranges, runs one on the calling thread and the rest on
/// the workers, and returns when all are done. Allocation-free per call (no Parallel.For / Task objects). Results are
/// independent of the thread count as long as jobs only write per-index state. Exceptions are rethrown on the caller.
/// </summary>
public sealed class WorkerPool : IDisposable
{
    private readonly Thread[] _threads;
    private readonly SemaphoreSlim[] _go;
    private readonly CountdownEvent _done = new(1);
    private readonly int[] _start;
    private readonly int[] _end;
    private IParallelRange? _job;
    private Exception? _error;
    private volatile bool _stopping;

    /// <param name="workers">Background threads (the caller's thread also works). 0 = always inline.</param>
    public WorkerPool(int workers)
    {
        if (workers < 0) throw new ArgumentOutOfRangeException(nameof(workers));
        _threads = new Thread[workers];
        _go = new SemaphoreSlim[workers];
        _start = new int[workers + 1];
        _end = new int[workers + 1];
        for (int w = 0; w < workers; w++)
        {
            _go[w] = new SemaphoreSlim(0);
            int index = w;
            _threads[w] = new Thread(() => Loop(index)) { IsBackground = true, Name = $"Bulwark.Worker{w}" };
            _threads[w].Start();
        }
    }

    /// <summary>A pool sized for this machine: one worker per extra core, at most <paramref name="max"/>.</summary>
    public static WorkerPool ForMachine(int max = 7) => new(Math.Clamp(Environment.ProcessorCount - 1, 0, max));

    public int Workers => _threads.Length;

    /// <summary>Runs <paramref name="job"/> over [0, count). Small counts (&lt; 2 × minPerRange) run inline.</summary>
    public void Run(IParallelRange job, int count, int minPerRange = 512)
    {
        if (count <= 0) return;
        int parts = Math.Min(_threads.Length + 1, Math.Max(1, count / Math.Max(1, minPerRange)));
        if (parts <= 1)
        {
            job.Execute(0, count);
            return;
        }
        int per = count / parts, extra = count % parts, at = 0;
        for (int p = 0; p < parts; p++)
        {
            int len = per + (p < extra ? 1 : 0);
            _start[p] = at;
            _end[p] = at + len;
            at += len;
        }
        _job = job;
        _error = null;
        _done.Reset(parts - 1);
        for (int w = 0; w < parts - 1; w++) _go[w].Release();
        try
        {
            job.Execute(_start[parts - 1], _end[parts - 1]); // the caller takes the last range
        }
        catch (Exception callerError)
        {
            Interlocked.CompareExchange(ref _error, callerError, null); // same path as worker failures
        }
        finally
        {
            _done.Wait();
            _job = null;
        }
        if (_error is { } e) throw new AggregateException("Worker failed.", e);
    }

    private void Loop(int w)
    {
        while (true)
        {
            _go[w].Wait();
            if (_stopping) return;
            try
            {
                _job!.Execute(_start[w], _end[w]);
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref _error, e, null);
            }
            finally
            {
                _done.Signal();
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        foreach (var go in _go) go.Release();
        foreach (var t in _threads) t.Join(100);
        _done.Dispose();
        foreach (var go in _go) go.Dispose();
    }
}
