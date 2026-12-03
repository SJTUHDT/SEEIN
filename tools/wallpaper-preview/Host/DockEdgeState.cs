using System.Windows;

namespace Seein.WallpaperPreview;

// Time-based hysteresis; no input interception and no persistent transparent edge strip.
internal sealed class DockEdgeState
{
    private long? _edgeSince,_leaveSince;
    internal bool Revealed {get;private set;}
    internal bool Update(long now,Point point,Rect monitor,Rect dock,bool enabled,bool hold)
    {
        var edge=point.X>=monitor.Left&&point.X<monitor.Right&&point.Y>=monitor.Bottom-1&&point.Y<monitor.Bottom;
        var keep=point.X>=dock.Left-48&&point.X<=dock.Right+48&&point.Y>=dock.Top-54&&point.Y<monitor.Bottom;
        if(!enabled){_edgeSince=_leaveSince=null;return Set(false);}
        if(!Revealed){
            _leaveSince=null;
            if(!edge){_edgeSince=null;return false;}
            _edgeSince??=now;
            if(now-_edgeSince>=140)return Set(true);
            return false;
        }
        _edgeSince=null;
        if(hold||edge||keep){_leaveSince=null;return false;}
        _leaveSince??=now;
        return now-_leaveSince>=280&&Set(false);
    }
    private bool Set(bool next){if(next==Revealed)return false;Revealed=next;return true;}
}
