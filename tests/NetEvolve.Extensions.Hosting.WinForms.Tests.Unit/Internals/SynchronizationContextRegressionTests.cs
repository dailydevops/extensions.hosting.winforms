namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Threading;
using System.Threading.Tasks;
using NetEvolve.Extensions.Hosting.WinForms.Internals;

// The calls under test are deliberately started first and awaited later.
#pragma warning disable CA2012, VSTHRD003
[NotInParallel]
public sealed class SynchronizationContextRegressionTests
{
    [Test]
    public async Task InvokeAsync_OnUiThread_CompletesInline(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        var inline = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        ui.Post(() => inline.SetResult(ui.Provider.InvokeAsync(() => 1, cancellationToken).IsCompleted));

        _ = await Assert
            .That(await inline.Task.WaitAsync(UiThread.Limit, cancellationToken).ConfigureAwait(false))
            .IsTrue();
    }

    [Test]
    public async Task InvokeAsync_CancelledBeforeStart_NeverRunsDelegate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        using var gate = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        ui.Post(() => gate.Wait(UiThread.Limit, CancellationToken.None));

        var executions = 0;
        var call = ui.Provider.InvokeAsync(() => Interlocked.Increment(ref executions), cts.Token).AsTask();
        await cts.CancelAsync().ConfigureAwait(false);
        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => call);
        gate.Set();
        await ui.Provider.InvokeAsync(() => { }, cancellationToken).ConfigureAwait(false);

        _ = await Assert.That(executions).IsEqualTo(0);
    }

    [Test]
    public async Task InvokeAsync_CancelledWhileRunning_ReturnsResult(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        using var cts = new CancellationTokenSource();

        var result = await ui
            .Provider.InvokeAsync(
                () =>
                {
                    cts.Cancel();
                    return 42;
                },
                cts.Token
            )
            .ConfigureAwait(false);

        _ = await Assert.That(result).IsEqualTo(42);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InvokeAsync_UiThreadEnds_FailsInsteadOfHanging(
        bool calledAfterwards,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        using var gate = new ManualResetEventSlim();
        ui.Post(() => gate.Wait(UiThread.Limit, CancellationToken.None));

        var pending = calledAfterwards ? null : ui.Provider.InvokeAsync(() => { }, cancellationToken).AsTask();
        ui.Provider.Close();
        pending ??= ui.Provider.InvokeAsync(() => { }, cancellationToken).AsTask();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pending.WaitAsync(UiThread.Limit, cancellationToken)
        );
        gate.Set();
    }

    [Test]
    public async Task InvokeAsync_DelegateThrows_PropagatesException(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();

        _ = await Assert.ThrowsAsync<FormatException>(async () =>
            await ui
                .Provider.InvokeAsync<int>(() => throw new FormatException("boom"), cancellationToken)
                .ConfigureAwait(false)
        );
    }
}
