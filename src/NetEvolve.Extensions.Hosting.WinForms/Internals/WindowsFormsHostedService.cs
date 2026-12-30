namespace NetEvolve.Extensions.Hosting.WinForms.Internals;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

internal sealed partial class WindowsFormsHostedService(
    IOptions<WindowsFormsOptions> options,
    IHostApplicationLifetime applicationLifetime,
    IServiceProvider serviceProvider,
    WindowsFormsSynchronizationContextProvider synchronizationContextProvider,
    ILogger<WindowsFormsHostedService> logger
) : IHostedService, IDisposable
{
    private readonly TaskCompletionSource _uiThreadStarted = new TaskCompletionSource(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly TaskCompletionSource _uiThreadExited = new TaskCompletionSource(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private Thread? _uiThread;

    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Owned by the container.")]
    private ApplicationContext? _applicationContext;
    private CancellationToken _startCancellationToken;
    private CancellationTokenRegistration _cancellationTokenRegistration;
    private readonly WindowsFormsOptions _options = options.Value;
    private volatile bool _isMessageLoopRunning;
    private bool _disposedValue;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _cancellationTokenRegistration = applicationLifetime.ApplicationStopping.Register(
            state =>
            {
                if (state is WindowsFormsHostedService hostedService)
                {
                    hostedService.OnApplicationStopping();
                }
            },
            this
        );

        _startCancellationToken = cancellationToken;
        _uiThread = new Thread(RunUIThread);
        _uiThread.SetApartmentState(ApartmentState.STA);
        _uiThread.Name = "Hosting UI Thread";
        _uiThread.Start();

        return _uiThreadStarted.Task.WaitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The UI thread cannot wait for its own end.
        if (_uiThread is null || _uiThread == Thread.CurrentThread)
        {
            return Task.CompletedTask;
        }

        return _uiThreadExited.Task.WaitAsync(cancellationToken);
    }

    private void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                _cancellationTokenRegistration.Dispose();

                // The host is gone, e.g. after the shutdown timeout. The message loop must not keep the process alive.
                if (_isMessageLoopRunning)
                {
#pragma warning disable VSTHRD001 // Posting to the raw message loop is the point.
                    synchronizationContextProvider.Context!.Post(_ => _applicationContext!.ExitThread(), null);
#pragma warning restore VSTHRD001
                }
            }

            _disposedValue = true;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void OnThreadExit(object? sender, EventArgs e)
    {
        _isMessageLoopRunning = false;
        applicationLifetime.StopApplication();
    }

    private void OnApplicationStopping()
    {
        if (!_isMessageLoopRunning)
        {
            return;
        }

        // Both are set before the message loop is reported as running.
        var applicationContext = _applicationContext!;

        // Never block the caller of StopApplication, the UI thread may be busy or even waiting for it.
        if (Thread.CurrentThread == _uiThread)
        {
            CloseUI(applicationContext);
        }
        else
        {
#pragma warning disable VSTHRD001 // Posting to the raw message loop is the point.
            synchronizationContextProvider.Context!.Post(_ => CloseUI(applicationContext), null);
#pragma warning restore VSTHRD001
        }
    }

    private static void CloseUI(ApplicationContext applicationContext)
    {
        var mainForm = applicationContext.MainForm;

        if (mainForm is not null && mainForm.IsHandleCreated)
        {
            // Closing disposes the form, unless a FormClosing handler cancels it. Then the UI stays open.
            mainForm.Close();
        }
        else
        {
            applicationContext.ExitThread();
        }
    }

    private void RunUIThread()
    {
        try
        {
            StartUIThread();
        }
        finally
        {
            synchronizationContextProvider.Close();
            _ = _uiThreadExited.TrySetResult();
        }
    }

    private void StartUIThread()
    {
        ApplicationContext applicationContext;
        try
        {
            _ = Application.SetHighDpiMode(_options.HighDpiMode);
            Application.SetCompatibleTextRenderingDefault(_options.CompatibleTextRenderingDefault);
            if (_options.EnableVisualStyles)
            {
                Application.EnableVisualStyles();
            }

            if (_options.DefaultFont is not null)
            {
                Application.SetDefaultFont(_options.DefaultFont);
            }

            // Disable the auto install of the WindowsFormsSynchronizationContext.
            WindowsFormsSynchronizationContext.AutoInstall = false;

            // Create the WindowsFormsSynchronizationContext and set it as the current synchronization context.
            synchronizationContextProvider.Context = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(synchronizationContextProvider.Context);

            if (_options.PreloadAction is not null)
            {
                using (var scope = serviceProvider.CreateScope())
                {
                    var formsProvider = scope.ServiceProvider.GetRequiredService<IFormularProvider>();
                    _options.PreloadAction.Invoke(scope.ServiceProvider, formsProvider);
                }
            }

            applicationContext = serviceProvider.GetRequiredService<ApplicationContext>();
        }
        catch (Exception ex)
        {
            _ = _uiThreadStarted.TrySetException(ex);
            return;
        }

        // A stop or cancellation during startup (e.g. by the PreloadAction) has no message loop to end yet.
        if (
            applicationLifetime.ApplicationStopping.IsCancellationRequested
            || _startCancellationToken.IsCancellationRequested
        )
        {
            _ = _uiThreadStarted.TrySetResult();
            return;
        }

        _applicationContext = applicationContext;
        Application.ThreadExit += OnThreadExit;
        try
        {
            _isMessageLoopRunning = true;
            _ = _uiThreadStarted.TrySetResult();
            Application.Run(applicationContext);
        }
        catch (Exception ex)
        {
            // Startup is already reported as successful, so the host has to be stopped instead.
            _isMessageLoopRunning = false;
            LogMessageLoopFailed(logger, ex);
            applicationLifetime.StopApplication();
        }
        finally
        {
            _isMessageLoopRunning = false;
            Application.ThreadExit -= OnThreadExit;
        }
    }

    [LoggerMessage(1, LogLevel.Critical, "The Windows Forms message loop failed.")]
    private static partial void LogMessageLoopFailed(ILogger logger, Exception exception);
}
