#if !SEEIN_WALLPAPER_PRODUCTION
using System.IO;
using System.Text.Json;
using System.Windows;

namespace Seein.WallpaperPreview;

internal static class DockEdgeCheck
{
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var checks=new Dictionary<string,bool>();
        var screen=new Rect(0,0,2560,1440);var dock=new Rect(1000,1340,560,80);var edge=new Point(100,1439);var away=new Point(300,800);var state=new DockEdgeState();
        checks["noTransparentHotZoneAboveEdge"]=!state.Update(0,new(1280,1437),screen,dock,true,false)&&!state.Revealed;
        checks["bottomEdgeRequiresDwell"]=!state.Update(0,edge,screen,dock,true,false)&&!state.Update(100,edge,screen,dock,true,false)&&state.Update(160,edge,screen,dock,true,false)&&state.Revealed;
        checks["wholeBottomEdgeReveals"]=state.Revealed;
        checks["corridorAllowsMovingIntoFloatingDock"]=!state.Update(250,new(1200,1400),screen,dock,true,false)&&state.Revealed;
        checks["leaveIsDelayed"]=!state.Update(300,away,screen,dock,true,false)&&!state.Update(500,away,screen,dock,true,false)&&state.Revealed;
        state.Update(550,new(1200,1380),screen,dock,true,false);state.Update(650,away,screen,dock,true,false);
        checks["reenterCancelsOldHide"]=!state.Update(800,away,screen,dock,true,false)&&state.Revealed;
        checks["menuAndPreviewKeepDockVisible"]=!state.Update(9000,away,screen,dock,true,true)&&state.Revealed;
        state.Update(9100,away,screen,dock,true,false);
        checks["releasesAfterMenuLeaves"]=state.Update(9500,away,screen,dock,true,false)&&!state.Revealed;
        state.Update(9600,edge,screen,dock,true,false);state.Update(9800,edge,screen,dock,true,false);
        checks["disableClearsReveal"]=state.Update(9900,edge,screen,dock,false,false)&&!state.Revealed;
        state.Update(10000,edge,screen,dock,true,false);
        checks["newEnableHasFreshDwell"]=!state.Revealed;
        var negative=new DockEdgeState();var leftScreen=new Rect(-2560,-1440,2560,1440);var leftDock=new Rect(-1560,-100,560,80);
        negative.Update(0,new(-2000,-1),leftScreen,leftDock,true,false);
        checks["negativeMonitorCoordinates"]=negative.Update(160,new(-2000,-1),leftScreen,leftDock,true,false)&&negative.Revealed;
        var migrated=new Layout{AutoHide=false,DockRevealRevision=0,Bottom=20}.Sanitize();
        checks["defaultMigratesOnceWithoutChangingPosition"]=migrated.AutoHide&&migrated.DockRevealRevision==1&&migrated.Bottom==20;
        checks["explicitAlwaysVisiblePreferencePersists"]=!(migrated with{AutoHide=false}).Sanitize().AutoHide;
        File.WriteAllText(Path.Combine(root,"dock-edge-check.json"),JsonSerializer.Serialize(new{passed=checks.Values.All(v=>v),checks},PreviewBridge.Json));
        Environment.ExitCode=checks.Values.All(v=>v)?0:1;
    }
}
#endif
