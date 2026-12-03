using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Seein.WallpaperPreview;
internal static class IconGeometry
{
    internal static BitmapSource Normalize(BitmapSource source,bool shellScaffold)
    {
        var image=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);var w=image.PixelWidth;var h=image.PixelHeight;var pixels=new byte[w*h*4];image.CopyPixels(pixels,w*4,0);
        if(shellScaffold)RemoveShellFrame(pixels,w,h);
        var box=Bounds(pixels,w,h,12);if(box.Width<=0)return source;
        var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);bitmap.Freeze();var crop=new CroppedBitmap(bitmap,box);crop.Freeze();return crop;
    }
    internal static Int32Rect Bounds(byte[] pixels,int width,int height,int alpha)
    {
        var left=width;var top=height;var right=-1;var bottom=-1;
        for(var y=0;y<height;y++)for(var x=0;x<width;x++)if(pixels[(y*width+x)*4+3]>=alpha){left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
        return right<left?new Int32Rect():new Int32Rect(left,top,right-left+1,bottom-top+1);
    }
    private static void RemoveShellFrame(byte[] pixels,int width,int height)
    {
        var strong=Bounds(pixels,width,height,96);var faint=Bounds(pixels,width,height,24);
        if(strong.Width<=0||strong.Width>width*.8||strong.Height>height*.8||faint.Width<width*.9||faint.Height<height*.9)return;
        var border=Math.Max(2,(int)Math.Ceiling(Math.Min(width,height)*.065));var count=0;var samples=0;
        for(var y=0;y<height;y++)for(var x=0;x<width;x++){
            var edge=Math.Min(Math.Min(x,width-1-x),Math.Min(y,height-1-y));var alpha=pixels[(y*width+x)*4+3];if(edge<border&&alpha>80)return;
            if(edge==0){samples++;if(alpha>=24)count++;}
        }
        if(samples==0||count<samples*.85)return;
        for(var y=0;y<height;y++)for(var x=0;x<width;x++)if(x<strong.X-2||x>strong.X+strong.Width+1||y<strong.Y-2||y>strong.Y+strong.Height+1)pixels[(y*width+x)*4+3]=0;
    }
}
