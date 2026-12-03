#if !SEEIN_WALLPAPER_PRODUCTION
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Seein.WallpaperPreview;

internal static class DockPreviewCheck
{
    internal static void Run(string root,bool automatic=false)
    {
        Directory.CreateDirectory(root);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var panel=new StackPanel{Margin=new Thickness(24)};
        var host=new Window{Title="SEEIN · Dock 预览隔离测试",Width=650,Height=610,Left=180,Top=80,Content=panel};
        panel.Children.Add(new TextBlock{Text="仅操作测试窗口，不连接正式壁纸。",FontSize=18,Margin=new Thickness(0,0,0,18)});
        var sources=new List<Window>();var sourcesClosed=new HashSet<Window>();var counter=0;
        var time=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        foreach(var (name,color) in new[]{("示例窗口一",Colors.SteelBlue),("示例窗口二",Colors.SeaGreen)}){
            var text=new TextBlock{Text=name,FontSize=32,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            var source=new Window{Title="SEEIN · "+name,Width=800,Height=460,Left=120+sources.Count*120,Top=420,Background=new SolidColorBrush(color),Content=text};
            source.Closed+=(_,_)=>sourcesClosed.Add(source);sources.Add(source);source.Show();
            time.Tick+=(_,_)=>text.Text=name+"\n实时计数 "+counter;
        }
        time.Tick+=(_,_)=>counter++;time.Start();
        DockTask TaskFor(string id)=>new(id,sources.Where(w=>!sourcesClosed.Contains(w)).Take(id=="single"?1:2).Select(w=>new DockWindow(new WindowInteropHelper(w).Handle.ToInt64().ToString("X"),Environment.ProcessId,w.Title,w.IsActive,w.WindowState==WindowState.Minimized)).ToArray(),"预览测试");
        using var transitions=new DockWindowTransition();DockPreviewPopup? popup=null;string? pinned=null;var commands=new List<string>();
        void Save()=>File.WriteAllText(Path.Combine(root,"preview-check.json"),JsonSerializer.Serialize(new{preview=popup?.Diagnostics(),transition=transitions.Diagnostics(),commands,counter,foreground=Foreground(),sources=sources.Select(w=>new{w.Title,state=w.WindowState.ToString(),w.Width,w.Height})},PreviewBridge.Json));
        popup=new DockPreviewPopup(id=>Task.FromResult<DockTask?>(TaskFor(id)),(id,w,command)=>{commands.Add(command+":"+w.Title);var source=sources.First(s=>new WindowInteropHelper(s).Handle.ToInt64().ToString("X")==w.Handle);if(command=="close")source.Close();else{source.WindowState=WindowState.Normal;source.Activate();pinned=null;}Save();return Task.CompletedTask;},_=>Save());
        // Only the test fixture appears in UI automation's inventory. Production stays a tool window.
        popup.ShowInTaskbar=true;popup.SourceInitialized+=(_,_)=>{var h=new WindowInteropHelper(popup).Handle;SetWindowLongPtrW(h,-20,(nint)((GetWindowLongPtrW(h,-20).ToInt64()&~0x80L)|0x40000L));};
        foreach(var (caption,id) in new[]{("单窗口预览","single"),("并列窗口预览","multiple")}){var button=new Button{Content=caption,Height=32,Margin=new Thickness(0,0,0,8)};button.Click+=(_,_)=>{pinned=id;popup.Present(TaskFor(id),new Rect(900,1100,50,50),PopupAppearance.Read(),true);Save();};panel.Children.Add(button);}
        var minimize=new Button{Content="最小化示例窗口二",Height=32};minimize.Click+=(_,_)=>{sources[1].WindowState=WindowState.Minimized;Save();};panel.Children.Add(minimize);
        var icons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        var dock=new Window{Title="SEEIN · 动画目标图标测试",Left=850,Top=1080,Width=250,Height=86,Content=icons,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,ShowActivated=false};
        var iconNodes=new List<Border>();foreach(var color in new[]{Colors.SteelBlue,Colors.SeaGreen}){var icon=new Border{Width=48,Height=48,Margin=new Thickness(16),CornerRadius=new CornerRadius(10),Background=new SolidColorBrush(color)};icons.Children.Add(icon);iconNodes.Add(icon);}dock.Show();
        foreach(var (caption,index,shrink) in new[]{("收起窗口一到蓝色图标",0,true),("从蓝色图标展开窗口一",0,false),("收起窗口二到绿色图标",1,true),("从绿色图标展开窗口二",1,false)}){
            var button=new Button{Content=caption,Height=30,Margin=new Thickness(0,5,0,0)};
            button.Click+=async(_,_)=>{pinned=null;popup.Dismiss(true);var source=sources[index];var h=new WindowInteropHelper(source).Handle;var item=new DockWindow(h.ToInt64().ToString("X"),Environment.ProcessId,source.Title,source.IsActive,source.WindowState==WindowState.Minimized);var a=iconNodes[index].PointToScreen(new Point(0,0));var b=iconNodes[index].PointToScreen(new Point(48,48));await transitions.RunAsync(item,new Rect(a,b),shrink,()=>{source.WindowState=shrink?WindowState.Minimized:WindowState.Normal;if(!shrink)source.Activate();return Task.FromResult(true);});Save();};panel.Children.Add(button);
        }
        var stability=new Button{Content="自动检查预览稳定性",Height=30,Margin=new Thickness(0,8,0,0)};
        stability.Click+=async(_,_)=>{pinned=null;stability.IsEnabled=false;var point=new Point(925,1125);var foreground=Foreground();popup.TestPointer=()=>point;popup.TestForeground=()=>(nint)foreground;popup.Dismiss(true);var anchor=new Rect(900,1100,50,50);var checks=new Dictionary<string,bool>();
            try{popup.Present(TaskFor("multiple"),anchor,PopupAppearance.Read(),true);var preparing=JsonSerializer.SerializeToElement(popup.Diagnostics());checks["notExposedDuringPreparation"]=preparing.GetProperty("preparing").GetBoolean()&&!preparing.GetProperty("visible").GetBoolean();checks["chromeAlwaysOpaque"]=preparing.GetProperty("frameOpacity").GetDouble()==1;await Task.Delay(350);var before=JsonSerializer.SerializeToElement(popup.Diagnostics());checks["preparedPlaneRevealed"]=before.GetProperty("visible").GetBoolean()&&before.GetProperty("alpha").GetDouble()==1;
                for(var i=0;i<12;i++){foreach(var source in sources)source.Title="SEEIN · 动态标题 "+i;await popup.RefreshForCheckAsync();await Task.Delay(20);}
                var after=JsonSerializer.SerializeToElement(popup.Diagnostics());checks["titleUpdatesKeepDwmRegistrations"]=before.GetProperty("registrations").GetInt32()==after.GetProperty("registrations").GetInt32();checks["titleUpdatesDoNotShowAgain"]=before.GetProperty("shows").GetInt32()==after.GetProperty("shows").GetInt32();
                point=new Point(0,0);await Task.Delay(650);var left=JsonSerializer.SerializeToElement(popup.Diagnostics());checks["leavingHidesOnce"]=!left.GetProperty("visible").GetBoolean()&&left.GetProperty("hides").GetInt32()==before.GetProperty("hides").GetInt32()+1;
                await popup.RefreshForCheckAsync();await Task.Delay(200);checks["lateRefreshCannotReopen"]=!JsonSerializer.SerializeToElement(popup.Diagnostics()).GetProperty("visible").GetBoolean();
                point=new Point(925,1125);popup.Present(TaskFor("multiple"),anchor,PopupAppearance.Read(),true);await Task.Delay(350);checks["reenterShowsWithoutRebuildLoop"]=JsonSerializer.SerializeToElement(popup.Diagnostics()).GetProperty("shows").GetInt32()==before.GetProperty("shows").GetInt32()+1;
                popup.Dismiss(true);popup.Present(TaskFor("multiple"),anchor,PopupAppearance.Read());point=new Point(0,0);await Task.Delay(400);checks["leaveDuringPreparationNeverShows"]=!JsonSerializer.SerializeToElement(popup.Diagnostics()).GetProperty("visible").GetBoolean();
                point=new Point(925,1125);popup.Present(TaskFor("multiple"),anchor,PopupAppearance.Read());popup.CancelPreparation();await Task.Delay(400);checks["cancelCannotShowLate"]=!JsonSerializer.SerializeToElement(popup.Diagnostics()).GetProperty("visible").GetBoolean();
                File.WriteAllText(Path.Combine(root,"stability-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(v=>v),checks,preview=popup.Diagnostics()},PreviewBridge.Json));
            }finally{popup.TestPointer=null;popup.TestForeground=null;popup.Dismiss(true);stability.IsEnabled=true;Save();}};panel.Children.Add(stability);
        var animations=new Button{Content="自动检查两图标的展开收起",Height=30,Margin=new Thickness(0,6,0,0)};
        animations.Click+=async(_,_)=>{pinned=null;popup.Dismiss(true);animations.IsEnabled=false;var checks=new Dictionary<string,bool>();var records=new List<object>();
            try{
                checks["shell-hook-registered"]=transitions.Registered;
                async Task<bool> WaitState(nint h,bool minimized){for(var attempt=0;attempt<40;attempt++){if(IsIconic(h)==minimized)return true;await Task.Delay(25);}return false;}
                for(var index=0;index<2;index++){
                    var source=sources[index];var h=new WindowInteropHelper(source).Handle;
                    source.WindowState=WindowState.Normal;await Task.Delay(100);GetWindowRect(h,out var before);
                    var a=iconNodes[index].PointToScreen(new Point(0,0));var b=iconNodes[index].PointToScreen(new Point(48,48));var icon=new Rect(a,b);
                    for(var round=0;round<3;round++)foreach(var shrink in new[]{true,false}){
                        host.Activate();var calls=0;var item=new DockWindow(h.ToInt64().ToString("X"),Environment.ProcessId,source.Title,false,!shrink);
                        var success=await transitions.RunAsync(item,icon,shrink,()=>{calls++;return Task.FromResult(DockWindows.ChangeState(h,shrink));});
                        var reached=await WaitState(h,shrink);await Task.Delay(180);
                        var data=JsonSerializer.SerializeToElement(transitions.Diagnostics(),PreviewBridge.Json);
                        var key=index+"-"+round+"-"+(shrink?"minimize":"restore");
                        checks[key+"-native-state"]=success&&reached&&calls==1;
                        checks[key+"-no-replacement-or-overrides"]=data.GetProperty("active").GetInt32()==0&&data.GetProperty("overrides").GetInt32()==0&&data.GetProperty("backend").GetString()=="windows-shell";
                        records.Add(new{index,round,shrink,last=data.GetProperty("last")});
                    }
                    GetWindowRect(h,out var after);checks[index+"-original-bounds-restored"]=before.Equals(after);
                    var supplied=transitions.QueryForCheck(h);
                    checks[index+"-shell-rect-matches-own-icon"]=supplied.Handled&&Math.Abs(supplied.Rect.Left-icon.Left)<1&&Math.Abs(supplied.Rect.Top-icon.Top)<1&&Math.Abs(supplied.Rect.Right-icon.Right)<1;
                }
                var maximized=new WindowInteropHelper(sources[1]).Handle;ShowWindowAsync(maximized,3);await Task.Delay(250);GetWindowRect(maximized,out var maxBefore);
                foreach(var shrink in new[]{true,false}){
                    await transitions.RunAsync(new(maximized.ToInt64().ToString("X"),Environment.ProcessId,sources[1].Title,false,!shrink),new Rect(960,1100,48,48),shrink,()=>Task.FromResult(DockWindows.ChangeState(maximized,shrink)));
                    await WaitState(maximized,shrink);await Task.Delay(250);
                }
                GetWindowRect(maximized,out var maxAfter);checks["maximized-restore-keeps-maximized-bounds"]=IsZoomed(maximized)&&maxBefore.Equals(maxAfter);
                var unknown=transitions.QueryForCheck(new WindowInteropHelper(host).Handle);checks["unmapped-windows-keep-native-target"]=!unknown.Handled&&unknown.Rect.Left==1&&unknown.Rect.Top==2;
                transitions.IsDockVisible=()=>false;var disabled=transitions.QueryForCheck(maximized);checks["hidden-dock-does-not-redirect-system-animation"]=!disabled.Handled&&disabled.Rect.Left==1;transitions.IsDockVisible=null;
                var final=JsonSerializer.SerializeToElement(transitions.Diagnostics(),PreviewBridge.Json);
                checks["real-shell-target-request-received"]=final.GetProperty("minRectRequests").GetInt32()>2;
                checks["no-projection-or-transition-override-left"]=final.GetProperty("active").GetInt32()==0&&final.GetProperty("busy").GetInt32()==0&&final.GetProperty("overrides").GetInt32()==0;
                File.WriteAllText(Path.Combine(root,"animation-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(v=>v),checks,records,diagnostics=transitions.Diagnostics()},PreviewBridge.Json));
            }catch(Exception error){File.WriteAllText(Path.Combine(root,"animation-check.json"),JsonSerializer.Serialize(new{passed=false,checks,error=error.ToString()},PreviewBridge.Json));}
            finally{animations.IsEnabled=true;Save();}};panel.Children.Add(animations);
        panel.Children.Add(new TextBlock{Text="还原与收起由 Windows 绘制；SEEIN 只向系统提供图标位置。",Margin=new Thickness(0,8,0,0),TextWrapping=TextWrapping.Wrap});
        var keep=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};keep.Tick+=(_,_)=>{if(pinned is not null)popup.Present(TaskFor(pinned),new Rect(900,1100,50,50),PopupAppearance.Read(),true);Save();};keep.Start();
        host.Closed+=(_,_)=>{pinned=null;keep.Stop();time.Stop();transitions.Dispose();popup.Close();dock.Close();foreach(var source in sources.Where(s=>!sourcesClosed.Contains(s)).ToArray())source.Close();app.Shutdown();};
        host.Show();host.Activate();
        if(automatic)host.Dispatcher.BeginInvoke(async()=>{
            stability.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));while(!stability.IsEnabled)await Task.Delay(100);
            animations.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));while(!animations.IsEnabled)await Task.Delay(100);
            await DesktopLayerCheck.RunAsync(root,host);host.Close();
        });
        app.Run();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool IsIconic(nint h);
    private static long Foreground()=>GetForegroundWindow().ToInt64();
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint h,int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern nint SetWindowLongPtrW(nint h,int index,nint value);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]private struct Bounds{public int Left,Top,Right,Bottom;}
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool GetWindowRect(nint h,out Bounds bounds);
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool ShowWindowAsync(nint h,int show);
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool SetForegroundWindow(nint h);
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool IsZoomed(nint h);
}
#endif
