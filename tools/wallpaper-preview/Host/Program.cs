using System.Text.Json;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
namespace Seein.WallpaperPreview;
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var guard=args.FirstOrDefault(a=>a.StartsWith("--taskbar-guard="));if(guard is not null){SystemTaskbarLease.Guard(guard[16..]);return;}
        var root=Path.GetFullPath(args.Length>0?args[0]:throw new ArgumentException("Preview work directory required."));Directory.CreateDirectory(root);
#if !SEEIN_WALLPAPER_PRODUCTION
        if(args.Contains("--self-test")){SelfCheck.Run(root);return;}
        if(args.Contains("--dock-edge-check")){DockEdgeCheck.Run(root);return;}
        if(args.Contains("--taskbar-snapshot")){File.WriteAllText(Path.Combine(root,"taskbar-snapshot.json"),JsonSerializer.Serialize(SystemTaskbarLease.Snapshot(),PreviewBridge.Json));return;}
        if(args.Contains("--dock-preview-check")){DockPreviewCheck.Run(root);return;}
        if(args.Contains("--auto-dock-check")){DockPreviewCheck.Run(root,true);return;}
        if(args.Contains("--popup-motion-check")){PopupMotionCheck.Run(root);return;}
        if(args.Contains("--contrast-check")){DockContrastCheck.Run(root);return;}
        var mediaCheck=args.FirstOrDefault(a=>a.StartsWith("--playback-check="));if(mediaCheck is not null){WallpaperPlaybackCheck.Run(root,mediaCheck[17..]);return;}
#endif
        if(args.Contains("--restore-windows")){StartupWallpaper.RestoreWindowsDefault();return;}
        var installed=args.Contains("--installed");var daemon=args.Contains("--daemon");
        using var instance=new Mutex(true,@"Local\Seein.Wallpaper."+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..16],out var created);
        if(!created)return;
        if(installed){var plugin=Path.Combine(InstallPaths.ModuleRoot,"module.sig");if(!File.Exists(plugin))return;
            var states=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Seein","modules.json");
            if(File.Exists(states)){using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(states));if(doc.RootElement.TryGetProperty("wallpaper",out var state)&&state.TryGetProperty("enabled",out var enabled)&&enabled.ValueKind==System.Text.Json.JsonValueKind.False)return;}}

        var app=new Application();var window=new Window{Title=installed?"SEEIN · 壁纸":"SEEIN · 壁纸预览控制台",Width=1080,Height=800,MinWidth=620,MinHeight=620,WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=System.Windows.Media.Brushes.White,ShowActivated=!args.Contains("--background")};
        var nativePlayer=false;
#if !SEEIN_WALLPAPER_PRODUCTION
        nativePlayer=args.Contains("--native-player");
#endif
        var browser=new WebView2();window.Content=browser;var bridge=new PreviewBridge(root,window){Installed=installed,UseNativePlayer=nativePlayer};var shuttingDown=false;
        CoreWebView2Environment? environment=null;ApplicationPopup? launcher=null;DesktopOverlay? overlay=null,dockLayer=null;DockPreviewPopup? dockPreview=null;DesktopWallpaper? background=null;var wallpaperPreviews=new List<DesktopWallpaper>();using var popups=new DesktopPopups(window.Dispatcher);
        bridge.NativeWallpaperRequested=async(entry,options,popout)=>{
            if(!popout&&background is {IsLoaded:true}&&background.FilePath==entry.File){background.Configure(options);return;}
            var next=new DesktopWallpaper(entry,popout,root);try{await next.OpenAsync(options);}catch{next.Close();throw;}
            if(popout)wallpaperPreviews.Add(next);else{var previous=background;background=next;previous?.Close();}
        };
        bridge.NativeWallpaperClosed=()=>{background?.Close();background=null;foreach(var preview in wallpaperPreviews)preview.Close();wallpaperPreviews.Clear();};
        bridge.NativeWallpaperDiagnostics=()=>new{engine=bridge.UseNativePlayer?"seein-mpv":"wallpaper-engine",background=background?.Diagnostics,previews=wallpaperPreviews.Where(p=>p.IsLoaded).Select(p=>p.Diagnostics).ToArray(),externalEngine=!bridge.UseNativePlayer};
        using var windowEvents=new DockWindowEvents(window.Dispatcher,()=>{bridge.InvalidateDock();dockLayer?.WindowListChanged();});
        bridge.LaunchPreparing=(id,name)=>dockLayer?.PrepareLaunchAsync(id,name)??Task.CompletedTask;
        bridge.LaunchFailed=id=>dockLayer?.LaunchFailed(id);
        using var transitions=new DockWindowTransition();bridge.DockTransitionDiagnostics=transitions.Diagnostics;
        transitions.IsDockVisible=()=>dockLayer is not null&&dockLayer.DockExposed;
        transitions.ResolveAnchor=(handle,pid)=>dockLayer is not null&&dockLayer.DockExposed&&bridge.AnchorFor(handle,pid) is DockAnchor anchor?dockLayer.ScreenAnchor(anchor):null;
        bridge.DockTransitionRequested=(id,item,minimize,action)=>dockLayer is not null&&dockLayer.DockExposed&&bridge.AnchorFor(id) is DockAnchor anchor?transitions.RunAsync(item,dockLayer.ScreenAnchor(anchor),minimize,action):action();
        bridge.DockPreviewRequested=(task,anchor,explicitRequest)=>{if(dockLayer is null||!dockLayer.DockExposed)return false;dockPreview??=new DockPreviewPopup(bridge.ReadDockTaskAsync,async(id,item,command)=>{await bridge.DockCommandAsync(id,item,command);dockLayer?.PreviewCommand(id,command);},visible=>dockLayer?.PreviewVisibility(visible),message=>dockLayer?.PreviewError(message));dockPreview.Present(task,dockLayer.ScreenAnchor(anchor),PopupAppearance.Read(),explicitRequest);return dockPreview.IsVisible;};
        bridge.DockPreviewHidden=()=>dockPreview?.Dismiss(true);bridge.DockPreviewDiagnostics=()=>dockPreview?.Diagnostics()??new{visible=false};
        bridge.DockPreviewPreparationCancelled=()=>dockPreview?.CancelPreparation();
        bridge.DesktopLayerDiagnostics=async()=>new{widgets=overlay is null?null:await overlay.DiagnosticsAsync(),dock=dockLayer is null?null:await dockLayer.DiagnosticsAsync(),taskbar=SystemTaskbarLease.Snapshot()};
        bridge.DesktopLayerRequested=async show=>{
            if(!show){dockPreview?.Dismiss(true);dockLayer?.Close();dockLayer=null;overlay?.Close();overlay=null;return;}
            if(overlay is not null&&overlay.IsLoaded&&dockLayer is not null&&dockLayer.IsLoaded)return;
            if(environment is null)throw new InvalidOperationException("桌面组件引擎尚未就绪。");
            overlay?.Close();dockLayer?.Close();var layer=new DesktopOverlay();overlay=layer;layer.Closed+=(_,_)=>{if(ReferenceEquals(overlay,layer))overlay=null;};
            var dock=new DesktopOverlay(true);dockLayer=dock;dock.Closed+=(_,_)=>{if(ReferenceEquals(dockLayer,dock))dockLayer=null;};
            try{await layer.InitializeAsync(environment,new Uri(bridge.Origin+"index.html?view=overlay&token="+bridge.Token));await dock.InitializeAsync(environment,new Uri(bridge.Origin+"index.html?view=dock&token="+bridge.Token));}catch{layer.Close();dock.Close();throw;}
        };
        bridge.PopupDiagnostics=()=>popups.Diagnostics(launcher);
        void Configure(CoreWebView2 view){view.Settings.IsStatusBarEnabled=false;view.Settings.AreDevToolsEnabled=false;view.NewWindowRequested+=(_,e)=>e.Handled=true;view.NavigationStarting+=(_,e)=>{if(!e.Uri.StartsWith(bridge.Origin,StringComparison.Ordinal))e.Cancel=true;};}
        bridge.LauncherRequested+=async mode=>{
            if(environment is null)return;var passive=mode.EndsWith("-passive",StringComparison.Ordinal);var uri=new Uri(bridge.Origin+"index.html?view=apps&token="+bridge.Token);
            if(launcher is not null){if(!launcher.Ready){launcher.Close();return;}if(!passive&&launcher.IsVisible&&!launcher.ClosingSoft){launcher.HideSoft();return;}popups.Place(launcher);launcher.Reveal(passive,bridge.Appearance);launcher.Browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"reveal\"}");return;}
            var panel=new ApplicationPopup(bridge.Appearance);launcher=panel;panel.Closed+=(_,_)=>launcher=null;panel.ShowActivated=!passive;panel.Show();
            try{await panel.Browser.EnsureCoreWebView2Async(environment);if(!ReferenceEquals(launcher,panel))return;Configure(panel.Browser.CoreWebView2);panel.Browser.CoreWebView2.WebMessageReceived+=(_,e)=>{
                try{using var message=System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);if(!message.RootElement.TryGetProperty("type",out var type))return;
                    if(type.GetString()=="seein-apps-ready"&&!panel.Ready){popups.Place(panel);panel.Reveal(passive,bridge.Appearance);}
                    else if(type.GetString()=="tray-action"&&panel.IsVisible){var data=message.RootElement;var anchor=data.GetProperty("anchor").Deserialize<DockAnchor>(PreviewBridge.Json)??throw new IOException("无效托盘位置。");bridge.TrayAction?.Invoke(data.GetProperty("id").GetString()??"",data.GetProperty("action").GetString()??"",anchor);}
                }catch(Exception error){panel.Browser.CoreWebView2.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new{type="tray-action-error",message=error.Message}));}
            };panel.Browser.Source=uri;}
            catch(Exception error){if(ReferenceEquals(launcher,panel)){MessageBox.Show(window,error.Message,"SEEIN 应用面板");panel.Close();}}
        };
        bridge.LauncherCloseRequested+=()=>launcher?.HideSoft();bridge.LauncherDragRequested+=()=>launcher?.BeginDrag();bridge.ModalStateChanged+=open=>{if(launcher is not null)launcher.ModalOpen=open;};
        using var tray=new SystemTrayIcons(window.Dispatcher);
        bridge.TrayDiagnostics=()=>tray.Diagnostics;
        bridge.TraySnapshot=tray.Snapshot;bridge.TrayImage=tray.Image;
        tray.Changed+=()=>{if(launcher is {IsVisible:true})launcher.Browser.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"tray-changed\"}");};
        bridge.DockLuminance=()=>dockLayer?.DockLuminance;
        bridge.TrayAction=(id,action,anchor)=>{if(launcher is not {IsVisible:true})throw new IOException("请从全部应用面板操作托盘。");var rect=launcher.ScreenAnchor(anchor);tray.Invoke(id,action,new System.Windows.Point(rect.Left+rect.Width/2,rect.Bottom),launcher);};
        bridge.PowerRequested+=action=>{WindowsPower.Execute(action);launcher?.HideSoft();};
        bridge.LauncherDockPressed+=pressed=>{if(pressed)launcher?.DockPress();else launcher?.DockRelease();};
        bridge.CaptureRequested=async()=>{var folder=Path.Combine(root,"evidence");Directory.CreateDirectory(folder);if(browser.CoreWebView2 is not null){using var stream=File.Create(Path.Combine(folder,"console.png"));browser.CoreWebView2.Resume();await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream).WaitAsync(TimeSpan.FromSeconds(5));}if(launcher?.Browser.CoreWebView2 is not null&&launcher.IsVisible){using var stream=File.Create(Path.Combine(folder,"applications.png"));launcher.Browser.CoreWebView2.Resume();await launcher.Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream).WaitAsync(TimeSpan.FromSeconds(5));}};
        var initialized=false;
        async void Initialize(){if(initialized)return;initialized=true;try{await bridge.StartAsync();environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"user","WebView"));var consoleUri=new Uri(bridge.Origin+"index.html?view=console&section=wallpapers&token="+bridge.Token);
            if(!daemon){await browser.EnsureCoreWebView2Async(environment);Configure(browser.CoreWebView2);browser.Source=consoleUri;}File.WriteAllText(Path.Combine(root,"session.json"),System.Text.Json.JsonSerializer.Serialize(new{pid=Environment.ProcessId,origin=bridge.Origin,token=bridge.Token,consoleUrl=consoleUri.AbsoluteUri,wallpaperUrl=bridge.Origin+"index.html?token="+bridge.Token},PreviewBridge.Json));if(args.Contains("--apply")||(args.Contains("--autostart")&&bridge.WallpaperEnabled)){try{await bridge.ApplyAsync(false);}catch(Exception error) when(args.Contains("--autostart")){File.AppendAllText(Path.Combine(root,"wallpaper.log"),error.Message+Environment.NewLine);await bridge.DesktopLayerRequested!(true);}}}catch(Exception error){if(!daemon)MessageBox.Show(window,error.Message,"SEEIN 壁纸");else {File.AppendAllText(Path.Combine(root,"wallpaper.log"),DateTimeOffset.Now.ToString("O")+" "+error+Environment.NewLine);Environment.ExitCode=1;}window.Close();}}
        window.Loaded+=(_,_)=>Initialize();
        window.Closing+=async(_,e)=>{if(shuttingDown)return;e.Cancel=true;shuttingDown=true;await Task.Yield();transitions.Dispose();dockPreview?.Close();launcher?.Close();try{bridge.NativeWallpaperClosed?.Invoke();if(installed){if(bridge.DesktopLayerRequested is not null)await bridge.DesktopLayerRequested(false);}else await bridge.RestoreAsync();}catch(Exception error){File.AppendAllText(Path.Combine(root,"preview.log"),error.Message+Environment.NewLine);}bridge.Dispose();browser.Dispose();popups.Dispose();window.Close();app.Shutdown();};if(daemon){app.ShutdownMode=ShutdownMode.OnExplicitShutdown;window.ShowInTaskbar=false;new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();app.Dispatcher.BeginInvoke((Action)Initialize);app.Run();}else app.Run(window);
    }
}
