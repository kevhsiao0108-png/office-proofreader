using System.Windows.Threading;

namespace Proofreader.App;

/// <summary>專門跟其他程式溝通的 STA 執行緒，Office 忙碌時不會卡住本程式的畫面。</summary>
public sealed class OfficeWorker
{
    readonly Dispatcher _dispatcher;

    public OfficeWorker()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            Native.CoRegisterMessageFilter(new RetryFilter(), out _);
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Office" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = ready.Task.Result;
    }

    public Task<T> Run<T>(Func<T> work) => _dispatcher.InvokeAsync(work).Task;
    public Task Run(Action work) => _dispatcher.InvokeAsync(work).Task;
}
