#if !SEEIN_WALLPAPER_PRODUCTION
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Media3D;

namespace Seein.WallpaperPreview;
internal static class WallpaperPlaybackCheck
{
    internal static void Run(string root,string video)
    {
        Directory.CreateDirectory(root);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var checks=new Dictionary<string,bool>();object? first=null,last=null;DesktopWallpaper? player=null;
        app.Dispatcher.BeginInvoke(async()=>{
            try{
                checks["noExternalEngineBefore"]=!System.Diagnostics.Process.GetProcessesByName("wallpaper64").Any();
                var identity=new WallpaperColorEffect(new WallpaperOptions());var row=(Point3D)identity.GetValue(WallpaperColorEffect.Row0Property);checks["defaultColorMatrixIsIdentity"]=Math.Abs(row.X-1)<.0001&&row.Y==0&&row.Z==0;
                var gray=new WallpaperColorEffect(new WallpaperOptions{Filter="grayscale"});row=(Point3D)gray.GetValue(WallpaperColorEffect.Row0Property);checks["grayscaleUsesLuminance"]=Math.Abs(row.X-.2126)<.0001&&Math.Abs(row.Y-.7152)<.0001;
                var entry=new WallpaperEntry("fixture","播放检查","video",video,"","",DateTime.UtcNow,DateTime.UtcNow,"fixture");
                player=new DesktopWallpaper(entry,true,root){ShowActivated=false,Width=480,Height=270};await player.OpenAsync(new WallpaperOptions{Filter="grayscale",Flip=true,Rate=125,Volume=0});first=player.Diagnostics;
                await Task.Delay(1600);last=player.Diagnostics;
                using var one=JsonDocument.Parse(JsonSerializer.Serialize(first,PreviewBridge.Json));using var two=JsonDocument.Parse(JsonSerializer.Serialize(last,PreviewBridge.Json));
                checks["videoDecoded"]=two.RootElement.GetProperty("width").GetInt32()>0;
                checks["playbackAdvances"]=two.RootElement.GetProperty("seconds").GetDouble()>one.RootElement.GetProperty("seconds").GetDouble()+.5;
                checks["flipAndRateKeepPlaybackAlive"]=player.IsVisible;
                player.Close();checks["windowCloses"]=!player.IsVisible;
                try{new DesktopWallpaper(entry with{Kind="scene"},true);checks["sceneRejected"]=false;}catch(IOException){checks["sceneRejected"]=true;}
                checks["noExternalEngineAfter"]=!System.Diagnostics.Process.GetProcessesByName("wallpaper64").Any();
            }catch(Exception error){checks["noException"]=false;File.WriteAllText(Path.Combine(root,"error.txt"),error.ToString());}
            finally{player?.Close();File.WriteAllText(Path.Combine(root,"playback-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(v=>v),checks,first,last},PreviewBridge.Json));app.Shutdown();}
        });app.Run();
    }
}
#endif
