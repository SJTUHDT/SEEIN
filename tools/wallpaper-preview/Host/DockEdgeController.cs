using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

internal sealed class DockEdgeController:IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Action<bool> _show,_elevate;
    private readonly DockEdgeState _state=new();
    private readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromMilliseconds(80)};
    private readonly DispatcherTimer _shellSettle=new(){Interval=TimeSpan.FromMilliseconds(160)};
    private readonly EventProc _events;
    private readonly nint _hook;
    private SystemTaskbarLease? _taskbar;
    private Rect _monitor,_dock;
    private bool _enabled,_hold,_disposed,_leaseAttempted;
    private long _lowerAt;
    private int _settlePasses;
    internal string? Error {get;private set;}
    internal bool Revealed=>_state.Revealed;
    internal bool Exposed=>!_enabled||_state.Revealed;
    internal DockEdgeController(Dispatcher dispatcher,Action<bool> show,Action<bool> elevate)
    {
        _dispatcher=dispatcher;_show=show;_elevate=elevate;
        _timer.Tick+=(_,_)=>Tick();_shellSettle.Tick+=(_,_)=>{_shellSettle.Stop();try{_taskbar?.Refresh();}catch(Exception error){Error=error.Message;}if(_settlePasses>0){_settlePasses--;_shellSettle.Interval=TimeSpan.FromMilliseconds(500);_shellSettle.Start();}};
        _events=(_,evt,h,obj,child,_,_)=>{
            if(_disposed||obj!=0||child!=0||h==0)return;
            var name=new StringBuilder(128);GetClassNameW(h,name,name.Capacity);
            if(name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")_dispatcher.BeginInvoke(()=>{if(_disposed)return;_shellSettle.Stop();_shellSettle.Start();});
        };
        // Observe only top-level creation/show, not taskbar children or input events.
        _hook=SetWinEventHook(0x8000,0x8002,0,_events,0,0,0);
    }
    internal void Configure(bool enabled,bool hold,Rect monitor,Rect dock)
    {
        _monitor=monitor;_dock=dock;_hold=hold;
        if(!_leaseAttempted){_leaseAttempted=true;try{_taskbar=SystemTaskbarLease.TryAcquire();_settlePasses=3;_shellSettle.Start();}catch(Exception error){Error=error.Message;}}
        if(_enabled==enabled)return;_enabled=enabled;
        if(enabled)_timer.Start();
        else{_timer.Stop();_state.Update(Environment.TickCount64,new(),monitor,dock,false,false);_show(false);_elevate(false);_lowerAt=0;}
    }
    internal void Suspend(){_timer.Stop();_shellSettle.Stop();_enabled=false;_state.Update(Environment.TickCount64,new(),_monitor,_dock,false,false);_show(false);_elevate(false);_taskbar?.Dispose();_taskbar=null;_leaseAttempted=false;_lowerAt=0;}
    private void Tick()
    {
        if(_disposed||!GetCursorPos(out var p))return;var now=Environment.TickCount64;
        if(_state.Update(now,new Point(p.X,p.Y),_monitor,_dock,_enabled,_hold)){
            if(_state.Revealed){_lowerAt=0;_elevate(true);_show(true);}
            else{_show(false);_lowerAt=now+300;}
        }
        if(_lowerAt!=0&&now>=_lowerAt){_lowerAt=0;_elevate(false);}
    }
    public void Dispose(){if(_disposed)return;_disposed=true;_timer.Stop();_shellSettle.Stop();if(_hook!=0)UnhookWinEvent(_hook);_taskbar?.Dispose();_taskbar=null;_elevate(false);}
    private delegate void EventProc(nint hook,uint evt,nint window,int obj,int child,uint thread,uint time);
    [StructLayout(LayoutKind.Sequential)]private struct PixelPoint{internal int X,Y;}
    [DllImport("user32.dll")]private static extern bool GetCursorPos(out PixelPoint p);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint h,StringBuilder name,int count);
    [DllImport("user32.dll")]private static extern nint SetWinEventHook(uint min,uint max,nint module,EventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]private static extern bool UnhookWinEvent(nint hook);
}
