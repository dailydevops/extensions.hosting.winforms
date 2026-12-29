namespace NetEvolve.Extensions.Hosting.WinForms.Internals;

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

internal sealed class WindowsFormsHostedService(
    IOptions<WindowsFormsOptions> options,
    IHostApplicationLifetime applicationLifetime,
    IServiceProvider serviceProvider,
    WindowsFormsSynchronizationContextProvider synchronizationContextProvider
) : IHostedService, IDisposable
{
    private readonly TaskCompletionSource _uiThreadStarted = new TaskCompletionSource(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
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

        var uiThread = new Thread(RunUIThread);
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Name = "Hosting UI Thread";
        uiThread.Start();

        return _uiThreadStarted.Task.WaitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                _cancellationTokenRegistration.Dispose();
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

        var applicationContext = serviceProvider.GetService<ApplicationContext>();
        var mainForm = applicationContext?.MainForm;

        // If the main form is not null and the handle is created, close and dispose it.
        if (mainForm is not null && mainForm.IsHandleCreated)
        {
            mainForm.Invoke(() =>
            {
                mainForm.Close();
                mainForm.Dispose();
            });
        }
        else if (synchronizationContextProvider.Context is not null)
        {
            synchronizationContextProvider.Invoke(() => applicationContext?.ExitThread());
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

        // A stop requested during startup (e.g. by the PreloadAction) has no message loop to end yet.
        if (applicationLifetime.ApplicationStopping.IsCancellationRequested)
        {
            _ = _uiThreadStarted.TrySetResult();
            return;
        }

        Application.ThreadExit += OnThreadExit;
        try
        {
            _isMessageLoopRunning = true;
            _ = _uiThreadStarted.TrySetResult();
            Application.Run(applicationContext);
        }
        finally
        {
            _isMessageLoopRunning = false;
            Application.ThreadExit -= OnThreadExit;
        }
    }
}
