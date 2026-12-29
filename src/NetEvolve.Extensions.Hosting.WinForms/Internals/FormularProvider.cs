namespace NetEvolve.Extensions.Hosting.WinForms.Internals;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;

/// <inheritdoc cref="IFormularProvider" />
internal sealed class FormularProvider(
    IServiceProvider serviceProvider,
    WindowsFormsSynchronizationContextProvider synchronizationContext
) : IFormularProvider
{
    private readonly ConditionalWeakTable<Form, IServiceScope> _scopes =
        new ConditionalWeakTable<Form, IServiceScope>();

    /// <inheritdoc />
    public T GetFormular<T>()
        where T : Form => OnUiThread(serviceProvider.GetRequiredService<T>);

    /// <inheritdoc />
    public async ValueTask<T> GetFormularAsync<T>(CancellationToken cancellationToken = default)
        where T : Form
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await synchronizationContext
            .InvokeAsync(serviceProvider.GetRequiredService<T>, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Form GetMainFormular()
    {
        var context = serviceProvider.GetRequiredService<ApplicationContext>();

        if (context.MainForm is null)
        {
            throw new InvalidOperationException("The main form is not set.");
        }

        return context.MainForm;
    }

    /// <inheritdoc />
    public ValueTask<Form> GetMainFormularAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var context = serviceProvider.GetRequiredService<ApplicationContext>();

        if (context.MainForm is null)
        {
            throw new InvalidOperationException("The main form is not set.");
        }

        return new ValueTask<Form>(context.MainForm);
    }

    /// <inheritdoc />
    public T GetScopedForm<T>()
        where T : Form => OnUiThread(CreateScopedForm<T>);

    /// <inheritdoc />
    public T GetScopedForm<T>([NotNull] IServiceScope scope)
        where T : Form
    {
        ArgumentNullException.ThrowIfNull(scope);

        return OnUiThread(scope.ServiceProvider.GetRequiredService<T>);
    }

    /// <inheritdoc />
    public async ValueTask<T> GetScopedFormAsync<T>(CancellationToken cancellationToken = default)
        where T : Form
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await synchronizationContext.InvokeAsync(CreateScopedForm<T>, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<T> GetScopedFormAsync<T>(IServiceScope scope, CancellationToken cancellationToken = default)
        where T : Form
    {
        ArgumentNullException.ThrowIfNull(scope);

        cancellationToken.ThrowIfCancellationRequested();

        return await synchronizationContext
            .InvokeAsync(scope.ServiceProvider.GetRequiredService<T>, cancellationToken)
            .ConfigureAwait(false);
    }

    // Before the UI thread has started there is nothing to marshal to.
    private T OnUiThread<T>(Func<T> factory) =>
        synchronizationContext.Context is null ? factory() : synchronizationContext.Invoke(factory)!;

    private T CreateScopedForm<T>()
        where T : Form
    {
        var scope = serviceProvider.CreateAsyncScope();
        try
        {
            var form = scope.ServiceProvider.GetRequiredService<T>();

            // A singleton form is returned again and again, only its first scope is bound to it.
            if (_scopes.TryAdd(form, scope))
            {
                form.Disposed += (_, _) => DisposeScope(scope);
            }
            else
            {
                DisposeScope(scope);
            }

            return form;
        }
        catch
        {
            DisposeScope(scope);
            throw;
        }
    }

    private static void DisposeScope(AsyncServiceScope scope)
    {
        var disposal = scope.DisposeAsync();
        if (disposal.IsCompleted)
        {
            // Surfaces exceptions of synchronous disposal to the caller.
            disposal.GetAwaiter().GetResult();
        }
        else
        {
            _ = disposal.AsTask();
        }
    }
}
