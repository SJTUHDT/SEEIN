using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Seein.WallpaperPreview;

internal static class WindowsPower
{
    internal static string Validate(string action)=>action is "lock" or "sleep" or "shutdown" or "restart"?action:throw new IOException("不支持的电源操作。");
    // Fixed allow-list; never pass webpage text to a shell. No /f: unsaved apps retain Windows protection.
    internal static string[] ShutdownArguments(string action)=>Validate(action) switch{
        "shutdown"=>["/s","/t","0"],"restart"=>["/r","/t","0"],_=>[]};
    internal static void Execute(string action)
    {
        Validate(action);
        if(action=="lock"){if(!LockWorkStation())throw new Win32Exception(Marshal.GetLastWin32Error());return;}
        if(action=="sleep"){Suspend();return;}
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe")){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        foreach(var arg in ShutdownArguments(action))start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new IOException("无法执行电源操作。");
    }
    private static void Suspend()
    {
        if(!OpenProcessToken(GetCurrentProcess(),0x28,out var token))throw new Win32Exception(Marshal.GetLastWin32Error());
        try{
            if(!LookupPrivilegeValueW(null,"SeShutdownPrivilege",out var luid))throw new Win32Exception(Marshal.GetLastWin32Error());
            var enabled=new TokenPrivileges{Count=1,Luid=luid,Attributes=2};
            if(!AdjustTokenPrivileges(token,false,ref enabled,Marshal.SizeOf<TokenPrivileges>(),out var previous,out _)||Marshal.GetLastWin32Error()!=0)throw new Win32Exception(Marshal.GetLastWin32Error());
            try{if(!SetSuspendState(false,false,false))throw new Win32Exception(Marshal.GetLastWin32Error());}
            finally{AdjustTokenPrivileges(token,false,ref previous,0,out _,out _);}
        }finally{CloseHandle(token);}
    }
    [StructLayout(LayoutKind.Sequential)]private struct Luid{public uint Low;public int High;}
    [StructLayout(LayoutKind.Sequential)]private struct TokenPrivileges{public uint Count;public Luid Luid;public uint Attributes;}
    [DllImport("user32.dll",SetLastError=true)]private static extern bool LockWorkStation();
    [DllImport("powrprof.dll",SetLastError=true)]private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)]bool hibernate,[MarshalAs(UnmanagedType.U1)]bool force,[MarshalAs(UnmanagedType.U1)]bool disableWake);
    [DllImport("kernel32.dll")]private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")]private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll",SetLastError=true)]private static extern bool OpenProcessToken(nint process,uint access,out nint token);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern bool LookupPrivilegeValueW(string? system,string name,out Luid value);
    [DllImport("advapi32.dll",SetLastError=true)]private static extern bool AdjustTokenPrivileges(nint token,bool disable,ref TokenPrivileges state,int size,out TokenPrivileges previous,out int needed);
}
