using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Seein.WallpaperPreview;

internal sealed class Telemetry:IDisposable
{
    private readonly CancellationTokenSource _stop=new();
    private readonly object _gate=new();
    private Dictionary<string,double?> _values=[];
    private double? _watts,_todayWh;
    private DateTimeOffset _sample=DateTimeOffset.MinValue;
    internal void Start()=>_=Task.Run(ReadAsync);
    internal object Snapshot()
    {
        lock(_gate)return new{connected=DateTimeOffset.UtcNow-_sample<TimeSpan.FromSeconds(6),timestamp=_sample,values=new Dictionary<string,double?>(_values),watts=_watts,todayWh=_todayWh};
    }
    private async Task ReadAsync()
    {
        var token=_stop.Token;
        while(!token.IsCancellationRequested)
        {
            try
            {
                await using var pipe=new NamedPipeClientStream(".","Seein.Service.v1",PipeDirection.InOut,PipeOptions.Asynchronous);
                await pipe.ConnectAsync(3000,token);
                using var reader=new StreamReader(pipe,Encoding.UTF8,false,4096,true);
                using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true){AutoFlush=true};
                // Subscribe to existing samples; never configure or rescan hardware.
                await writer.WriteLineAsync("{\"type\":\"hello\",\"payload\":{}}");
                while(!token.IsCancellationRequested)
                {
                    var line=await reader.ReadLineAsync(token);if(line is null)break;
                    if(line.Length>1024*1024)throw new IOException("Oversized sensor message.");
                    using var document=JsonDocument.Parse(line);var root=document.RootElement;
                    if(!root.TryGetProperty("payload",out var payload)||!root.TryGetProperty("type",out var type))continue;
                    lock(_gate)
                    {
                        if(type.GetString()=="sensorSnapshot")
                        {
                            var wanted=new[]{"cpu.total.load","cpu.package.temp","cpu.average.clock","gpu.core.load","gpu.core.temp","memory.load","network.down.bps","network.up.bps"};
                            if(payload.TryGetProperty("values",out var values))foreach(var key in wanted)_values[key]=values.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.Number&&value.TryGetDouble(out var number)&&double.IsFinite(number)?number:null;
                            if(payload.TryGetProperty("timestamp",out var stamp)&&stamp.TryGetDateTimeOffset(out var when))_sample=when;
                        }
                        else if(type.GetString()=="powerSnapshot")
                        {
                            _watts=payload.TryGetProperty("watts",out var watts)&&watts.ValueKind==JsonValueKind.Number&&watts.TryGetDouble(out var w)?w:null;
                            _todayWh=payload.TryGetProperty("todayWh",out var today)&&today.ValueKind==JsonValueKind.Number&&today.TryGetDouble(out var wh)?wh:null;
                        }
                    }
                }
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){break;}
            catch(Exception){/* The UI displays stale/offline state instead of invented values. */}
            try{await Task.Delay(2500,token);}catch(OperationCanceledException){break;}
        }
    }
    public void Dispose()=>_stop.Cancel();
}
