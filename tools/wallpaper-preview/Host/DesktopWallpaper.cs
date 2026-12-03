using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
namespace Seein.WallpaperPreview;
// Native D3D11 child renderer; no WPF video surface.
internal sealed class DesktopWallpaper
{
    private HwndSource? _source;private MpvPlayback? _player;
    private readonly WallpaperEntry _entry;private readonly bool _popout;private readonly string _root;
    private readonly Dispatcher _dispatcher=Dispatcher.CurrentDispatcher;private bool _closed;
    internal string FilePath=>_entry.File;
    internal bool IsLoaded=>!_closed&&_source is not null&&IsWindow(_source.Handle);
    internal bool IsVisible=>IsLoaded&&IsWindowVisible(_source!.Handle);
    internal bool ShowActivated{get;set;}=true;
    internal double Width{get;set;}=1280;internal double Height{get;set;}=720;
    internal object Diagnostics{get{var hwnd=_source?.Handle??0;var parent=GetParent(hwnd);var name=new StringBuilder(128);GetClassNameW(parent,name,name.Capacity);return new{engine="seein-mpv",kind=_entry.Kind,file=_entry.File,visible=IsVisible,parentVisible=IsWindowVisible(parent),parentClass=name.ToString(),width=(int)(_player?.Number("video-out-params/w")??0),height=(int)(_player?.Number("video-out-params/h")??0),seconds=_player?.Number("time-pos"),hardwareDecoder=_player?.Read("hwdec-current"),renderer=_player?.Read("current-gpu-context"),externalEngine=false};}}
    internal DesktopWallpaper(WallpaperEntry entry,bool popout,string? root=null){if(entry.Kind is not ("image" or "video"))throw new IOException("SEEIN 独立播放器支持图片和视频，不会启动 Wallpaper Engine。");_entry=entry;_popout=popout;_root=root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Seein","Wallpaper");}
    internal async Task OpenAsync(WallpaperOptions options)
    {
        var parent=_popout?0:BackgroundParent();if(!_popout&&parent==0)throw new IOException("Windows 桌面尚未准备好。");
        var name=new StringBuilder(128);GetClassNameW(parent,name,name.Capacity);
        _source=new HwndSource(new HwndSourceParameters("SEEIN · 壁纸播放"){ParentWindow=parent,WindowStyle=_popout?0x00cf0000:0x46000000,ExtendedWindowStyle=_popout?0:0x080000a0|(name.ToString()=="Progman"?0x80000:0),PositionX=0,PositionY=0,Width=_popout?(int)Width:GetSystemMetrics(0),Height=_popout?(int)Height:GetSystemMetrics(1)});
        _source.AddHook((nint hwnd,int msg,nint wp,nint lp,ref bool handled)=>{if(msg==0x10){handled=true;Close();}return 0;});var window=_source.Handle;
        if(!_popout){
            if(name.ToString()=="Progman"){SetLayeredWindowAttributes(window,0,255,2);var icons=FindWindowExW(parent,0,"SHELLDLL_DefView",null);if(icons!=0)SetWindowPos(window,icons,0,0,0,0,0x13);var worker=FindWindowExW(parent,0,"WorkerW",null);if(worker!=0)SetWindowPos(worker,1,0,0,0,0,0x13);}
            var point=new PixelPoint();MapWindowPoints(0,parent,ref point,1);SetWindowPos(window,0,point.X,point.Y,GetSystemMetrics(0),GetSystemMetrics(1),0x14);
        }
        _player=new MpvPlayback(window,_root);_player.Configure(options);_player.Load(_entry.File);var started=System.Diagnostics.Stopwatch.StartNew();
        while(_player.Number("video-out-params/w")<1){if(started.Elapsed.TotalSeconds>12)throw new IOException("视频渲染器未输出画面。");await Task.Delay(40);}
        ShowWindow(window,_popout&&ShowActivated?5:4);
    }
    internal void Configure(WallpaperOptions options)=>_player?.Configure(options);
    internal void Close(){if(_closed)return;_closed=true;var source=_source;_source=null;var player=_player;_player=null;if(source is not null)ShowWindow(source.Handle,0);_=Task.Run(()=>player?.Dispose()).ContinueWith(_=>{if(!_dispatcher.HasShutdownStarted)_dispatcher.BeginInvoke(()=>source?.Dispose());},TaskScheduler.Default);}
    internal static nint ShellDesktop(){nint desktop=0;EnumWindows((h,_)=>{if(FindWindowExW(h,0,"SHELLDLL_DefView",null)!=0){desktop=h;return false;}return true;},0);return desktop!=0?desktop:FindWindowW("Progman",null);}
    private static nint BackgroundParent(){var progman=FindWindowW("Progman",null);if(progman==0)return 0;SendMessageTimeoutW(progman,0x052c,0xd,1,2,1000,out _);if(FindWindowExW(progman,0,"SHELLDLL_DefView",null)!=0&&(GetWindowLongPtrW(progman,-20).ToInt64()&0x00200000)!=0)return progman;nint worker=0;EnumWindows((h,_)=>{if(FindWindowExW(h,0,"SHELLDLL_DefView",null)!=0){worker=FindWindowExW(0,h,"WorkerW",null);return false;}return true;},0);return worker;}
    private delegate bool EnumProc(nint window,nint value);
    [StructLayout(LayoutKind.Sequential)]private struct PixelPoint{internal int X,Y;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowW(string cls,string? title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowExW(nint parent,nint after,string cls,string? title);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint window,int index);
    [DllImport("user32.dll")]private static extern nint GetParent(nint window);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]private static extern int MapWindowPoints(nint from,nint to,ref PixelPoint point,uint count);
    [DllImport("user32.dll")]private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")]private static extern nint SendMessageTimeoutW(nint window,uint msg,nint wp,nint lp,uint flags,uint timeout,out nint result);
    [DllImport("user32.dll")]private static extern bool ShowWindow(nint window,int cmd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint window,StringBuilder name,int count);
    [DllImport("user32.dll")]private static extern bool SetLayeredWindowAttributes(nint window,uint color,byte alpha,uint flags);
}
