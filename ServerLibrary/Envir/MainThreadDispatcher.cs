using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Server.Envir
{
    /// <summary>
    /// Marshals work onto the environment (game loop) thread.
    /// Game state is single-threaded: anything outside the loop (web admin, plugins, timers)
    /// that reads mutable state or changes it must go through <see cref="InvokeAsync(Action)"/>.
    /// </summary>
    public static class MainThreadDispatcher
    {
        private static readonly ConcurrentQueue<WorkItem> Queue = new ConcurrentQueue<WorkItem>();
        private static volatile Thread _owner;

        /// <summary>True while a loop thread is bound and draining the queue.</summary>
        public static bool IsRunning => _owner != null;

        /// <summary>True when the caller is already on the bound loop thread.</summary>
        public static bool IsOnMainThread => _owner != null && Thread.CurrentThread == _owner;

        /// <summary>Called by the loop thread before it starts processing frames.</summary>
        public static void Bind(Thread owner)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        /// <summary>Called by the loop thread when it stops. Pending work is cancelled.</summary>
        public static void Unbind()
        {
            _owner = null;

            while (Queue.TryDequeue(out WorkItem item))
                item.Cancel();
        }

        public static Task InvokeAsync(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));

            return InvokeAsync<object>(() =>
            {
                action();
                return null;
            });
        }

        public static Task<T> InvokeAsync<T>(Func<T> func)
        {
            if (func == null) throw new ArgumentNullException(nameof(func));

            if (IsOnMainThread)
            {
                try
                {
                    return Task.FromResult(func());
                }
                catch (Exception ex)
                {
                    return Task.FromException<T>(ex);
                }
            }

            if (!IsRunning)
                return Task.FromException<T>(new InvalidOperationException("The server environment is not running."));

            var item = new WorkItem<T>(func);
            Queue.Enqueue(item);

            // The loop may have stopped between the IsRunning check and Enqueue.
            if (!IsRunning && Queue.TryDequeue(out WorkItem orphan))
                orphan.Cancel();

            return item.Task;
        }

        /// <summary>
        /// Runs the work queued before this call. Work queued while draining waits for the next frame,
        /// so a steady stream of requests cannot stall the game loop.
        /// </summary>
        public static int ProcessQueue()
        {
            if (!IsOnMainThread)
                throw new InvalidOperationException("ProcessQueue must be called from the bound loop thread.");

            int count = Queue.Count;
            int processed = 0;

            for (int i = 0; i < count && Queue.TryDequeue(out WorkItem item); i++)
            {
                item.Execute();
                processed++;
            }

            return processed;
        }

        private abstract class WorkItem
        {
            public abstract void Execute();
            public abstract void Cancel();
        }

        private sealed class WorkItem<T> : WorkItem
        {
            private readonly Func<T> _func;
            private readonly TaskCompletionSource<T> _source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

            public WorkItem(Func<T> func)
            {
                _func = func;
            }

            public Task<T> Task => _source.Task;

            public override void Execute()
            {
                try
                {
                    _source.TrySetResult(_func());
                }
                catch (Exception ex)
                {
                    _source.TrySetException(ex);
                }
            }

            public override void Cancel()
            {
                _source.TrySetCanceled();
            }
        }
    }
}
