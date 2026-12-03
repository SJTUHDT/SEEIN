using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

// Composition WebView input is forwarded by WPF. Its separate, layered Chromium
// visual-host HWND must never intercept physical input above Explorer.
internal sealed class CompositionInputGuard:IDisposable
{
    private readonly uint _pid;
    private readonly Dispatcher _dispatcher;
    private readonly EventProc _events;
    private readonly nint _hook;
    private readonly Dictionary<nint,long> _changed=[];
    private bool _disposed;
    internal CompositionInputGuard(uint browserPid,Dispatcher dispatcher)
    {
        _pid=browserPid;_dispatcher=dispatcher;_events=OnEvent;
        _hook=SetWinEventHook(0x8001,0x8002,0,_events,_pid,0,0);
        Refresh();
    }
    private void OnEvent(nint hook,uint evt,nint h,int obj,int child,uint thread,uint time)
    {if(obj==0&&child==0)_dispatcher.BeginInvoke(()=>{if(evt==0x8001)_changed.Remove(h);else Protect(h);});}
    internal void Refresh()=>EnumWindows((h,_)=>{Protect(h);return true;},0);
    private void Protect(nint h)
    {
        if(_disposed||!IsWindowVisible(h)||GetParent(h)!=0||GetWindowThreadProcessId(h,out var pid)==0||pid!=_pid)return;
        var name=new StringBuilder(128);GetClassNameW(h,name,name.Capacity);
        var style=GetWindowLongPtrW(h,-20).ToInt64();
        // Only layered, nonactivating tool surfaces belonging to this browser.
        // Do not touch normal browser windows, child views or native popups.
        if(name.ToString()!="Chrome_WidgetWin_1"||(GetWindowLongPtrW(h,-16).ToInt64()&0x40000000)!=0||(style&0x08080080)!=0x08080080)return;
        if((style&0x20)==0){_changed.TryAdd(h,style);SetWindowLongPtrW(h,-20,(nint)(style|0x20));}
    }
    internal object Diagnostics()=>new{browserPid=_pid,protectedWindows=_changed.Keys.Select(h=>h.ToInt64()).ToArray()};
    public void Dispose(){_disposed=true;if(_hook!=0)UnhookWinEvent(_hook);foreach(var (h,style) in _changed){if(IsWindow(h)&&GetWindowThreadProcessId(h,out var pid)!=0&&pid==_pid)SetWindowLongPtrW(h,-20,(nint)style);}_changed.Clear();}
    private delegate bool EnumProc(nint h,nint value);
    private delegate void EventProc(nint hook,uint evt,nint h,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]private static extern nint SetWinEventHook(uint min,uint max,nint module,EventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll")]private static extern bool IsWindow(nint h);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")]private static extern nint GetParent(nint h);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint h,StringBuilder value,int size);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll")]private static extern nint SetWindowLongPtrW(nint h,int index,nint value);
}
