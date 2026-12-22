using Server.Envir;

// Checks for MainThreadDispatcher. Runs a stand-in game loop thread; no database or network is started.

int failures = 0;
int checks = 0;

void Check(bool condition, string name)
{
    checks++;
    if (condition) return;
    failures++;
    Console.Error.WriteLine($"FAIL: {name}");
}

async Task<bool> Throws<TException>(Func<Task> action) where TException : Exception
{
    try { await action(); return false; }
    catch (TException) { return true; }
}

// 1. Not running: work is rejected, never silently run on the caller's thread.
Check(!MainThreadDispatcher.IsRunning, "dispatcher starts unbound");
Check(await Throws<InvalidOperationException>(() => MainThreadDispatcher.InvokeAsync(() => { })), "invoke while stopped is rejected");

// Stand-in game loop.
using var stop = new CancellationTokenSource();
Thread loopThread = null!;
var bound = new ManualResetEventSlim();
long frames = 0;

loopThread = new Thread(() =>
{
    MainThreadDispatcher.Bind(Thread.CurrentThread);
    bound.Set();
    while (!stop.IsCancellationRequested)
    {
        MainThreadDispatcher.ProcessQueue();
        Interlocked.Increment(ref frames);
        Thread.Sleep(1);
    }
    MainThreadDispatcher.Unbind();
}) { IsBackground = true, Name = "FakeEnvirLoop" };
loopThread.Start();
bound.Wait();

// 2. Concurrency: 16 threads x 1,000 calls mutate a non-atomic counter. Correct total proves serial execution.
const int Threads = 16, PerThread = 1000;
int counter = 0;
int wrongThread = 0;
var callers = Enumerable.Range(0, Threads).Select(_ => Task.Run(async () =>
{
    var pending = new List<Task>(PerThread);
    for (int i = 0; i < PerThread; i++)
        pending.Add(MainThreadDispatcher.InvokeAsync(() =>
        {
            if (Thread.CurrentThread != loopThread) Interlocked.Increment(ref wrongThread);
            counter++;
        }));
    await Task.WhenAll(pending);
})).ToArray();
await Task.WhenAll(callers);
Check(counter == Threads * PerThread, $"all {Threads * PerThread} actions ran exactly once (got {counter})");
Check(wrongThread == 0, $"every action ran on the loop thread (wrong: {wrongThread})");

// 3. Return values.
int value = await MainThreadDispatcher.InvokeAsync(() => 42);
Check(value == 42, "InvokeAsync<T> returns the value");
string threadName = await MainThreadDispatcher.InvokeAsync(() => Thread.CurrentThread.Name ?? "");
Check(threadName == "FakeEnvirLoop", "value computed on loop thread");

// 4. Exceptions reach the caller; the loop survives.
Check(await Throws<ArgumentException>(() => MainThreadDispatcher.InvokeAsync(() => throw new ArgumentException("boom"))), "exception propagates to caller");
long framesBefore = Interlocked.Read(ref frames);
await MainThreadDispatcher.InvokeAsync(() => { });
Check(loopThread.IsAlive && Interlocked.Read(ref frames) >= framesBefore, "loop keeps running after a faulted action");

// 5. Re-entrancy: invoking from the loop thread runs inline (no deadlock).
bool nestedRan = await MainThreadDispatcher.InvokeAsync(() =>
{
    Task<bool> nested = MainThreadDispatcher.InvokeAsync(() => true);
    return nested.IsCompleted && nested.Result;
});
Check(nestedRan, "nested invoke on loop thread runs inline");

// 6. Fairness: work queued during a drain waits for the next frame.
var gate = new ManualResetEventSlim();
var blocker = MainThreadDispatcher.InvokeAsync(() => gate.Wait(5000)); // occupies one frame
var queued = Enumerable.Range(0, 100).Select(_ => MainThreadDispatcher.InvokeAsync(() => { })).ToArray();
gate.Set();
await blocker;
await Task.WhenAll(queued);
Check(queued.All(t => t.IsCompletedSuccessfully), "work queued while a frame is busy completes on later frames");

// 7. ProcessQueue from a foreign thread is refused.
Check(await Throws<InvalidOperationException>(() => Task.Run(() => MainThreadDispatcher.ProcessQueue())), "ProcessQueue off-thread is refused");

// 8. Stop: pending work is cancelled, later work rejected.
var stuck = new ManualResetEventSlim();
var hold = MainThreadDispatcher.InvokeAsync(() => stuck.Wait(5000));
await Task.Delay(50);
var pendingAtStop = Enumerable.Range(0, 10).Select(_ => MainThreadDispatcher.InvokeAsync(() => { })).ToArray();
stop.Cancel();
stuck.Set();
await hold;
loopThread.Join(5000);
int cancelled = 0, ran = 0;
foreach (var t in pendingAtStop)
{
    try { await t; ran++; }
    catch (TaskCanceledException) { cancelled++; }
}
Check(cancelled + ran == pendingAtStop.Length, "every pending task settles at stop (ran or cancelled)");
Check(!MainThreadDispatcher.IsRunning, "dispatcher unbound after loop exit");
Check(await Throws<InvalidOperationException>(() => MainThreadDispatcher.InvokeAsync(() => { })), "invoke after stop is rejected");

// LogBuffer (P1-7): sequence-numbered ring buffer read by the web admin log pages.
{
    var buf = new LogBuffer(5);
    var empty = buf.Read(-1, 10, out long last0, out long missed0);
    Check(empty.Count == 0 && last0 == 0 && missed0 == 0, "log buffer: empty read");

    for (int i = 1; i <= 3; i++) buf.Add(DateTime.UtcNow, "line " + i);
    var all = buf.Read(-1, 10, out long last1, out _);
    Check(all.Count == 3 && all[0].Seq == 1 && all[2].Text == "line 3" && last1 == 3, "log buffer: newest read returns entries oldest first");
    Check(buf.Read(-1, 2, out _, out _).Select(e => e.Seq).SequenceEqual(new long[] { 2, 3 }), "log buffer: newest read honours the limit (keeps the newest)");
    Check(buf.Read(1, 10, out _, out _).Select(e => e.Seq).SequenceEqual(new long[] { 2, 3 }), "log buffer: read after seq returns only newer entries");
    Check(buf.Read(3, 10, out long last2, out long m2).Count == 0 && last2 == 3 && m2 == 0, "log buffer: caught-up reader gets nothing");

    for (int i = 4; i <= 9; i++) buf.Add(DateTime.UtcNow, "line " + i); // 9 written, capacity 5 keeps 5..9
    var wrapped = buf.Read(1, 10, out long last3, out long missed3);
    Check(wrapped.Select(e => e.Seq).SequenceEqual(new long[] { 5, 6, 7, 8, 9 }) && last3 == 9 && missed3 == 3, "log buffer: overwritten entries are reported as missed (2..4)");
    Check(buf.Read(7, 1, out _, out _).Single().Seq == 8, "log buffer: limit applies from the oldest unread entry");
    Check(buf.Read(-1, 100, out _, out _).Count == 5, "log buffer: limit is clamped to capacity");

    // Concurrent writers: every sequence is unique and the newest entries are retained.
    var big = new LogBuffer(1000);
    Parallel.For(0, 8, w => { for (int i = 0; i < 5000; i++) big.Add(DateTime.UtcNow, $"{w}:{i}"); });
    var tail = big.Read(-1, 1000, out long bigLast, out _);
    Check(bigLast == 40000 && tail.Count == 1000 && tail.Select(e => e.Seq).Distinct().Count() == 1000 && tail[0].Seq == 39001, "log buffer: 40000 concurrent adds keep unique sequences and the newest 1000");
}

if (failures > 0)
{
    Console.Error.WriteLine($"{failures} of {checks} dispatcher checks failed.");
    return 1;
}

Console.WriteLine($"Passed {checks} dispatcher checks ({Threads * PerThread} concurrent invokes; settled at stop: {ran} ran, {cancelled} cancelled).");
return 0;
