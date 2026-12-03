using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

// Preview-scoped adapter for the installed seewin's paired glass/content HWNDs.
// Uses accessibility window events, never mouse/keyboard hooks or input capture.
internal sealed class DesktopPopups : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly EventProc _events;
    private readonly nint _showHook;
    private readonly nint _foregroundHook;
    private readonly HashSet<uint> _pids=[];
    private DateTime _checked;
    private Point? _anchor;
    internal DesktopPopups(Dispatcher dispatcher)
    {
        _dispatcher=dispatcher;_events=OnEvent;
        _showHook=SetWinEventHook(0x8002,0x8002,0,_events,0,0,0);
        _foregroundHook=SetWinEventHook(3,3,0,_events,0,0,0);
        _dispatcher.BeginInvoke(()=>{RefreshPids();EnumWindows((h,_)=>{if(IsWindowVisible(h)&&IsContent(h,out var name)&&name is "文件" or "Files" or "檔案")Handle(h,0x8002);return true;},0);});
    }
    private void RefreshPids()
    {
        if((DateTime.UtcNow-_checked).TotalSeconds<2)return;_checked=DateTime.UtcNow;_pids.Clear();
        foreach(var p in Process.GetProcessesByName("seewin"))using(p)try{if(p.SessionId==Process.GetCurrentProcess().SessionId)_pids.Add((uint)p.Id);}catch(InvalidOperationException){}
    }
    private bool IsContent(nint h,out string title)
    {
        title="";GetWindowThreadProcessId(h,out var pid);if(!_pids.Contains(pid))return false;
        var cls=new StringBuilder(128);GetClassNameW(h,cls,cls.Capacity);if(!cls.ToString().StartsWith("Pane011",StringComparison.Ordinal)||(GetWindowLongPtrW(h,-20).ToInt64()&0x20)!=0)return false;
        var text=new StringBuilder(128);GetWindowTextW(h,text,text.Capacity);title=text.ToString();return true;
    }
    internal Point Anchor()
    {
        RefreshPids();
        EnumWindows((h,_)=>{if(IsContent(h,out var title)&&title is "启动器" or "啟動器" or "Launcher"&&GetWindowRect(h,out var r)&&r.Right-r.Left>200){var d=GetDpiForWindow(h)/96d;if(IsWindowVisible(h)||r.Left!=(int)(48*d)||r.Top!=(int)(48*d))_anchor=new Point((r.Left+r.Right)/2d,r.Top+30*d);}return true;},0);
        if(_anchor is {} known)return known;
        // Same default search-row anchor as seewin: 592×60, top quarter of work area.
        var w=SystemParameters.WorkArea;var scale=PresentationSource.FromVisual(Application.Current.MainWindow)?.CompositionTarget.TransformToDevice.M11??1;
        return new Point((w.Left+w.Width/2)*scale,(w.Top+(w.Height-60)/4+30)*scale);
    }
    private void OnEvent(nint hook,uint evt,nint h,int obj,int child,uint thread,uint time)
    {
        if(h==0||obj!=0||child!=0)return;
        _dispatcher.BeginInvoke(()=>Handle(h,evt));
    }
    private void Handle(nint h,uint evt)
    {
        RefreshPids();if(!IsContent(h,out var title))return;
        if(title is "启动器" or "啟動器" or "Launcher"){Anchor();RaisePair(h);return;}
        if(title is not ("文件" or "檔案" or "Files"))return;
        RaisePair(h);
        // seewin now anchors both HWNDs before its first visible frame. Never
        // correct their position after Show: that produces a visible teleport.
    }
    private static void RaisePair(nint h){SetWindowPos(h,-1,0,0,0,0,0x213);var cls=new StringBuilder(128);GetClassNameW(h,cls,cls.Capacity);EnumWindows((candidate,_)=>{if(candidate==h)return true;var other=new StringBuilder(128);GetClassNameW(candidate,other,other.Capacity);if(other.ToString()==cls.ToString()&&(GetWindowLongPtrW(candidate,-20).ToInt64()&0x20)!=0)SetWindowPos(candidate,h,0,0,0,0,0x213);return true;},0);}
    internal void Place(ApplicationPopup panel)
    {
        var p=Anchor();var hwnd=new WindowInteropHelper(panel).Handle;var dpi=GetDpiForWindow(hwnd)/96d;
        var x=(int)Math.Round(p.X-panel.ActualWidth*dpi/2);var y=(int)Math.Round(p.Y-30*dpi);
        panel.WindowStartupLocation=WindowStartupLocation.Manual;
        panel.Left=x/dpi;panel.Top=y/dpi;
        SetWindowPos(hwnd,-1,x,y,0,0,0x211);
    }
    internal object Diagnostics(ApplicationPopup? panel)
    {
        var center=Anchor();var windows=new List<object>();
        EnumWindows((h,_)=>{if(IsContent(h,out var name)&&GetWindowRect(h,out var r))windows.Add(new{name,zOrder=Rank(h),visible=IsWindowVisible(h),left=r.Left,top=r.Top,width=r.Right-r.Left,height=r.Bottom-r.Top,topmost=(GetWindowLongPtrW(h,-20).ToInt64()&8)!=0,headerX=(r.Left+r.Right)/2d,headerY=r.Top+(name is "文件" or "Files"?28:30)*GetDpiForWindow(h)/96d});return true;},0);
        if(panel is not null&&GetWindowRect(new WindowInteropHelper(panel).Handle,out var a))windows.Add(new{name="全部应用",zOrder=Rank(new WindowInteropHelper(panel).Handle),visible=panel.IsVisible,left=a.Left,top=a.Top,width=a.Right-a.Left,height=a.Bottom-a.Top,topmost=panel.Topmost,headerX=(a.Left+a.Right)/2d,headerY=a.Top+30*GetDpiForWindow(new WindowInteropHelper(panel).Handle)/96d});
        return new{anchor=center,windows};
    }
    private static int Rank(nint h){int rank=0;while((h=GetWindow(h,3))!=0&&rank<10000)rank++;return rank;}
    public void Dispose(){if(_showHook!=0)UnhookWinEvent(_showHook);if(_foregroundHook!=0)UnhookWinEvent(_foregroundHook);}
    private delegate void EventProc(nint hook,uint evt,nint window,int obj,int child,uint thread,uint time);
    private delegate bool EnumProc(nint window,nint value);
    [StructLayout(LayoutKind.Sequential)]private struct RectI{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]private static extern nint SetWinEventHook(uint min,uint max,nint module,EventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint h,StringBuilder value,int length);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetWindowTextW(nint h,StringBuilder value,int length);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll")]private static extern bool GetWindowRect(nint h,out RectI rect);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")]private static extern nint GetWindow(nint h,uint command);
    [DllImport("user32.dll")]private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,uint flags);
}
