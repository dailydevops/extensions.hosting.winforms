namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using NetEvolve.Extensions.Hosting.WinForms.Internals;

// The synchronous API and a concrete IFormularProvider are what is under test.
#pragma warning disable CA1849, CA1859, S6966, VSTHRD103
[NotInParallel]
public sealed class FormularProviderRegressionTests
{
    [Test]
    public async Task GetFormular_FromFormConstructionGraph_DoesNotDeadlock(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        IFormularProvider provider = null!;
        using var services = new ServiceCollection()
            .AddTransient<ChildForm>()
            .AddTransient(unused =>
            {
                _ = provider.GetFormular<ChildForm>();
                return new ParentForm();
            })
            .BuildServiceProvider();
        provider = new FormularProvider(services, ui.Provider);

        var pending = provider.GetFormularAsync<ParentForm>(cancellationToken).AsTask();

        _ = await Assert
            .That(await pending.WaitAsync(UiThread.Limit, cancellationToken).ConfigureAwait(false))
            .IsNotNull();
    }

    [Test]
    public async Task GetFormular_OnUiThreadWhileAsyncRequestPending_DoesNotDeadlock(
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        using var services = new ServiceCollection()
            .AddTransient<ParentForm>()
            .AddTransient<ChildForm>()
            .BuildServiceProvider();
        var provider = new FormularProvider(services, ui.Provider);
        using var entered = new ManualResetEventSlim();
        using var requested = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();

        ui.Post(() =>
        {
            entered.Set();
            _ = requested.Wait(UiThread.Limit, cancellationToken);
            _ = provider.GetFormular<ChildForm>();
            done.Set();
        });
        _ = entered.Wait(UiThread.Limit, cancellationToken);
        var pending = provider.GetFormularAsync<ParentForm>(cancellationToken).AsTask();
        requested.Set();

        _ = await Assert.That(done.Wait(UiThread.Limit, cancellationToken)).IsTrue();
        _ = await pending.ConfigureAwait(false);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GetFormular_FromWorkerThread_CreatesFormOnUiThread(
        bool scoped,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var ui = new UiThread();
        Thread? constructedOn = null;
        using var services = new ServiceCollection()
            .AddTransient(_ =>
            {
                constructedOn = Thread.CurrentThread;
                return new ChildForm();
            })
            .BuildServiceProvider();
        var provider = new FormularProvider(services, ui.Provider);

        _ = await Task.Run(
                () => scoped ? provider.GetScopedForm<ChildForm>() : provider.GetFormular<ChildForm>(),
                cancellationToken
            )
            .WaitAsync(UiThread.Limit, cancellationToken)
            .ConfigureAwait(false);

        _ = await Assert.That(constructedOn).IsSameReferenceAs(ui.Thread);
    }

    [Test]
    public async Task GetScopedForm_SingletonForm_DoesNotAccumulateScopes()
    {
        using var services = new ServiceCollection().AddSingleton<ChildForm>().BuildServiceProvider();
        var tracking = new TrackingScopeFactory(services);
        var provider = new FormularProvider(tracking, new WindowsFormsSynchronizationContextProvider());

        Resolve(provider);
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        _ = await Assert.That(tracking.Scopes.Count(x => x.IsAlive)).IsLessThanOrEqualTo(1);
        GC.KeepAlive(services.GetRequiredService<ChildForm>());
    }

    [Test]
    public async Task GetScopedForm_AsyncDisposableDependency_DisposedWithForm()
    {
        using var services = new ServiceCollection()
            .AddScoped<AsyncOnly>()
            .AddTransient<AsyncDependencyForm>()
            .BuildServiceProvider();
        var provider = new FormularProvider(services, new WindowsFormsSynchronizationContextProvider());
        var form = provider.GetScopedForm<AsyncDependencyForm>();

        form.Dispose();

        _ = await Assert.That(form.Dependency.IsDisposed).IsTrue();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Resolve(FormularProvider provider)
    {
        for (var i = 0; i < 100; i++)
        {
            _ = provider.GetScopedForm<ChildForm>();
        }
    }

#pragma warning disable CA1812
    private sealed class ParentForm : Form { }

    private sealed class ChildForm : Form { }

    private sealed class AsyncOnly : IAsyncDisposable
    {
        public bool IsDisposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AsyncDependencyForm(AsyncOnly dependency) : Form
    {
        public AsyncOnly Dependency { get; } = dependency;
    }
#pragma warning restore CA1812

    private sealed class TrackingScopeFactory(IServiceProvider inner) : IServiceProvider, IServiceScopeFactory
    {
        public List<WeakReference> Scopes { get; } = [];

        public object? GetService(Type serviceType) =>
            serviceType == typeof(IServiceScopeFactory) ? this : inner.GetService(serviceType);

        public IServiceScope CreateScope()
        {
            var scope = inner.GetRequiredService<IServiceScopeFactory>().CreateScope();
            Scopes.Add(new WeakReference(scope));
            return scope;
        }
    }
}
