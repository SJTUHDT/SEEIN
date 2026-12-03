using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

// Explorer continues to own the system tray. We mirror its notification messages
// and deliver the documented notification-icon callbacks from our own buttons.
internal sealed class SystemTrayIcons : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string,Entry> _entries=[];
    private readonly Dictionary<string,byte[]> _images=[];
    private HwndSource? _sink;
    private nint _explorer;
    private bool _active,_disposed;
    private string? _error;
    private readonly uint _taskbarCreated=RegisterWindowMessageW("TaskbarCreated");
    private long _revision;
    private object? _lastAction;
    internal SystemTrayIcons(Dispatcher dispatcher){_dispatcher=dispatcher;}
    internal object Diagnostics=>new{active=_active,count=_entries.Count,images=_images.Count,error=_error,revision=_revision,mode="inline",taskbarActivated=false,nativeOverflowOpened=false,lastAction=_lastAction};
    internal event Action? Changed;
    internal void Start()
    {
        if(_disposed)throw new ObjectDisposedException(nameof(SystemTrayIcons));
        if(_sink is null){_sink=new HwndSource(new HwndSourceParameters("SEEIN.TrayNotifications"){WindowStyle=0,ExtendedWindowStyle=0x80});_sink.AddHook(Receive);}
        var tray=FindWindowW("Shell_TrayWnd",null);
        if(_active&&tray==_explorer)return;
        StopTrayObserver();_active=false;_explorer=tray;
        if(tray==0||!StartTrayObserver(_sink.Handle,tray)){_error="系统托盘连接暂不可用";return;}
        _active=true;_error=null;
        // Standard shell recreation notification: apps register their existing
        // icons again. No taskbar activation, UIA invocation or native flyout.
        SendNotifyMessageW(0xffff,_taskbarCreated,0,0);
    }
    private nint Receive(nint hwnd,int msg,nint wp,nint lp,ref bool handled)
    {
        if(msg==0x4a&&wp==_explorer){
            var copy=Marshal.PtrToStructure<CopyData>(lp);
            if(copy.Id==0x53454554&&copy.Length==Marshal.SizeOf<Packet>()&&copy.Data!=0){
                var packet=Marshal.PtrToStructure<Packet>(copy.Data);
                if(packet.Size==copy.Length){
                    var icon=packet.Icon!=0?CopyIcon((nint)packet.Icon):0;
                    _dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{try{Apply(packet,icon);}finally{if(icon!=0)DestroyIcon(icon);}});
                }
                handled=true;return 1;
            }
        }
        if((uint)msg==_taskbarCreated&&_active&&FindWindowW("Shell_TrayWnd",null)!=_explorer){
            _dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{_entries.Clear();Start();Notify();});
        }
        return 0;
    }
    private void Apply(Packet p,nint image)
    {
        if(_disposed)return;
        var guid=(p.Flags&0x20)!=0&&p.Guid!=Guid.Empty?p.Guid:Guid.Empty;
        var entry=_entries.Values.FirstOrDefault(e=>guid!=Guid.Empty?e.Guid==guid:e.Window==(nint)p.Window&&e.Uid==p.Uid);
        if(p.Operation==2){if(entry is not null){_entries.Remove(entry.Id);PruneImages();Notify();}return;}
        if(p.Window==0||!IsWindow((nint)p.Window))return;
        GetWindowThreadProcessId((nint)p.Window,out var pid);
        if(entry is not null&&entry.Pid!=pid){_entries.Remove(entry.Id);entry=null;}
        var before=entry is null?null:entry.Signature;
        entry??=new Entry{Id=Guid.NewGuid().ToString("N"),Window=(nint)p.Window,Uid=p.Uid,Guid=guid,Pid=pid};
        if(p.Operation==4){if(p.Version<=4)entry.Version=p.Version;}
        else{
            if((p.Flags&1)!=0)entry.Callback=p.Callback;
            if((p.Flags&4)!=0)entry.Title=p.Tip.Trim();
            if((p.Flags&8)!=0&&(p.Mask&1)!=0)entry.Hidden=(p.State&1)!=0;
            if(image!=0){
                try{
                    var source=Imaging.CreateBitmapSourceFromHIcon(image,Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(32,32));
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(source));using var stream=new MemoryStream();encoder.Save(stream);var bytes=stream.ToArray();
                    var hash=Convert.ToHexString(SHA256.HashData(bytes))[..20];_images[hash]=bytes;entry.Image=hash;
                }catch(Exception error) when(error is ArgumentException or ExternalException or InvalidOperationException){}
            }
        }
        _entries[entry.Id]=entry;if(before!=entry.Signature){PruneImages();Notify();}
    }
    private void Notify(){_revision++;Changed?.Invoke();}
    internal object Snapshot()
    {
        Start();
        foreach(var e in _entries.Values.ToArray()){GetWindowThreadProcessId(e.Window,out var pid);if(!IsWindow(e.Window)||pid!=e.Pid)_entries.Remove(e.Id);}PruneImages();
        return new{items=_entries.Values.Where(e=>!e.Hidden&&e.Callback>=0x400&&e.Image is not null).Select(e=>new{id=e.Id,name=string.IsNullOrWhiteSpace(e.Title)?"托盘应用":e.Title,image=e.Image}).ToArray(),error=_error,revision=_revision};
    }
    private void PruneImages(){var used=_entries.Values.Select(e=>e.Image).ToHashSet();foreach(var hash in _images.Keys.Where(k=>!used.Contains(k)).ToArray())_images.Remove(hash);}
    internal byte[] Image(string hash)
    {
        if(hash.Length!=20||!hash.All(Uri.IsHexDigit))throw new IOException("无效托盘图标。");
        return _images.TryGetValue(hash,out var bytes)?bytes:throw new FileNotFoundException("图标已更新。");
    }
    internal void Invoke(string id,string action,Point point,ApplicationPopup owner)
    {
        var started=Stopwatch.GetTimestamp();
        if(action is not ("click" or "double" or "context"))throw new IOException("未知托盘操作。");
        if(!_entries.TryGetValue(id,out var e)||!IsWindow(e.Window))throw new IOException("该托盘应用已退出。");
        GetWindowThreadProcessId(e.Window,out var pid);if(pid!=e.Pid||e.Callback<0x400)throw new IOException("托盘图标已失效。");
        if(!owner.IsActive)owner.Activate();AllowSetForegroundWindow(e.Pid);
        void Send(uint message){var v4=e.Version>=4;var w=v4?(nint)(uint)(((ushort)(int)point.X)|((uint)(ushort)(int)point.Y<<16)):(nint)e.Uid;var l=v4?(nint)(uint)((e.Uid<<16)|(message&0xffff)):(nint)message;SendNotifyMessageW(e.Window,e.Callback,w,l);}
        if(action=="context"){owner.ModalOpen=true;Send(e.Version>=4?0x7bu:0x204u);if(e.Version<4)Send(0x205);ReleaseMenu(owner);}
        else if(action=="click"){Send(0x200);Send(0x201);Send(0x202);if(e.Version>=4)Send(0x400);}
        else if(action=="double"){Send(0x203);Send(0x202);}
        _lastAction=new{action,dispatchMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds};
    }
    private static async void ReleaseMenu(ApplicationPopup owner)
    {
        try{await Task.Delay(250);for(var i=0;i<120;i++){var name=new StringBuilder(64);GetClassNameW(GetForegroundWindow(),name,name.Capacity);if(name.ToString()!="#32768")break;await Task.Delay(250);}}finally{owner.ModalOpen=false;}
    }
    public void Dispose(){if(_disposed)return;_disposed=true;if(_active)StopTrayObserver();_active=false;_sink?.Dispose();_sink=null;}
    private sealed class Entry{internal string Id="",Title="";internal string? Image;internal nint Window;internal uint Uid,Pid,Callback,Version;internal Guid Guid;internal bool Hidden;internal string Signature=>$"{Title}|{Image}|{Callback}|{Version}|{Hidden}";}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]internal struct Packet{public uint Size,Operation,Window,Uid,Flags,Callback,State,Mask,Version;public Guid Guid;public ulong Icon;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;}
    [StructLayout(LayoutKind.Sequential)]private struct CopyData{public nint Id;public int Length;public nint Data;}
    [DllImport("seetraybridge.dll")]private static extern bool StartTrayObserver(nint sink,nint tray);
    [DllImport("seetraybridge.dll")]private static extern void StopTrayObserver();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowW(string cls,string? title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")]private static extern bool SendNotifyMessageW(nint hwnd,uint msg,nint wp,nint lp);
    [DllImport("user32.dll")]private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32.dll")]private static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")]private static extern nint CopyIcon(nint icon);
    [DllImport("user32.dll")]private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint hwnd,StringBuilder text,int count);
}
