namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using NetEvolve.Extensions.Hosting.WinForms.Internals;

// The calls under test complete synchronously on the UI thread.
#pragma warning disable CA2012
[NotInParallel]
public sealed class FormularProviderAllocationTests
{
    private const int Calls = 100;

    [Test]
    public async Task GetFormular_OnUiThread_AllocatesNothingOnTopOfTheContainer(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var additional = await MeasureOnUiThread(
                (provider, unused, services) =>
                    AllocatedBytes(() => _ = provider.GetFormular<Form>())
                    - AllocatedBytes(() => _ = services.GetRequiredService<Form>()),
                cancellationToken
            )
            .ConfigureAwait(false);

        _ = await Assert.That(additional / Calls).IsEqualTo(0L);
    }

    [Test]
    public async Task GetFormularAsync_OnUiThread_AllocatesNothingOnTopOfInvokeAsync(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // InvokeAsync is the baseline, Debug builds allocate its state machine even when it completes inline.
        var additional = await MeasureOnUiThread(
                (provider, synchronizationContext, services) =>
                    AllocatedBytes(() => _ = provider.GetFormularAsync<Form>(CancellationToken.None))
                    - AllocatedBytes(() =>
                        _ = synchronizationContext.InvokeAsync(
                            static x => x.GetRequiredService<Form>(),
                            services,
                            CancellationToken.None
                        )
                    ),
                cancellationToken
            )
            .ConfigureAwait(false);

        _ = await Assert.That(additional / Calls).IsEqualTo(0L);
    }

    [Test]
    public async Task GetScopedForm_SingletonForm_AllocatesOnlyTheScope(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var additional = await MeasureOnUiThread(
                (provider, unused, services) =>
                {
                    // The first call binds its scope to the form.
                    _ = provider.GetScopedForm<Form>();

                    return AllocatedBytes(() => _ = provider.GetScopedForm<Form>())
                        - AllocatedBytes(() =>
                        {
                            var scope = services.CreateAsyncScope();
                            _ = scope.ServiceProvider.GetRequiredService<Form>();
#pragma warning disable VSTHRD002 // Completes synchronously.
                            scope.DisposeAsync().GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
                        });
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        _ = await Assert.That(additional / Calls).IsEqualTo(0L);
    }

    private static async Task<long> MeasureOnUiThread(
        Func<FormularProvider, WindowsFormsSynchronizationContextProvider, IServiceProvider, long> measure,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        var measured = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var services = new ServiceCollection().AddSingleton<Form>().BuildServiceProvider();
        await using (services.ConfigureAwait(false))
        {
            ui.Post(() =>
                measured.SetResult(measure(new FormularProvider(services, ui.Provider), ui.Provider, services))
            );

            return await measured.Task.WaitAsync(UiThread.Limit, cancellationToken).ConfigureAwait(false);
        }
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
