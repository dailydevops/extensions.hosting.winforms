namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Threading;
using System.Threading.Tasks;

#pragma warning disable VSTHRD001 // The raw Send is the baseline of the measurement.
[NotInParallel]
public sealed class SynchronizationContextAllocationTests
{
    private const int Calls = 100;

    [Test]
    public async Task Invoke_OnUiThread_DoesNotAllocate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        var measured = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action action = static () => { };
        Func<int> function = static () => 1;
        Func<int, int> withInput = static x => x;

        ui.Post(() =>
        {
            void Call()
            {
                ui.Provider.Invoke(action);
                _ = ui.Provider.Invoke(function);
                _ = ui.Provider.Invoke(withInput, 1);
            }

            measured.SetResult(AllocatedBytes(Call));
        });

        var bytes = await measured.Task.WaitAsync(UiThread.Limit, cancellationToken).ConfigureAwait(false);

        _ = await Assert.That(bytes).IsEqualTo(0L);
    }

    [Test]
    public async Task Invoke_FromWorkerThread_AllocatesOneStateObjectOnTopOfSend(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        Action action = static () => { };
        SendOrPostCallback callback = static _ => { };

        var send = AllocatedBytes(() => ui.Provider.Context!.Send(callback, null));
        var invoke = AllocatedBytes(() => ui.Provider.Invoke(action));

        // A closure and its delegate cost about 90 bytes, one state object at most 40.
        _ = await Assert.That((invoke - send) / Calls).IsLessThanOrEqualTo(48L);
    }

    // Allocations of the calling thread only, so other tests do not disturb the result.
    private static long AllocatedBytes(Action call)
    {
        call();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++)
        {
            call();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
