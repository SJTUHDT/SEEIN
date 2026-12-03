using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Seein.WallpaperPreview;

internal sealed record DockWindow(string Handle,int Pid,string Title,bool Active,bool Minimized);
internal sealed record DockTask(string Id,DockWindow[] Windows,string Name="");
internal sealed record WindowIdentity(nint Handle,int Pid,string Title,string Class,string Executable,string AppId,bool Active,bool Minimized,string Location="");

// Window identity is based on the actual executable/AUMID, never a guessed title match.
// Lifecycle notifications invalidate the cache; slow polling is only a fallback.
internal sealed class DockWindows(AppCatalog catalog)
{
    internal Func<string,DockWindow,bool,Func<Task<bool>>,Task<bool>>? Transition;
    private readonly SemaphoreSlim _gate=new(1);
    private readonly Dictionary<int,(string Path,string AppId,DateTime Read)> _processes=[];
    private Dictionary<long,string> _locations=[];
    private DateTime _locationsRead;
    private Task<Dictionary<long,string>>? _locationScan;
    private readonly List<string> _temporalOrder=[];
    private DockTask[] _cached=[];
    private string _key="";
    private DateTime _read;
    private long _revision,_cachedRevision;
    internal void Invalidate()=>Interlocked.Increment(ref _revision);
    internal string? EntryFor(nint handle,int pid){var text=handle.ToInt64().ToString("X");return _cached.FirstOrDefault(task=>task.Windows.Any(window=>window.Pid==pid&&window.Handle==text))?.Id;}
    internal static string LaunchEntryId(AppEntry entry,string[] pinned,AppEntry[] apps,string? browser,string downloads)
    {
        if(pinned.Contains(entry.Id))return entry.Id;
        var identity=new WindowIdentity(0,0,"","",entry.Executable??entry.Target,entry.AppUserModelId??entry.Target,false,false);
        return pinned.FirstOrDefault(id=>Matches(id,apps.FirstOrDefault(app=>app.Id==id),identity,browser,downloads))??entry.Id;
    }
    internal string LaunchEntryId(AppEntry entry,string[] pinned,AppEntry[] apps)=>LaunchEntryId(entry,pinned,apps,DefaultBrowser(),ShellLocations.Downloads());
    internal async Task<DockTask[]> SnapshotAsync(string[] ids,bool fresh=false)
    {
        await _gate.WaitAsync();
        try{
            var key=string.Join('|',ids);
            var revision=Volatile.Read(ref _revision);
            if(!fresh&&revision==_cachedRevision&&key==_key&&DateTime.UtcNow-_read<TimeSpan.FromMilliseconds(900))return _cached;
            var apps=await catalog.GetAsync();
            if(_locationScan?.IsCompleted==true){if(_locationScan.IsCompletedSuccessfully)_locations=_locationScan.Result;else _= _locationScan.Exception;_locationScan=null;}
            if(ids.Any(id=>id is "downloads" or "trash")&&_locationScan is null&&DateTime.UtcNow-_locationsRead>TimeSpan.FromSeconds(4)){
                _locationsRead=DateTime.UtcNow;_locationScan=AppCatalog.ExplorerLocationsAsync();
            }
            var windows=ReadWindows();var browser=DefaultBrowser();var downloads=ShellLocations.Downloads();
            var groups=ids.ToDictionary(id=>id,_=>new List<WindowIdentity>());var names=apps.ToDictionary(a=>a.Id,a=>a.Name);var temporal=new HashSet<string>();
            foreach(var window in windows){
                var matched=ids.Where(id=>Matches(id,apps.FirstOrDefault(a=>a.Id==id),window,browser,downloads)).ToArray();
                if(matched.Length>0){foreach(var id in matched)groups[id].Add(window);continue;}
                var explorer=Path.GetFileName(window.Executable).Equals("explorer.exe",StringComparison.OrdinalIgnoreCase);
                var app=explorer?catalog.RegisterRunning(window.Executable,null,"文件资源管理器"):apps.FirstOrDefault(a=>!string.IsNullOrWhiteSpace(window.AppId)&&(a.AppUserModelId==window.AppId||a.Target==window.AppId))??apps.FirstOrDefault(a=>Matches(a.Id,a,window,browser,downloads));
                if(app is null){var name=Path.GetFileNameWithoutExtension(window.Executable);app=catalog.RegisterRunning(window.Executable,window.AppId,name);temporal.Add(app.Id);}
                names[app.Id]=app.Name;if(!groups.TryGetValue(app.Id,out var group))groups[app.Id]=group=[];group.Add(window);
            }
            catalog.KeepRunning(groups.Keys);
            var open=groups.Keys.Where(id=>!ids.Contains(id)&&groups[id].Count>0).ToHashSet();_temporalOrder.RemoveAll(id=>!open.Contains(id));foreach(var id in open)if(!_temporalOrder.Contains(id))_temporalOrder.Add(id);
            _cached=ids.Concat(_temporalOrder).Select(id=>new DockTask(id,groups[id].Select(w=>new DockWindow(w.Handle.ToInt64().ToString("X"),w.Pid,w.Title,w.Active,w.Minimized)).ToArray(),names.GetValueOrDefault(id,""))).ToArray();
            _key=key;_read=DateTime.UtcNow;_cachedRevision=revision;return _cached;
        }finally{_gate.Release();}
    }
    internal static bool Matches(string id,AppEntry? app,WindowIdentity window,string? browser,string downloads)
    {
        var file=Path.GetFileName(window.Executable);
        static bool Same(string? a,string? b)=>!string.IsNullOrWhiteSpace(a)&&!string.IsNullOrWhiteSpace(b)&&string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        static bool SteamHelper(string? executable,string path)=>string.Equals(Path.GetFileName(executable),"steam.exe",StringComparison.OrdinalIgnoreCase)&&string.Equals(Path.GetFileName(path),"steamwebhelper.exe",StringComparison.OrdinalIgnoreCase)&&path.StartsWith((Path.GetDirectoryName(executable)??"\0")+'\\',StringComparison.OrdinalIgnoreCase);
        if(app is not null){
            var exactId=Same(app.AppUserModelId,window.AppId)||Same(app.Target,window.AppId);
            // Folder shortcuts can all name explorer.exe; they are not all the Explorer app.
            if(Same(file,"explorer.exe"))return exactId||Same(app.Target,window.Executable);
            return Same(app.Executable,window.Executable)||Same(app.Target,window.Executable)||exactId||SteamHelper(app.Executable,window.Executable);
        }
        return id switch{
            "seein"=>Same(file,"Seein.Tray.exe"),
            "pdf"=>Same(file,"Seein.Tray.exe")&&window.Title.StartsWith("SeePDF",StringComparison.OrdinalIgnoreCase),
            "steam"=>Same(file,"steam.exe")||SteamHelper(SteamExecutable(),window.Executable),
            "browser"=>Same(browser,window.Executable),
            "files"=>Same(file,"seewin.exe")&&(window.Title is "文件" or "Files" or "檔案"),
            "downloads"=>Same(file,"explorer.exe")&&Same(window.Location.TrimEnd('\\'),downloads.TrimEnd('\\')),
            "trash"=>Same(file,"explorer.exe")&&window.Location.Contains("645FF040-5081-101B-9F08-00AA002F954E",StringComparison.OrdinalIgnoreCase),
            _=>false
        };
    }
    private List<WindowIdentity> ReadWindows()
    {
        var result=new List<WindowIdentity>();var foreground=GetForegroundWindow();var seen=new HashSet<int>();
        EnumWindows((handle,_)=>{
            if(!IsWindowVisible(handle))return true;
            var ex=GetWindowLongPtrW(handle,-20).ToInt64();var cls=new StringBuilder(160);GetClassNameW(handle,cls,cls.Capacity);
            var name=cls.ToString();var fileSearch=name.StartsWith("Pane011",StringComparison.Ordinal);
            if((ex&0x20)!=0)return true; // Glass/composition helpers are never application windows.
            if(name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")return true;
            if(!fileSearch&&((ex&0x80)!=0||((ex&0x08000000)!=0&&(ex&0x40000)==0)||(GetWindow(handle,4)!=0&&(ex&0x40000)==0)))return true;
            if(DwmGetWindowAttribute(handle,14,out var cloaked,sizeof(int))==0&&cloaked!=0)return true;
            var title=new StringBuilder(512);GetWindowTextW(handle,title,title.Capacity);if(title.Length==0)return true;
            GetWindowThreadProcessId(handle,out var rawPid);var pid=(int)rawPid;if(pid==Environment.ProcessId)return true;
            seen.Add(pid);var process=ProcessIdentity(pid);if(string.IsNullOrEmpty(process.Path))return true;
            var appId=WindowAppId(handle);if(string.IsNullOrEmpty(appId))appId=process.AppId;
            result.Add(new(handle,pid,title.ToString(),name,process.Path,appId,handle==foreground||handle==GetAncestor(foreground,3),IsIconic(handle),_locations.GetValueOrDefault(handle.ToInt64(),"")));return true;
        },0);
        foreach(var pid in _processes.Keys.Where(p=>!seen.Contains(p)).ToArray())_processes.Remove(pid);
        return result;
    }
    private (string Path,string AppId,DateTime Read) ProcessIdentity(int pid)
    {
        if(_processes.TryGetValue(pid,out var known)&&DateTime.UtcNow-known.Read<TimeSpan.FromSeconds(5))return known;
        var process=OpenProcess(0x1000,false,pid);var path="";var appId="";
        if(process!=0)try{var text=new StringBuilder(32768);uint size=(uint)text.Capacity;if(QueryFullProcessImageNameW(process,0,text,ref size))path=text.ToString();uint length=0;GetApplicationUserModelId(process,ref length,null);if(length is >0 and <4096){var id=new StringBuilder((int)length);if(GetApplicationUserModelId(process,ref length,id)==0)appId=id.ToString();}}finally{CloseHandle(process);}
        return _processes[pid]=(path,appId,DateTime.UtcNow);
    }
    internal async Task<bool> ActivateAsync(string id,string handleText,bool toggle,string[] pinned)
    {
        var tasks=await SnapshotAsync(pinned,true);var window=tasks.FirstOrDefault(t=>t.Id==id)?.Windows.FirstOrDefault(w=>w.Handle==handleText)??throw new IOException("窗口已经关闭或不属于此入口。");
        var handle=(nint)Convert.ToInt64(window.Handle,16);if(!IsWindow(handle))return false;
        GetWindowThreadProcessId(handle,out var pid);if(pid!=window.Pid)return false;
        var minimize=toggle&&(GetForegroundWindow()==handle||GetAncestor(GetForegroundWindow(),3)==handle);
        async Task<bool> Execute(){if(!IsWindow(handle))return false;GetWindowThreadProcessId(handle,out var actual);if(actual!=window.Pid)return false;
            if(minimize){var accepted=ChangeState(handle,true);Invalidate();return accepted;}
            var requested=false;
            if(IsIconic(handle)){requested=ChangeState(handle,false);if(!requested)return false;for(var i=0;i<12&&IsIconic(handle)&&IsWindow(handle);i++)await Task.Delay(16);}
            if(!IsWindow(handle))return false;GetWindowThreadProcessId(handle,out actual);if(actual!=window.Pid)return false;
            var popup=GetLastActivePopup(handle);var target=popup!=0&&IsWindowVisible(popup)?popup:handle;var focused=SetForegroundWindow(target);Invalidate();return requested||focused||GetForegroundWindow()==target;
        }
        return Transition is not null&&(minimize||IsIconic(handle))?await Transition(id,window,minimize,Execute):await Execute();
    }
    internal static bool ChangeState(nint handle,bool minimize)=>IsWindow(handle)&&(minimize?ShowWindowAsync(handle,6):(PostMessageW(handle,0x112,(nint)0xF120,0)||ShowWindowAsync(handle,9)));
    internal async Task CloseAsync(string id,DockWindow window,string[] pinned)
    {
        var task=(await SnapshotAsync(pinned,true)).FirstOrDefault(t=>t.Id==id);
        if(task?.Windows.Any(w=>w.Handle==window.Handle&&w.Pid==window.Pid)!=true)throw new IOException("窗口已经关闭。");
        var handle=(nint)Convert.ToInt64(window.Handle,16);GetWindowThreadProcessId(handle,out var pid);
        if(pid!=window.Pid||!PostMessageW(handle,0x10,0,0))throw new IOException("无法关闭此窗口。");
        _read=DateTime.MinValue;
    }
    private static string? DefaultBrowser(){try{using var choice=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");if(choice?.GetValue("ProgId") is string prog){using var command=Registry.ClassesRoot.OpenSubKey(prog+@"\shell\open\command");return AppCatalog.ExecutableFromCommand(command?.GetValue(null)?.ToString());}}catch(System.Security.SecurityException){}return null;}
    private static string? SteamExecutable(){using var key=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");return key?.GetValue("SteamExe")?.ToString()?.Replace('/','\\');}
    private static string WindowAppId(nint window){object? store=null;var value=new PropVariant();try{var iid=typeof(IPropertyStore).GUID;if(SHGetPropertyStoreForWindow(window,ref iid,out var properties)!=0)return "";store=properties;var key=new PropertyKey{Format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Id=5};return properties.GetValue(ref key,out value)==0&&value.Type==31?Marshal.PtrToStringUni(value.Pointer)??"":"";}catch(COMException){return "";}finally{PropVariantClear(ref value);if(store is not null)Marshal.ReleaseComObject(store);}}
    [StructLayout(LayoutKind.Sequential)]private struct PropertyKey{public Guid Format;public uint Id;}
    [StructLayout(LayoutKind.Explicit,Size=24)]private struct PropVariant{[FieldOffset(0)]public ushort Type;[FieldOffset(8)]public nint Pointer;}
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]private interface IPropertyStore{[PreserveSig]int GetCount(out uint count);[PreserveSig]int GetAt(uint index,out PropertyKey key);[PreserveSig]int GetValue(ref PropertyKey key,out PropVariant value);[PreserveSig]int SetValue(ref PropertyKey key,ref PropVariant value);[PreserveSig]int Commit();}
    private delegate bool EnumProc(nint window,nint value);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")]private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern nint GetAncestor(nint window,uint flags);
    [DllImport("user32.dll")]private static extern nint GetWindow(nint window,uint command);
    [DllImport("user32.dll")]private static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetWindowTextW(nint window,StringBuilder title,int count);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint window,StringBuilder title,int count);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint window,int index);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    [DllImport("user32.dll")]private static extern bool ShowWindowAsync(nint window,int command);
    [DllImport("user32.dll")]private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")]private static extern bool PostMessageW(nint window,uint message,nint w,nint l);
    [DllImport("kernel32.dll")]private static extern nint OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")]private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern bool QueryFullProcessImageNameW(nint process,uint flags,StringBuilder path,ref uint size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern int GetApplicationUserModelId(nint process,ref uint length,StringBuilder? id);
    [DllImport("dwmapi.dll")]private static extern int DwmGetWindowAttribute(nint window,int attribute,out int value,int size);
    [DllImport("shell32.dll")]private static extern int SHGetPropertyStoreForWindow(nint window,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IPropertyStore store);
    [DllImport("ole32.dll")]private static extern int PropVariantClear(ref PropVariant value);
}
