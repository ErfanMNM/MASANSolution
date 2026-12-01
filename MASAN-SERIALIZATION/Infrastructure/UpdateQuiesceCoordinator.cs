using System;
using System.Threading;

namespace MASAN_SERIALIZATION.Infrastructure
{
    /// <summary>
    /// Coordinates the application side of an update shutdown.
    ///
    /// The coordinator deliberately knows nothing about WinForms, cameras or
    /// SQLite. The host supplies an admission gate, a stop request and a
    /// drain predicate so the same contract can be exercised by production
    /// code and by a deterministic harness.
    /// </summary>
    public enum UpdateLifecycleState
    {
        Running,
        UpdateRequested,
        Quiescing,
        Draining,
        ReadyToExit,
        Failed
    }

    public sealed class UpdateQuiesceCoordinator
    {
        private readonly object sync = new object();
        private UpdateLifecycleState state = UpdateLifecycleState.Running;

        public UpdateLifecycleState State
        {
            get
            {
                lock (sync) return state;
            }
        }

        /// <summary>
        /// Atomically requests quiesce, stops new admission, asks workers to
        /// stop and waits until the host reports a fully drained boundary.
        /// </summary>
        public bool TryQuiesce(
            Func<bool> enterQuiesce,
            Action requestStop,
            Func<bool> isDrained,
            TimeSpan timeout,
            Action abort,
            out string failure)
        {
            return TryQuiesce(enterQuiesce, requestStop, _ => isDrained(), timeout, abort, out failure);
        }

        /// <summary>
        /// Deadline-aware form. The callback receives the remaining budget and
        /// must return before it expires. This is used for flush operations
        /// that otherwise could block outside the coordinator's deadline.
        /// </summary>
        public bool TryQuiesce(
            Func<bool> enterQuiesce,
            Action requestStop,
            Func<TimeSpan, bool> isDrained,
            TimeSpan timeout,
            Action abort,
            out string failure)
        {
            if (enterQuiesce == null) throw new ArgumentNullException("enterQuiesce");
            if (requestStop == null) throw new ArgumentNullException("requestStop");
            if (isDrained == null) throw new ArgumentNullException("isDrained");
            if (timeout < TimeSpan.Zero) throw new ArgumentOutOfRangeException("timeout");

            failure = null;
            lock (sync)
            {
                if (state != UpdateLifecycleState.Running)
                {
                    failure = "Update lifecycle is already in state " + state + ".";
                    return false;
                }
                state = UpdateLifecycleState.UpdateRequested;
            }

            bool admitted = false;
            try
            {
                admitted = enterQuiesce();
                if (!admitted)
                {
                    failure = "Application is busy or has pending work.";
                    FailAndAbort(abort);
                    return false;
                }

                SetState(UpdateLifecycleState.Quiescing);
                requestStop();
                SetState(UpdateLifecycleState.Draining);

                var deadline = DateTime.UtcNow + timeout;
                while (true)
                {
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        failure = "Application did not drain before the update timeout.";
                        FailAndAbort(abort);
                        return false;
                    }

                    if (isDrained(remaining)) break;

                    if (DateTime.UtcNow >= deadline)
                    {
                        failure = "Application did not drain before the update timeout.";
                        FailAndAbort(abort);
                        return false;
                    }

                    var sleep = remaining < TimeSpan.FromMilliseconds(25)
                        ? remaining
                        : TimeSpan.FromMilliseconds(25);
                    Thread.Sleep(sleep);
                }

                SetState(UpdateLifecycleState.ReadyToExit);
                return true;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                FailAndAbort(abort);
                return false;
            }
        }

        /// <summary>
        /// Allows a failed request to be retried after the host restores its
        /// production state and releases the admission gate.
        /// </summary>
        public void ResetAfterFailure()
        {
            lock (sync)
            {
                if (state == UpdateLifecycleState.Failed)
                    state = UpdateLifecycleState.Running;
            }
        }

        private void SetState(UpdateLifecycleState next)
        {
            lock (sync) state = next;
        }

        private void FailAndAbort(Action abort)
        {
            SetState(UpdateLifecycleState.Failed);
            if (abort != null)
            {
                try { abort(); }
                catch { /* Preserve the original lifecycle failure. */ }
            }
        }
    }
}
