using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Seein.WallpaperPreview;
internal sealed class StartupWallpaper(string root)
{
    private string? _cached;
    internal static string WindowsDefault => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web", "Wallpaper", "Windows", "img0.jpg");
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool SystemParametersInfoW(uint action,uint parameter,string value,uint flags);
    internal static void RestoreWindowsDefault()
    {
        if(!File.Exists(WindowsDefault))throw new FileNotFoundException("Windows 默认壁纸不存在。",WindowsDefault);
        if(!SystemParametersInfoW(20,0,WindowsDefault,3))throw new System.ComponentModel.Win32Exception();
    }
    internal async Task PrepareAsync(WallpaperEntry entry)
    {
        var target=Path.Combine(root,"project","assets","startup.jpg");
        if(_cached==entry.Id&&File.Exists(target))return;
        BitmapSource? source=null;
        var file=entry.Kind=="image"?entry.File:entry.Preview;
        if(File.Exists(file))try{using var input=File.OpenRead(file);source=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];}catch(NotSupportedException){}
        if(source is null&&entry.Kind=="video")
        {
            var player=new MediaPlayer{Volume=0};var opened=new TaskCompletionSource();
            player.MediaOpened+=(_,_)=>opened.TrySetResult();player.MediaFailed+=(_,e)=>opened.TrySetException(e.ErrorException);
            try{player.Open(new Uri(entry.File));await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));player.Play();await Task.Delay(180);player.Pause();
                var visual=new DrawingVisual();using(var draw=visual.RenderOpen())draw.DrawVideo(player,new Rect(0,0,1920,1080));
                var frame=new RenderTargetBitmap(1920,1080,96,96,PixelFormats.Pbgra32);frame.Render(visual);frame.Freeze();source=frame;
            }catch(Exception e)when(e is IOException or NotSupportedException or TimeoutException){}finally{player.Close();}
        }
        if(source is null)return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);var encoder=new JpegBitmapEncoder{QualityLevel=92};encoder.Frames.Add(BitmapFrame.Create(source));
        using(var output=File.Create(target+".tmp"))encoder.Save(output);File.Move(target+".tmp",target,true);
        if(!SystemParametersInfoW(20,0,target,1))throw new System.ComponentModel.Win32Exception();
        _cached=entry.Id;
    }
}
