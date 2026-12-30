namespace NetEvolve.Extensions.Hosting.WinForms.Internals;

using System;
using System.Threading;

// State of one synchronous call: a single object instead of a closure and a delegate.
internal sealed class SendCall<TInput, TResult>(Func<TInput, TResult> action, TInput input)
{
    public static readonly SendOrPostCallback Run = static state =>
    {
        var call = (SendCall<TInput, TResult>)state!;
        call.Result = call._action(call._input);
    };

    private readonly Func<TInput, TResult> _action = action;
    private readonly TInput _input = input;

    public TResult Result { get; private set; } = default!;
}
