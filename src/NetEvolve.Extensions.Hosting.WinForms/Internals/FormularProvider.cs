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
    // Only the keys matter: the forms which already have a scope bound to them.
    private readonly ConditionalWeakTable<Form, object?> _scopedForms = new ConditionalWeakTable<Form, object?>();

    /// <inheritdoc />
    public T GetFormular<T>()
        where T : Form => OnUiThread(static services => services.GetRequiredService<T>(), serviceProvider);

    /// <inheritdoc />
    public ValueTask<T> GetFormularAsync<T>(CancellationToken cancellationToken = default)
        where T : Form =>
        // The provider checks the token and reports cancellation through the returned task.
        synchronizationContext.InvokeAsync(
            static services => services.GetRequiredService<T>(),
            serviceProvider,
            cancellationToken
        );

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
        where T : Form => OnUiThread(static provider => provider.CreateScopedForm<T>(), this);

    /// <inheritdoc />
    public T GetScopedForm<T>([NotNull] IServiceScope scope)
        where T : Form
    {
        ArgumentNullException.ThrowIfNull(scope);

        return OnUiThread(static services => services.GetRequiredService<T>(), scope.ServiceProvider);
    }

    /// <inheritdoc />
    public ValueTask<T> GetScopedFormAsync<T>(CancellationToken cancellationToken = default)
        where T : Form =>
        synchronizationContext.InvokeAsync(static provider => provider.CreateScopedForm<T>(), this, cancellationToken);

#pragma warning disable NE0009 // Checked by InvokeAsync, so cancellation is reported through the returned task.
    /// <inheritdoc />
    public ValueTask<T> GetScopedFormAsync<T>(IServiceScope scope, CancellationToken cancellationToken = default)
        where T : Form
    {
        ArgumentNullException.ThrowIfNull(scope);

        return synchronizationContext.InvokeAsync(
            static services => services.GetRequiredService<T>(),
            scope.ServiceProvider,
            cancellationToken
        );
    }

#pragma warning restore NE0009

    // Before the UI thread has started there is nothing to marshal to.
    private T OnUiThread<TState, T>(Func<TState, T> factory, TState state) =>
        synchronizationContext.Context is null ? factory(state) : synchronizationContext.Invoke(factory, state)!;

    private T CreateScopedForm<T>()
        where T : Form
    {
        var scope = serviceProvider.CreateAsyncScope();
        try
        {
            var form = scope.ServiceProvider.GetRequiredService<T>();

            // A singleton form is returned again and again, only its first scope is bound to it.
            if (_scopedForms.TryAdd(form, null))
            {
                DisposeWithForm(form, scope);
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

    // Separate method, so the closure is only allocated when a scope is bound.
    private static void DisposeWithForm(Form form, AsyncServiceScope scope) =>
        form.Disposed += (_, _) => DisposeScope(scope);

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
