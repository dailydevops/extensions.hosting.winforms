namespace NetEvolve.Extensions.Hosting.WinForms.Internals;

using System;
using System.Threading;
using System.Threading.Tasks;

// Either the delegate runs or the call is abandoned, never both. A running delegate is always awaited,
// otherwise its result (e.g. a new form) would be lost.
internal sealed class Invocation<TInput, TResult>(
    Func<TInput, TResult> action,
    TInput input,
    CancellationToken cancellationToken
) : TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously)
{
    public static readonly Action<object?> Cancel = static state =>
    {
        var invocation = (Invocation<TInput, TResult>)state!;
        if (invocation.TryClaim())
        {
            invocation.SetCanceled(invocation._cancellationToken);
        }
    };

    public static readonly Action<object?> Abort = static state =>
    {
        var invocation = (Invocation<TInput, TResult>)state!;
        if (invocation.TryClaim())
        {
            invocation.SetException(new InvalidOperationException("The UI thread has ended."));
        }
    };

    public static readonly SendOrPostCallback Run = static state => ((Invocation<TInput, TResult>)state!).Execute();

    private readonly CancellationToken _cancellationToken = cancellationToken;
    private int _claimed;

    private bool TryClaim() => Interlocked.Exchange(ref _claimed, 1) == 0;

    private void Execute()
    {
        if (!TryClaim())
        {
            return;
        }

        try
        {
            SetResult(action(input));
        }
        catch (Exception e)
        {
            SetException(e);
        }
    }
}
