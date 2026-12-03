using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace Seein.WallpaperPreview;

// A native region, not HTTRANSPARENT (which only forwards within one thread).
// Explorer is another process, so transparent WebView pixels alone are insufficient.
internal static class DesktopInputRegion
{
    internal static Rect[] Decode(JsonElement data,int width,int height)
    {
        var vw=data.GetProperty("width").GetDouble();var vh=data.GetProperty("height").GetDouble();
        if(!double.IsFinite(vw+vh)||vw<=0||vh<=0)throw new InvalidOperationException("Invalid desktop region viewport.");
        return data.GetProperty("rects").EnumerateArray().Take(128).Select(r=>{
            var x=r.GetProperty("x").GetDouble();var y=r.GetProperty("y").GetDouble();var w=r.GetProperty("width").GetDouble();var h=r.GetProperty("height").GetDouble();
            if(!double.IsFinite(x+y+w+h)||w<0||h<0)throw new InvalidOperationException("Invalid desktop region.");
            var left=Math.Clamp(Math.Floor(x*width/vw),0,width);var top=Math.Clamp(Math.Floor(y*height/vh),0,height);
            var right=Math.Clamp(Math.Ceiling((x+w)*width/vw),left,width);var bottom=Math.Clamp(Math.Ceiling((y+h)*height/vh),top,height);
            return new Rect(left,top,right-left,bottom-top);
        }).Where(r=>r.Width>0&&r.Height>0).ToArray();
    }
    internal static void Apply(nint window,IEnumerable<Rect> rectangles)
    {
        var region=CreateRectRgn(0,0,0,0);
        try{
            foreach(var r in rectangles){var part=CreateRectRgn((int)r.Left,(int)r.Top,(int)r.Right,(int)r.Bottom);try{if(CombineRgn(region,region,part,2)==0)throw new InvalidOperationException("Desktop region combination failed.");}finally{DeleteObject(part);}}
            if(SetWindowRgn(window,region,true)==0)throw new InvalidOperationException("Desktop input region could not be applied.");
            region=0; // Windows owns the region after a successful SetWindowRgn.
        }finally{if(region!=0)DeleteObject(region);}
    }
    internal const string Script="""
        (()=>{
          let queued=false,last='';
          const publish=()=>{
            queued=false;
            const root=document.querySelector('.wallpaper');if(!root)return;
            const rects=[];
            const add=(e,pad=0)=>{const s=getComputedStyle(e),r=e.getBoundingClientRect();if(s.display==='none'||s.visibility==='hidden'||r.width<=0||r.height<=0)return;rects.push({x:r.x-pad,y:r.y-pad,width:r.width+pad*2,height:r.height+pad*2});};
            if(root.classList.contains('editing')||root.querySelector('.dock-context-layer'))rects.push({x:0,y:0,width:innerWidth,height:innerHeight});
            else{
              root.querySelectorAll('.desktop-clock,.desktop-widget,.desktop-edit-entry,.widget-gallery,.wallpaper-toast,.drag-app-ghost,.dock-task-exit').forEach(e=>add(e,4));
              const dock=root.querySelector('.dock');if(dock&&(!dock.classList.contains('dock-hidden')||dock.classList.contains('dock-sliding')))add(dock,42);
              root.querySelectorAll('.dock-reveal').forEach(e=>add(e));
            }
            const d=root.querySelector('.dock');const dock=d&&!d.classList.contains('dock-hidden')?d.getBoundingClientRect().toJSON():null;
            const target=d?{x:d.offsetLeft,y:d.offsetTop,width:d.offsetWidth,height:d.offsetHeight}:null;
            const message=JSON.stringify({type:'desktop-input-region',width:innerWidth,height:innerHeight,rects,dock,dockTarget:target,autoHide:d?.dataset.autoHide==='true',dockHold:d?.dataset.dockHold==='true'});
            if(message!==last){last=message;window.chrome.webview.postMessage(JSON.parse(message));}
          };
          const schedule=()=>{if(!queued){queued=true;requestAnimationFrame(publish);}};
          addEventListener('DOMContentLoaded',()=>{new MutationObserver(schedule).observe(document.body,{subtree:true,childList:true,characterData:true,attributes:true,attributeFilter:['style','class','data-dock-hold','data-auto-hide']});new ResizeObserver(schedule).observe(document.body);schedule();},{once:true});
          addEventListener('resize',schedule);document.addEventListener('transitionend',schedule,true);document.fonts.ready.then(schedule);document.fonts.addEventListener('loadingdone',schedule);
          addEventListener('seein-dock-motion',schedule);
          addEventListener('seein-input-refresh',()=>{last='';schedule();});
          let motion=0,until=0;
          document.addEventListener('transitionrun',e=>{if(!e.target.matches('.dock'))return;until=performance.now()+320;if(motion)return;const tick=()=>{publish();motion=performance.now()<until?requestAnimationFrame(tick):0;};motion=requestAnimationFrame(tick);},true);
        })();
        """;
    [DllImport("gdi32.dll")]private static extern nint CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")]private static extern int CombineRgn(nint target,nint a,nint b,int mode);
    [DllImport("gdi32.dll")]private static extern bool DeleteObject(nint region);
    [DllImport("user32.dll")]private static extern int SetWindowRgn(nint window,nint region,bool redraw);
}
