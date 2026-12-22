using Avalonia.Threading;

namespace Bridge;

/// <summary>What the shared clipboard code needs from the app's window thread, with the names WinForms uses.</summary>
public sealed class UiThread
{
    public bool IsHandleCreated => true;
    public bool IsDisposed { get; private set; }
    public void Close() => IsDisposed = true;
    public void Invoke(Action a) { if (Dispatcher.UIThread.CheckAccess()) a(); else Dispatcher.UIThread.Invoke(a); }
    public void BeginInvoke(Action a) => Dispatcher.UIThread.Post(a);
}
