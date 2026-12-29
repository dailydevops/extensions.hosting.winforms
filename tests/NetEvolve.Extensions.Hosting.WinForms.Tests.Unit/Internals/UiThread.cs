namespace NetEvolve.Extensions.Hosting.WinForms.Tests.Unit.Internals;

using System;
using System.Threading;
using System.Windows.Forms;
using NetEvolve.Extensions.Hosting.WinForms.Internals;

// Real message loop on a background thread, so a deadlock cannot keep the test process alive.
internal sealed class UiThread : IDisposable
{
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    public UiThread()
    {
        using var ready = new ManualResetEventSlim();
        Thread = new Thread(() =>
        {
            WindowsFormsSynchronizationContext.AutoInstall = false;
            var context = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(context);
            Provider.Context = context;
            context.Post(_ => ready.Set(), null);
            Application.Run(new ApplicationContext());
        })
        {
            IsBackground = true,
        };
        Thread.SetApartmentState(ApartmentState.STA);
        Thread.Start();
        _ = ready.Wait(Limit);
    }

    public WindowsFormsSynchronizationContextProvider Provider { get; } =
        new WindowsFormsSynchronizationContextProvider();

    public Thread Thread { get; }

#pragma warning disable VSTHRD001 // The raw message loop is what the tests need.
    public void Post(Action action) => Provider.Context!.Post(_ => action(), null);
#pragma warning restore VSTHRD001

    public void Dispose() => Post(Application.ExitThread);
}
