using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Seein.WallpaperPreview;

internal static class SelfCheck
{
    internal static void Run(string root)
    {
        Directory.CreateDirectory(Path.Combine(root,"user"));Directory.CreateDirectory(Path.Combine(root,"project"));
        var checks=new Dictionary<string,bool>();
        try
        {
            checks["powerCommandsAreFixedAndDoNotForceCloseApps"]=WindowsPower.ShutdownArguments("shutdown").SequenceEqual(new[]{"/s","/t","0"})&&WindowsPower.ShutdownArguments("restart").SequenceEqual(new[]{"/r","/t","0"});
            checks["lockAndSleepNeverUseShutdownCommand"]=WindowsPower.ShutdownArguments("lock").Length==0&&WindowsPower.ShutdownArguments("sleep").Length==0;
            var steamLaunch=new AppEntry("app-steam-fixture","Steam",@"C:\Games\Steam\steam.exe");
            checks["launchFeedbackReusesPinnedBuiltinWithoutDuplicateIcon"]=DockWindows.LaunchEntryId(steamLaunch,["steam"],[steamLaunch],null,"")=="steam";
            checks["unpinnedLaunchKeepsCatalogIdentity"]=DockWindows.LaunchEntryId(steamLaunch,["seein"],[steamLaunch],null,"")==steamLaunch.Id;
            checks["shellTargetUsesPhysicalDockBounds"]=DockWindowTransition.TryRectangle(new(1310,1367,40,40),out var target)&&target.Left==1310&&target.Top==1367&&target.Right==1350&&target.Bottom==1407;
            checks["shellTargetHandlesNegativeMonitorCoordinates"]=DockWindowTransition.TryRectangle(new(-1400,1000,40,40),out var negative)&&negative.Left==-1400&&negative.Right==-1360;
            checks["invalidShellTargetDoesNotWrapCoordinates"]=!DockWindowTransition.TryRectangle(new(40000,0,40,40),out _)&&!DockWindowTransition.TryRectangle(new(0,0,0,40),out _);
            try{WindowsPower.Validate("shutdown /f");checks["powerRejectsArbitraryCommands"]=false;}catch(IOException){checks["powerRejectsArbitraryCommands"]=true;}
            using(var bootstrap=JsonDocument.Parse(PreviewBridge.BootstrapJson("http://127.0.0.1:1/","test",new Layout{Widgets=[]},new{fonts=Array.Empty<object>()}))){var initial=bootstrap.RootElement.GetProperty("initial");checks["firstFrameUsesWebConfigCasing"]=initial.GetProperty("config").GetProperty("widgets").GetArrayLength()==0&&initial.GetProperty("config").TryGetProperty("items",out _)&&initial.GetProperty("assets").TryGetProperty("fonts",out _);}
            var layout=(new Layout{DockRevision=1,Size=double.NaN,ClockSize=999,ClockColor="bad",Widgets=[new(){X=-20,Y=200}],Items=["launcher","launcher","unknown"]}).Sanitize();
            checks["layoutBounds"]=layout.Size==40&&layout.ClockSize==180&&layout.ClockColor=="#FFFFFF"&&layout.Widgets[0].X==0&&layout.Widgets[0].Y==100&&layout.Items.SequenceEqual(new[]{"allapps"});
            var dock=(new Layout{Items=["steam","clipboard","files","settings"]}).Sanitize();
            checks["dockMigrationPreservesOrder"]=dock.DockRevision==1&&dock.Items.SequenceEqual(new[]{"steam","files","downloads","trash"})&&!(dock with{Items=["files","trash"]}).Sanitize().Items.Contains("downloads");
            checks["downloadsKnownFolderResolved"]=Path.IsPathFullyQualified(ShellLocations.Downloads())&&Directory.Exists(ShellLocations.Downloads());
            var fixtureWindow=new WindowIdentity(123,4,"Document","Main",@"C:\Apps\Sample.exe","sample.app",false,true);
            checks["dockMatchesIdentityNotTitle"]=DockWindows.Matches("fixture",new("fixture","Document",@"C:\Apps\Sample.exe"),fixtureWindow,null,"")&&!DockWindows.Matches("fixture",new("fixture","Document",@"C:\Apps\Other.exe"),fixtureWindow,null,"")&&DockWindows.Matches("fixture",new("fixture","Other","sample.app"),fixtureWindow,null,"");
            checks["dockFolderAndBrowserIdentity"]=DockWindows.Matches("browser",null,fixtureWindow,@"C:\Apps\Sample.exe","")&&!DockWindows.Matches("downloads",null,fixtureWindow,null,@"C:\Downloads")&&DockWindows.Matches("downloads",null,fixtureWindow with{Executable=@"C:\Windows\explorer.exe",Location=@"C:\Downloads"},null,@"C:\Downloads");
            checks["quotedBrowserCommandResolved"]=AppCatalog.ExecutableFromCommand("\"C:\\Program Files\\Browser\\browser.exe\" --url %1")==@"C:\Program Files\Browser\browser.exe";
            var fit=DockPreviewPopup.Fit(new System.Windows.Rect(0,0,220,138),1920,1080);checks["dockPreviewMaintainsAspectAndBounds"]=Math.Abs(fit.Width/fit.Height-16d/9)<.001&&fit.Width<=220&&fit.Height<=138&&fit.Top>0;
            var vertical=DockPreviewPopup.Fit(new System.Windows.Rect(0,0,220,138),600,1000);checks["dockPortraitPreviewNotStretched"]=vertical.Height==138&&Math.Abs(vertical.Width/vertical.Height-.6)<.001&&vertical.Left>0;
            var a="app-"+new string('A',24);var b="app-"+new string('B',24);var f="folder-"+new string('a',32);
            var folders=(new Layout{Folders=[new(){Id=f,Name="常用",Items=[a,a,b,"bad"]},new(){Id="folder-"+new string('b',32),Items=[a]}],AppOrder=[f,a,f,"bad"]}).Sanitize();
            checks["folderMembershipAndOrderValidated"]=folders.Folders.Length==1&&folders.Folders[0].Items.SequenceEqual(new[]{a,b})&&folders.AppOrder.SequenceEqual(new[]{f,a});
            var single=(new Layout{Applications=[a,b],Folders=[new(){Id=f,Items=[a,b]}],AppOrder=[b,f]} with{Applications=[a]}).Sanitize();
            checks["singleFolderExpandsInPlace"]=single.Folders.Length==0&&single.AppOrder.SequenceEqual(new[]{b,a});
            var fontsBefore=Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)).Length;
            var assets=new LocalAssets(root);assets.Initialize();
            var font=assets.ImportFontFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"georgia.ttf"));
            checks["fontImportedLocally"]=File.Exists(Path.Combine(root,"project",font.Url!))&&font.Family.StartsWith("SeeClock-");
            checks["systemFontsUntouched"]=fontsBefore==Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)).Length;
            var invalid=Path.Combine(root,"user","invalid-font.ttf");File.WriteAllBytes(invalid,new byte[16]);
            try{assets.ImportFontFile(invalid);checks["invalidFontRejected"]=false;}catch(IOException){checks["invalidFontRejected"]=true;}
            var pixels=new byte[32*32*4];for(var y=8;y<24;y++)for(var x=8;x<24;x++){var n=(y*32+x)*4;pixels[n]=180;pixels[n+1]=100;pixels[n+2]=60;pixels[n+3]=255;}
            var source=Path.Combine(root,"user","alpha.png");var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32,32,96,96,PixelFormats.Bgra32,null,pixels,128)));using(var stream=File.Create(source))encoder.Save(stream);
            var url=assets.ImportIconFile(source,"steam");using(var stream=File.OpenRead(Path.Combine(root,"project",url))){var frame=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];var decoded=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);var actual=new byte[16*16*4];decoded.CopyPixels(actual,64,0);checks["iconTrimWithoutNewBackground"]=frame.PixelWidth==16&&frame.PixelHeight==16&&Enumerable.Range(0,256).All(i=>actual[i*4]==180&&actual[i*4+1]==100&&actual[i*4+2]==60&&actual[i*4+3]==255);}
            checks["windowsToolsNotSelectedByDefault"]=!AppCatalog.Recommended(new("a","Windows PowerShell","powershell.exe"))&&!AppCatalog.Recommended(new("b","Windows 内存诊断","mdsched.exe"))&&!AppCatalog.Recommended(new("c","卸载微信","uninstall.exe"))&&AppCatalog.Recommended(new("d","微信","wechat.exe"));
            checks["embeddedClockStyleWritten"]=File.ReadAllText(Path.Combine(root,"project","runtime-fonts.css")).Contains("data:font/otf;base64,")&&File.ReadAllText(Path.Combine(root,"project","runtime-fonts.css")).Contains("font-weight:800");
            var wallpapers=new WallpaperLibrary(root);wallpapers.Initialize();
            using(var record=JsonDocument.Parse(JsonSerializer.Serialize(wallpapers.Snapshot("default"),PreviewBridge.Json))){var items=record.RootElement.GetProperty("items");checks["recentWallpaperBatchImported"]=items.GetArrayLength()>=19;
                var video=items.EnumerateArray().First(e=>e.GetProperty("kind").GetString()=="video").GetProperty("id").GetString()!;
                checks["wallpaperVideoReferencesOriginal"]=wallpapers.Asset(video,false).StartsWith(@"D:\Steam\steamapps\workshop\content",StringComparison.OrdinalIgnoreCase);
                var thumb=wallpapers.Asset(video,true);using var stream=File.OpenRead(thumb);var bitmap=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];checks["wallpaperThumbnailBounded"]=bitmap.PixelWidth<=320&&bitmap.PixelHeight<=320;}
            var batchRoot=Path.Combine(root,"batch-library");var media=Path.Combine(batchRoot,"media");Directory.CreateDirectory(media);Directory.CreateDirectory(Path.Combine(batchRoot,"user"));
            var clip=Path.Combine(media,"Scene.mp4");File.WriteAllBytes(clip,new byte[16]);File.Copy(source,Path.Combine(media,"preview.png"),true);
            var direct=WallpaperLibrary.Read(clip,"fixture");File.WriteAllText(Path.Combine(batchRoot,"user","wallpapers.json"),JsonSerializer.Serialize(new[]{direct},PreviewBridge.Json));
            File.WriteAllText(Path.Combine(media,"project.json"),"{\"title\":\"Project title\",\"type\":\"video\",\"file\":\"Scene.mp4\",\"preview\":\"preview.png\"}");
            var batch=new WallpaperLibrary(batchRoot);batch.Initialize();batch.ImportDirectory(new System.Windows.Window(),media);batch.ImportDirectory(new System.Windows.Window(),media);
            using var batchJson=JsonDocument.Parse(JsonSerializer.Serialize(batch.Snapshot(direct.Id),PreviewBridge.Json));
            checks["folderImportDeduplicatesMediaAndExcludesPreview"]=batchJson.RootElement.GetProperty("items").GetArrayLength()==2&&batch.Get(direct.Id).Name=="Project title"&&batch.Get(direct.Id).Preview.EndsWith("preview.png");
            batch.Forget(direct.Id);checks["forgetPreservesOriginalMedia"]=File.Exists(clip);
            var bounded=new WallpaperOptions{Rate=double.NaN,Volume=999,Alignment=99,Brightness=-20,Filter="invalid",SchemeColor="bad"}.Sanitize();
            checks["wallpaperOptionsBounds"]=bounded.Rate==100&&bounded.Volume==100&&bounded.Alignment==3&&bounded.Brightness==0&&bounded.Filter=="none"&&bounded.SchemeColor=="#000000";
            var packet=(new WallpaperOptions{Rate=125,Flip=true,SchemeColor="#3366CC"}).EngineProperties("video",true);
            using var packetJson=JsonDocument.Parse(JsonSerializer.Serialize(packet));var packetValues=packetJson.RootElement.EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.Clone());var decodedOptions=WallpaperOptions.Read(packetValues);
            checks["nativeWallpaperPropertyRoundTrip"]=decodedOptions.Rate==125&&decodedOptions.Flip&&decodedOptions.SchemeColor=="#3366CC"&&!packet.ContainsKey("audioprocessing")&&(new WallpaperOptions()).EngineProperties("web",false).Keys.SequenceEqual(new[]{"audioprocessing"});
            var optionsStore=new WallpaperOptionStore(root);optionsStore.Initialize();optionsStore.Save("fixture",decodedOptions);var reloadStore=new WallpaperOptionStore(root);reloadStore.Initialize();checks["wallpaperOptionsPersistPerEntry"]=reloadStore.Get("fixture")==decodedOptions&&reloadStore.Get("missing")==null;
            var catalog=new AppCatalog(root);var apps=catalog.GetAsync().GetAwaiter().GetResult();checks["registeredAppsEnumerated"]=apps.Length>0&&apps.Select(a=>a.Id).Distinct().Count()==apps.Length;
            var observed=new DockWindows(catalog).SnapshotAsync(new[]{"seein","steam","browser","downloads","files"}).GetAwaiter().GetResult();
            var shellErrors=new List<string>();var locations=AppCatalog.ExplorerLocationsAsync(shellErrors).GetAwaiter().GetResult();File.WriteAllText(Path.Combine(root,"explorer-check.json"),JsonSerializer.Serialize(new{locations,shellErrors},PreviewBridge.Json));
            checks["dockEnumeratesActualWindowHandles"]=new[]{"seein","steam","browser","downloads","files"}.All(id=>observed.Count(t=>t.Id==id)==1)&&observed.SelectMany(t=>t.Windows).All(w=>w.Pid!=Environment.ProcessId&&w.Handle.Length>0&&w.Title.Length>0);
            var transientPath=Path.Combine(root,"fixtures","fixture.exe");var transient=catalog.RegisterRunning(transientPath,"fixture.custom.id","固定记录测试");catalog.PinRunning(transient.Id);var refreshed=new AppCatalog(root).GetAsync().GetAwaiter().GetResult();checks["runningAppPinSurvivesHostRestart"]=refreshed.Any(a=>a.Id==transient.Id&&a.Target==transientPath&&a.Executable==transientPath&&a.Imported);
            File.WriteAllText(Path.Combine(root,"dock-window-check.json"),JsonSerializer.Serialize(new{observed,apps=apps.Where(a=>a.Name is "Steam" or "夸克" or "Seein").Select(a=>new{a.Name,a.Target,a.Executable,a.AppUserModelId})},PreviewBridge.Json));
            var app=apps.FirstOrDefault(a=>a.Name=="记事本")??apps[0];var icon=catalog.IconAsync(app.Id).GetAwaiter().GetResult();checks["nativeIconExtracted"]=new FileInfo(icon).Length>0;
            File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(x=>x),checks,appCount=apps.Length},PreviewBridge.Json));
        }
        catch(Exception error){File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(new{passed=false,checks,error=error.ToString()},PreviewBridge.Json));}
    }
}
