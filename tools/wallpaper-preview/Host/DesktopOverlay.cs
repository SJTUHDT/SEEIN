using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Seein.WallpaperPreview;
internal sealed class DesktopOverlay:Window
{
    private readonly WebView2CompositionControl _browser=new(){DefaultBackgroundColor=System.Drawing.Color.Transparent};
    private DesktopLayerPlacement? _placement;
    private readonly bool _dockOnly;
    private DockEdgeController? _edge;
    internal bool DockExposed=>IsVisible&&(_edge?.Exposed??true);
    private CompositionInputGuard? _compositionInput;
    private System.Windows.Rect[] _inputRegions=[];
    private readonly Dictionary<string,TaskCompletionSource> _launchFrames=[];
    private readonly DockContrastSampler _contrast=new();
    internal double? DockLuminance=>_contrast.Read();
    internal void WindowListChanged()=>_browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"dock-windows-changed\"}");
    internal void LaunchFailed(string id)=>_browser.CoreWebView2?.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new{type="dock-launch-failed",id}));
    internal async Task PrepareLaunchAsync(string id,string name)
    {
        if(_browser.CoreWebView2 is null||!IsVisible)return;
        var nonce=Guid.NewGuid().ToString("N");var frame=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);_launchFrames[nonce]=frame;
        _browser.CoreWebView2.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new{type="dock-launching",id,name,nonce}));
        try{await frame.Task.WaitAsync(TimeSpan.FromMilliseconds(250));}catch(TimeoutException){}finally{_launchFrames.Remove(nonce);}
    }
    internal DesktopOverlay(bool dockOnly=false)
    {
        _dockOnly=dockOnly;Title=dockOnly?"SEEIN · Dock":"SEEIN · 桌面组件层";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;ShowActivated=false;AllowsTransparency=true;Background=Brushes.Transparent;Opacity=1;Content=_browser;
        Closed+=(_,_)=>{_edge?.Dispose();_placement?.Dispose();_compositionInput?.Dispose();_browser.Dispose();};
    }
    internal System.Windows.Rect ScreenAnchor(DockAnchor anchor)
    {
        if(anchor.ViewWidth<=0||anchor.ViewHeight<=0||anchor.Width<=0||anchor.Height<=0||!double.IsFinite(anchor.X+anchor.Y+anchor.Width+anchor.Height+anchor.ViewWidth+anchor.ViewHeight))throw new IOException("无效的Dock位置。");
        var scaleX=_browser.ActualWidth/anchor.ViewWidth;var scaleY=_browser.ActualHeight/anchor.ViewHeight;
        var a=_browser.PointToScreen(new Point(anchor.X*scaleX,anchor.Y*scaleY));var b=_browser.PointToScreen(new Point((anchor.X+anchor.Width)*scaleX,(anchor.Y+anchor.Height)*scaleY));
        return new(a,b);
    }
    internal void PreviewVisibility(bool visible)=>_browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"dock-preview-state\",\"visible\":"+(visible?"true":"false")+"}");
    internal void PreviewCommand(string id,string action)=>_browser.CoreWebView2?.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new{type="dock-window-command",id,action}));
    internal void PreviewError(string message)=>_browser.CoreWebView2?.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new{type="dock-window-error",message}));
    internal async Task InitializeAsync(CoreWebView2Environment environment,Uri source)
    {
        var parent=DesktopWallpaper.ShellDesktop();if(parent==0)throw new InvalidOperationException("无法定位 Windows 桌面层，已保留原预览。");
        var dpi=GetDpiForWindow(parent)/96d;if(dpi<=0)dpi=1;Width=GetSystemMetrics(0)/dpi;Height=GetSystemMetrics(1)/dpi;Left=0;Top=0;
        Show();var hwnd=new WindowInteropHelper(this).Handle;
        DesktopInputRegion.Apply(hwnd,[]);
        await _browser.EnsureCoreWebView2Async(environment);_browser.CoreWebView2.Settings.IsStatusBarEnabled=false;_browser.CoreWebView2.Settings.AreDevToolsEnabled=false;
        await _browser.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(DesktopInputRegion.Script);
        _browser.CoreWebView2.WebMessageReceived+=(_,e)=>{
            try{using var doc=System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);if(!doc.RootElement.TryGetProperty("type",out var type))return;if(type.GetString()=="dock-launch-frame"){if(doc.RootElement.TryGetProperty("nonce",out var nonce)&&_launchFrames.TryGetValue(nonce.GetString()??"",out var frame))frame.TrySetResult();return;}if(type.GetString()!="desktop-input-region")return;GetWindowRect(hwnd,out var bounds);_contrast.Update(hwnd,doc.RootElement,bounds.Left,bounds.Top,bounds.Right-bounds.Left,bounds.Bottom-bounds.Top);var regions=DesktopInputRegion.Decode(doc.RootElement,bounds.Right-bounds.Left,bounds.Bottom-bounds.Top);if(!_inputRegions.SequenceEqual(regions)){_inputRegions=regions;DesktopInputRegion.Apply(hwnd,_inputRegions);}if(_dockOnly&&_edge is not null&&doc.RootElement.TryGetProperty("dockTarget",out var target)&&target.ValueKind==System.Text.Json.JsonValueKind.Object){var sx=(bounds.Right-bounds.Left)/doc.RootElement.GetProperty("width").GetDouble();var sy=(bounds.Bottom-bounds.Top)/doc.RootElement.GetProperty("height").GetDouble();var rect=new System.Windows.Rect(bounds.Left+target.GetProperty("x").GetDouble()*sx,bounds.Top+target.GetProperty("y").GetDouble()*sy,target.GetProperty("width").GetDouble()*sx,target.GetProperty("height").GetDouble()*sy);_edge.Configure(doc.RootElement.GetProperty("autoHide").GetBoolean(),doc.RootElement.GetProperty("dockHold").GetBoolean(),new(bounds.Left,bounds.Top,bounds.Right-bounds.Left,bounds.Bottom-bounds.Top),rect);}else if(_dockOnly)_edge?.Suspend();}
            catch(System.Text.Json.JsonException){}catch(InvalidOperationException){}
        };
        _browser.CoreWebView2.NewWindowRequested+=(_,e)=>e.Handled=true;
        var loaded=new TaskCompletionSource();_browser.CoreWebView2.NavigationCompleted+=(_,e)=>{if(e.IsSuccess)loaded.TrySetResult();else loaded.TrySetException(new IOException("桌面组件层加载失败。"));};
        _browser.Source=source;await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));Opacity=1;
        _compositionInput=new CompositionInputGuard(_browser.CoreWebView2.BrowserProcessId,Dispatcher);
        // Initialize the composition surface while it is a visible top-level window.
        // Moving a not-yet-painted capture surface into WorkerW can leave it blank.
        await Dispatcher.InvokeAsync(()=>UpdateLayout(),System.Windows.Threading.DispatcherPriority.Render);
        await Task.Delay(250);
        // Keep the GPU-backed transparent surface top-level. Layered WPF child
        // surfaces may report valid content while WorkerW never composites them.
        // Keep independent ownership; shell events restore desktop-only ordering.
        SetWindowLongPtrW(hwnd,-20,(nint)(GetWindowLongPtrW(hwnd,-20).ToInt64()|0x08000080L));
        _placement=new DesktopLayerPlacement(hwnd,parent,Dispatcher,()=>_browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"desktop-input-reset\"}"));
        if(_dockOnly){_edge=new DockEdgeController(Dispatcher,value=>_browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"dock-edge-state\",\"visible\":"+(value?"true":"false")+"}"),value=>_placement.SetElevated(value));await _browser.CoreWebView2.ExecuteScriptAsync("dispatchEvent(new Event('seein-input-refresh'))");}

    }
    internal async Task<object> DiagnosticsAsync()
    {
        var h=new WindowInteropHelper(this).Handle;var p=GetWindow(h,4);var c=new StringBuilder(128);GetClassNameW(p,c,c.Capacity);GetWindowRect(h,out var r);
        var content=_browser.CoreWebView2 is null?null:await _browser.CoreWebView2.ExecuteScriptAsync("JSON.stringify({url:location.href,ready:document.readyState,width:innerWidth,height:innerHeight,text:document.body.innerText,bridge:!!window.__SEEIN_BRIDGE__,dock:[...document.querySelectorAll('.dock')].map(e=>({rect:e.getBoundingClientRect().toJSON(),display:getComputedStyle(e).display,visibility:getComputedStyle(e).visibility,opacity:getComputedStyle(e).opacity})),html:document.getElementById('root')?.innerHTML.slice(0,500)})");
        var siblings=new List<object>();var first=GetWindow(p,5);for(var next=first;next!=0;next=GetWindow(next,2)){var name=new StringBuilder(128);GetClassNameW(next,name,name.Capacity);GetWindowThreadProcessId(next,out var pid);GetWindowRect(next,out var sr);siblings.Add(new{handle=next.ToInt64(),name=name.ToString(),pid,visible=IsWindowVisible(next),left=sr.Left,top=sr.Top,width=sr.Right-sr.Left,height=sr.Bottom-sr.Top});}
        var images=new List<object>();void Inspect(DependencyObject v){if(v is System.Windows.Controls.Image image)images.Add(new{source=image.Source?.GetType().FullName,width=image.ActualWidth,height=image.ActualHeight,visible=image.IsVisible,front=image.Source is System.Windows.Interop.D3DImage d?d.IsFrontBufferAvailable:(bool?)null});for(var i=0;i<VisualTreeHelper.GetChildrenCount(v);i++)Inspect(VisualTreeHelper.GetChild(v,i));}Inspect(_browser);
        return new{content,siblings,images,dockOnly=_dockOnly,dockRevealed=_edge?.Revealed,edgeError=_edge?.Error,taskbar=SystemTaskbarLease.Snapshot(),compositionInput=_compositionInput?.Diagnostics(),inputRegions=_inputRegions.Select(v=>new{x=v.X,y=v.Y,width=v.Width,height=v.Height}),repairs=_placement?.Repairs,visible=IsVisible,loaded=IsLoaded,opacity=Opacity,handle=h.ToInt64(),parent=p.ToInt64(),parentClass=c.ToString(),left=r.Left,top=r.Top,width=r.Right-r.Left,height=r.Bottom-r.Top};
    }
    private delegate bool EnumProc(nint window,nint value);
    [StructLayout(LayoutKind.Sequential)]private struct Rect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowExW(nint parent,nint after,string className,string? title);
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumProc callback,nint value);
    [DllImport("user32.dll")]private static extern bool EnumChildWindows(nint parent,EnumProc callback,nint value);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32.dll")]private static extern bool GetWindowRect(nint h,out Rect rect);
    [DllImport("user32.dll")]private static extern bool GetClientRect(nint h,out Rect rect);
    [DllImport("user32.dll")]private static extern nint GetWindow(nint h,uint command);
    [DllImport("user32.dll")]private static extern nint GetParent(nint h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint h,StringBuilder value,int length);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll",SetLastError=true)]private static extern nint SetWindowLongPtrW(nint h,int index,nint value);
    [DllImport("user32.dll")]private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")]private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
}
