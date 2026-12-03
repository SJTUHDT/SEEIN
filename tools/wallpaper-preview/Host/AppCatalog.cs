using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Seein.WallpaperPreview;

internal sealed record AppEntry(string Id,string Name,string Target,bool Imported=false,string? Executable=null,string? AppUserModelId=null);
internal sealed class AppCatalog
{
    private readonly string _root;
    private readonly object _gate=new();
    private readonly SemaphoreSlim _scanGate=new(1),_iconGate=new(2);
    private AppEntry[] _apps=[];
    private readonly Dictionary<string,AppEntry> _running=[];
    private DateTime _scanned=DateTime.MinValue;
    internal AppCatalog(string root){_root=root;}
    internal bool Contains(string id){lock(_gate)return _apps.Any(a=>a.Id==id)||_running.ContainsKey(id);}
    internal AppEntry RegisterRunning(string executable,string? appId,string name){lock(_gate){var target=appId?.Contains('!')==true?appId:executable;var app=Create(name,target) with{Executable=executable,AppUserModelId=appId};_running[app.Id]=app;return app;}}
    internal void PinRunning(string id){lock(_gate){var app=_apps.FirstOrDefault(a=>a.Id==id)??_running.GetValueOrDefault(id)??throw new IOException("应用窗口已关闭。");app=app with{Imported=true};_apps=_apps.Where(a=>a.Id!=id).Append(app).ToArray();Directory.CreateDirectory(Path.Combine(_root,"user"));File.WriteAllText(Path.Combine(_root,"user","imported-apps.json"),JsonSerializer.Serialize(_apps.Where(a=>a.Imported).ToArray(),PreviewBridge.Json));}}
    internal void KeepRunning(IEnumerable<string> ids){lock(_gate){var keep=ids.ToHashSet();foreach(var id in _running.Keys.Where(id=>!keep.Contains(id)).ToArray())_running.Remove(id);}}
    internal void KeepSelected(IEnumerable<string> ids){foreach(var id in ids){bool transient;lock(_gate)transient=_running.ContainsKey(id);if(transient)PinRunning(id);}}
    internal async Task<AppEntry[]> GetAsync(bool refresh=false)
    {
        await _scanGate.WaitAsync();
        try{
            if(refresh||DateTime.UtcNow-_scanned>TimeSpan.FromMinutes(5)){
                var apps=await Sta(Scan);
                lock(_gate){_apps=apps;_scanned=DateTime.UtcNow;}
            }
            lock(_gate)return _apps.Concat(_running.Values).DistinctBy(a=>a.Id).ToArray();
        }finally{_scanGate.Release();}
    }
    private AppEntry[] Scan()
    {
        var result=new List<AppEntry>();object? shell=null,folder=null,items=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            folder=((dynamic)shell!).NameSpace("shell:AppsFolder");items=((dynamic)folder!).Items();
            for(var i=0;i<(int)((dynamic)items).Count;i++){
                object? item=null;
                try{item=((dynamic)items).Item(i);string name=((dynamic)item).Name;string target=((dynamic)item).Path;
                    if(!string.IsNullOrWhiteSpace(name)&&!string.IsNullOrWhiteSpace(target)){
                        var app=Create(name,target);
                        result.Add(app with{Executable=Property(item,"System.Link.TargetParsingPath")??ExecutableFromCommand(Property(item,"System.AppUserModel.RelaunchCommand"))??app.Executable,AppUserModelId=Property(item,"System.AppUserModel.ID")??(!File.Exists(target)?target:null)});
                    }
                }catch(COMException){}finally{Release(item);}
            }
        }finally{Release(items);Release(folder);Release(shell);}
        var path=Path.Combine(_root,"user","imported-apps.json");
        if(File.Exists(path))try{result.AddRange((JsonSerializer.Deserialize<AppEntry[]>(File.ReadAllText(path),PreviewBridge.Json)??[]).Select(a=>a.Executable is null?Create(a.Name,a.Target,a.Imported) with{AppUserModelId=a.AppUserModelId}:a));}catch(JsonException){}
        return result.DistinctBy(a=>a.Id).OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    internal static bool Recommended(AppEntry app)
    {
        if(app.Imported)return true;var name=app.Name.ToLowerInvariant();
        var excluded=new[]{"控制面板","快速助手","单击以执行","屏幕键盘","远程桌面","终端","系统配置","系统信息","powershell","命令提示","内存诊断","windows 工具","安全","防火墙","管理","驱动","恢复","备份","组件服务","服务","odbc","iscsi","注册表","字符映射","讲述人","放大镜","步骤记录","事件查看","任务计划","运行","卸载","修复","uninstall","reset settings","unload","support","help","manual","documentation","tutorial","示例","语言首选","资源监视","性能监视","磁盘清理","碎片整理","反馈","获取帮助","入门","语音访问","实时字幕","official website","what is new"};
        return !excluded.Any(name.Contains)&&!app.Target.StartsWith("::{",StringComparison.Ordinal);
    }
    internal async Task<string[]> SuggestedAsync()
    {
        var apps=await GetAsync();var preferred=new[]{"Seein","Steam","QQ","微信","钉钉","夸克","Microsoft Edge","记事本","计算器","画图","Word","Excel","PowerPoint","QuickLook","黑盒语音"};
        return apps.Where(Recommended).OrderBy(a=>{var i=Array.FindIndex(preferred,n=>string.Equals(a.Name,n,StringComparison.OrdinalIgnoreCase));return i<0?999:i;}).ThenBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).Take(24).Select(a=>a.Id).ToArray();
    }
    private static string? Property(object item,string key){try{var value=((dynamic)item).ExtendedProperty(key)?.ToString();return string.IsNullOrWhiteSpace(value)?null:value;}catch(COMException){return null;}}
    internal static string? ExecutableFromCommand(string? command){if(string.IsNullOrWhiteSpace(command))return null;var match=System.Text.RegularExpressions.Regex.Match(Environment.ExpandEnvironmentVariables(command),"^\\s*(?:\"([^\"]+\\.exe)\"|([^\\s]+\\.exe))",System.Text.RegularExpressions.RegexOptions.IgnoreCase);return match.Success?(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value):null;}
    private static AppEntry Create(string name,string target,bool imported=false){
        string? executable=target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?target:null;
        if(target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)&&File.Exists(target)){object? shell=null,link=null;try{shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);link=((dynamic)shell!).CreateShortcut(target);executable=((dynamic)link).TargetPath;}catch(COMException){}finally{Release(link);Release(shell);}}
        return new("app-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToUpperInvariant())))[..24],name,target,imported,executable);
    }
    internal static Task<Dictionary<long,string>> ExplorerLocationsAsync(List<string>? errors=null)=>Sta(()=>{
        var result=new Dictionary<long,string>();object? shell=null,windows=null;
        try{shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);windows=((dynamic)shell!).Windows();for(var i=0;i<(int)((dynamic)windows).Count;i++){object? window=null,document=null,folder=null,self=null;try{window=((dynamic)windows).Item(i);document=((dynamic)window).Document;folder=((dynamic)document).Folder;self=((dynamic)folder).Self;result[(long)((dynamic)window).HWND]=((dynamic)self).Path;}catch(Exception e)when(e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){errors?.Add(e.Message);}finally{Release(self);Release(folder);Release(document);Release(window);}}}finally{Release(windows);Release(shell);}return result;
    });
    internal async Task<AppEntry?> ImportAsync(Window owner)
    {
        var file=await owner.Dispatcher.InvokeAsync(()=>{
            var dialog=new OpenFileDialog{Title="添加应用到壁纸",Filter="应用或快捷方式|*.exe;*.lnk;*.url;*.appref-ms",Multiselect=false};
            return dialog.ShowDialog(owner)==true?dialog.FileName:null;
        });
        if(file is null)return null;
        var app=Create(Path.GetFileNameWithoutExtension(file),file,true);
        lock(_gate){_apps=_apps.Where(a=>a.Id!=app.Id).Append(app).ToArray();File.WriteAllText(Path.Combine(_root,"user","imported-apps.json"),JsonSerializer.Serialize(_apps.Where(a=>a.Imported).ToArray(),PreviewBridge.Json));}return app;
    }
    internal async Task LaunchAsync(string id)
    {
        await GetAsync();AppEntry app;lock(_gate)app=_apps.FirstOrDefault(a=>a.Id==id)??_running.GetValueOrDefault(id)??throw new IOException("应用已移除，请刷新应用列表。");
        if(File.Exists(app.Target))Process.Start(new ProcessStartInfo(app.Target){UseShellExecute=true});
        else{var start=new ProcessStartInfo("explorer.exe"){UseShellExecute=true};start.ArgumentList.Add("shell:AppsFolder\\"+app.Target);Process.Start(start);}
    }
    internal async Task<string> IconAsync(string id)
    {
        AppEntry app;lock(_gate)app=_apps.FirstOrDefault(a=>a.Id==id)??_running.GetValueOrDefault(id)??throw new FileNotFoundException("应用不在当前列表。");
        var folder=Path.Combine(_root,"project","app-icons-v2");Directory.CreateDirectory(folder);var file=Path.Combine(folder,id+".png");
        if(File.Exists(file))return file;
        await _iconGate.WaitAsync();
        try{
            if(!File.Exists(file))await Sta(()=>{ExtractIcon(app,file);return true;});
            return file;
        }finally{_iconGate.Release();}
    }
    private static Task<T> Sta<T>(Func<T> work)
    {
        var done=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{try{done.SetResult(work());}catch(Exception error){done.SetException(error);}}){IsBackground=true,Name="SeeWall Shell"};thread.SetApartmentState(ApartmentState.STA);thread.Start();return done.Task;
    }
    private static void Release(object? value){if(value is not null&&Marshal.IsComObject(value))Marshal.ReleaseComObject(value);}
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageFactory{[PreserveSig]int GetImage(Size size,uint flags,out IntPtr bitmap);}
    [StructLayout(LayoutKind.Sequential)]private struct Size{public int Width,Height;public Size(int width,int height){Width=width;Height=height;}}
    [StructLayout(LayoutKind.Sequential)]private struct BitmapInfoHeader{public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,SizeImage;public int XPelsPerMeter,YPelsPerMeter;public uint ClrUsed,ClrImportant;}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=true)]private static extern int SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IImageFactory item);
    [DllImport("gdi32.dll")]private static extern bool DeleteObject(IntPtr bitmap);
    [DllImport("gdi32.dll")]private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]private static extern int GetDIBits(IntPtr dc,IntPtr bitmap,uint start,uint lines,byte[]? bits,ref BitmapInfoHeader info,uint usage);
    private static void ExtractIcon(AppEntry app,string file)
    {
        var path=File.Exists(app.Target)?app.Target:"shell:AppsFolder\\"+app.Target;
        var iid=typeof(IImageFactory).GUID;Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out var item));
        IntPtr bitmap=IntPtr.Zero,dc=IntPtr.Zero;
        try{
            Marshal.ThrowExceptionForHR(item.GetImage(new Size(96,96),0x105,out bitmap));
            dc=CreateCompatibleDC(IntPtr.Zero);var info=new BitmapInfoHeader{Size=40};
            if(GetDIBits(dc,bitmap,0,0,null,ref info,0)==0)throw new IOException("无法读取应用图标。");
            var width=info.Width;var height=Math.Abs(info.Height);if(width is <=0 or >512||height is <=0 or >512)throw new IOException("无效的图标尺寸。");
            info.Height=-height;info.BitCount=32;info.Planes=1;info.Compression=0;var pixels=new byte[width*height*4];
            if(GetDIBits(dc,bitmap,0,(uint)height,pixels,ref info,0)==0)throw new IOException("无法读取图标像素。");
            // Some legacy shell icons have no alpha channel; only those receive opaque alpha.
            var anyAlpha=false;for(var i=3;i<pixels.Length;i+=4)anyAlpha|=pixels[i]!=0;
            if(!anyAlpha)for(var i=3;i<pixels.Length;i+=4)pixels[i]=255;
            var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);image.Freeze();
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(IconGeometry.Normalize(image,true)));using var stream=File.Create(file);encoder.Save(stream);
        }finally{if(dc!=IntPtr.Zero)DeleteDC(dc);if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);Release(item);}
    }
}
