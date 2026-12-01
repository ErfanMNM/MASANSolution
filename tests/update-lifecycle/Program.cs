using MASAN_SERIALIZATION.Infrastructure;
using System;
using System.Threading;

namespace UpdateLifecycleRegression
{
    internal static class Program
    {
        private static int Main()
        {
            try
            {
                RejectsSecondRequest();
                WaitsForDrainAndCommitsReadyState();
                TimeoutAbortsAndAllowsRetry();
                QueueStopResumeDoesNotOverlapWriters();
                Console.WriteLine("Update lifecycle regression passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static void RejectsSecondRequest()
        {
            var coordinator = new UpdateQuiesceCoordinator();
            string failure;
            Assert(coordinator.TryQuiesce(() => true, () => { }, () => true,
                TimeSpan.FromMilliseconds(50), () => { }, out failure), "first request was rejected");
            Assert(coordinator.State == UpdateLifecycleState.ReadyToExit, "first request did not reach ReadyToExit");
            Assert(!coordinator.TryQuiesce(() => true, () => { }, () => true,
                TimeSpan.FromMilliseconds(50), () => { }, out failure), "second request was admitted");
        }

        private static void WaitsForDrainAndCommitsReadyState()
        {
            var coordinator = new UpdateQuiesceCoordinator();
            int polls = 0;
            bool stopRequested = false;
            string failure;
            Assert(coordinator.TryQuiesce(() => true, () => stopRequested = true,
                () => stopRequested && Interlocked.Increment(ref polls) >= 3,
                TimeSpan.FromMilliseconds(500), () => { }, out failure), "drain request failed: " + failure);
            Assert(polls >= 3, "drain predicate was not observed until complete");
            Assert(coordinator.State == UpdateLifecycleState.ReadyToExit, "drain did not commit ready state");
        }

        private static void TimeoutAbortsAndAllowsRetry()
        {
            var coordinator = new UpdateQuiesceCoordinator();
            int aborts = 0;
            string failure;
            Assert(!coordinator.TryQuiesce(() => true, () => { }, () => false,
                TimeSpan.FromMilliseconds(60), () => Interlocked.Increment(ref aborts), out failure), "timeout was accepted");
            Assert(aborts == 1 && coordinator.State == UpdateLifecycleState.Failed, "timeout did not abort safely");
            coordinator.ResetAfterFailure();
            Assert(coordinator.State == UpdateLifecycleState.Running, "failed coordinator did not reset");
            Assert(coordinator.TryQuiesce(() => true, () => { }, () => true,
                TimeSpan.FromMilliseconds(100), () => { }, out failure), "retry request was not admitted");
            Assert(coordinator.State == UpdateLifecycleState.ReadyToExit, "retry did not reach ReadyToExit");
        }

        private static void QueueStopResumeDoesNotOverlapWriters()
        {
            var host = new QueueHost();
            host.Start();
            Assert(host.WriterCount == 1, "queue did not start exactly one writer");
            Assert(!host.Stop(TimeSpan.FromMilliseconds(1)), "blocked queue stopped before its release");
            Assert(!host.Resume(TimeSpan.Zero), "resume created a writer while the old writer was alive");
            host.Release();
            Assert(host.Resume(TimeSpan.FromMilliseconds(500)), "queue did not resume after old writer exited");
            Assert(host.WriterCount == 2, "queue resume created the wrong number of writers");
            Assert(host.MaxActiveWriters == 1, "queue writers overlapped");
            host.Release();
            host.Stop(TimeSpan.FromMilliseconds(500));
        }

        private sealed class QueueHost
        {
            private readonly object sync = new object();
            private ManualResetEventSlim release = new ManualResetEventSlim(false);
            private ManualResetEventSlim started = new ManualResetEventSlim(false);
            private Thread worker;
            private volatile bool stopRequested;
            private int writerCount;
            private int activeWriters;
            private int maxActiveWriters;
            public int WriterCount { get { return Volatile.Read(ref writerCount); } }
            public int MaxActiveWriters { get { return Volatile.Read(ref maxActiveWriters); } }

            public void Start()
            {
                lock (sync)
                {
                    if (worker != null && worker.IsAlive) return;
                    stopRequested = false;
                    release = new ManualResetEventSlim(false);
                    started = new ManualResetEventSlim(false);
                    worker = new Thread(Run) { IsBackground = true };
                    worker.Start();
                }
                Assert(started.Wait(500), "queue writer did not start");
            }

            public bool Stop(TimeSpan timeout)
            {
                Thread current;
                lock (sync) { stopRequested = true; current = worker; }
                return current == null || !current.IsAlive || current.Join(timeout);
            }

            public bool Resume(TimeSpan timeout)
            {
                Thread current;
                lock (sync) { current = worker; }
                if (current != null && current.IsAlive)
                {
                    if (!stopRequested) return true;
                    if (timeout <= TimeSpan.Zero || !current.Join(timeout)) return false;
                }
                Start();
                return true;
            }

            public void Release() { release.Set(); }

            private void Run()
            {
                Interlocked.Increment(ref writerCount);
                var active = Interlocked.Increment(ref activeWriters);
                while (true)
                {
                    var previous = Volatile.Read(ref maxActiveWriters);
                    if (active <= previous || Interlocked.CompareExchange(ref maxActiveWriters, active, previous) == previous) break;
                }
                started.Set();
                release.Wait();
                Interlocked.Decrement(ref activeWriters);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
