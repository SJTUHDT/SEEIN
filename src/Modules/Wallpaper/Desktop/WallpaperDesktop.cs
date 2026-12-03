using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Seein.Contracts;

namespace Seein.Tray;
public sealed class WallpaperDesktop : DesktopModule
{
    private WallpaperView? _view;
    private readonly SemaphoreSlim _start = new(1);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(4) };
    private string Root => Path.Combine(Services.UserDataRoot,"Wallpaper");
    public override IEnumerable<ModulePage> Pages => [Page("tool-wallpaper","壁纸","小工具",()=>_view??=new WallpaperView(this))];
    public override async Task StartAsync(CancellationToken token) => _ = await EnsureRunningAsync(token);
    private async Task<Session?> ReadSessionAsync(CancellationToken token)
    {
        try
        {
            var session=JsonSerializer.Deserialize<Session>(await File.ReadAllTextAsync(Path.Combine(Root,"session.json"),token),new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if(session is null||!Uri.TryCreate(session.Origin,UriKind.Absolute,out var uri)||!uri.IsLoopback)return null;
            using var process=Process.GetProcessById(session.Pid);
            if(!string.Equals(process.MainModule?.FileName,Path.Combine(Services.InstallRoot,"Plugins","wallpaper","host","seewall.exe"),StringComparison.OrdinalIgnoreCase))return null;
            using var response=await _http.GetAsync(session.Origin+"api/state?token="+session.Token,token);return response.IsSuccessStatusCode?session:null;
        }
        catch(Exception e)when(e is IOException or ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){return null;}
    }
    private async Task<Session> EnsureRunningAsync(CancellationToken token)
    {
        await _start.WaitAsync(token);
        try
        {
            if(await ReadSessionAsync(token) is Session existing)return existing;
            Directory.CreateDirectory(Root);
            var start=new ProcessStartInfo(Path.Combine(Services.InstallRoot,"Plugins","wallpaper","host","seewall.exe")){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            foreach(var arg in new[]{Root,"--installed","--daemon","--autostart"})start.ArgumentList.Add(arg);
            using var process=Process.Start(start)??throw new IOException("壁纸进程未能启动。");
            for(var i=0;i<80;i++){token.ThrowIfCancellationRequested();if(await ReadSessionAsync(token) is Session session)return session;if(process.HasExited)throw new IOException("壁纸进程启动失败，请查看壁纸日志。");await Task.Delay(100,token);}
            throw new TimeoutException("壁纸启动超时。");
        }
        finally{_start.Release();}
    }
    public override async Task StopAsync(CancellationToken token)
    {
        if(await ReadSessionAsync(token) is Session session)try{using var reply=await _http.PostAsync(session.Origin+"api/diagnostics/quit?token="+session.Token,new StringContent("{}"),token);}catch(HttpRequestException){}
    }
    public override void Dispose(){_view?.Dispose();_http.Dispose();_start.Dispose();base.Dispose();}
    private sealed record Session(int Pid,string Origin,string Token,string ConsoleUrl);
    private sealed class WallpaperView : UserControl,IDisposable
    {
        private readonly WallpaperDesktop _module;
        private readonly Grid _grid=new();
        private readonly TextBlock _status=new(){Text="正在连接壁纸…",Margin=new Thickness(20)};
        private readonly WebView2 _browser=new();
        private readonly Button _apply=new(){Content="应用到桌面",Margin=new Thickness(8,0,0,0)};
        private string _section="wallpapers";
        private bool _loading,_ready;
        internal WallpaperView(WallpaperDesktop module)
        {
            _module=module;Content=_grid;
            _grid.SetResourceReference(Panel.BackgroundProperty,"WindowBrush");
            _grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});_grid.RowDefinitions.Add(new RowDefinition());
            var bar=new DockPanel{Margin=new Thickness(0,0,0,10),LastChildFill=false};
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(actions,Dock.Right);
            var restore=new Button{Content="恢复 Windows 壁纸",Margin=new Thickness(8,0,0,0)};
            restore.Click+=async(_,_)=>await CommandAsync("restore");_apply.Click+=async(_,_)=>await CommandAsync("apply");_apply.Visibility=Visibility.Collapsed;
            var reset=new Button{Content="重置布局",Margin=new Thickness(8,0,0,0)};reset.Click+=(_,_)=>SendHost("reset-layout");
            actions.Children.Add(reset);actions.Children.Add(restore);actions.Children.Add(_apply);bar.Children.Add(actions);
            var tabs=new WrapPanel();var frame=new Border{Child=tabs,HorizontalAlignment=HorizontalAlignment.Left};frame.SetResourceReference(StyleProperty,"SegmentedHostStyle");bar.Children.Add(frame);
            foreach(var tab in new[]{("wallpapers","壁纸"),("dock","Dock"),("clock","时间"),("widgets","小组件"),("links","应用")}){
                var button=new RadioButton{Content=tab.Item2,Tag=tab.Item1,GroupName="WallpaperSections",IsChecked=tab.Item1==_section};button.SetResourceReference(StyleProperty,"SegmentedButtonStyle");
                button.Checked+=(_,_)=>{_section=tab.Item1;_apply.Visibility=_section=="wallpapers"?Visibility.Collapsed:Visibility.Visible;SendHost();};tabs.Children.Add(button);
            }
            _grid.Children.Add(bar);Grid.SetRow(_status,1);Grid.SetRow(_browser,1);_grid.Children.Add(_status);_grid.Children.Add(_browser);
            DesktopThemeManager.Changed+=ThemeChanged;
            Loaded+=async(_,_)=>await InitializeAsync();
            IsVisibleChanged+=async(_,_)=>{if(_browser.CoreWebView2 is null)return;if(IsVisible)_browser.CoreWebView2.Resume();else try{await _browser.CoreWebView2.TrySuspendAsync();}catch(InvalidOperationException){}};
        }
        private async Task InitializeAsync()
        {
            if(_loading||_ready)return;_loading=true;
            try
            {
                var session=await _module.EnsureRunningAsync(CancellationToken.None);
                var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(_module.Root,"user","ConsoleWebView"));
                await _browser.EnsureCoreWebView2Async(environment);
                _browser.CoreWebView2.Settings.IsStatusBarEnabled=false;_browser.CoreWebView2.Settings.AreDevToolsEnabled=false;
                _browser.CoreWebView2.NewWindowRequested+=(_,e)=>e.Handled=true;
                _browser.CoreWebView2.WebMessageReceived+=(_,e)=>{try{using var message=JsonDocument.Parse(e.WebMessageAsJson);if(message.RootElement.TryGetProperty("type",out var type)&&type.GetString()=="seein-wallpaper-ready")SendHost();}catch(JsonException){}};
                _browser.CoreWebView2.NavigationCompleted+=(_,e)=>{if(e.IsSuccess){SendHost();_status.Visibility=Visibility.Collapsed;}else{_status.Text="壁纸页面加载失败，请切换页面后重试。";_status.Visibility=Visibility.Visible;}};
                _browser.Source=new Uri(session.ConsoleUrl+"&embedded=seein");_status.Visibility=Visibility.Collapsed;_ready=true;
            }
            catch(Exception e){_status.Text="壁纸页面暂时不可用："+e.Message;_browser.Visibility=Visibility.Collapsed;}
            finally{_loading=false;}
        }
        private void ThemeChanged()=>Dispatcher.BeginInvoke((Action)(()=>SendHost()));
        private void SendHost(string? action=null)
        {
            if(_browser.CoreWebView2 is null)return;
            if(TryFindResource("WindowBrush") is System.Windows.Media.SolidColorBrush background){var c=background.Color;_browser.DefaultBackgroundColor=System.Drawing.Color.FromArgb(c.A,c.R,c.G,c.B);}
            var palette=new Dictionary<string,string>();
            foreach(var pair in new[]{("window","WindowBrush"),("panel","PanelBrush"),("panel-alt","PanelAltBrush"),("button","ButtonBrush"),("text","TextBrush"),("muted","MutedTextBrush"),("stroke","CardStrokeBrush"),("control-stroke","ControlStrokeBrush"),("accent","AccentFillBrush"),("accent-text","AccentTextBrush"),("hover","HoverBrush"),("selected","AccentSoftBrush")})
                if(TryFindResource(pair.Item2) is System.Windows.Media.SolidColorBrush brush){var c=brush.Color;palette[pair.Item1]=FormattableString.Invariant($"rgba({c.R},{c.G},{c.B},{c.A/255d})");}
            _browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{type="seein-wallpaper-host",section=_section,palette,dark=DesktopThemeManager.IsDark,action}));
        }
        private async Task CommandAsync(string command)
        {
            try{var session=await _module.EnsureRunningAsync(CancellationToken.None);using var response=await _module._http.PostAsync(session.Origin+"api/"+command+"?token="+session.Token,new StringContent("{}",System.Text.Encoding.UTF8,"application/json"));response.EnsureSuccessStatusCode();}
            catch(Exception e){_module.Host.Notify("壁纸",e.Message,true);}
        }
        public void Dispose(){DesktopThemeManager.Changed-=ThemeChanged;_browser.Dispose();}
    }
}
