namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Threading;
using System.Threading.Tasks;
using NetEvolve.Extensions.Hosting.WinForms.Internals;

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
    public async Task Invoke_FromOtherThread_AllocatesOnlyOneStateObject(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // What Windows Forms allocates per Send varies with the thread timing, so it is replaced.
        var provider = new WindowsFormsSynchronizationContextProvider { Context = new InlineSendContext() };
        Action action = static () => { };

        var bytes = AllocatedBytes(() => provider.Invoke(action));

        // One state object has 40 bytes, a closure and its delegate about 90.
        _ = await Assert.That(bytes / Calls).IsLessThanOrEqualTo(48L);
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

    private sealed class InlineSendContext : SynchronizationContext
    {
        public override void Send(SendOrPostCallback d, object? state) => d(state);
    }
}
