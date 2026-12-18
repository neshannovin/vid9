using System.Windows;
using System.Windows.Threading;

namespace BatchVideoStudio.App;

public partial class App : Application
{
    private bool _smokeTestMode;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        StartupDiagnostics.Write("Application object created.");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _smokeTestMode = e.Args.Any(argument =>
            string.Equals(argument, "--smoke-test", StringComparison.OrdinalIgnoreCase));

        StartupDiagnostics.Write(
            $"Startup started. SmokeTest={_smokeTestMode}; OS={Environment.OSVersion}; " +
            $"Runtime={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; " +
            $"BaseDirectory={AppContext.BaseDirectory}");

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            StartupDiagnostics.Write("Main window Show() completed.");

            if (_smokeTestMode)
            {
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    if (!window.IsLoaded || !window.IsVisible || window.Content is null)
                    {
                        StartupDiagnostics.Write("Smoke test failed: main window did not finish loading.");
                        Shutdown(2);
                        return;
                    }

                    StartupDiagnostics.Write("Smoke test passed: main window loaded successfully.");
                    Shutdown(0);
                }));
            }
        }
        catch (Exception exception)
        {
            StartupDiagnostics.Write("Fatal exception during application startup.", exception);
            if (!_smokeTestMode)
            {
                MessageBox.Show(
                    $"برنامه نتوانست اجرا شود.{Environment.NewLine}{Environment.NewLine}{exception.Message}{Environment.NewLine}{Environment.NewLine}گزارش کامل در این مسیر ذخیره شده است:{Environment.NewLine}{StartupDiagnostics.LogFilePath}",
                    "خطا در اجرای Batch Video Studio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        StartupDiagnostics.Write("Unhandled UI dispatcher exception.", e.Exception);
        e.Handled = true;
        if (_smokeTestMode)
        {
            Shutdown(1);
            return;
        }

        MessageBox.Show(
            $"یک خطای پیش‌بینی‌نشده رخ داد.{Environment.NewLine}{Environment.NewLine}{e.Exception.Message}{Environment.NewLine}{Environment.NewLine}گزارش کامل:{Environment.NewLine}{StartupDiagnostics.LogFilePath}",
            "خطای برنامه",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        StartupDiagnostics.Write("Unhandled AppDomain exception. IsTerminating=" + e.IsTerminating, e.ExceptionObject as Exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        StartupDiagnostics.Write("Unobserved task exception.", e.Exception);
        e.SetObserved();
    }
}
