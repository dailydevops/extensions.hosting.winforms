namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetEvolve.Extensions.Hosting.WinForms.Internals;

// The blocking waits are what is under test.
#pragma warning disable CA1849, S6966, VSTHRD001, VSTHRD103
[NotInParallel]
public sealed class HostedServiceRegressionTests
{
    [Test]
    public async Task StartAsync_Cancelled_DoesNotEnterMessageLoop(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Thread? uiThread = null;
        using var host = Build<PlainForm>(options =>
            options.PreloadAction = (_, _) =>
            {
                uiThread = Thread.CurrentThread;
                entered.Set();
                _ = release.Wait(UiThread.Limit, CancellationToken.None);
            }
        );
        using var cts = new CancellationTokenSource();

        var start = host.StartAsync(cts.Token);
        _ = entered.Wait(UiThread.Limit, cancellationToken);
        await cts.CancelAsync().ConfigureAwait(false);
#pragma warning disable VSTHRD003
        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => start);
#pragma warning restore VSTHRD003
        release.Set();

        _ = await Assert.That(uiThread!.Join(UiThread.Limit)).IsTrue();
    }

    [Test]
    public async Task StopApplication_UiThreadBusy_DoesNotBlockAndStopAsyncHonoursToken(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var host = Build<PlainForm>();
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
        var form = WaitForMainForm<PlainForm>(host, cancellationToken);
        using var release = new ManualResetEventSlim();
        _ = form.BeginInvoke(() => release.Wait(UiThread.Limit, CancellationToken.None));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        var stop = Task.Run(() => host.StopAsync(timeout.Token), cancellationToken);
        var completed = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5), cancellationToken))
            .ConfigureAwait(false);
        release.Set();

        _ = await Assert.That(completed).IsSameReferenceAs(stop);
    }

    [Test]
    public async Task StopAsync_WaitsForUiThreadToEnd(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var host = Build<PlainForm>();
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
        var form = WaitForMainForm<PlainForm>(host, cancellationToken);

        await host.StopAsync(cancellationToken).ConfigureAwait(false);

        _ = await Assert.That(form.IsDisposed).IsTrue();
    }

    [Test]
    public async Task ExceptionFromMessageLoop_StopsHost(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var host = Build<ThrowingShowForm>();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The loop may fail while the host is still starting, which it reports as a canceled start.
        }

        _ = await Assert.That(lifetime.ApplicationStopping.WaitHandle.WaitOne(UiThread.Limit)).IsTrue();
    }

    [Test]
    public async Task StopApplication_FormClosingCancelled_KeepsFormOpen(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var host = Build<VetoForm>();
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
        var form = WaitForMainForm<VetoForm>(host, cancellationToken);

        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        // The close request of the host is posted, so the calls below could otherwise run before it.
        _ = await Assert.That(form.CloseRequested.Wait(UiThread.Limit, cancellationToken)).IsTrue();
        var disposed = (bool)form.Invoke(() => form.IsDisposed);
        form.Invoke(() =>
        {
            form.AllowClose();
            form.Close();
        });
        await host.StopAsync(cancellationToken).ConfigureAwait(false);

        _ = await Assert.That(disposed).IsFalse();
        _ = await Assert.That(form.CloseRequests).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HostDisposed_WhileUiStillOpen_EndsUiThread(
        bool veto,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        Thread? uiThread = null;
        using var release = new ManualResetEventSlim();
        using (var host = Build<VetoForm>(options => options.PreloadAction = (_, _) => uiThread = Thread.CurrentThread))
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            var form = WaitForMainForm<VetoForm>(host, cancellationToken);
            if (!veto)
            {
                form.Invoke(form.AllowClose);
                _ = form.BeginInvoke(() => release.Wait(UiThread.Limit, CancellationToken.None));
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            try
            {
                await host.StopAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The shutdown timeout elapsed, as intended.
            }
        }

        release.Set();

        _ = await Assert.That(uiThread!.Join(UiThread.Limit)).IsTrue();
    }

    [Test]
    public async Task StopAsync_FromUiThread_DoesNotWaitForItself(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var host = Build<PlainForm>();
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
        var form = WaitForMainForm<PlainForm>(host, cancellationToken);

        var stop = (Task)form.Invoke(() => host.StopAsync(cancellationToken));
#pragma warning disable VSTHRD003
        await stop.WaitAsync(UiThread.Limit, cancellationToken).ConfigureAwait(false);
#pragma warning restore VSTHRD003

        _ = await Assert.That(form.IsDisposed).IsTrue();
    }

    [Test]
    public async Task StopAsync_ContextWithoutMainForm_EndsUiThread(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Thread? uiThread = null;
        var builder = Host.CreateApplicationBuilder();
        _ = builder.Logging.ClearProviders();
        _ = builder.UseWindowsForms<ApplicationContext>(configure: options =>
            options.PreloadAction = (_, _) => uiThread = Thread.CurrentThread
        );
        using var host = builder.Build();
        await host.StartAsync(cancellationToken).ConfigureAwait(false);

        await host.StopAsync(cancellationToken).ConfigureAwait(false);

        _ = await Assert.That(uiThread!.Join(UiThread.Limit)).IsTrue();
    }

    [Test]
    public async Task StopAsync_NeverStarted_Completes(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var host = Build<PlainForm>();
        var service = host.Services.GetServices<IHostedService>().OfType<WindowsFormsHostedService>().Single();

        _ = await Assert.That(service.StopAsync(cancellationToken).IsCompletedSuccessfully).IsTrue();
    }

    private static IHost Build<T>(Action<WindowsFormsOptions>? configure = null)
        where T : Form =>
        Host.CreateDefaultBuilder()
            .ConfigureLogging(logging => logging.ClearProviders())
            .UseWindowsForms<T>(configure)
            .Build();

    private static T WaitForMainForm<T>(IHost host, CancellationToken cancellationToken)
        where T : Form
    {
        cancellationToken.ThrowIfCancellationRequested();

        var form = host.Services.GetRequiredService<T>();
        _ = SpinWait.SpinUntil(() => form.IsHandleCreated || cancellationToken.IsCancellationRequested, UiThread.Limit);
        return form;
    }

#pragma warning disable CA1812
    private sealed class PlainForm : Form { }

    private sealed class ThrowingShowForm : Form
    {
        protected override void SetVisibleCore(bool value) => throw new FormatException("show failed");
    }

    private sealed class VetoForm : Form
    {
        private bool _allowClose;

        public VetoForm() =>
            FormClosing += (_, e) =>
            {
                CloseRequests++;
                e.Cancel = !_allowClose;
                CloseRequested.Set();
            };

        public void AllowClose() => _allowClose = true;

        public int CloseRequests { get; private set; }

        // Not disposed, the form may still be closed while the test ends.
        public ManualResetEventSlim CloseRequested { get; } = new ManualResetEventSlim();
    }
#pragma warning restore CA1812
}
