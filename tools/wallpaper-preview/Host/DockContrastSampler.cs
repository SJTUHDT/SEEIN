using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Seein.WallpaperPreview;

// Reuses existing state requests, at most once per two seconds. One 1px strip
// transfer supplies nine padding samples; never capture/encode full frames.
internal sealed class DockContrastSampler
{
    private readonly object _gate=new();
    private nint _window;
    private Area? _area;
    private long _last;
    private double? _value;
    internal void Update(nint window,JsonElement message,int left,int top,int width,int height)
    {
        lock(_gate){
            _window=window;_area=null;
            if(!message.TryGetProperty("dock",out var dock)||dock.ValueKind!=JsonValueKind.Object)return;
            var vw=message.GetProperty("width").GetDouble();var vh=message.GetProperty("height").GetDouble();
            var x=dock.GetProperty("x").GetDouble();var y=dock.GetProperty("y").GetDouble();var w=dock.GetProperty("width").GetDouble();var h=dock.GetProperty("height").GetDouble();
            if(!double.IsFinite(vw+vh+x+y+w+h)||vw<=0||vh<=0||w<=0||h<=0||x<0||y<0||x+w>vw+1||y+h>vh+1)return;
            _area=new(left+(int)(x*width/vw),top+(int)(y*height/vh),Math.Max(1,(int)(w*width/vw)),Math.Max(1,(int)(h*height/vh)));
        }
    }
    internal double? Read()
    {
        lock(_gate){
            if(_area is not {} area||!IsWindowVisible(_window)||Stopwatch.GetElapsedTime(_last).TotalSeconds<2)return _value;
            _last=Stopwatch.GetTimestamp();
            var hit=WindowFromPoint(new PixelPoint{X=area.X+area.Width/2,Y=area.Y+area.Height/2});
            if(GetAncestor(hit,2)!=_window)return _value;
            var dc=GetDC(0);if(dc==0)return _value;
            nint memory=0,bitmap=0,previous=0;
            try{
                var width=Math.Clamp(area.Width-8,1,16384);
                memory=CreateCompatibleDC(dc);if(memory==0)return _value;
                var info=new BitmapInfo{Size=40,Width=width,Height=-1,Planes=1,Bits=32};
                bitmap=CreateDIBSection(dc,ref info,0,out var pixels,0,0);if(bitmap==0||pixels==0)return _value;
                previous=SelectObject(memory,bitmap);
                if(!BitBlt(memory,0,0,width,1,dc,area.X+4,area.Y+Math.Min(4,area.Height/4),0x40cc0020))return _value;
                var total=0d;var count=0;
                for(var i=0;i<9;i++){
                    var pixel=unchecked((uint)Marshal.ReadInt32(pixels,Math.Min(width-1,(int)(width*((i+.5)/9)))*4));
                    static double Linear(uint c){var s=c/255d;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
                    total+=.2126*Linear((pixel>>16)&255)+.7152*Linear((pixel>>8)&255)+.0722*Linear(pixel&255);count++;
                }
                if(count>0)_value=Math.Clamp(total/count,0,1);
            }finally{if(previous!=0)SelectObject(memory,previous);if(bitmap!=0)DeleteObject(bitmap);if(memory!=0)DeleteDC(memory);ReleaseDC(0,dc);}
            return _value;
        }
    }
    private readonly record struct Area(int X,int Y,int Width,int Height);
    [StructLayout(LayoutKind.Sequential)]private struct PixelPoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct BitmapInfo{public int Size,Width,Height;public ushort Planes,Bits;public uint Compression,ImageSize;public int X,Y;public uint Used,Important;}
    [DllImport("user32.dll")]private static extern nint WindowFromPoint(PixelPoint point);
    [DllImport("user32.dll")]private static extern nint GetAncestor(nint window,uint flags);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]private static extern int ReleaseDC(nint window,nint dc);
    [DllImport("gdi32.dll")]private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")]private static extern nint CreateDIBSection(nint dc,ref BitmapInfo info,uint usage,out nint pixels,nint section,uint offset);
    [DllImport("gdi32.dll")]private static extern nint SelectObject(nint dc,nint bitmap);
    [DllImport("gdi32.dll")]private static extern bool BitBlt(nint dc,int x,int y,int width,int height,nint source,int sx,int sy,uint mode);
    [DllImport("gdi32.dll")]private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")]private static extern bool DeleteDC(nint dc);
}
