using System.Diagnostics;
using System.Text.Json;

// Run one short-lived copy of the desktop binary so the interpreter and its heap
// are returned to the OS after each cache miss. Station data stays off argv.
static class ForecastWorker
{
    record Request(int Watts,int Antenna,string Origin,string Target,string[] Bands,DateTime Utc);
    record Response(List<ForecastCell> Cells,double? Muf,string Details);

    public static async Task<Forecast> Run(ForecastOptions options,string origin,string target,string[] bands,
        DateTime utc,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var exe=Environment.ProcessPath ?? throw new InvalidOperationException();
        var start=new ProcessStartInfo(exe) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        };
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        start.ArgumentList.Add("--forecast-worker");
        start.Environment["DOTNET_GCHeapHardLimit"]="3000000"; // hexadecimal, 48 MiB managed heap
        start.Environment["DOTNET_TieredPGO"]="0";
        using var worker=Process.Start(start) ?? throw new InvalidOperationException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));
        using var stop=timeout.Token.Register(() =>
        {
            try { if (!worker.HasExited) worker.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var request=new Request(options.Watts,options.Antenna,origin[..4],target[..4],bands,utc);
        await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
        worker.StandardInput.Close();
        var output=await worker.StandardOutput.ReadToEndAsync(timeout.Token);
        await worker.WaitForExitAsync(timeout.Token);
        if (worker.ExitCode!=0) throw new InvalidDataException();
        var response=JsonSerializer.Deserialize<Response>(output) ?? throw new InvalidDataException();
        var forecast=new Forecast { Muf=response.Muf,Details=response.Details };
        forecast.Cells.AddRange(response.Cells);
        return forecast;
    }

    public static void Execute()
    {
        try
        {
            using var self=Process.GetCurrentProcess();
            try { self.PriorityClass=ProcessPriorityClass.BelowNormal; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or NotSupportedException) { }
            var input=JsonSerializer.Deserialize<Request>(Console.ReadLine() ?? "")!;
            var options=new ForecastOptions(ForecastSource.Local,input.Watts,Antenna:input.Antenna);
            if (!options.Valid()) throw new InvalidDataException();
            var result=new Forecast();
            result.Calculate(options,Radio.Position(input.Origin)!.Value,Radio.Position(input.Target)!.Value,input.Bands,input.Utc);
            Console.WriteLine(JsonSerializer.Serialize(new Response(result.Cells,result.Muf,result.Details)));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Forecast unavailable · "+e.GetType().Name);
            Environment.ExitCode=1;
        }
    }
}
