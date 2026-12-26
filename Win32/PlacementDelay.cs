using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Bemo
{
    /// A normal timer tick between documents can add hundreds of milliseconds to
    /// a group resize. Use a one-shot timer without changing system timer resolution.
    public sealed class PlacementDelay : WaitHandle
    {
        const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 2;
        const uint TIMER_MODIFY_STATE = 0x0002;
        const uint SYNCHRONIZE = 0x00100000;

        [DllImport("kernel32.dll")]
        static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);

        [DllImport("kernel32.dll")]
        static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period,
            IntPtr completion, IntPtr argument, bool resume);

        PlacementDelay()
        {
            SafeWaitHandle = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero,
                CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, SYNCHRONIZE | TIMER_MODIFY_STATE);
        }

        public static void Schedule(int milliseconds, Action next)
        {
            var timer = new PlacementDelay();
            if (!timer.SafeWaitHandle.IsInvalid)
            {
                // Arm only after registration so even an immediate callback can unregister.
                RegisteredWaitHandle wait = null;
                wait = ThreadPool.RegisterWaitForSingleObject(timer, (_, _) =>
                {
                    wait.Unregister(null);
                    timer.Dispose();
                    next();
                }, null, Timeout.Infinite, true);
                long due = -milliseconds * TimeSpan.TicksPerMillisecond;
                if (SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                    return;
                wait.Unregister(null);
            }
            timer.Dispose();
            // Older Windows versions do not support high-resolution timers.
            Task.Delay(milliseconds).ContinueWith(_ => next(), TaskScheduler.Default);
        }
    }
}
