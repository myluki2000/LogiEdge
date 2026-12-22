using System.Collections.Concurrent;
using Timer = System.Timers.Timer;
using ElapsedEventArgs = System.Timers.ElapsedEventArgs;

namespace LogiEdge.WebUI.Shared.Components
{
    /// <summary>
    /// Debounces async actions (e.g. auto-saves) behind a delay timer: each call restarts the delay and the
    /// enqueued actions run in order once the queue stays quiet for <c>delayMilliseconds</c>.
    /// Pure logic without any Blazor dependency, so owners can create it eagerly (e.g. in a field initializer)
    /// and hand it to consumers that only need the behavior, while <see cref="DebouncerStatusComponent"/>
    /// renders the "Saving changes..."/"All changes saved." UI for its state.
    /// </summary>
    public sealed class Debouncer : IAsyncDisposable
    {
        private readonly ConcurrentQueue<Func<Task>> _actionsQueue = [];
        private readonly SemaphoreSlim _drainLock = new(1, 1);
        private Timer _saveTimer;

        /// <summary>Raised whenever the queued-state changes (on enqueue and after the queue has been drained).</summary>
        public event Action? StateChanged;

        public Debouncer(int delayMilliseconds)
        {
            _saveTimer = new Timer(delayMilliseconds);
            _saveTimer.Elapsed += OnSaveTimerElapsed;
            _saveTimer.AutoReset = false;
        }

        /// <summary>True while actions are waiting to run.</summary>
        public bool HasEnqueuedActions => !_actionsQueue.IsEmpty;

        /// <summary>Enqueues an action and (re)starts the delay timer.</summary>
        public void Debounce(Func<Task> action)
        {
            _actionsQueue.Enqueue(action);
            StateChanged?.Invoke();

            lock (_saveTimer)
            {
                _saveTimer.Stop();
                _saveTimer.Start();
            }
        }

        /// <summary>Stops the pending timer and runs all enqueued actions now; completes when the queue has been drained.</summary>
        public Task FlushAsync()
        {
            lock (_saveTimer)
            {
                _saveTimer.Stop();
            }

            return InvokeActionsAsync();
        }

        // ReSharper disable once AsyncVoidMethod
        private async void OnSaveTimerElapsed(object? sender, ElapsedEventArgs e)
        {
            lock (_saveTimer)
            {
                _saveTimer.Stop();
            }

            await InvokeActionsAsync();
        }

        private async Task InvokeActionsAsync()
        {
            await _drainLock.WaitAsync();
            try
            {
                while (_actionsQueue.TryDequeue(out Func<Task>? action))
                {
                    await action.Invoke();
                }

                StateChanged?.Invoke();
            }
            finally
            {
                _drainLock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            lock (_saveTimer)
            {
                _saveTimer.Dispose();
            }

            // Any outstanding tasks may not be properly executed, but this is the best we can do in Dispose.
            await InvokeActionsAsync();

            _drainLock.Dispose();
        }
    }
}
