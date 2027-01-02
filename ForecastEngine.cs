using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// Only used by the short-lived worker. The pinned Lite.QuickJs native bridge
// exposes opaque handles so the host never needs the platform's JSValue layout.
sealed class ForecastEngine : IDisposable
{
    const string Library="litequickjs";
    [DllImport(Library)] static extern nint lite_runtime_new();
    [DllImport(Library)] static extern void lite_runtime_free(nint runtime);
    [DllImport(Library)] static extern void lite_runtime_set_memory_limit(nint runtime,nuint bytes);
    [DllImport(Library)] static extern void lite_set_interrupt_callback(nint runtime,Interrupt interrupt);
    [DllImport(Library)] static extern nint lite_context_new(nint runtime);
    [DllImport(Library)] static extern void lite_context_free(nint context);
    [DllImport(Library)] static extern nint lite_eval(nint context,[MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        nuint length,[MarshalAs(UnmanagedType.LPUTF8Str)] string filename,int flags);
    [DllImport(Library)] static extern void lite_value_free(nint value);
    [DllImport(Library)] static extern nint lite_to_string(nint value,out nuint length);
    [DllImport(Library)] static extern void lite_string_free(nint text);
    delegate int Interrupt();

    readonly nint runtime,context;
    readonly Interrupt interrupt;
    readonly Stopwatch slice=Stopwatch.StartNew();
    int Yield()
    {
        if (slice.ElapsedMilliseconds>=10)
        {
            Thread.Sleep(15);
            slice.Restart();
        }
        return 0;
    }

    public ForecastEngine()
    {
        runtime=lite_runtime_new();
        if (runtime==0) throw new InvalidOperationException();
        interrupt=Yield;
        lite_runtime_set_memory_limit(runtime,24*1024*1024);
        lite_set_interrupt_callback(runtime,interrupt);
        context=lite_context_new(runtime);
        if (context==0)
        {
            lite_runtime_free(runtime);
            throw new InvalidOperationException();
        }
    }

    public string Eval(string source)
    {
        var value=lite_eval(context,source,(nuint)Encoding.UTF8.GetByteCount(source),"forecast.js",0);
        if (value==0) throw new InvalidDataException();
        try
        {
            var text=lite_to_string(value,out var length);
            if (text==0) throw new InvalidDataException();
            try { return Marshal.PtrToStringUTF8(text,checked((int)length))!; }
            finally { lite_string_free(text); }
        }
        finally { lite_value_free(value); }
    }

    public void Dispose()
    {
        lite_context_free(context);
        lite_runtime_free(runtime);
        GC.KeepAlive(interrupt);
    }
}
