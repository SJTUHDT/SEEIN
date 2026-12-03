#if !SEEIN_WALLPAPER_PRODUCTION
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace Seein.WallpaperPreview;
internal static class DesktopLayerCheck
{
    internal static async Task RunAsync(string root,Window host)
    {
        var checks=new Dictionary<string,bool>();var resets=0;
        var desktop=new Window{Title="SEEIN · 模拟壁纸",Width=200,Height=160,Left=190,Top=120,ShowActivated=false};desktop.Show();
        var layer=new Window{Title="SEEIN · 模拟组件",Width=180,Height=140,Left=200,Top=130,ShowActivated=false,ShowInTaskbar=false,Owner=desktop};layer.Show();
        var h=new WindowInteropHelper(layer).Handle;var parent=new WindowInteropHelper(desktop).Handle;
        using(var placement=new DesktopLayerPlacement(h,parent,host.Dispatcher,()=>resets++)){
            checks["noWorkerOwner"]=GetWindow(h,4)==0;
            checks["nonTopmost"]=((long)GetWindowLongPtrW(h,-20)&8)==0;
            var page=new Window{Title="SEEIN · 模拟普通页面",Width=180,Height=100,Left=210,Top=140};page.Show();page.Activate();await Task.Delay(300);
            checks["pageAboveComponents"]=Rank(new WindowInteropHelper(page).Handle)<Rank(h);
            checks["componentsAboveWallpaper"]=Rank(h)<Rank(parent);
            checks["foregroundResetsStaleInput"]=resets>0;
            for(var i=0;i<5;i++){SetWindowPos(h,0,0,0,0,0,0x13);placement.Repair();checks["repair-"+i]=Rank(new WindowInteropHelper(page).Handle)<Rank(h)&&Rank(h)<Rank(parent);}
            checks["doesNotActivateDesktopLayer"]=GetForegroundWindow()!=h;
            page.Close();
        }
        layer.Close();desktop.Close();
        // Exercise real native hit testing, not just rectangle calculations.
        var under=new Window{Title="SEEIN · 点击穿透目标",Width=240,Height=180,Left=30,Top=500,Topmost=true,ShowActivated=false};under.Show();
        var over=new Window{Title="SEEIN · 局部组件测试",Width=240,Height=180,Left=30,Top=500,Topmost=true,ShowActivated=false,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=System.Windows.Media.Brushes.SteelBlue};over.Show();
        var overHandle=new WindowInteropHelper(over).Handle;var underHandle=new WindowInteropHelper(under).Handle;
        try{
            using var regionData=JsonDocument.Parse("{\"width\":240,\"height\":180,\"rects\":[{\"x\":0,\"y\":0,\"width\":60,\"height\":60},{\"x\":180,\"y\":120,\"width\":60,\"height\":60}]}");
            var rects=DesktopInputRegion.Decode(regionData.RootElement,240,180);DesktopInputRegion.Apply(overHandle,rects);await Task.Delay(100);
            var hit=over.PointToScreen(new Point(20,20));var blank=over.PointToScreen(new Point(120,90));
            checks["componentReceivesNativeHit"]=WindowFromPoint(new(){X=(int)hit.X,Y=(int)hit.Y})==overHandle;
            checks["emptyAreaHitsUnderlyingWindow"]=WindowFromPoint(new(){X=(int)blank.X,Y=(int)blank.Y})==underHandle;
            DesktopInputRegion.Apply(overHandle,[]);checks["emptyRegionDoesNotIntercept"]=WindowFromPoint(new(){X=(int)hit.X,Y=(int)hit.Y})!=overHandle;
            var scaled=DesktopInputRegion.Decode(regionData.RootElement,480,360);checks["cssRegionsScaleToPhysicalPixels"]=scaled[0]==new Rect(0,0,120,120)&&scaled[1]==new Rect(360,240,120,120);
        }finally{over.Close();under.Close();}
        File.WriteAllText(Path.Combine(root,"layer-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(x=>x),checks,resets},PreviewBridge.Json));
    }
    private static int Rank(nint h){var n=0;while((h=GetWindow(h,3))!=0&&n<10000)n++;return n;}
    [DllImport("user32.dll")]private static extern nint GetWindow(nint h,uint cmd);
    [StructLayout(LayoutKind.Sequential)]private struct NativePoint{public int X,Y;}
    [DllImport("user32.dll")]private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
}
#endif
