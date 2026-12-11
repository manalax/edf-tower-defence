namespace Bulwark.Tests.Core;

using System;
using System.Threading;
using Bulwark.Core;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>F2.7: persistent worker pool for data-parallel sim phases.</summary>
[TestSuite]
public class WorkerPoolTest
{
    private sealed class Square : IParallelRange
    {
        public readonly long[] Out = new long[100_000];
        public int Threads;
        private readonly ThreadLocal<bool> _seen = new(() => false);

        public void Execute(int start, int end)
        {
            if (!_seen.Value) { _seen.Value = true; Interlocked.Increment(ref Threads); }
            for (int i = start; i < end; i++) Out[i] = (long)i * i;
        }
    }

    private sealed class Throws : IParallelRange
    {
        public void Execute(int start, int end)
        {
            if (start > 0) throw new InvalidOperationException("boom");
        }
    }

    [TestCase]
    public void CoversEveryIndexOnceAcrossThreads()
    {
        using var pool = new WorkerPool(3);
        var job = new Square();
        for (int round = 0; round < 20; round++) pool.Run(job, job.Out.Length, 1000);
        for (int i = 0; i < job.Out.Length; i++) AssertThat(job.Out[i]).IsEqual((long)i * i);
        AssertThat(job.Threads).IsGreater(1);
    }

    [TestCase]
    public void SmallJobsRunInlineAndErrorsPropagate()
    {
        using var pool = new WorkerPool(3);
        var small = new Square();
        pool.Run(small, 100, 512);
        AssertThat(small.Threads).IsEqual(1);
        AssertThrown(() => pool.Run(new Throws(), 100_000, 1000)).IsInstanceOf<Exception>().HasMessage("boom"); // GdUnit unwraps the AggregateException
        pool.Run(small, 50_000, 1000); // still usable after a failure
        AssertThat(small.Out[49_999]).IsEqual(49_999L * 49_999);
    }
}
