// Waiting for WinRT operations on a worker thread (System.Runtime.WindowsRuntime can't be used with the split metadata).

using System;
using System.Diagnostics;
using System.Threading;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace MacDock
{
    static class WinRt
    {
        static void Finish(IAsyncInfo op, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (op.Status == AsyncStatus.Started)
            {
                if (sw.ElapsedMilliseconds > ms) { op.Cancel(); throw new TimeoutException("Windows didn't answer in time"); }
                Thread.Sleep(5);
            }
            if (op.Status != AsyncStatus.Completed) throw new InvalidOperationException(op.ErrorCode == null ? "Cancelled" : op.ErrorCode.Message);
        }

        public static void Wait(IAsyncAction op, int ms = 30000) { Finish(op, ms); }
        public static T Wait<T>(IAsyncOperation<T> op, int ms = 30000) { Finish(op, ms); return op.GetResults(); }
        public static T Wait<T, P>(IAsyncOperationWithProgress<T, P> op, int ms = 30000) { Finish(op, ms); return op.GetResults(); }

        public static byte[] Read(DataReader reader, uint size)
        {
            var load = reader.LoadAsync(size);
            Finish(load, 30000);
            var data = new byte[load.GetResults()];
            reader.ReadBytes(data);
            return data;
        }
    }
}
