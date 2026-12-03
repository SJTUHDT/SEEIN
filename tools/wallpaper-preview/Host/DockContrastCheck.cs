#if !SEEIN_WALLPAPER_PRODUCTION
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Seein.WallpaperPreview;
internal static class DockContrastCheck
{
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var window=new Window{Title="SEEIN · 图标明暗取色检查",Width=340,Height=110,Left=80,Top=120,ShowActivated=false,ShowInTaskbar=false,Topmost=true,WindowStyle=WindowStyle.None,Background=Brushes.White};
        var checks=new Dictionary<string,bool>();var values=new List<object>();
        app.Dispatcher.BeginInvoke(async()=>{
            try{
                window.Show();await Task.Delay(160);var origin=window.PointToScreen(new Point(0,0));
                var sampler=new DockContrastSampler();using var message=JsonDocument.Parse("{\"width\":340,\"height\":110,\"dock\":{\"x\":0,\"y\":0,\"width\":340,\"height\":110}}");
                sampler.Update(new WindowInteropHelper(window).Handle,message.RootElement,(int)origin.X,(int)origin.Y,340,110);
                var clock=Stopwatch.StartNew();var white=sampler.Read();values.Add(new{background="white",luminance=white,milliseconds=clock.Elapsed.TotalMilliseconds});checks["lightBackgroundMeasured"]=white is >.95;
                window.Background=Brushes.Black;await Task.Delay(2150);clock.Restart();var black=sampler.Read();values.Add(new{background="black",luminance=black,milliseconds=clock.Elapsed.TotalMilliseconds});checks["darkBackgroundMeasured"]=black is <.05;
                clock.Restart();for(var i=0;i<1000;i++)sampler.Read();checks["cachedReadsDoNotRecapture"]=clock.Elapsed.TotalMilliseconds<50;
                window.Hide();checks["hiddenSurfaceRetainsLastValue"]=sampler.Read()==black;
            }catch(Exception error){checks["noException"]=false;File.WriteAllText(Path.Combine(root,"error.txt"),error.ToString());}
            finally{File.WriteAllText(Path.Combine(root,"contrast-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(x=>x),checks,values},PreviewBridge.Json));window.Close();app.Shutdown();}
        });app.Run();
    }
}
#endif
