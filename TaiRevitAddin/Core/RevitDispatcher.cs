using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Autodesk.Revit.UI;

namespace TaiRevitAddin.Core
{
    /// <summary>
    /// Bộ điều phối ExternalEvent chuẩn Revit API:
    /// Chuyển tiếp mọi lệnh từ HTTP/MCP Server vào đúng Main UI Thread của Revit một cách an toàn tuyệt đối.
    /// </summary>
    public class RevitDispatcher : IExternalEventHandler
    {
        private class DispatchItem
        {
            public Func<UIApplication, object> Work { get; set; }
            public TaskCompletionSource<object> Tcs { get; set; }
        }

        private readonly ConcurrentQueue<DispatchItem> _queue = new ConcurrentQueue<DispatchItem>();
        private ExternalEvent _externalEvent;

        public void Initialize()
        {
            _externalEvent = ExternalEvent.Create(this);
        }

        public Task<object> RunOnRevitThreadAsync(Func<UIApplication, object> work)
        {
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Enqueue(new DispatchItem { Work = work, Tcs = tcs });
            _externalEvent?.Raise();
            return tcs.Task;
        }

        public void Execute(UIApplication app)
        {
            while (_queue.TryDequeue(out var item))
            {
                try
                {
                    object result = item.Work(app);
                    item.Tcs.TrySetResult(result);
                }
                catch (Exception ex)
                {
                    item.Tcs.TrySetException(ex);
                }
            }
        }

        public string GetName() => "TaiRevitAddin_AI_Bridge_Dispatcher";
    }
}
