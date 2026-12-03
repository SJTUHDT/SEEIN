#if !SEEIN_WALLPAPER_PRODUCTION
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace Seein.WallpaperPreview;
internal static class PopupMotionCheck
{
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var panel=new ApplicationPopup(PopupAppearance.Read()){ShowActivated=false};
        var checks=new Dictionary<string,bool>();
        app.Dispatcher.BeginInvoke(async()=>{
            try{
                var notifications=0;
                using(var events=new DockWindowEvents(app.Dispatcher,()=>notifications++,true)){
                    var fixture=new Window{Title="SEEIN lifecycle notification fixture",Width=40,Height=40,ShowActivated=false,ShowInTaskbar=false,Left=-10000,Top=-10000};fixture.Show();await Task.Delay(100);checks["windowShowNotifiesWithoutPolling"]=notifications>0;var previous=notifications;fixture.Close();await Task.Delay(100);checks["windowCloseNotifiesWithoutPolling"]=notifications>previous;
                }
                panel.Show();var h=new WindowInteropHelper(panel).Handle;DwmGetWindowAttribute(h,14,out int cloak,4);checks["initialWindowCloaked"]=cloak!=0;
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"WebView"));await panel.Browser.EnsureCoreWebView2Async(env);
                var ready=new TaskCompletionSource();panel.Browser.CoreWebView2.NavigationCompleted+=(_,e)=>{if(e.IsSuccess)ready.TrySetResult();else ready.TrySetException(new IOException("Fixture navigation failed"));};
                panel.Browser.CoreWebView2.NavigateToString("<html><body style='font:24px Segoe UI;background:#fafafa'>SEEIN popup readiness fixture</body></html>");await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                panel.Left=260;panel.Top=200;panel.Reveal(true,PopupAppearance.Read());GetWindowRect(h,out var before);var firstHeader=panel.Browser.PointToScreen(new Point(400,30));await Task.Delay(350);GetWindowRect(h,out var after);var settledHeader=panel.Browser.PointToScreen(new Point(400,30));
                checks["headerAnchorDoesNotDriftDuringExpansion"]=(settledHeader-firstHeader).Length<1;
                checks["firstRevealDoesNotMove"]=before.Equals(after);DwmGetWindowAttribute(h,14,out cloak,4);checks["readyWindowUncloaked"]=cloak==0;
                panel.Reveal(true,PopupAppearance.Read());checks["already-visible-reveal-keeps-opacity"]=(panel.Content as FrameworkElement)?.Opacity>=.99;
                for(var i=0;i<5;i++){panel.HideSoft();await Task.Delay(35);panel.Reveal(true,PopupAppearance.Read());await Task.Delay(170);checks["reverse-"+i]=panel.IsVisible&&!panel.ClosingSoft&&!panel.Browser.CoreWebView2.IsSuspended;}
                panel.HideSoft();await Task.Delay(135);panel.Reveal(true,PopupAppearance.Read());await Task.Delay(500);
                checks["oldSuspendCannotBlankReopenedWindow"]=panel.IsVisible&&!panel.Browser.CoreWebView2.IsSuspended;
                checks["reopenedContentResponds"]=await panel.Browser.CoreWebView2.ExecuteScriptAsync("document.body.textContent").WaitAsync(TimeSpan.FromSeconds(3)) is string text&&text.Contains("readiness fixture");
                using(var stream=File.Create(Path.Combine(root,"popup.png")))await panel.Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
                panel.HideSoft();await Task.Delay(300);checks["closingActuallyHidesWindow"]=!panel.IsVisible;
            }catch(Exception error){checks["completedWithoutException"]=false;File.WriteAllText(Path.Combine(root,"error.txt"),error.ToString());}
            finally{File.WriteAllText(Path.Combine(root,"popup-motion-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(v=>v),checks},PreviewBridge.Json));panel.Close();app.Shutdown();}
        });
        app.Run();
    }
    [StructLayout(LayoutKind.Sequential)]private struct Bounds{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]private static extern bool GetWindowRect(nint h,out Bounds r);
    [DllImport("dwmapi.dll")]private static extern int DwmGetWindowAttribute(nint h,int attr,out int value,int size);
}
#endif
