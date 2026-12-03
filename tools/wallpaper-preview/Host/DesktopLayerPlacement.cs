using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

// An independent non-topmost desktop surface. Never own it by WorkerW: Explorer
// moves that owner during taskbar/desktop transitions and carries owned windows.
internal sealed class DesktopLayerPlacement : IDisposable
{
    private readonly nint _window;
    private readonly Dispatcher _dispatcher;
    private readonly Action _resetInput;
    private readonly EventProc _events;
    private readonly List<nint> _hooks=[];
    private readonly DispatcherTimer _settle=new(){Interval=TimeSpan.FromMilliseconds(120)};
    private nint _desktop;
    private bool _disposed,_reset,_elevated;
    internal int Repairs {get;private set;}
    internal DesktopLayerPlacement(nint window,nint desktop,Dispatcher dispatcher,Action resetInput)
    {
        _window=window;_desktop=desktop;_dispatcher=dispatcher;_resetInput=resetInput;_events=OnEvent;
        SetWindowLongPtrW(window,-8,0);
        _settle.Tick+=(_,_)=>{_settle.Stop();if(_reset){_reset=false;_resetInput();}Repair();};
        foreach(var range in new[]{(3u,3u),(0x8000u,0x8004u),(0x17u,0x17u)})_hooks.Add(SetWinEventHook(range.Item1,range.Item2,0,_events,0,0,0));
        Repair();
    }
    private void OnEvent(nint hook,uint evt,nint h,int obj,int child,uint thread,uint time)
    {
        if(_disposed||h==_window||obj!=0||child!=0)return;
        var shell=Class(h) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "WorkerW" or "Progman";
        // Ignore per-control events and our preview's animation reorders. Shell
        // transitions and foreground changes are sufficient; no polling/input hook.
        if(evt!=3&&evt!=0x17&&!shell)return;
        _dispatcher.BeginInvoke(()=>{if(_disposed)return;_reset|=evt==3||shell;_settle.Stop();_settle.Start();});
    }
    internal void Repair()
    {
        if(_disposed||_elevated||!IsWindow(_window))return;
        if(!IsWindow(_desktop)){
            _desktop=0;EnumWindows((h,_)=>{if(Class(h) is "WorkerW" or "Progman"&&IsWindowVisible(h))_desktop=h;return true;},0);
        }
        if(_desktop==0)return;
        // Directly below the last ordinary window above the wallpaper. Removing
        // ownership prevents Explorer from subsequently promoting the clock.
        var above=GetWindow(_desktop,3);while(above==_window)above=GetWindow(above,3);
        if(above==0){SetWindowPos(_window,1,0,0,0,0,0x13);return;}
        // A topmost shell surface can transiently precede WorkerW. Inserting after
        // a topmost window would promote us too, so defer until it settles.
        if((GetWindowLongPtrW(above,-20).ToInt64()&8)!=0)return;
        var current=GetWindow(_window,3);
        if(current!=above||!IsWindowVisible(_window)||(GetWindowLongPtrW(_window,-20).ToInt64()&8)!=0){
            SetWindowPos(_window,above,0,0,0,0,0x53);Repairs++;
        }
    }
    internal void SetElevated(bool value)
    {
        if(_disposed||_elevated==value)return;_elevated=value;
        SetWindowPos(_window,value?-1:-2,0,0,0,0,0x13);
        if(!value)Repair();
    }
    private static string Class(nint h){var name=new StringBuilder(128);GetClassNameW(h,name,name.Capacity);return name.ToString();}
    public void Dispose(){_disposed=true;_settle.Stop();foreach(var hook in _hooks)if(hook!=0)UnhookWinEvent(hook);_hooks.Clear();}
    private delegate void EventProc(nint hook,uint evt,nint window,int obj,int child,uint thread,uint time);
    private delegate bool EnumProc(nint h,nint value);
    [DllImport("user32.dll")]private static extern nint SetWinEventHook(uint min,uint max,nint module,EventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]private static extern bool IsWindow(nint h);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint h,StringBuilder name,int length);
    [DllImport("user32.dll")]private static extern nint GetWindow(nint h,uint cmd);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll")]private static extern nint SetWindowLongPtrW(nint h,int index,nint value);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,uint flags);
}
