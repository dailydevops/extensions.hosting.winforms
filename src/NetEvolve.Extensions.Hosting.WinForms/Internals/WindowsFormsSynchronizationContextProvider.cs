namespace NetEvolve.Extensions.Hosting.WinForms.Internals;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

/// <inheritdoc cref="IWindowsFormsSynchronizationContextProvider" />
[SuppressMessage("Usage", "VSTHRD001:Avoid legacy thread switching APIs", Justification = "As designed.")]
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The source holds no unmanaged resources and must accept late registrations."
)]
internal sealed class WindowsFormsSynchronizationContextProvider : IWindowsFormsSynchronizationContextProvider
{
    // Never disposed: late calls still register on it, and it owns no unmanaged resources.
    private readonly CancellationTokenSource _closed = new CancellationTokenSource();

    internal SynchronizationContext? Context { get; set; }

    /// <inheritdoc/>
    public void Invoke([NotNull] Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Context is null)
        {
            throw new InvalidOperationException("The synchronization context is not set.");
        }

        Context.Send(
            delegate
            {
                action();
            },
            null
        );
    }

    /// <inheritdoc/>
    [return: MaybeNull]
    public TResult Invoke<TResult>([NotNull] Func<TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Context is null)
        {
            throw new InvalidOperationException("The synchronization context is not set.");
        }

        TResult result = default!;
        Context.Send(
            delegate
            {
                result = action();
            },
            null
        );

        return result;
    }

    /// <inheritdoc/>
    [return: MaybeNull]
    public TResult Invoke<TResult, TInput>([NotNull] Func<TInput, TResult> action, TInput input)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Context is null)
        {
            throw new InvalidOperationException("The synchronization context is not set.");
        }

        TResult result = default!;
        Context.Send(
            delegate
            {
                result = action(input);
            },
            null
        );

        return result;
    }

#pragma warning disable NE0009 // Checked by InvokeCoreAsync, so cancellation is reported through the returned task.
    /// <inheritdoc/>
    public ValueTask InvokeAsync([NotNull] Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        return new ValueTask(
            InvokeCoreAsync(
                    static x =>
                    {
                        x();
                        return true;
                    },
                    action,
                    cancellationToken
                )
                .AsTask()
        );
    }

    /// <inheritdoc/>
    public ValueTask<TResult> InvokeAsync<TResult>(
        [NotNull] Func<TResult> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);

        return InvokeCoreAsync(static x => x(), action, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<TResult> InvokeAsync<TResult, TInput>(
        [NotNull] Func<TInput, TResult> action,
        TInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);

        return InvokeCoreAsync(action, input, cancellationToken);
    }

#pragma warning restore NE0009

    // Called when the UI thread ends: nothing pumps the posted calls anymore.
    internal void Close() => _closed.Cancel();

    private async ValueTask<TResult> InvokeCoreAsync<TInput, TResult>(
        Func<TInput, TResult> action,
        TInput input,
        CancellationToken cancellationToken
    )
    {
        if (Context is null)
        {
            throw new InvalidOperationException("The synchronization context is not set.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Already on the UI thread, posting would only deadlock callers who wait for the result.
        if (SynchronizationContext.Current == Context)
        {
            return action(input);
        }

        var invocation = new Invocation<TInput, TResult>(action, input, cancellationToken);

        // Static callbacks with state: no closure and no delegate per call.
        using var cancellation = cancellationToken.UnsafeRegister(Invocation<TInput, TResult>.Cancel, invocation);
        using var closing = _closed.Token.UnsafeRegister(Invocation<TInput, TResult>.Abort, invocation);

        Context.Post(Invocation<TInput, TResult>.Run, invocation);

        return await invocation.Task.ConfigureAwait(true);
    }
}
