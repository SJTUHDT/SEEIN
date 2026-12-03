using System.IO;
using System.Text.Json;
using Microsoft.Win32;
namespace Seein.WallpaperPreview;
internal sealed record PopupAppearance(bool Dark,double Radius,double MotionSpeed,double Tint,double Luminosity,double Saturation,string Font)
{
    internal static PopupAppearance Read()
    {
        var dark=false;using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))dark=key?.GetValue("AppsUseLightTheme") is int light&&light==0;
        var radius=20d;var speed=1d;var tint=.42;var lum=.38;var saturation=1.6;var font="MiSans VF, Microsoft YaHei UI, Segoe UI Variable";
        try{
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Seein","Tools","pane","settings.json");using var doc=JsonDocument.Parse(File.ReadAllText(path));var g=doc.RootElement.GetProperty("General");
            if(g.TryGetProperty("Theme",out var theme)){var name=theme.ToString();if(name=="Dark"||name=="2")dark=true;else if(name=="Light"||name=="1")dark=false;}
            if(g.TryGetProperty("PanelRadius",out var r))radius=Math.Clamp(r.GetDouble(),0,100);if(g.TryGetProperty("MotionSpeed",out var s))speed=Math.Clamp(s.GetDouble(),.1,5);
            if(g.TryGetProperty("UiFont",out var f)&&f.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(f.GetString()))font=f.GetString()!;
            if(g.TryGetProperty(dark?"GlassDark":"GlassLight",out var glass)){tint=Math.Clamp(glass.GetProperty("TintOpacity").GetDouble(),0,1);lum=Math.Clamp(glass.GetProperty("LuminosityOpacity").GetDouble(),0,1);saturation=Math.Clamp(glass.GetProperty("Saturation").GetDouble(),0,2);}
        }catch(Exception error)when(error is IOException or JsonException or KeyNotFoundException or InvalidOperationException){}
        return new(dark,radius,speed,tint,lum,saturation,font);
    }
}
