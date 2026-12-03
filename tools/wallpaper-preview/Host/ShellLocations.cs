using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Seein.WallpaperPreview;
internal static class ShellLocations
{
    [DllImport("shell32.dll")]private static extern int SHGetKnownFolderPath(in Guid id,uint flags,nint token,out nint path);
    internal static string Downloads()
    {
        var id=new Guid("374DE290-123F-4565-9164-39C4925E467B");
        Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(id,0,0,out var p));
        try{return Marshal.PtrToStringUni(p)??throw new IOException("未找到下载文件夹。");}finally{Marshal.FreeCoTaskMem(p);}
    }
    internal static void Open(string id)
    {
        var target=id=="trash"?"shell:RecycleBinFolder":Downloads();
        if(id=="downloads"&&!Directory.Exists(target))throw new DirectoryNotFoundException("下载文件夹已移动或不存在。");
        var start=new ProcessStartInfo("explorer.exe"){UseShellExecute=true};start.ArgumentList.Add(target);Process.Start(start);
    }
}
