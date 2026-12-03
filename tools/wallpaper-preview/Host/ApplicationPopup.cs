using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Wpf;

namespace Seein.WallpaperPreview;
internal sealed class ApplicationPopup:Window
{
    internal readonly WebView2CompositionControl Browser=new(){DefaultBackgroundColor=System.Drawing.Color.Transparent};
    private readonly Grid _frame;
    private PopupAppearance _appearance;
    private bool _closing;
    private int _presentation;
    private bool _ready;
    internal bool ClosingSoft=>_closing;
    private DateTime _dockPress;
    internal void DockPress()=>_dockPress=DateTime.UtcNow;
    internal async void DockRelease(){await Task.Delay(220);_dockPress=DateTime.MinValue;if(!IsActive&&!ModalOpen)HideSoft();}
    internal bool ModalOpen {get;set;}
    internal Rect ScreenAnchor(DockAnchor anchor)
    {
        if(anchor.ViewWidth<=0||anchor.ViewHeight<=0||anchor.Width<=0||anchor.Height<=0||anchor.X<0||anchor.Y<0||anchor.X+anchor.Width>anchor.ViewWidth+1||anchor.Y+anchor.Height>anchor.ViewHeight+1||!double.IsFinite(anchor.X+anchor.Y+anchor.Width+anchor.Height+anchor.ViewWidth+anchor.ViewHeight))throw new IOException("无效的托盘按钮位置。");
        var x=Browser.ActualWidth/anchor.ViewWidth;var y=Browser.ActualHeight/anchor.ViewHeight;
        return new Rect(Browser.PointToScreen(new Point(anchor.X*x,anchor.Y*y)),Browser.PointToScreen(new Point((anchor.X+anchor.Width)*x,(anchor.Y+anchor.Height)*y)));
    }
    internal ApplicationPopup(PopupAppearance appearance)
    {
        _appearance=appearance;Title="SEEIN · 全部应用";Width=800;Height=600;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Topmost=true;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Background=Brushes.Transparent;
        _frame=new Grid{RenderTransformOrigin=new Point(.5,.05),RenderTransform=new ScaleTransform(1,1)};_frame.Children.Add(Browser);Content=_frame;
        SourceInitialized+=(_,_)=>{ApplyMaterial();var cloak=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,13,ref cloak,4);};
        Deactivated+=async(_,_)=>{await Task.Delay(140);if(!IsActive&&!ModalOpen&&(DateTime.UtcNow-_dockPress).TotalSeconds>2)HideSoft();};
        Closed+=(_,_)=>Browser.Dispose();
    }
    [DllImport("dwmapi.dll")]private static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    [DllImport("dwmapi.dll")]private static extern int DwmExtendFrameIntoClientArea(IntPtr window,ref Margins margins);
    [StructLayout(LayoutKind.Sequential)]private struct Margins{public int Left,Right,Top,Bottom;}
    private void ApplyMaterial()
    {
        var hwnd=new WindowInteropHelper(this).Handle;var backdrop=3;var dark=_appearance.Dark?1:0;var rounded=2;
        DwmSetWindowAttribute(hwnd,38,ref backdrop,4);DwmSetWindowAttribute(hwnd,20,ref dark,4);DwmSetWindowAttribute(hwnd,33,ref rounded,4);
        var margins=new Margins{Left=-1,Right=-1,Top=-1,Bottom=-1};DwmExtendFrameIntoClientArea(hwnd,ref margins);
        if(PresentationSource.FromVisual(this) is HwndSource source)source.CompositionTarget.BackgroundColor=Colors.Transparent;
    }
    internal void Reveal(bool passive,PopupAppearance appearance)
    {
        if(_ready&&IsVisible&&!_closing){_appearance=appearance;Browser.CoreWebView2?.Resume();ApplyMaterial();if(!passive)Activate();return;}
        var reversing=_closing&&IsVisible;++_presentation;_appearance=appearance;_closing=false;ShowActivated=!passive;Browser.CoreWebView2?.Resume();
        var scale=(ScaleTransform)_frame.RenderTransform;var fromScale=reversing?scale.ScaleX:.94;var fromOpacity=reversing?_frame.Opacity:0;
        var motion=SystemParameters.ClientAreaAnimation?appearance.MotionSpeed:0;
        _frame.BeginAnimation(OpacityProperty,null);_frame.Opacity=fromOpacity;
        Show();ApplyMaterial();var cloak=0;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,13,ref cloak,4);_ready=true;
        if(!passive)Activate();
        var grow=new DoubleAnimation(fromScale,1,TimeSpan.FromMilliseconds(220*motion)){EasingFunction=new PaneSpring()};
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,grow);scale.BeginAnimation(ScaleTransform.ScaleYProperty,grow);
        _frame.BeginAnimation(OpacityProperty,new DoubleAnimation(fromOpacity,1,TimeSpan.FromMilliseconds(120*motion)));
    }
    internal void HideSoft()
    {
        if(!IsVisible||_closing)return;_closing=true;var version=++_presentation;
        var fade=new DoubleAnimation(_frame.Opacity,0,TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?120*_appearance.MotionSpeed:0));fade.Completed+=async(_,_)=>{if(!_closing||version!=_presentation)return;Hide();if(Browser.CoreWebView2 is not null)try{await Browser.CoreWebView2.TrySuspendAsync();if(version!=_presentation&&IsVisible)Browser.CoreWebView2.Resume();}catch{}};_frame.BeginAnimation(OpacityProperty,fade);
    }
    internal bool Ready=>_ready;
    internal void BeginDrag(){if(System.Windows.Input.Mouse.LeftButton==System.Windows.Input.MouseButtonState.Pressed)try{DragMove();}catch(InvalidOperationException){}}
    private sealed class PaneSpring:EasingFunctionBase
    {
        protected override Freezable CreateInstanceCore()=>new PaneSpring();
        protected override double EaseInCore(double progress){double lo=0,hi=1;for(var i=0;i<20;i++){var t=(lo+hi)/2;var x=3*(1-t)*(1-t)*t*.34+3*(1-t)*t*t*.64+t*t*t;if(x<progress)lo=t;else hi=t;}var u=(lo+hi)/2;return 3*(1-u)*(1-u)*u*1.36+3*(1-u)*u*u+u*u*u;}
        internal PaneSpring(){EasingMode=EasingMode.EaseIn;}
    }
}
