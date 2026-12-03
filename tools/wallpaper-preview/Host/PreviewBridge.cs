using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Seein.WallpaperPreview;

internal sealed class PreviewBridge:IDisposable
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true};
    internal static readonly HashSet<string> Actions=["launcher","seein","files","clipboard","pdf","browser","steam","settings","allapps","downloads","trash"];
    private readonly string _root;
    private readonly Window _window;
    private readonly Telemetry _telemetry=new();
    private readonly AppCatalog _apps;
    private readonly DockWindows _dockWindows;
    private readonly LocalAssets _assets;
    private readonly WallpaperLibrary _wallpapers;
    private readonly WallpaperOptionStore _wallpaperOptions;
    private readonly StartupWallpaper _startup;
    internal bool Installed {get;init;}
    internal bool UseNativePlayer {get;init;}
    private bool _enginePopout;
    private string? _pendingWallpaperId;
    internal bool WallpaperEnabled=>_config.WallpaperEnabled;
    internal Func<bool,Task>? DesktopLayerRequested;
    internal Func<WallpaperEntry,WallpaperOptions,bool,Task>? NativeWallpaperRequested;
    internal Action? NativeWallpaperClosed;
    internal Func<object>? NativeWallpaperDiagnostics;
    internal Func<Task<object>>? DesktopLayerDiagnostics;
    internal Func<DockTask,DockAnchor,bool,bool>? DockPreviewRequested;
    internal Action? DockPreviewHidden;
    internal Action? DockPreviewPreparationCancelled;
    internal Func<object>? DockPreviewDiagnostics;
    private int _previewGeneration;
    internal Func<string,DockWindow,bool,Func<Task<bool>>,Task<bool>>? DockTransitionRequested;
    internal Func<object>? DockTransitionDiagnostics;
    private readonly Dictionary<string,DockAnchor> _dockAnchors=[];
    internal DockAnchor? AnchorFor(string id)=>_dockAnchors.GetValueOrDefault(id);
    internal DockAnchor? AnchorFor(nint handle,int pid)=>_dockWindows.EntryFor(handle,pid) is string id?AnchorFor(id):null;
    private string? _activeFile;
    private string? _activeProject;
    internal event Action<string>? LauncherRequested;
    internal event Action? LauncherCloseRequested;
    internal Func<object>? TraySnapshot;
    internal Func<string,byte[]>? TrayImage;
    internal Action<string,string,DockAnchor>? TrayAction;
    internal Func<object>? TrayDiagnostics;
    internal Func<double?>? DockLuminance;
    internal event Action<string>? PowerRequested;
    internal Func<string,string,Task>? LaunchPreparing;
    internal Action<string>? LaunchFailed;
    internal void InvalidateDock()=>_dockWindows.Invalidate();
    internal event Action? LauncherDragRequested;
    internal event Action<bool>? LauncherDockPressed;
    internal event Action<bool>? ModalStateChanged;
    internal PopupAppearance Appearance {get;private set;}=PopupAppearance.Read();
    private readonly Dictionary<string,JsonElement> _clients=[];
    private readonly object _clientGate=new();
    internal Func<Task>? CaptureRequested;
    internal Func<object>? PopupDiagnostics;
    private readonly CancellationTokenSource _stop=new();
    private readonly HttpListener _listener=new();
    private readonly SemaphoreSlim _wallpaperGate=new(1);
    private readonly object _configGate=new();
    private Layout _config=new();
    private bool _applied;
    private readonly SemaphoreSlim _saveGate=new(1);
    private string? _original;
    private readonly string _project;
    internal string Origin{get;private set;}="";
    internal string Token{get;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    internal PreviewBridge(string root,Window window){_root=root;_window=window;_apps=new(root);_dockWindows=new(_apps);_dockWindows.Transition=(id,item,minimize,action)=>DockTransitionRequested?.Invoke(id,item,minimize,action)??action();_assets=new(root);_wallpapers=new(root);_wallpaperOptions=new(root);_startup=new(root);_project=Path.Combine(root,"project","project.json");}
    internal async Task StartAsync()
    {
        if(Installed){var payload=Path.Combine(InstallPaths.ModuleRoot,"web");
            foreach(var source in Directory.EnumerateFiles(payload,"*",SearchOption.AllDirectories)){var target=Path.Combine(_root,"project",Path.GetRelativePath(payload,source));Directory.CreateDirectory(Path.GetDirectoryName(target)!);if(!File.Exists(target)||new FileInfo(source).Length!=new FileInfo(target).Length||File.GetLastWriteTimeUtc(source)>File.GetLastWriteTimeUtc(target))File.Copy(source,target,true);}}
        var config=Path.Combine(_root,"user","layout.json");Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        if(File.Exists(config))try{var loaded=JsonSerializer.Deserialize<Layout>(await File.ReadAllTextAsync(config),Json)??new();_config=loaded.Sanitize();if(loaded.DockRevealRevision<1)await SaveLayoutAsync(_config);}catch(JsonException){}
        _assets.Initialize();_wallpapers.Initialize();_wallpaperOptions.Initialize();
        var probe=new TcpListener(IPAddress.Loopback,0);probe.Start();var port=((IPEndPoint)probe.LocalEndpoint).Port;probe.Stop();
        Origin=$"http://127.0.0.1:{port}/";
        await File.WriteAllTextAsync(Path.Combine(_root,"project","bridge-config.js"),"window.__SEEIN_BRIDGE__="+BootstrapJson(Origin,Token,_config,_assets.Snapshot())+";");
        _listener.Prefixes.Add(Origin);_listener.Start();_telemetry.Start();_=Task.Run(ServeAsync);
    }
    internal static string BootstrapJson(string origin,string token,Layout config,object assets)=>JsonSerializer.Serialize(new{origin,token,initial=new{config,background=new{id="startup",kind="image",startup=true},assets}},Json);
    private object State(){lock(_configGate){var bg=_wallpapers.Get(_pendingWallpaperId??_config.WallpaperId);return new{background=new{id=bg.Id,kind=bg.Kind,name=bg.Name,options=_wallpaperOptions.Get(bg.Id)??new WallpaperOptions()},config=_config,nativePlayer=UseNativePlayer,metrics=_telemetry.Snapshot(),applied=_applied,original=_original,readOnlySensors=true,assets=_assets.Snapshot(),appearance=Appearance,dockLuminance=DockLuminance?.Invoke()};}}
    internal async Task<DockTask?> ReadDockTaskAsync(string id)=>(await _dockWindows.SnapshotAsync(_config.Items,true)).FirstOrDefault(t=>t.Id==id);
    internal async Task DockCommandAsync(string id,DockWindow window,string command){if(command=="close")await _dockWindows.CloseAsync(id,window,_config.Items);else if(!await _dockWindows.ActivateAsync(id,window.Handle,false,_config.Items))throw new IOException("Windows暂未允许切换到此窗口。");}
    private async Task ServeAsync()
    {
        while(!_stop.IsCancellationRequested)
        {
            try{var context=await _listener.GetContextAsync().WaitAsync(_stop.Token);_=RespondAsync(context);}
            catch(Exception)when(_stop.IsCancellationRequested){break;}
        }
    }
    private async Task RespondAsync(HttpListenerContext context)
    {
        try
        {
            var request=context.Request;var response=context.Response;var origin=request.Headers["Origin"];
            if(origin is not null&&origin!="null"&&origin!=Origin.TrimEnd('/')){response.StatusCode=403;return;}
            response.Headers["Access-Control-Allow-Origin"]=origin??Origin.TrimEnd('/');response.Headers["Vary"]="Origin";
            response.Headers["Access-Control-Allow-Methods"]="GET,POST,OPTIONS";response.Headers["Access-Control-Allow-Headers"]="Content-Type";
            response.Headers["Cache-Control"]="no-store";
            if(request.HttpMethod=="OPTIONS"){response.StatusCode=204;return;}
            var path=request.Url!.AbsolutePath;
            if(path.StartsWith("/api/",StringComparison.Ordinal))
            {
                if(request.QueryString["token"]!=Token){response.StatusCode=403;return;}
                if(path=="/api/diagnostics/popups"&&request.HttpMethod=="GET"){var geometry=await _window.Dispatcher.InvokeAsync(()=>PopupDiagnostics?.Invoke());await ReplyAsync(response,geometry??new{});return;}
                if(path=="/api/diagnostics/tray"&&request.HttpMethod=="GET"){await ReplyAsync(response,TrayDiagnostics?.Invoke()??new{});return;}
                if(path=="/api/apps/tray"&&request.HttpMethod=="GET"){var value=await _window.Dispatcher.InvokeAsync(()=>TraySnapshot?.Invoke()??new{items=Array.Empty<object>()});await ReplyAsync(response,value);return;}
                if(path=="/api/apps/tray-image"&&request.HttpMethod=="GET"){var trayBytes=await _window.Dispatcher.InvokeAsync(()=>TrayImage?.Invoke(request.QueryString["id"]??"")??throw new IOException("托盘图标尚未加载。"));response.ContentType="image/png";await response.OutputStream.WriteAsync(trayBytes);return;}
                if(path=="/api/diagnostics/desktop-layer"&&request.HttpMethod=="GET"){var data=DesktopLayerDiagnostics is null?null:await _window.Dispatcher.InvokeAsync(DesktopLayerDiagnostics).Task.Unwrap();await ReplyAsync(response,data??new{active=false});return;}
                if(path=="/api/diagnostics/wallpaper"&&request.HttpMethod=="GET"){await ReplyAsync(response,new{current=await CurrentWallpaperAsync(),active=_activeFile,project=_activeProject,original=_original,applied=_applied,playback=await _window.Dispatcher.InvokeAsync(()=>NativeWallpaperDiagnostics?.Invoke())});return;}
                if(path=="/api/wallpapers/details"&&request.HttpMethod=="GET"){var entry=_wallpapers.Get(request.QueryString["id"]??"default");var data=await WallpaperDetailsAsync(entry);await ReplyAsync(response,data);return;}
                if(path=="/api/wallpapers"&&request.HttpMethod=="GET"){await ReplyAsync(response,_wallpapers.Snapshot(_config.WallpaperId));return;}
                if(path=="/api/wallpapers/asset"&&request.HttpMethod=="GET"){await SendAssetAsync(request,response,_wallpapers.Asset(request.QueryString["id"]??"default",request.QueryString["role"]=="preview"));return;}
                if(path=="/api/state"&&request.HttpMethod=="GET"){await ReplyAsync(response,State());return;}
                if(path=="/api/dock/windows"&&request.HttpMethod=="GET"){await ReplyAsync(response,new{items=await _dockWindows.SnapshotAsync(_config.Items)});return;}
                if(path=="/api/diagnostics/dock-preview"&&request.HttpMethod=="GET"){await ReplyAsync(response,await _window.Dispatcher.InvokeAsync(()=>DockPreviewDiagnostics?.Invoke()??new{visible=false}));return;}
                if(path=="/api/diagnostics/dock-transition"&&request.HttpMethod=="GET"){await ReplyAsync(response,await _window.Dispatcher.InvokeAsync(()=>DockTransitionDiagnostics?.Invoke()??new{active=0}));return;}
                if(path=="/api/apps"&&request.HttpMethod=="GET"){var apps=await _apps.GetAsync(request.QueryString["refresh"]=="1");if(_config.Applications is null)await SaveLayoutAsync(_config with{Applications=await _apps.SuggestedAsync()});await ReplyAsync(response,new{apps=apps.Select(a=>new{a.Id,a.Name,recommended=AppCatalog.Recommended(a)}),order=_config.AppOrder,selected=_config.Applications});return;}
                if(path=="/api/icons/display"&&request.HttpMethod=="GET"){var filePath=_assets.DisplayIcon(request.QueryString["id"]??"");response.ContentType="image/png";var data=await File.ReadAllBytesAsync(filePath);response.ContentLength64=data.Length;await response.OutputStream.WriteAsync(data);return;}
                if(path=="/api/diagnostics/clients"&&request.HttpMethod=="GET"){JsonElement[] clients;lock(_clientGate)clients=_clients.Values.ToArray();await ReplyAsync(response,new{clients});return;}
                if(path=="/api/apps/icon"&&request.HttpMethod=="GET"){var iconFile=await _apps.IconAsync(request.QueryString["id"]??"");response.ContentType="image/png";var data=await File.ReadAllBytesAsync(iconFile);response.ContentLength64=data.Length;await response.OutputStream.WriteAsync(data);return;}
                if(request.HttpMethod!="POST"||request.ContentLength64 is <0 or >131072){response.StatusCode=400;return;}
                using var reader=new StreamReader(request.InputStream,Encoding.UTF8);var body=await reader.ReadToEndAsync();
                switch(path)
                {
                    case "/api/dock/layout":
                        using(var doc=JsonDocument.Parse(body)){var entries=doc.RootElement.GetProperty("entries");if(entries.GetArrayLength()>256)throw new IOException("Dock项目过多。");var layoutEntries=entries.EnumerateArray().Select(e=>(Id:e.GetProperty("id").GetString()!,Anchor:e.GetProperty("anchor").Deserialize<DockAnchor>(Json)!)).ToArray();await _window.Dispatcher.InvokeAsync(()=>{_dockAnchors.Clear();foreach(var entry in layoutEntries)if(entry.Anchor is not null)_dockAnchors[entry.Id]=entry.Anchor;});}break;
                    case "/api/dock/preview":
                        var generation=Interlocked.Increment(ref _previewGeneration);
                        using(var doc=JsonDocument.Parse(body)){
                            if(!doc.RootElement.GetProperty("show").GetBoolean()){await _window.Dispatcher.InvokeAsync(()=>{if(doc.RootElement.TryGetProperty("pendingOnly",out var pending)&&pending.GetBoolean())DockPreviewPreparationCancelled?.Invoke();else DockPreviewHidden?.Invoke();});await ReplyAsync(response,new{native=DockPreviewRequested is not null});return;}
                            var id=doc.RootElement.GetProperty("id").GetString()!;var task=await ReadDockTaskAsync(id);
                            var anchor=doc.RootElement.GetProperty("anchor").Deserialize<DockAnchor>(Json)??throw new IOException("无效的Dock位置。");var explicitRequest=doc.RootElement.TryGetProperty("explicit",out var flag)&&flag.GetBoolean();
                            await _window.Dispatcher.InvokeAsync(()=>_dockAnchors[id]=anchor);
                            var shown=task is not null&&task.Windows.Length>0&&await _window.Dispatcher.InvokeAsync(()=>generation==_previewGeneration&&(DockPreviewRequested?.Invoke(task,anchor,explicitRequest)??false));
                            await ReplyAsync(response,new{native=DockPreviewRequested is not null,shown});return;
                        }
                    case "/api/dock/activate":
                        using(var doc=JsonDocument.Parse(body)){var id=doc.RootElement.GetProperty("id").GetString()!;var handle=doc.RootElement.GetProperty("handle").GetString()!;var toggle=doc.RootElement.TryGetProperty("toggle",out var t)&&t.GetBoolean();var anchor=doc.RootElement.TryGetProperty("anchor",out var a)?a.Deserialize<DockAnchor>(Json):null;var result=await _window.Dispatcher.InvokeAsync(()=>{if(anchor is not null)_dockAnchors[id]=anchor;return _dockWindows.ActivateAsync(id,handle,toggle,_config.Items);}).Task.Unwrap();if(!result)throw new IOException("窗口已关闭，或 Windows 暂未允许切换到此窗口。");}break;
                    case "/api/dock/pin":
                        using(var doc=JsonDocument.Parse(body)){var id=doc.RootElement.GetProperty("id").GetString()!;if(_config.Items.Length>=18&&!_config.Items.Contains(id))throw new IOException("固定入口最多18个，请先取消部分固定。");var tasks=await _dockWindows.SnapshotAsync(_config.Items,true);if(!tasks.Any(t=>t.Id==id&&t.Windows.Length>0))throw new IOException("应用窗口已关闭。");_apps.PinRunning(id);await SaveLayoutAsync(_config with{Items=_config.Items.Where(i=>i is not ("downloads" or "trash")).Append(id).Concat(_config.Items.Where(i=>i is "downloads" or "trash")).Distinct().ToArray()});}break;
                    case "/api/config":
                        var next=(JsonSerializer.Deserialize<Layout>(body,Json)??throw new InvalidDataException("Invalid layout")).Sanitize();
                        await SaveLayoutAsync(next);
                        await ReplyAsync(response,State());return;
                    case "/api/wallpapers/scan":
                        var importedCount=await Task.Run(_wallpapers.ScanRecent);await ReplyAsync(response,new{added=importedCount,library=_wallpapers.Snapshot(_config.WallpaperId)});return;
                    case "/api/wallpapers/import":
                        var wallpaper=await _window.Dispatcher.InvokeAsync(()=>_wallpapers.Import(_window));await ReplyAsync(response,new{wallpaper,library=_wallpapers.Snapshot(_config.WallpaperId)});return;
                    case "/api/wallpapers/import-folder":
                        using(var doc=JsonDocument.Parse(body)){var folder=doc.RootElement.TryGetProperty("path",out var value)?value.GetString():null;var batchResult=await _window.Dispatcher.InvokeAsync(()=>_wallpapers.ImportDirectory(_window,folder));await ReplyAsync(response,new{result=batchResult,library=_wallpapers.Snapshot(_config.WallpaperId)});return;}
                    case "/api/wallpapers/select":
                        using(var doc=JsonDocument.Parse(body)){var id=doc.RootElement.GetProperty("id").GetString()!;var selected=_wallpapers.Get(id);if(selected.Id!=id||!File.Exists(selected.File))throw new IOException("壁纸源文件已移动或删除，请重新导入。");if(UseNativePlayer&&selected.Kind is not ("image" or "video"))throw new IOException("独立播放器试验仅支持图片和视频。");if(doc.RootElement.TryGetProperty("options",out var options))_wallpaperOptions.Save(id,JsonSerializer.Deserialize<WallpaperOptions>(options,Json)??new());await ApplyAsync(false,id);await SaveLayoutAsync(_config with{WallpaperId=id,WallpaperEnabled=true});}await ReplyAsync(response,State());return;
                    case "/api/wallpapers/forget":
                        using(var doc=JsonDocument.Parse(body)){var id=doc.RootElement.GetProperty("id").GetString()!;if(id==_config.WallpaperId)throw new IOException("请先切换到其他壁纸，再移除此记录。");_wallpapers.Forget(id);}await ReplyAsync(response,_wallpapers.Snapshot(_config.WallpaperId));return;
                    case "/api/apps/order":
                        var order=JsonSerializer.Deserialize<string[]>(body,Json)??[];
                        await SaveLayoutAsync(_config with{AppOrder=order});break;
                    case "/api/apps/selection":
                        var selectedApps=JsonSerializer.Deserialize<string[]>(body,Json)??[];_apps.KeepSelected(selectedApps);await SaveLayoutAsync(_config with{Applications=selectedApps});break;
                    case "/api/apps/drag":await _window.Dispatcher.InvokeAsync(()=>LauncherDragRequested?.Invoke());break;
                    case "/api/apps/dock-press":await _window.Dispatcher.InvokeAsync(()=>LauncherDockPressed?.Invoke(true));break;
                    case "/api/apps/dock-release":await _window.Dispatcher.InvokeAsync(()=>LauncherDockPressed?.Invoke(false));break;
                    case "/api/diagnostics/client":
                        if(body.Length>12000)throw new IOException("诊断消息过大。");using(var doc=JsonDocument.Parse(body)){var id=doc.RootElement.GetProperty("client").GetString()??"unknown";lock(_clientGate){_clients[id]=doc.RootElement.Clone();while(_clients.Count>16)_clients.Remove(_clients.Keys.First());}}break;
                    case "/api/apps/open":
                        using(var doc=JsonDocument.Parse(body))await LaunchAppAsync(doc.RootElement.GetProperty("id").GetString()!);break;
                    case "/api/apps/import":
                        await _window.Dispatcher.InvokeAsync(()=>ModalStateChanged?.Invoke(true));AppEntry? imported;try{imported=await _apps.ImportAsync(_window);}finally{await _window.Dispatcher.InvokeAsync(()=>ModalStateChanged?.Invoke(false));}await ReplyAsync(response,new{app=imported is null?null:new{imported.Id,imported.Name}});return;
                    case "/api/apps/close":await _window.Dispatcher.InvokeAsync(()=>LauncherCloseRequested?.Invoke());break;
                    case "/api/apps/tray":
                        using(var doc=JsonDocument.Parse(body)){
                            var anchor=doc.RootElement.GetProperty("anchor").Deserialize<DockAnchor>(Json)??throw new IOException("未提供托盘按钮位置。");
                            var id=doc.RootElement.GetProperty("id").GetString()??"";var action=doc.RootElement.GetProperty("action").GetString()??"";
                            if(TrayAction is null)throw new IOException("托盘尚未就绪。");
                            await _window.Dispatcher.InvokeAsync(()=>TrayAction(id,action,anchor));
                        }break;
                    case "/api/apps/power":
                        using(var doc=JsonDocument.Parse(body)){var action=doc.RootElement.GetProperty("action").GetString()??"";WindowsPower.Validate(action);await _window.Dispatcher.InvokeAsync(()=>PowerRequested?.Invoke(action));}break;
                    case "/api/diagnostics/quit":await _window.Dispatcher.InvokeAsync(()=>_window.Close());return;
#if !SEEIN_WALLPAPER_PRODUCTION
                    // Isolate the video renderer during A/B sampling without removing Dock/widgets.
                    case "/api/diagnostics/player-stop":await _window.Dispatcher.InvokeAsync(()=>NativeWallpaperClosed?.Invoke());break;
#endif
                    case "/api/diagnostics/capture":
                        if(CaptureRequested is not null)await _window.Dispatcher.InvokeAsync(CaptureRequested).Task.Unwrap();break;
                    case "/api/diagnostics/show-apps":await _window.Dispatcher.InvokeAsync(()=>LauncherRequested?.Invoke("apps-passive"));break;
                    case "/api/font/import":
                        var font=await _window.Dispatcher.InvokeAsync(()=>{ModalStateChanged?.Invoke(true);try{return _assets.ImportFont(_window);}finally{ModalStateChanged?.Invoke(false);}});await ReplyAsync(response,new{font,assets=_assets.Snapshot()});return;
                    case "/api/icon/import":
                        using(var doc=JsonDocument.Parse(body)){var id=doc.RootElement.GetProperty("id").GetString()!;if(!Actions.Contains(id)&&!_apps.Contains(id))throw new IOException("请选择有效应用。");var url=await _window.Dispatcher.InvokeAsync(()=>{ModalStateChanged?.Invoke(true);try{return _assets.ImportIcon(_window,id);}finally{ModalStateChanged?.Invoke(false);}});await ReplyAsync(response,new{url,assets=_assets.Snapshot()});return;}
                    case "/api/apply":await SaveLayoutAsync(_config with{WallpaperEnabled=true});await ApplyAsync(false);break;
                    case "/api/popout":await ApplyAsync(true);break;
                    case "/api/restore":await RestoreAsync(true);break;
                    case "/api/action":
                        using(var doc=JsonDocument.Parse(body))await ActionAsync(doc.RootElement.GetProperty("id").GetString()!);break;
                    default:response.StatusCode=404;return;
                }
                await ReplyAsync(response,new{ok=true});return;
            }
            var relative=Uri.UnescapeDataString(path.TrimStart('/'));if(relative.Length==0)relative="index.html";
            var contentRoot=Path.GetFullPath(Path.Combine(_root,"project"))+Path.DirectorySeparatorChar;
            var file=Path.GetFullPath(Path.Combine(contentRoot,relative));
            if(!file.StartsWith(contentRoot,StringComparison.OrdinalIgnoreCase)||!File.Exists(file)){response.StatusCode=404;return;}
            response.ContentType=Path.GetExtension(file).ToLowerInvariant() switch{".html"=>"text/html; charset=utf-8",".js"=>"text/javascript; charset=utf-8",".css"=>"text/css; charset=utf-8",".json"=>"application/json",".jpg"=>"image/jpeg",".png"=>"image/png",".ico"=>"image/x-icon",".otf"=>"font/otf",".ttf"=>"font/ttf",".woff"=>"font/woff",".woff2"=>"font/woff2",_=>"application/octet-stream"};
            using var source=File.OpenRead(file);response.ContentLength64=source.Length;await source.CopyToAsync(response.OutputStream);
        }
        catch(Exception error){try{context.Response.StatusCode=500;await ReplyAsync(context.Response,new{error=error.Message});}catch{}}
        finally{try{context.Response.Close();}catch{}}
    }
    private static async Task SendAssetAsync(HttpListenerRequest request,HttpListenerResponse response,string file)
    {
        using var stream=File.OpenRead(file);var length=stream.Length;long start=0,end=length-1;
        response.Headers["Accept-Ranges"]="bytes";
        if(request.Headers["Range"] is string range&&range.StartsWith("bytes=",StringComparison.Ordinal)){
            var pair=range[6..].Split('-');
            if(pair.Length!=2||!long.TryParse(pair[0],out start)||start<0||start>=length){response.StatusCode=416;response.Headers["Content-Range"]="bytes */"+length;return;}
            if(long.TryParse(pair[1],out var requested))end=Math.Min(requested,end);
            if(end<start){response.StatusCode=416;return;}response.StatusCode=206;response.Headers["Content-Range"]=$"bytes {start}-{end}/{length}";
        }
        response.ContentType=Path.GetExtension(file).ToLowerInvariant() switch{".png"=>"image/png",".jpg" or ".jpeg"=>"image/jpeg",".webp"=>"image/webp",".gif"=>"image/gif",".mp4" or ".m4v"=>"video/mp4",".webm"=>"video/webm",".mov"=>"video/quicktime",_=>"application/octet-stream"};
        response.ContentLength64=end-start+1;stream.Position=start;var buffer=new byte[128*1024];var remaining=end-start+1;
        while(remaining>0){var read=await stream.ReadAsync(buffer.AsMemory(0,(int)Math.Min(remaining,buffer.Length)));if(read==0)break;await response.OutputStream.WriteAsync(buffer.AsMemory(0,read));remaining-=read;}
    }
    private static async Task ReplyAsync(HttpListenerResponse response,object value){response.ContentType="application/json; charset=utf-8";var bytes=JsonSerializer.SerializeToUtf8Bytes(value,Json);response.ContentLength64=bytes.Length;await response.OutputStream.WriteAsync(bytes);}
    private static Dictionary<string,JsonElement> ProjectValues(WallpaperEntry entry)
    {
        var values=new Dictionary<string,JsonElement>();if(!File.Exists(entry.Project))return values;
        try{using var doc=JsonDocument.Parse(File.ReadAllText(entry.Project));var j=doc.RootElement;
            if(j.TryGetProperty("general",out var g)&&g.TryGetProperty("properties",out var p))foreach(var property in p.EnumerateObject())if(property.Value.TryGetProperty("value",out var v))values[property.Name]=v.Clone();
            if(j.TryGetProperty("preset",out var preset))foreach(var property in preset.EnumerateObject())values[property.Name]=property.Value.Clone();
        }catch(Exception e)when(e is IOException or JsonException){}return values;
    }
    private static bool HasSchemeColor(WallpaperEntry entry)=>ProjectValues(entry).ContainsKey("schemecolor");
    private Task<object> WallpaperDetailsAsync(WallpaperEntry entry)
    {
        var values=ProjectValues(entry);
        return Task.FromResult<object>(new{options=_wallpaperOptions.Get(entry.Id)??WallpaperOptions.Read(values),capabilities=new{rate=entry.Kind is "scene" or "video",volume=entry.Kind=="video",audio=entry.Kind is "scene" or "web",alignment=entry.Kind is "image" or "scene" or "video",flip=entry.Kind is "image" or "scene" or "video",scheme=HasSchemeColor(entry)||entry.Kind=="image",color=entry.Kind is "image" or "scene" or "video",filter=entry.Kind=="image"}});
    }
    internal async Task ApplyAsync(bool popout,string? wallpaperId=null)
    {
        await _wallpaperGate.WaitAsync();
        try
        {
            var entry=_wallpapers.Get(wallpaperId??_config.WallpaperId);
            lock(_configGate)_pendingWallpaperId=entry.Id;
            var options=_wallpaperOptions.Get(entry.Id)??WallpaperOptions.Read(ProjectValues(entry));
            if(UseNativePlayer){
                if(entry.Kind is not ("image" or "video"))throw new IOException("独立播放器试验仅支持图片和视频。");
                if(NativeWallpaperRequested is null)throw new IOException("独立播放器尚未就绪。");
                await _window.Dispatcher.InvokeAsync(()=>NativeWallpaperRequested(entry,options,popout)).Task.Unwrap();
            }else{
                var target=entry.Kind=="image"?_project:entry.File;
                if(popout){await WallpaperEngineClient.ExecuteAsync("-control","openWallpaper","-file",target,"-playInWindow","SEEIN Wallpaper Preview","-width","1280","-height","720","-activate","1");_enginePopout=true;return;}
                if(!_applied||!string.Equals(_activeFile,entry.File,StringComparison.OrdinalIgnoreCase))await WallpaperEngineClient.ExecuteAsync("-control","openWallpaper","-file",target,"-monitor","0");
                var values=options.EngineProperties(entry.Kind,HasSchemeColor(entry));
                if(values.Count>0)await WallpaperEngineClient.ExecuteAsync("-control","applyProperties","-properties","RAW~("+JsonSerializer.Serialize(values)+")~END","-monitor","0");
            }
            if(popout)return;
            if(!_applied){_original=StartupWallpaper.WindowsDefault;await File.WriteAllTextAsync(Path.Combine(_root,"user","original-wallpaper.json"),JsonSerializer.Serialize(new{original=_original},Json));}
            _activeFile=entry.File;_activeProject=entry.Project;_applied=true;
            lock(_configGate)_config=_config with{WallpaperId=entry.Id};
            if(Installed)try{await _window.Dispatcher.InvokeAsync(()=>_startup.PrepareAsync(entry)).Task.Unwrap();}catch(Exception e){File.AppendAllText(Path.Combine(_root,"wallpaper.log"),"Startup image: "+e.Message+Environment.NewLine);}
            if(DesktopLayerRequested is not null)await _window.Dispatcher.InvokeAsync(()=>DesktopLayerRequested(true)).Task.Unwrap();

        }
        finally{lock(_configGate)_pendingWallpaperId=null;_wallpaperGate.Release();}
    }
    internal async Task RestoreAsync(bool persist=false)
    {
        await _wallpaperGate.WaitAsync();
        try{
            if(DesktopLayerRequested is not null)await _window.Dispatcher.InvokeAsync(()=>DesktopLayerRequested(false)).Task.Unwrap();
            await _window.Dispatcher.InvokeAsync(()=>NativeWallpaperClosed?.Invoke());
            if(!UseNativePlayer&&WallpaperEngineClient.Running()){
                if(_enginePopout){await WallpaperEngineClient.ExecuteAsync("-control","closeWallpaper","-location","SEEIN Wallpaper Preview");_enginePopout=false;}
                if(_applied)await WallpaperEngineClient.ExecuteAsync("-control","closeWallpaper","-monitor","0");
            }
            StartupWallpaper.RestoreWindowsDefault();_applied=false;
            if(persist)await SaveLayoutAsync(_config with{WallpaperEnabled=false});
        }finally{_wallpaperGate.Release();}
    }
    private Task<string> CurrentWallpaperAsync()=>Task.FromResult(_activeFile??StartupWallpaper.WindowsDefault);
    private async Task SaveLayoutAsync(Layout layout)
    {
        await _saveGate.WaitAsync();
        try{
            var next=layout.Sanitize();var file=Path.Combine(_root,"user","layout.json");
            await File.WriteAllTextAsync(file+".tmp",JsonSerializer.Serialize(next,Json));File.Move(file+".tmp",file,true);
            lock(_configGate)_config=next;
        }finally{_saveGate.Release();}
    }
    private async Task ActionAsync(string id)
    {
        if(id.StartsWith("app-")){await LaunchAppAsync(id);return;}
        if(!Actions.Contains(id))throw new InvalidDataException("不支持的快捷入口。");
        if(id is "launcher" or "allapps"){Appearance=PopupAppearance.Read();await _window.Dispatcher.InvokeAsync(()=>LauncherRequested?.Invoke("apps"));return;}
        if(id is "downloads" or "trash"){ShellLocations.Open(id);return;}
        if(id=="settings"&&Installed){var start=new ProcessStartInfo(Path.Combine(InstallPaths.InstallRoot,"App","Seein.Tray.exe")){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add("--page=tool-wallpaper");Process.Start(start);return;}
        if(id=="settings"){await _window.Dispatcher.InvokeAsync(()=>{_window.Show();if(_window.WindowState==WindowState.Minimized)_window.WindowState=WindowState.Normal;_window.Activate();});return;}
        if(id is "launcher" or "files" or "clipboard")
        {
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Seein");
            var pipeName="Seein.Tools."+WindowsIdentity.GetCurrent().User!.Value+"."+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)))[..12]+".pane";
            await using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));await pipe.ConnectAsync(timeout.Token);
            using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true){AutoFlush=true};using var reader=new StreamReader(pipe,Encoding.UTF8,false,4096,true);
            var requestId=Guid.NewGuid().ToString("N");var action=id switch{"launcher"=>"pane.launcher","files"=>"pane.files",_=>"pane.clipboard"};
            await writer.WriteLineAsync(JsonSerializer.Serialize(new{id=requestId,version=1,operation="execute",action}));
            var reply=await reader.ReadLineAsync(timeout.Token)??throw new IOException("SEEIN 启动器未响应。");using var doc=JsonDocument.Parse(reply);
            if(doc.RootElement.GetProperty("id").GetString()!=requestId||!doc.RootElement.GetProperty("success").GetBoolean())throw new IOException("SEEIN 启动器未能执行该操作。");return;
        }
        if(id=="pdf")
        {
            var selected=await _window.Dispatcher.InvokeAsync(()=>{var picker=new OpenFileDialog{Title="在 SeePDF 打开文档",Filter="PDF、Markdown、LaTeX|*.pdf;*.md;*.markdown;*.tex"};return picker.ShowDialog(_window)==true?picker.FileName:null;});
            if(selected is null)return;
            var start=new ProcessStartInfo(Path.Combine(InstallPaths.InstallRoot,"App","Seein.Tray.exe")){UseShellExecute=true};start.ArgumentList.Add("--open-document");start.ArgumentList.Add(selected);Process.Start(start);return;
        }
        Process.Start(new ProcessStartInfo(id switch{"seein"=>Path.Combine(InstallPaths.InstallRoot,"App","Seein.Tray.exe"),"steam"=>"steam://open/main",_=>"https://www.bing.com"}){UseShellExecute=true});
    }
    private async Task LaunchAppAsync(string id)
    {
        var apps=await _apps.GetAsync();var entry=apps.FirstOrDefault(a=>a.Id==id)??throw new IOException("应用入口已失效。");
        var dockId=_dockWindows.LaunchEntryId(entry,_config.Items,apps);
        if(LaunchPreparing is not null)await _window.Dispatcher.InvokeAsync(()=>LaunchPreparing(dockId,entry.Name)).Task.Unwrap();
        try{await _apps.LaunchAsync(id);}
        catch{await _window.Dispatcher.InvokeAsync(()=>LaunchFailed?.Invoke(dockId));throw;}
    }
    public void Dispose(){_stop.Cancel();_listener.Close();_telemetry.Dispose();}
}
