using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// No máximo um aviso pendente na fila da interface. A precisão do temporizador
// vale só para esta instância, sem alterar a resolução do relógio do Windows.
sealed class Pulse : IDisposable
{
    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW")]
    static extern IntPtr CreateTimer(IntPtr attributes, IntPtr name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period,
        IntPtr callback, IntPtr argument, bool wake);

    readonly AutoResetEvent change = new AutoResetEvent(false);
    readonly SynchronizationContext ui;
    readonly SendOrPostCallback deliver;
    readonly Thread thread;
    readonly Action tick;
    volatile int interval = Timeout.Infinite;
    volatile bool closed;
    int posted;

    public Pulse(Action tick)
    {
        this.tick = tick;
        deliver = Deliver;
        ui = SynchronizationContext.Current;
        if (ui == null) throw new InvalidOperationException("A interface ainda não iniciou.");
        thread = new Thread(Loop) { Name = "Spell Audio • leitura", IsBackground = true };
        thread.Start();
    }

    public int Interval
    {
        get { return interval; }
        set
        {
            if (value == interval || closed) return;
            interval = value <= 0 ? Timeout.Infinite : value;
            change.Set();
        }
    }

    public void Stop() { Interval = Timeout.Infinite; }

    void Deliver(object state)
    {
        try
        {
            if (!closed && interval > 0) tick();
        }
        finally { Interlocked.Exchange(ref posted, 0); }
    }

    internal sealed class NativeTimer : WaitHandle
    {
        public NativeTimer(IntPtr handle) { SafeWaitHandle = new SafeWaitHandle(handle, true); }

        // Só para o decodificador sem dispositivo de saída. O mixer não espera.
        internal static void YieldToCodec(NativeTimer timer, int microseconds)
        {
            long due = -microseconds * 10L;
            if (timer != null && SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                timer.WaitOne(10);
            else Thread.Sleep(1);
        }
    }

    internal static NativeTimer NewTimer()
    {
        const uint highResolution = 2, modifyAndWait = 0x00100002;
        var handle = CreateTimer(IntPtr.Zero, IntPtr.Zero, highResolution, modifyAndWait);
        return handle == IntPtr.Zero ? null : new NativeTimer(handle);
    }

    void Loop()
    {
        using (var timer = NewTimer())
        {
            bool precise = timer != null;
            var waits = precise ? new WaitHandle[] { change, timer } : null;
            while (!closed)
            {
                int ms = interval;
                if (precise && ms > 0 && ms <= 25)
                {
                    long due = -10000L * ms;
                    if (!SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                    {
                        precise = false;
                        continue;
                    }
                    if (WaitHandle.WaitAny(waits) != 1) continue;
                }
                else if (change.WaitOne(ms)) continue;

                if (closed || interval <= 0 || Interlocked.CompareExchange(ref posted, 1, 0) != 0) continue;
                try { ui.Post(deliver, null); }
                catch (InvalidOperationException) { break; }
                catch (System.ComponentModel.InvalidAsynchronousStateException) { break; }
            }
        }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        change.Set();
        thread.Join();
        change.Dispose();
    }
}
