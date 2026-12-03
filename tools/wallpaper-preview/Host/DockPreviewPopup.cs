using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

internal sealed record DockAnchor(double X,double Y,double Width,double Height,double ViewWidth,double ViewHeight);

// DWM owns the live images. No screenshots, disk cache, input hook or background capture loop.
internal sealed class DockPreviewPopup:Window
{
    private sealed class Tile(DockWindow window,StackPanel card,Border surface,TextBlock title,Button close,nint thumbnail)
    {internal DockWindow Window=window;internal readonly StackPanel Card=card;internal readonly Border Surface=surface;internal readonly TextBlock Title=title;internal readonly Button Close=close;internal readonly nint Thumbnail=thumbnail;}
    private readonly List<Tile> _tiles=[];
    private readonly Border _frame=new(){Padding=new Thickness(8),CornerRadius=new CornerRadius(8)};
    private readonly StackPanel _cards=new(){Orientation=Orientation.Horizontal};
    private readonly ScrollViewer _scroll=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
    private readonly DispatcherTimer _watch=new(){Interval=TimeSpan.FromMilliseconds(100)};
    private readonly Func<string,Task<DockTask?>> _read;
    private readonly Func<string,DockWindow,string,Task> _command;
    private readonly Action<bool> _visibility;
    private readonly Action<string>? _error;
    private string _id="";
    private Rect _anchor;
    private PopupAppearance _appearance=PopupAppearance.Read();
    private DateTime _outside,_refresh,_animationStart;
    private nint _foreground;
    private bool _busy,_rendering,_hiding,_disposed,_preparing;
    private Rect _target;
    private double _alpha=1,_animationFrom;
    private int _presentation,_registrations,_releases,_shows,_hides;
#if !SEEIN_WALLPAPER_PRODUCTION
    internal Func<Point?>? TestPointer;
    internal Func<nint>? TestForeground;
    internal Task RefreshForCheckAsync()=>RefreshAsync();
#endif
    private Point? Pointer(){
#if !SEEIN_WALLPAPER_PRODUCTION
        if(TestPointer is not null)return TestPointer();
#endif
        return GetCursorPos(out var p)?new Point(p.X,p.Y):null;
    }
    private nint ForegroundWindow(){
#if !SEEIN_WALLPAPER_PRODUCTION
        if(TestForeground is not null)return TestForeground();
#endif
        return GetForegroundWindow();
    }
    internal DockPreviewPopup(Func<string,Task<DockTask?>> read,Func<string,DockWindow,string,Task> command,Action<bool> visibility,Action<string>? error=null)
    {
        _read=read;_command=command;_visibility=visibility;_error=error;
        Title="SEEIN · 窗口预览";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;ShowActivated=false;Topmost=true;
        Background=Brushes.Transparent;FontFamily=new FontFamily("Segoe UI Variable, Microsoft YaHei UI");FontSize=12;
        _scroll.Content=_cards;_frame.Child=_scroll;Content=_frame;
        SourceInitialized+=(_,_)=>{var h=new WindowInteropHelper(this).Handle;SetWindowLongPtrW(h,-20,(nint)(GetWindowLongPtrW(h,-20).ToInt64()|0x08000080L));if(PresentationSource.FromVisual(this) is HwndSource source)source.AddHook(Message);var rounded=2;DwmSetWindowAttribute(h,33,ref rounded,4);};
        _scroll.ScrollChanged+=(_,_)=>UpdateThumbnails();
        _scroll.PreviewMouseWheel+=(_,e)=>{_scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset-e.Delta*2);e.Handled=true;};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){Dismiss(true);e.Handled=true;}};
        _watch.Tick+=async(_,_)=>await WatchAsync();
        Closed+=(_,_)=>{_disposed=true;_watch.Stop();StopRendering();ClearThumbnails();};
    }
    private nint Message(nint h,int message,nint w,nint l,ref bool handled){if(message==0x21){handled=true;return 3;}if(message==0x86){Dispatcher.BeginInvoke(UpdateThumbnails);};return 0;}
    internal bool ContainsPointer(Rect anchor)
    {
        return Pointer() is Point p&&anchor.Contains(p);
    }
    internal void CancelPreparation(){if(_preparing)Dismiss(true);}
    internal void Present(DockTask task,Rect anchor,PopupAppearance appearance,bool explicitRequest=false)
    {
        if(_disposed||task.Windows.Length==0||(!explicitRequest&&!ContainsPointer(anchor)))return;
        if(IsVisible&&_id!=task.Id)Dismiss(true);
        var first=!IsVisible;_appearance=appearance;_anchor=anchor;_outside=DateTime.MinValue;_id=task.Id;
        if(first){_preparing=true;_alpha=0;_frame.Opacity=1;_foreground=ForegroundWindow();new WindowInteropHelper(this).EnsureHandle();}
        ApplyTheme();Reconcile(task);Place(task.Windows.Length);
        if(first){
            var version=++_presentation;ShowActivated=false;Show();UpdateLayout();UpdateThumbnails();
            _=PrepareAsync(version,explicitRequest);
        }else if(!_preparing){if(_hiding)Animate(false);else UpdateThumbnails();_watch.Start();}
    }
    private async Task PrepareAsync(int version,bool explicitRequest)
    {
        // Warm both WPF chrome and opaque live thumbnails outside the desktop.
        // Cloaking or independently fading the two composition planes exposes a
        // black HWND before its first DWM image. Reveal the complete plane instead.
        await Dispatcher.InvokeAsync(()=>{UpdateLayout();UpdateThumbnails();},DispatcherPriority.Render);
        DwmFlush();await Task.Delay(explicitRequest?120:300);
        if(_disposed||version!=_presentation||!IsVisible)return;
        if((!explicitRequest&&!ContainsPointer(_anchor))||ForegroundWindow()!=_foreground){Dismiss(true);return;}
        UpdateLayout();UpdateThumbnails();DwmFlush();
        _preparing=false;_shows++;MovePlane(0);Animate(false);_watch.Start();_visibility(true);
    }
    private void ApplyTheme()
    {
        FontFamily=new FontFamily(_appearance.Font);var dark=_appearance.Dark;
        _frame.Background=new SolidColorBrush(dark?Color.FromRgb(40,40,40):Color.FromRgb(249,249,249));
        _frame.BorderBrush=new SolidColorBrush(dark?Color.FromRgb(72,72,72):Color.FromRgb(218,218,218));_frame.BorderThickness=new Thickness(1);
        Foreground=new SolidColorBrush(dark?Colors.White:Color.FromRgb(30,30,30));
        foreach(var tile in _tiles){tile.Close.Foreground=Foreground;tile.Surface.Background=new SolidColorBrush(dark?Color.FromRgb(28,28,28):Color.FromRgb(235,235,235));}
    }
    private void Place(int count)
    {
        var dpi=VisualTreeHelper.GetDpi(this);var work=MonitorWork(_anchor);
        Width=Math.Min(count*228+18,(work.Width-16)/dpi.DpiScaleX);Height=190;
        UpdateLayout();
        var pxWidth=Width*dpi.DpiScaleX;var pxHeight=Height*dpi.DpiScaleY;
        var x=Math.Clamp(_anchor.X+_anchor.Width/2-pxWidth/2,work.Left+8,Math.Max(work.Left+8,work.Right-pxWidth-8));
        var y=_anchor.Top-pxHeight-12;if(y<work.Top)y=Math.Min(work.Bottom-pxHeight-8,_anchor.Bottom+12);
        _target=new Rect(x,y,pxWidth,pxHeight);
        if(_preparing)SetWindowPos(new WindowInteropHelper(this).Handle,(nint)(-1),(int)work.Right+10000,(int)work.Bottom+10000,(int)Math.Ceiling(pxWidth),(int)Math.Ceiling(pxHeight),0x10);
        else MovePlane(_alpha);
    }
    private void MovePlane(double progress)=>SetWindowPos(new WindowInteropHelper(this).Handle,(nint)(-1),(int)Math.Round(_target.X),(int)Math.Round(_target.Y+12*(1-progress)),(int)Math.Ceiling(_target.Width),(int)Math.Ceiling(_target.Height),0x10);
    private bool Reconcile(DockTask task)
    {
        var changed=false;var wanted=task.Windows.Select(w=>(w.Handle,w.Pid)).ToHashSet();
        foreach(var tile in _tiles.Where(t=>!wanted.Contains((t.Window.Handle,t.Window.Pid))).ToArray()){if(tile.Thumbnail!=0){DwmUnregisterThumbnail(tile.Thumbnail);_releases++;}_cards.Children.Remove(tile.Card);_tiles.Remove(tile);changed=true;}
        var hwnd=new WindowInteropHelper(this).Handle;
        foreach(var window in task.Windows){
            var tile=_tiles.FirstOrDefault(t=>t.Window.Handle==window.Handle&&t.Window.Pid==window.Pid);
            if(tile is not null){tile.Window=window;tile.Title.Text=window.Title;tile.Title.ToolTip=window.Title;tile.Surface.BorderThickness=new Thickness(window.Active?2:0);AutomationProperties.SetName(tile.Close,"关闭窗口："+window.Title);continue;}
            changed=true;
            var card=new StackPanel{Width=220,Margin=new Thickness(4,0,4,0)};
            var header=new DockPanel{Height=30,LastChildFill=true};
            var close=new Button{Content="\uE8BB",FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=10,Width=26,Height=24,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=Foreground,ToolTip="关闭窗口",Padding=new Thickness(0)};
            AutomationProperties.SetName(close,"关闭窗口："+window.Title);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
            var title=new TextBlock{Text=window.Title,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,6,0),ToolTip=window.Title};header.Children.Add(title);
            var surface=new Border{Height=138,Background=new SolidColorBrush(_appearance.Dark?Color.FromRgb(28,28,28):Color.FromRgb(235,235,235)),CornerRadius=new CornerRadius(4),Cursor=Cursors.Hand,Focusable=true,BorderThickness=new Thickness(window.Active?2:0),BorderBrush=new SolidColorBrush(Color.FromRgb(0,120,212))};
            AutomationProperties.SetName(surface,"预览窗口："+window.Title);
            card.Children.Add(header);card.Children.Add(surface);_cards.Children.Add(card);
            nint thumbnail=0;var source=ConvertHandle(window.Handle);
            if(Valid(window)&&DwmRegisterThumbnail(hwnd,source,out thumbnail)==0){_registrations++;surface.Child=new TextBlock{Text=window.Minimized?"已最小化":"",Opacity=0};}
            else {thumbnail=0;surface.Child=new TextBlock{Text="此窗口暂不提供预览",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Opacity=.65};}
            var created=new Tile(window,card,surface,title,close,thumbnail);_tiles.Add(created);
            surface.MouseLeftButtonUp+=async(_,e)=>{e.Handled=true;await CommandAsync(created.Window,"activate");};
            surface.KeyDown+=async(_,e)=>{if(e.Key is Key.Enter or Key.Space){e.Handled=true;await CommandAsync(created.Window,"activate");}};
            close.Click+=async(_,_)=>await CommandAsync(created.Window,"close");
        }
        for(var index=0;index<task.Windows.Length;index++){var window=task.Windows[index];var tile=_tiles.First(t=>t.Window.Handle==window.Handle&&t.Window.Pid==window.Pid);if(_cards.Children.IndexOf(tile.Card)!=index){_cards.Children.Remove(tile.Card);_cards.Children.Insert(index,tile.Card);changed=true;}}
        UpdateLayout();UpdateThumbnails();return changed;
    }
    private async Task CommandAsync(DockWindow window,string action)
    {
        var id=_id;
        try{if(action!="close")Dismiss(true);await _command(id,window,action);if(id!=_id)return;if(action=="close"){_refresh=DateTime.MinValue;await RefreshAsync();}}
        catch(InvalidOperationException error){_error?.Invoke(error.Message);Dismiss(true);}catch(System.IO.IOException error){_error?.Invoke(error.Message);Dismiss(true);}
    }
    private async Task RefreshAsync()
    {
        if(_busy)return;_busy=true;var id=_id;
        try{var task=await _read(id);if(!IsVisible||_hiding||id!=_id)return;if(task is null||task.Windows.Length==0){Dismiss(true);return;}_appearance=PopupAppearance.Read();ApplyTheme();if(Reconcile(task))Place(task.Windows.Length);UpdateThumbnails();}
        catch(System.IO.IOException){Dismiss(true);}catch(InvalidOperationException){Dismiss(true);}
        finally{_busy=false;}
    }
    private async Task WatchAsync()
    {
        if(!IsVisible){_watch.Stop();return;}
        var foreground=ForegroundWindow();if(foreground!=_foreground&&foreground!=new WindowInteropHelper(this).Handle){Dismiss(true);return;}
        GetWindowRect(new WindowInteropHelper(this).Handle,out var bounds);var panel=new Rect(bounds.Left,bounds.Top,bounds.Right-bounds.Left,bounds.Bottom-bounds.Top);
        var bridge=new Rect(Math.Min(panel.Left,_anchor.Left)-6,Math.Min(panel.Bottom,_anchor.Bottom)-18,Math.Max(panel.Right,_anchor.Right)-Math.Min(panel.Left,_anchor.Left)+12,Math.Abs(_anchor.Top-panel.Bottom)+36);
        var pointer=Pointer();var panelHit=panel;panelHit.Inflate(5,5);var anchorHit=_anchor;anchorHit.Inflate(7,7);
        if(pointer is Point p&&(panelHit.Contains(p)||bridge.Contains(p)||anchorHit.Contains(p))){_outside=DateTime.MinValue;if(_hiding)Animate(false);}
        else if(_outside==DateTime.MinValue)_outside=DateTime.UtcNow;
        else if(DateTime.UtcNow-_outside>TimeSpan.FromMilliseconds(240))Dismiss();
        if(!_hiding&&DateTime.UtcNow-_refresh>TimeSpan.FromSeconds(1)){_refresh=DateTime.UtcNow;await RefreshAsync();}
    }
    internal void Dismiss(bool immediately=false)
    {
        if(!IsVisible)return;
        if(immediately||_preparing||!SystemParameters.ClientAreaAnimation){++_presentation;StopRendering();_alpha=0;Hide();if(!_preparing)_hides++;_preparing=false;_watch.Stop();ClearThumbnails();_cards.Children.Clear();_visibility(false);_hiding=false;return;}
        if(!_hiding)Animate(true);
    }
    private void Animate(bool hiding)
    {
        _hiding=hiding;_animationFrom=_alpha;_animationStart=DateTime.UtcNow;
        if(!SystemParameters.ClientAreaAnimation){_alpha=hiding?0:1;MovePlane(_alpha);if(hiding)Dismiss(true);return;}
        if(!_rendering){_rendering=true;CompositionTarget.Rendering+=Render;}
    }
    private void Render(object? sender,EventArgs e)
    {
        var t=Math.Clamp((DateTime.UtcNow-_animationStart).TotalMilliseconds/(_hiding?100:150),0,1);var ease=1-Math.Pow(1-t,3);
        _alpha=_animationFrom+((_hiding?0:1)-_animationFrom)*ease;MovePlane(_alpha);
        if(t>=1){StopRendering();if(_hiding)Dismiss(true);}
    }
    private void StopRendering(){if(_rendering)CompositionTarget.Rendering-=Render;_rendering=false;}
    private void UpdateThumbnails()
    {
        if(!IsVisible)return;var scale=VisualTreeHelper.GetDpi(this);
        foreach(var tile in _tiles){if(tile.Thumbnail==0)continue;
            var p=tile.Surface.TranslatePoint(new Point(0,0),this);var dest=Fit(new Rect(p.X*scale.DpiScaleX,p.Y*scale.DpiScaleY,tile.Surface.ActualWidth*scale.DpiScaleX,tile.Surface.ActualHeight*scale.DpiScaleY),DwmQueryThumbnailSourceSize(tile.Thumbnail,out var size)==0?size.Width:0,size.Height);
            var clipLeft=9*scale.DpiScaleX;var clipRight=(ActualWidth-9)*scale.DpiScaleX;
            var visible=dest.Left>=clipLeft-1&&dest.Right<=clipRight+1&&Valid(tile.Window);
            var props=new ThumbnailProperties{Flags=1|4|8|16,Destination=new NativeRect{Left=(int)dest.Left,Top=(int)dest.Top,Right=(int)dest.Right,Bottom=(int)dest.Bottom},Opacity=255,Visible=visible,ClientOnly=false};
            DwmUpdateThumbnailProperties(tile.Thumbnail,ref props);
        }
    }
    internal object Diagnostics()=>new{visible=IsVisible&&!_preparing,preparing=_preparing,id=_id,tiles=_tiles.Select(t=>new{t.Window.Title,t.Window.Handle,registered=t.Thumbnail!=0}).ToArray(),alpha=_alpha,frameOpacity=_frame.Opacity,rendering=_rendering,registrations=_registrations,releases=_releases,shows=_shows,hides=_hides};
    internal static Rect Fit(Rect bounds,int width,int height){if(width<=0||height<=0)return bounds;var factor=Math.Min(bounds.Width/width,bounds.Height/height);return new(bounds.Left+(bounds.Width-width*factor)/2,bounds.Top+(bounds.Height-height*factor)/2,width*factor,height*factor);}
    private void ClearThumbnails(){foreach(var t in _tiles)if(t.Thumbnail!=0){DwmUnregisterThumbnail(t.Thumbnail);_releases++;}_tiles.Clear();}
    private static nint ConvertHandle(string value)=>(nint)Convert.ToInt64(value,16);
    private static bool Valid(DockWindow window){var h=ConvertHandle(window.Handle);return IsWindow(h)&&GetWindowThreadProcessId(h,out var pid)!=0&&pid==window.Pid;}
    private static Rect MonitorWork(Rect anchor){var point=new NativePoint{X=(int)(anchor.X+anchor.Width/2),Y=(int)anchor.Y};var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};return GetMonitorInfoW(MonitorFromPoint(point,2),ref info)?new(info.Work.Left,info.Work.Top,info.Work.Right-info.Work.Left,info.Work.Bottom-info.Work.Top):SystemParameters.WorkArea;}
    [StructLayout(LayoutKind.Sequential)]private struct NativeRect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct NativePoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct NativeSize{public int Width,Height;}
    [StructLayout(LayoutKind.Sequential)]private struct MonitorInfo{public int Size;public NativeRect Monitor,Work;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)]private struct ThumbnailProperties{public uint Flags;public NativeRect Destination,Source;public byte Opacity;[MarshalAs(UnmanagedType.Bool)]public bool Visible;[MarshalAs(UnmanagedType.Bool)]public bool ClientOnly;}
    [DllImport("dwmapi.dll")]private static extern int DwmRegisterThumbnail(nint destination,nint source,out nint thumbnail);
    [DllImport("dwmapi.dll")]private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")]private static extern int DwmQueryThumbnailSourceSize(nint thumbnail,out NativeSize size);
    [DllImport("dwmapi.dll")]private static extern int DwmUpdateThumbnailProperties(nint thumbnail,ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")]private static extern int DwmSetWindowAttribute(nint window,int attribute,ref int value,int size);
    [DllImport("dwmapi.dll")]private static extern int DwmFlush();
    [DllImport("user32.dll")]private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern bool GetWindowRect(nint window,out NativeRect rect);
    [DllImport("user32.dll")]private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [DllImport("user32.dll")]private static extern nint SetWindowLongPtrW(nint h,int index,nint value);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]private static extern nint MonitorFromPoint(NativePoint point,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
}
