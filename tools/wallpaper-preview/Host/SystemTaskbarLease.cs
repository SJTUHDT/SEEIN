using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Seein.WallpaperPreview;

// Suppress Explorer's auto-hide edge only while the replacement Dock is available.
// A waiting child restores visibility on normal release or parent process failure.
internal sealed class SystemTaskbarLease:IDisposable
{
    internal sealed record Bar(long Handle,uint Pid,bool Visible,int[]? AutoHideEdges=null,long? ExStyle=null,uint? ColorKey=null,byte? Alpha=null,uint? LayerFlags=null);
    private sealed record Area(int Left,int Top,int Right,int Bottom);
    private sealed record Lease(int Owner,long StartTicks,string Release,string Ready,Bar[] Bars,uint? AppBarState=null,Area? WorkArea=null);
    private static readonly string StateFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Seein","Runtime","taskbar-lease.json");
    private static readonly string MutexName=@"Local\Seein.Taskbar.Lease."+Process.GetCurrentProcess().SessionId;
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _release;
    private readonly Process _guard;
    private Lease _state;
    private bool _disposed;
    private static bool? _workAreaSetResult;
    private static int _workAreaSetError;
    private SystemTaskbarLease(Mutex mutex,EventWaitHandle release,Process guard,Lease state){_mutex=mutex;_release=release;_guard=guard;_state=state;}
    internal static SystemTaskbarLease? TryAcquire()
    {
        var mutex=new Mutex(false,MutexName);
        bool owned;try{owned=mutex.WaitOne(1000);}catch(AbandonedMutexException){owned=true;}
        if(!owned){mutex.Dispose();return null;}
        EventWaitHandle? release=null;Process? guard=null;
        try{
            using var current=Process.GetCurrentProcess();var key=Guid.NewGuid().ToString("N");
            var bars=Capture();var originalState=ReadState();SystemParametersInfoW(0x30,0,out var work,0);var originalArea=new Area(work.Left,work.Top,work.Right,work.Bottom);
            // Recover original visibility if a new host races an old guard after a crash.
            try{var old=JsonSerializer.Deserialize<Lease>(File.ReadAllText(StateFile));if(old is not null){originalState=old.AppBarState??originalState;originalArea=old.WorkArea??originalArea;bars=bars.Select(b=>{var original=old.Bars.FirstOrDefault(o=>o.Handle==b.Handle&&o.Pid==b.Pid);return original is null?b:b with{Visible=b.Visible||original.Visible,AutoHideEdges=(b.AutoHideEdges??[]).Concat(original.AutoHideEdges??[]).Distinct().ToArray(),ExStyle=original.ExStyle??b.ExStyle,ColorKey=original.ColorKey??b.ColorKey,Alpha=original.Alpha??b.Alpha,LayerFlags=original.LayerFlags??b.LayerFlags};}).ToArray();}}catch(Exception e)when(e is IOException or JsonException){}
            var state=new Lease(Environment.ProcessId,current.StartTime.ToUniversalTime().Ticks,@"Local\Seein.Taskbar.Release."+key,@"Local\Seein.Taskbar.Ready."+key,bars,originalState,originalArea);
            Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);Write(state);
            release=new EventWaitHandle(false,EventResetMode.ManualReset,state.Release);
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,state.Ready);
            var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            start.ArgumentList.Add(Path.GetDirectoryName(StateFile)!);start.ArgumentList.Add("--taskbar-guard="+state.Owner+":"+state.StartTicks);
            guard=Process.Start(start)??throw new IOException("无法准备任务栏恢复进程。");
            if(!ready.WaitOne(5000))throw new IOException("任务栏恢复进程未就绪，保留系统任务栏。");
            var result=new SystemTaskbarLease(mutex,release,guard,state);if((ReadState()&1)!=0)SetState(0);result.Refresh();return result;
        }catch{release?.Set();release?.Dispose();guard?.Dispose();mutex.ReleaseMutex();mutex.Dispose();throw;}
    }
    internal void Refresh()
    {
        if(_disposed)return;
        var bars=Capture();var next=_state.Bars.Concat(bars.Where(b=>!_state.Bars.Any(o=>o.Handle==b.Handle&&o.Pid==b.Pid))).ToArray();
        if(next.Length!=_state.Bars.Length){_state=_state with{Bars=next};Write(_state);}
        foreach(var bar in bars){
            if(!IsTaskbar((nint)bar.Handle))continue;
            foreach(var edge in bar.AutoHideEdges??[]){var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>(),Edge=(uint)edge};if(SHAppBarMessage(7,ref data)==(nuint)bar.Handle){data.Window=(nint)bar.Handle;data.Param=0;SHAppBarMessage(8,ref data);}}
        }
        foreach(var bar in bars){var h=(nint)bar.Handle;var style=GetWindowLongPtrW(h,-20).ToInt64();if((style&0x80020)!=0x80020)SetWindowLongPtrW(h,-20,(nint)(style|0x80020));if(!SetLayeredWindowAttributes(h,0,0,2))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());if(bar.Visible)ShowWindowAsync(h,0);}
        // Some apps leave a non-client line whenever ABS_AUTOHIDE is set, even
        // without a registered auto-hide bar. Keep it off and reclaim its space.
        if(_state.WorkArea is Area original){var target=new Rect{Left=original.Left,Top=original.Top,Right=original.Right,Bottom=original.Bottom};if((_state.AppBarState.GetValueOrDefault()&1)==0){var monitor=MonitorFromPoint(new(){X=0,Y=0},1);var info=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};if(GetMonitorInfoW(monitor,ref info))target.Bottom=info.Monitor.Bottom;}SetWorkArea(target);}
    }
    internal static object Snapshot(){var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>()};var state=SHAppBarMessage(4,ref data).ToUInt64();data.Edge=3;var edge=SHAppBarMessage(7,ref data);SystemParametersInfoW(0x30,0,out var work,0);return new{autoHide=(state&1)!=0,bottomAutoHideBar=edge.ToUInt64(),workAreaSetResult=_workAreaSetResult,workAreaSetError=_workAreaSetError,workArea=new{left=work.Left,top=work.Top,right=work.Right,bottom=work.Bottom},bars=Capture().Select(b=>{GetWindowRect((nint)b.Handle,out var r);return new{b.Handle,b.Pid,b.Visible,b.ExStyle,b.Alpha,b.LayerFlags,left=r.Left,top=r.Top,right=r.Right,bottom=r.Bottom};}).ToArray()};}
    private static void Write(Lease state){File.WriteAllText(StateFile+".tmp",JsonSerializer.Serialize(state));File.Move(StateFile+".tmp",StateFile,true);}
    private static Bar[] Capture(){var bars=new List<Bar>();EnumWindows((h,_)=>{if(IsTaskbar(h)){GetWindowThreadProcessId(h,out var pid);var edges=new List<int>();for(var i=0;i<4;i++){var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>(),Edge=(uint)i};if(SHAppBarMessage(7,ref data)==(nuint)h)edges.Add(i);}var layered=GetLayeredWindowAttributes(h,out var color,out var alpha,out var flags);bars.Add(new(h.ToInt64(),pid,IsWindowVisible(h),edges.ToArray(),GetWindowLongPtrW(h,-20).ToInt64(),layered?color:null,layered?alpha:null,layered?flags:null));}return true;},0);return bars.ToArray();}
    private static bool IsTaskbar(nint h){var name=new StringBuilder(128);GetClassNameW(h,name,name.Capacity);if(name.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))return false;GetWindowThreadProcessId(h,out var pid);try{using var p=Process.GetProcessById((int)pid);return p.SessionId==Process.GetCurrentProcess().SessionId&&string.Equals(p.MainModule?.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase);}catch{return false;}}
    private static uint ReadState(){var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>()};return (uint)SHAppBarMessage(4,ref data);}
    private static void SetState(uint state){var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>(),Param=(nint)state};SHAppBarMessage(10,ref data);}
    private static void SetWorkArea(Rect target){SystemParametersInfoW(0x30,0,out var current,0);if(current.Left==target.Left&&current.Top==target.Top&&current.Right==target.Right&&current.Bottom==target.Bottom)return;_workAreaSetResult=SystemParametersInfoSetW(0x2f,0,ref target,0);_workAreaSetError=_workAreaSetResult==true?0:Marshal.GetLastWin32Error();if(_workAreaSetResult!=true)throw new System.ComponentModel.Win32Exception(_workAreaSetError);}
    private static void Restore(Lease state){if(state.AppBarState is uint original&&ReadState()!=original)SetState(original);foreach(var bar in state.Bars)if(IsTaskbar((nint)bar.Handle)){var h=(nint)bar.Handle;GetWindowThreadProcessId(h,out var pid);if(pid!=bar.Pid)continue;if(bar.ExStyle is long style){SetWindowLongPtrW(h,-20,(nint)style);if((style&0x80000)!=0&&bar.Alpha is byte alpha&&bar.LayerFlags is uint flags)SetLayeredWindowAttributes(h,bar.ColorKey.GetValueOrDefault(),alpha,flags);}if((state.AppBarState.GetValueOrDefault(1)&1)!=0)foreach(var edge in bar.AutoHideEdges??[]){var data=new AppBarData{Size=(uint)Marshal.SizeOf<AppBarData>(),Window=h,Edge=(uint)edge,Param=1};SHAppBarMessage(8,ref data);}if(bar.Visible)ShowWindowAsync(h,8);}if(state.WorkArea is Area area)SetWorkArea(new(){Left=area.Left,Top=area.Top,Right=area.Right,Bottom=area.Bottom});}
    internal static void Guard(string argument)
    {
        try{
            var parts=argument.Split(':');if(parts.Length!=2)return;var owner=int.Parse(parts[0]);var ticks=long.Parse(parts[1]);
            using var parent=Process.GetProcessById(owner);if(parent.StartTime.ToUniversalTime().Ticks!=ticks||!string.Equals(parent.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return;
            var state=JsonSerializer.Deserialize<Lease>(File.ReadAllText(StateFile));if(state is null||state.Owner!=owner||state.StartTicks!=ticks)return;
            using var release=EventWaitHandle.OpenExisting(state.Release);using var ready=EventWaitHandle.OpenExisting(state.Ready);ready.Set();
            WaitForMultipleObjects(2,[parent.Handle,release.SafeWaitHandle.DangerousGetHandle()],false,uint.MaxValue);
            using var mutex=new Mutex(false,MutexName);bool owned;try{owned=mutex.WaitOne(1500);}catch(AbandonedMutexException){owned=true;}
            if(!owned)return;
            try{var latest=JsonSerializer.Deserialize<Lease>(File.ReadAllText(StateFile));if(latest?.Owner==owner&&latest.StartTicks==ticks){Restore(latest);Thread.Sleep(250);Restore(latest);File.Delete(StateFile);}}finally{mutex.ReleaseMutex();}
        }catch{/* A recovery helper must never create an error dialog. */}
    }
    public void Dispose(){if(_disposed)return;_disposed=true;try{Restore(_state);}finally{_release.Set();_mutex.ReleaseMutex();_mutex.Dispose();_guard.WaitForExit(500);_guard.Dispose();_release.Dispose();}}
    private delegate bool EnumProc(nint h,nint value);
    [StructLayout(LayoutKind.Sequential)]private struct Rect{internal int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct PixelPoint{internal int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct MonitorInfo{internal uint Size;internal Rect Monitor,Work;internal uint Flags;}
    [StructLayout(LayoutKind.Sequential)]private struct AppBarData{internal uint Size;internal nint Window;internal uint Callback,Edge;internal Rect Bounds;internal nint Param;}
    [DllImport("shell32.dll")]private static extern nuint SHAppBarMessage(uint message,ref AppBarData data);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint h,StringBuilder name,int count);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")]private static extern bool GetWindowRect(nint h,out Rect r);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern bool SystemParametersInfoW(uint action,uint parameter,out Rect rect,uint flags);
    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]private static extern bool SystemParametersInfoSetW(uint action,uint parameter,ref Rect rect,uint flags);
    [DllImport("user32.dll")]private static extern nint MonitorFromPoint(PixelPoint point,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")]private static extern bool ShowWindowAsync(nint h,int command);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll",SetLastError=true)]private static extern nint SetWindowLongPtrW(nint h,int index,nint value);
    [DllImport("user32.dll",SetLastError=true)]private static extern bool SetLayeredWindowAttributes(nint h,uint color,byte alpha,uint flags);
    [DllImport("user32.dll")]private static extern bool GetLayeredWindowAttributes(nint h,out uint color,out byte alpha,out uint flags);
    [DllImport("kernel32.dll")]private static extern uint WaitForMultipleObjects(uint count,nint[] handles,bool all,uint timeout);
}
