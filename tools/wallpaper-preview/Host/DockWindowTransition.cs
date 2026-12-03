using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Seein.WallpaperPreview;

// Windows owns the real window's animation. This hidden shell listener only
// supplies the Dock button bounds; it never creates a visual stand-in window.
// Pattern reviewed against ManagedShell's HSHELL_GETMINRECT handler.
internal sealed class DockWindowTransition:IDisposable
{
    private readonly HwndSource _messages;
    private readonly int _shellMessage;
    private readonly Dictionary<nint,(int Pid,Rect Bounds,DateTime At)> _targets=[];
    private readonly HashSet<nint> _busy=[];
    private bool _disposed;
    private int _requests,_handled;
    private object? _last;
    internal Func<nint,int,Rect?>? ResolveAnchor;
    internal Func<bool>? IsDockVisible;
    internal bool Registered {get;}
    internal DockWindowTransition()
    {
        _shellMessage=RegisterWindowMessageW("SHELLHOOK");
        _messages=new HwndSource(new HwndSourceParameters("SEEIN Dock animation targets"){
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080,
            PositionX=-32000,PositionY=-32000,Width=0,Height=0
        });
        _messages.AddHook(Message);
        Registered=_shellMessage!=0&&RegisterShellHookWindow(_messages.Handle);
    }
    internal static bool TryRectangle(Rect bounds,out DockRect rect)
    {
        rect=default;
        if(bounds.IsEmpty||!double.IsFinite(bounds.X+bounds.Y+bounds.Width+bounds.Height)||bounds.Width<1||bounds.Height<1)return false;
        var left=Math.Floor(bounds.Left);var top=Math.Floor(bounds.Top);var right=Math.Ceiling(bounds.Right);var bottom=Math.Ceiling(bounds.Bottom);
        if(left<short.MinValue||top<short.MinValue||right>short.MaxValue||bottom>short.MaxValue)return false;
        rect=new(){Left=(short)left,Top=(short)top,Right=(short)right,Bottom=(short)bottom};return true;
    }
    private void SetTarget(nint handle,int pid,Rect icon)
    {
        if(!TryRectangle(icon,out _))return;
        _targets[handle]=(pid,icon,DateTime.UtcNow);
        if(_targets.Count>128)foreach(var stale in _targets.Where(p=>!Valid(p.Key,p.Value.Pid)||DateTime.UtcNow-p.Value.At>TimeSpan.FromMinutes(30)).Select(p=>p.Key).ToArray())_targets.Remove(stale);
    }
    internal async Task<bool> RunAsync(DockWindow window,Rect icon,bool minimize,Func<Task<bool>> action)
    {
        var handle=(nint)Convert.ToInt64(window.Handle,16);
        if(_disposed||!Valid(handle,window.Pid))return false;
        SetTarget(handle,window.Pid,icon);
        // Do not suppress Windows transitions, resize the app, or wait for a
        // copied thumbnail. Posting one native command is the complete operation.
        _busy.Add(handle);
        try{
            var result=await action();
            _last=new{handle=window.Handle,pid=window.Pid,minimize,icon,backend="windows-shell",animated=SystemParameters.ClientAreaAnimation,finished=true,result};
            return result;
        }finally{_busy.Remove(handle);}
    }
    private nint Message(nint window,int message,nint w,nint pointer,ref bool handled)
    {
        if(_disposed||message!=_shellMessage||w!=5||pointer==0)return 0;
        if(IsDockVisible?.Invoke()==false)return 0;
        _requests++;
        var length=(nuint)Marshal.SizeOf<ShellInfo>();
        // The message contains an in-process marshalled structure. Checked
        // copies avoid dereferencing a bad pointer from an unrelated message.
        if(!ReadProcessMemory(GetCurrentProcess(),pointer,out var info,length,out var read)||read!=length)return 0;
        GetWindowThreadProcessId(info.Handle,out var rawPid);var pid=(int)rawPid;
        if(!Valid(info.Handle,pid))return 0;
        Rect? target=null;var hasKnown=_targets.TryGetValue(info.Handle,out var known)&&known.Pid==pid;
        // A direct click wins over aliases (e.g. SEEIN and SeePDF sharing a PID).
        // Later shell-driven operations use the most recent live Dock geometry.
        if(hasKnown&&DateTime.UtcNow-known.At<TimeSpan.FromSeconds(2))target=known.Bounds;
        if(target is null)try{target=ResolveAnchor?.Invoke(info.Handle,pid);}catch(InvalidOperationException){}catch(System.IO.IOException){}
        if(target is null&&hasKnown)target=known.Bounds;
        if(target is not Rect bounds||!TryRectangle(bounds,out var rect))return 0;
        info.Rect=rect;
        if(!WriteProcessMemory(GetCurrentProcess(),pointer,ref info,length,out var written)||written!=length)return 0;
        _handled++;handled=true;return 1;
    }
    internal object Diagnostics()=>new{backend="windows-shell",shellHookRegistered=Registered&&!_disposed,minRectRequests=_requests,minRectHandled=_handled,targets=_targets.Count,active=0,busy=_busy.Count,overrides=0,restoreFailures=0,last=_last,samples=Array.Empty<object>()};
    public void Dispose()
    {
        if(_disposed)return;_disposed=true;
        if(Registered)DeregisterShellHookWindow(_messages.Handle);
        _messages.RemoveHook(Message);_messages.Dispose();_targets.Clear();_busy.Clear();
    }
#if !SEEIN_WALLPAPER_PRODUCTION
    internal (bool Handled,DockRect Rect) QueryForCheck(nint window)
    {
        var info=new ShellInfo{Handle=window,Rect=new(){Left=1,Top=2,Right=3,Bottom=4}};
        var pointer=Marshal.AllocHGlobal(Marshal.SizeOf<ShellInfo>());
        try{Marshal.StructureToPtr(info,pointer,false);var result=SendMessageW(_messages.Handle,_shellMessage,5,pointer);return(result==1,Marshal.PtrToStructure<ShellInfo>(pointer).Rect);}
        finally{Marshal.FreeHGlobal(pointer);}
    }
    [DllImport("user32.dll")]private static extern nint SendMessageW(nint window,int message,nint w,nint l);
#endif
    private static bool Valid(nint handle,int pid)=>pid>0&&IsWindow(handle)&&GetWindowThreadProcessId(handle,out var actual)!=0&&actual==pid;
    [StructLayout(LayoutKind.Sequential)]internal struct DockRect{public short Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct ShellInfo{public nint Handle;public DockRect Rect;}
    [DllImport("user32.dll")]private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll")]private static extern bool RegisterShellHookWindow(nint window);
    [DllImport("user32.dll")]private static extern bool DeregisterShellHookWindow(nint window);
    [DllImport("kernel32.dll")]private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")]private static extern bool ReadProcessMemory(nint process,nint address,out ShellInfo value,nuint size,out nuint read);
    [DllImport("kernel32.dll")]private static extern bool WriteProcessMemory(nint process,nint address,ref ShellInfo value,nuint size,out nuint written);
}
