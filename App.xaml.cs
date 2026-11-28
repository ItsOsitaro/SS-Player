using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace SSPlayer;

/// <summary>
/// Entry point for SS Player — WinUI 3 unpackaged application.
/// Enforces single-instance architecture via Mutex and Named Pipe forwarding.
/// </summary>
public partial class App : Application
{
    private const string PipeName = "SSPlayer_SingleInstance_Pipe";
    private static Mutex? _singleInstanceMutex;
    private static CancellationTokenSource? _pipeCts;

    private MainWindow? _mainWindow;

    public static event Action<string>? FileActivatedFromPipe;

    public static void OnFileActivatedFromPipe(string fileOrCmd)
    {
        FileActivatedFromPipe?.Invoke(fileOrCmd);
    }

    public App()
    {
        _singleInstanceMutex = new Mutex(true, "SSPlayer_SingleInstance_Mutex_Global", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            var cmdArgs = Environment.GetCommandLineArgs();
            string payload = "ACTIVATE";
            if (cmdArgs.Length > 2 && string.Equals(cmdArgs[1], "--enqueue", StringComparison.OrdinalIgnoreCase))
            {
                payload = "ENQUEUE|" + cmdArgs[2].Trim().Trim('"');
            }
            else if (cmdArgs.Length > 1 && !string.IsNullOrWhiteSpace(cmdArgs[1]))
            {
                payload = cmdArgs[1].Trim().Trim('"');
            }

            SendArgsToRunningInstance(payload);
            Environment.Exit(0);
            return;
        }

        StartPipeServer();

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            LogException("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            LogException("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        this.UnhandledException += (s, e) =>
        {
            LogException("Application.UnhandledException", e.Exception);
            e.Handled = false;
        };

        InitializeComponent();
    }

    private static void SendArgsToRunningInstance(string payload)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500); // 1.5s timeout
            using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
            writer.WriteLine(payload);
        }
        catch
        {
            // Fail silently if running instance did not respond in time
        }
    }

    private static void StartPipeServer()
    {
        _pipeCts = new CancellationTokenSource();
        var token = _pipeCts.Token;

        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    using var reader = new StreamReader(server, Encoding.UTF8);
                    string? line = await reader.ReadLineAsync();

                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        OnFileActivatedFromPipe(line.Trim().Trim('"'));
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    try
                    {
                        await Task.Delay(200, token).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }, token);
    }

    public static void ReleaseSingleInstance()
    {
        try
        {
            _pipeCts?.Cancel();
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch
        {
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _mainWindow = new MainWindow();
            _mainWindow.Activate();
        }
        catch (Exception ex)
        {
            LogException("App.OnLaunched", ex);
            throw;
        }
    }

    [ThreadStatic]
    private static bool _inLogException;

    private static void LogException(string source, Exception? ex)
    {
        if (_inLogException) return;
        _inLogException = true;
        try
        {
            string envStack = Environment.StackTrace;
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{source}] HResult=0x{ex?.HResult ?? 0:X8} {ex?.GetType().FullName}: {ex?.Message}\n{ex?.StackTrace}\nCALLSITE:\n{envStack}\n";
            if (ex?.InnerException != null)
            {
                entry += $"InnerException: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}\n{ex.InnerException.StackTrace}\n";
            }

            try
            {
                Services.AppPaths.EnsureDirectory(Services.AppPaths.LogsDirectory);
                string appDataLog = Path.Combine(Services.AppPaths.LogsDirectory, "crash.log");
                File.AppendAllText(appDataLog, entry + "\n");
            }
            catch { }

            string logPath = Path.Combine(AppContext.BaseDirectory, "startup_error.log");
            File.AppendAllText(logPath, entry + "\n");
        }
        catch
        {
            // Avoid crashing in the crash logger
        }
        finally
        {
            _inLogException = false;
        }
    }
}
