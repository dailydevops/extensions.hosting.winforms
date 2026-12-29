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

    /// <inheritdoc/>
    public async ValueTask InvokeAsync([NotNull] Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        _ = await InvokeCoreAsync(
                static x =>
                {
                    x();
                    return true;
                },
                action,
                cancellationToken
            )
            .ConfigureAwait(true);
    }

    /// <inheritdoc/>
    public async ValueTask<TResult> InvokeAsync<TResult>(
        [NotNull] Func<TResult> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        return await InvokeCoreAsync(static x => x(), action, cancellationToken).ConfigureAwait(true);
    }

    /// <inheritdoc/>
    public async ValueTask<TResult> InvokeAsync<TResult, TInput>(
        [NotNull] Func<TInput, TResult> action,
        TInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        return await InvokeCoreAsync(action, input, cancellationToken).ConfigureAwait(true);
    }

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

        var tcs = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Either the delegate runs or the call is abandoned, never both. A running delegate is always awaited,
        // otherwise its result (e.g. a new form) would be lost.
        var claimed = 0;
        bool TryClaim() => Interlocked.Exchange(ref claimed, 1) == 0;

        using var cancellation = cancellationToken.Register(() =>
        {
            if (TryClaim())
            {
                tcs.SetCanceled(cancellationToken);
            }
        });
        using var closing = _closed.Token.Register(() =>
        {
            if (TryClaim())
            {
                tcs.SetException(new InvalidOperationException("The UI thread has ended."));
            }
        });

        Context.Post(
            delegate
            {
                if (!TryClaim())
                {
                    return;
                }

                try
                {
                    tcs.SetResult(action(input));
                }
                catch (Exception e)
                {
                    tcs.SetException(e);
                }
            },
            null
        );

        return await tcs.Task.ConfigureAwait(true);
    }
}
