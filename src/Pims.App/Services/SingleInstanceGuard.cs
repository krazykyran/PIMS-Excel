using System.Runtime.InteropServices;

namespace Pims.App.Services;

/// <summary>
/// Ensures only one PIMS process runs per user session. A second launch signals the
/// existing instance to activate its main window, then exits.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\PIMS-SingleInstance";
    private const string ActivateEventName = @"Local\PIMS-ActivateExisting";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _listener;
    private Action? _activateExisting;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, EventWaitHandle activateEvent)
    {
        _mutex = mutex;
        _activateEvent = activateEvent;
        _listener = new Thread(ListenForActivation)
        {
            IsBackground = true,
            Name = "PIMS-SingleInstance"
        };
        _listener.Start();
    }

    /// <summary>
    /// Tries to become the sole running instance. When false, the existing instance
    /// has been asked to come to the foreground.
    /// </summary>
    public static bool TryAcquire(out SingleInstanceGuard? guard)
    {
        var mutex = new Mutex(initiallyOwned: false, name: MutexName);
        bool ownsMutex;
        try
        {
            ownsMutex = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // Previous instance crashed without releasing — we now own it.
            ownsMutex = true;
        }

        if (!ownsMutex)
        {
            mutex.Dispose();
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                existing.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // Existing instance has not published the activate event yet.
            }

            guard = null;
            return false;
        }

        var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        guard = new SingleInstanceGuard(mutex, activateEvent);
        return true;
    }

    public void SetActivateHandler(Action activateExisting) =>
        _activateExisting = activateExisting;

    private void ListenForActivation()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                if (_activateEvent.WaitOne(500) && !_cts.IsCancellationRequested)
                {
                    _activateExisting?.Invoke();
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                // Keep listening; activation is best-effort.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        try
        {
            _activateEvent.Set();
        }
        catch
        {
            // Ignore
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch
        {
            // Ignore if not owned
        }

        _activateEvent.Dispose();
        _mutex.Dispose();
        _cts.Dispose();
    }
}

internal static class NativeWindowActivation
{
    private const int SwRestore = 9;

    public static void BringToForeground(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SwRestore);
        }

        SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);
}
