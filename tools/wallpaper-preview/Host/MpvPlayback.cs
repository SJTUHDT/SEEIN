using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Media3D;

namespace Seein.WallpaperPreview;

internal sealed class MpvPlayback:IDisposable
{
    private nint _context;
    private readonly string _shader;
    static MpvPlayback(){NativeLibrary.SetDllImportResolver(typeof(MpvPlayback).Assembly,(name,_,_)=>name=="libmpv-2.dll"?NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory,"wallpaper-player","libmpv-2.dll")):0);}
    internal MpvPlayback(nint window,string root)
    {
        Directory.CreateDirectory(Path.Combine(root,"user","wallpaper-shaders"));_shader=Path.Combine(root,"user","wallpaper-shaders",Guid.NewGuid().ToString("N")+".glsl");
        _context=mpv_create();if(_context==0)throw new IOException("无法创建 SEEIN 视频渲染器。");
        try{
            foreach(var (key,value) in new[]{("wid",window.ToInt64().ToString(CultureInfo.InvariantCulture)),("vo","gpu-next"),("gpu-api","d3d11"),("hwdec","auto-safe"),("config","no"),("terminal","no"),("osc","no"),("osd-level","0"),("input-default-bindings","no"),("input-vo-keyboard","no"),("input-cursor","no"),("loop-file","inf"),("image-display-duration","inf"),("keep-open","yes"),("audio-display","no"),("volume","0")})Check(mpv_set_option_string(_context,key,value));
            Check(mpv_initialize(_context));
        }catch{Dispose();throw;}
    }
    private static void Check(int value){if(value<0)throw new IOException("视频引擎："+Marshal.PtrToStringUTF8(mpv_error_string(value)));}
    internal void Load(string file)=>Command("loadfile",file);
    internal void Command(params string[] parts)
    {
        var strings=parts.Select(Marshal.StringToCoTaskMemUTF8).ToArray();var array=Marshal.AllocHGlobal((parts.Length+1)*IntPtr.Size);
        try{for(var i=0;i<strings.Length;i++)Marshal.WriteIntPtr(array,i*IntPtr.Size,strings[i]);Marshal.WriteIntPtr(array,strings.Length*IntPtr.Size,0);Check(mpv_command(_context,array));}
        finally{foreach(var text in strings)Marshal.FreeCoTaskMem(text);Marshal.FreeHGlobal(array);}
    }
    internal string? Read(string property){var value=mpv_get_property_string(_context,property);if(value==0)return null;try{return Marshal.PtrToStringUTF8(value);}finally{mpv_free(value);}}
    internal double Number(string property)=>double.TryParse(Read(property),NumberStyles.Float,CultureInfo.InvariantCulture,out var value)?value:0;
    private void Set(string key,string value)=>Check(mpv_set_property_string(_context,key,value));
    internal void Configure(WallpaperOptions options)
    {
        Set("speed",(options.Rate/100).ToString(CultureInfo.InvariantCulture));Set("volume",options.Volume.ToString(CultureInfo.InvariantCulture));
        Set("keepaspect",options.Alignment==2?"no":"yes");Set("video-unscaled",options.Alignment==1?"yes":"no");Set("panscan",options.Alignment==0?"1":"0");
        Set("background-color",options.SchemeColor);
        if(!options.ColorEnabled&&options.Filter=="none"&&!options.Flip){Set("glsl-shaders","");return;}
        var effect=new WallpaperColorEffect(options);var a=(Point3D)effect.GetValue(WallpaperColorEffect.Row0Property);var b=(Point3D)effect.GetValue(WallpaperColorEffect.Row1Property);var c=(Point3D)effect.GetValue(WallpaperColorEffect.Row2Property);var bias=(Point3D)effect.GetValue(WallpaperColorEffect.BiasProperty);
        static string V(Point3D v)=>FormattableString.Invariant($"vec3({v.X:F7},{v.Y:F7},{v.Z:F7})");
        var code="//!HOOK MAIN\n//!BIND HOOKED\nvec4 hook(){vec2 uv=HOOKED_pos;"+(options.Flip?"uv.x=1.0-uv.x;":"")+"vec4 p=HOOKED_tex(uv);vec3 x=p.rgb/max(p.a,0.0001);return vec4(clamp(vec3(dot(x,"+V(a)+"),dot(x,"+V(b)+"),dot(x,"+V(c)+"))+"+V(bias)+",0.0,1.0)*p.a,p.a);}";
        File.WriteAllText(_shader,code,new UTF8Encoding(false));Set("glsl-shaders","");Set("glsl-shaders",_shader);
    }
    public void Dispose(){var context=Interlocked.Exchange(ref _context,0);if(context!=0)mpv_terminate_destroy(context);try{if(File.Exists(_shader))File.Delete(_shader);}catch(IOException){}}
    [DllImport("libmpv-2.dll")]private static extern nint mpv_create();
    [DllImport("libmpv-2.dll")]private static extern int mpv_initialize(nint context);
    [DllImport("libmpv-2.dll")]private static extern void mpv_terminate_destroy(nint context);
    [DllImport("libmpv-2.dll")]private static extern int mpv_set_option_string(nint context,[MarshalAs(UnmanagedType.LPUTF8Str)]string name,[MarshalAs(UnmanagedType.LPUTF8Str)]string value);
    [DllImport("libmpv-2.dll")]private static extern int mpv_set_property_string(nint context,[MarshalAs(UnmanagedType.LPUTF8Str)]string name,[MarshalAs(UnmanagedType.LPUTF8Str)]string value);
    [DllImport("libmpv-2.dll")]private static extern nint mpv_get_property_string(nint context,[MarshalAs(UnmanagedType.LPUTF8Str)]string name);
    [DllImport("libmpv-2.dll")]private static extern int mpv_command(nint context,nint args);
    [DllImport("libmpv-2.dll")]private static extern void mpv_free(nint value);
    [DllImport("libmpv-2.dll")]private static extern nint mpv_error_string(int error);
}
