using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

// Shell lifecycle notifications only: no keyboard/mouse hooks, injection or fast polling.
internal sealed class DockWindowEvents:IDisposable
{
    private readonly WinEventProc _callback;
    private readonly DispatcherTimer _timer;
    private readonly List<nint> _hooks=[];
    private readonly HashSet<nint> _topWindows=[];
    internal DockWindowEvents(Dispatcher dispatcher,Action changed,bool includeOwnProcess=false)
    {
        EnumWindows((window,_)=>{_topWindows.Add(window);return true;},0);
        _timer=new DispatcherTimer(DispatcherPriority.Normal,dispatcher){Interval=TimeSpan.FromMilliseconds(32)};
        _timer.Tick+=(_,_)=>{_timer.Stop();changed();};
        _callback=(_,kind,window,obj,child,_,_)=>{
            if(window==0||obj!=0||child!=0)return;
            if(kind==0x8001){if(!_topWindows.Remove(window))return;}
            else {if(GetAncestor(window,2)!=window)return;_topWindows.Add(window);}
            if(!_timer.IsEnabled)_timer.Start();
        };
        foreach(var range in new[]{(0x8000u,0x8003u),(3u,3u),(0x16u,0x17u)})
            _hooks.Add(SetWinEventHook(range.Item1,range.Item2,0,_callback,0,0,includeOwnProcess?0u:2u)); // OUTOFCONTEXT | SKIPOWNPROCESS
    }
    public void Dispose(){_timer.Stop();foreach(var hook in _hooks)if(hook!=0)UnhookWinEvent(hook);_hooks.Clear();GC.KeepAlive(_callback);}
    private delegate void WinEventProc(nint hook,uint kind,nint window,int obj,int child,uint thread,uint time);
    private delegate bool EnumProc(nint window,nint parameter);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint parameter);
    [DllImport("user32.dll")]private static extern nint SetWinEventHook(uint min,uint max,nint module,WinEventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]private static extern nint GetAncestor(nint window,uint flags);
}
