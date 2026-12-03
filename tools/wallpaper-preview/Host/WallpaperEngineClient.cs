using System.Diagnostics;
using System.IO;

namespace Seein.WallpaperPreview;

// Only explicit playback operations may start the engine. Reading settings never does.
internal static class WallpaperEngineClient
{
    private static string Engine => InstallPaths.SteamLibraries().Select(p=>Path.Combine(p,"steamapps","common","wallpaper_engine","wallpaper64.exe")).FirstOrDefault(File.Exists)??"";
    private static ProcessStartInfo StartInfo(params string[] args)
    {
        if(!File.Exists(Engine))throw new IOException("未找到 Wallpaper Engine，请检查安装位置。");
        var start=new ProcessStartInfo(Engine){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Engine)!,RedirectStandardOutput=true,RedirectStandardError=true};
        if(args.Length==6&&args[1]=="applyProperties")start.Arguments="-control applyProperties -properties "+args[3]+" -monitor 0";
        else foreach(var value in args)start.ArgumentList.Add(value);
        return start;
    }
    internal static bool Running()
    {
        foreach(var process in Process.GetProcessesByName("wallpaper64"))using(process)
            try{if(process.SessionId==Process.GetCurrentProcess().SessionId&&string.Equals(process.MainModule?.FileName,Engine,StringComparison.OrdinalIgnoreCase))return true;}catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){}
        return false;
    }
    internal static async Task<string> ExecuteAsync(params string[] args)
    {
        if(!Running()){
            // The first invocation becomes the resident player; never wait for it to exit.
            var start=StartInfo("-control","play");start.RedirectStandardOutput=false;start.RedirectStandardError=false;
            using var resident=Process.Start(start)??throw new IOException("无法启动 Wallpaper Engine。");
            await Task.Delay(1500);
            if(resident.HasExited&&!Running())throw new IOException("Wallpaper Engine 启动失败。");
        }
        using var command=Process.Start(StartInfo(args))??throw new IOException("无法连接 Wallpaper Engine。");
        var output=command.StandardOutput.ReadToEndAsync();var errors=command.StandardError.ReadToEndAsync();
        await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        var result=await output;var error=await errors;
        if(command.ExitCode!=0)throw new IOException("Wallpaper Engine 返回 "+command.ExitCode+"："+error);
        return result.Trim().Trim('"');
    }
}
