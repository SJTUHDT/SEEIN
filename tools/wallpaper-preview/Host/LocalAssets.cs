using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Seein.WallpaperPreview;

internal sealed record FontEntry(string Id, string Name, string Family, string? Url = null);
internal sealed class LocalAssets
{
    private readonly string _root;
    private readonly List<FontEntry> _fonts = [
        new("segoe","Segoe UI Variable","Segoe UI Variable"), new("bahnschrift","Bahnschrift","Bahnschrift"),
        new("consolas","Consolas","Consolas"),new("georgia","Georgia","Georgia"),new("yahei","微软雅黑","Microsoft YaHei UI")
    ];
    private readonly Dictionary<string,string> _icons = [];
    private readonly object _gate = new();
    internal string DisplayIcon(string id)
    {
        var source=id switch{"steam"=>"assets/steam.png","seein"=>"assets/seein.ico","pdf"=>"assets/pdf.ico",_=>throw new FileNotFoundException("没有这个图标。")};
        lock(_gate)if(_icons.TryGetValue(id,out var custom))source=custom;
        var file=Path.Combine(_root,"project",source);var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))[..12];
        var folder=Path.Combine(_root,"project","normalized-icons");Directory.CreateDirectory(folder);var target=Path.Combine(folder,id+"-"+hash+".png");
        if(!File.Exists(target)){using var input=File.OpenRead(file);var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);var frame=decoder.Frames.OrderByDescending(f=>f.PixelWidth).First();var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(IconGeometry.Normalize(frame,false)));using var output=File.Create(target);encoder.Save(output);}return target;
    }
    internal LocalAssets(string root) { _root=root; }
    internal object Snapshot() { lock(_gate) return new{fonts=_fonts.ToArray(),icons=new Dictionary<string,string>(_icons)}; }
    internal void Initialize()
    {
        var fontsDir=Path.Combine(_root,"project","user-fonts");Directory.CreateDirectory(fontsDir);
        var metadata=Path.Combine(_root,"user","assets.json");
        if(File.Exists(metadata))try{
            using var doc=JsonDocument.Parse(File.ReadAllText(metadata));
            if(doc.RootElement.TryGetProperty("fonts",out var fonts))foreach(var item in fonts.EnumerateArray()){
                var entry=item.Deserialize<FontEntry>(PreviewBridge.Json);
                if(entry is not null&&entry.Id.StartsWith("font-")&&File.Exists(Path.Combine(_root,"project",entry.Url??"")))_fonts.Add(entry);
            }
            if(doc.RootElement.TryGetProperty("icons",out var icons))foreach(var item in icons.EnumerateObject())if(File.Exists(Path.Combine(_root,"project",item.Value.GetString()??"")))_icons[item.Name]=item.Value.GetString()!;
        }catch(JsonException){}
        WriteFontStyles();
    }
    internal void WriteFontStyles()
    {
        var css=new StringBuilder();
        lock(_gate)foreach(var font in _fonts.Where(f=>f.Url is not null)){
            var bytes=File.ReadAllBytes(Path.Combine(_root,"project",font.Url!));var extension=Path.GetExtension(font.Url!).ToLowerInvariant();
            var format=extension switch{".otf"=>"opentype",".woff"=>"woff",".woff2"=>"woff2",_=>"truetype"};var mime=extension switch{".otf"=>"font/otf",".woff"=>"font/woff",".woff2"=>"font/woff2",_=>"font/ttf"};
            css.Append("@font-face{font-family:'").Append(font.Family).Append("';src:url(data:").Append(mime).Append(";base64,").Append(Convert.ToBase64String(bytes)).Append(") format('").Append(format).Append("');font-display:swap;font-weight:").Append(font.Id=="reference-clock"?"800":"400").Append(";}");
        }
        File.WriteAllText(Path.Combine(_root,"project","runtime-fonts.css"),css.ToString());
    }
    private void Save(){WriteFontStyles();File.WriteAllText(Path.Combine(_root,"user","assets.json"),JsonSerializer.Serialize(new{fonts=_fonts.Where(f=>f.Id.StartsWith("font-")).ToArray(),icons=_icons},PreviewBridge.Json));}
    internal FontEntry? ImportFont(Window owner)
    {
        var dialog=new OpenFileDialog{Title="导入时间模块字体",Filter="字体文件|*.ttf;*.otf;*.woff;*.woff2",Multiselect=false};
        if(dialog.ShowDialog(owner)!=true)return null;
        return ImportFontFile(dialog.FileName);
    }
    internal FontEntry ImportFontFile(string path)
    {
        var file=new FileInfo(path);if(file.Length is <=0 or >20000000)throw new IOException("请选择20MB以内的字体。");
        var bytes=File.ReadAllBytes(file.FullName);var magic=Encoding.ASCII.GetString(bytes.Take(4).ToArray());
        if(!(bytes.Length>4&&(magic is "OTTO" or "wOFF" or "wOF2"||bytes.Take(4).SequenceEqual(new byte[]{0,1,0,0}))))throw new IOException("不支持的字体文件格式。");
        var id="font-"+Convert.ToHexString(SHA256.HashData(bytes))[..20];var url="user-fonts/"+id+file.Extension.ToLowerInvariant();
        var entry=new FontEntry(id,Path.GetFileNameWithoutExtension(file.Name),"SeeClock-"+id,url);
        lock(_gate){File.WriteAllBytes(Path.Combine(_root,"project",url),bytes);_fonts.RemoveAll(f=>f.Id==id);_fonts.Add(entry);Save();}return entry;
    }
    internal string? ImportIcon(Window owner,string id)
    {
        var dialog=new OpenFileDialog{Title="选择图标（保留原始透明轮廓）",Filter="图标与图片|*.png;*.ico;*.jpg;*.jpeg;*.webp",Multiselect=false};
        if(dialog.ShowDialog(owner)!=true)return null;
        return ImportIconFile(dialog.FileName,id);
    }
    internal string ImportIconFile(string path,string id)
    {
        if(new FileInfo(path).Length>10000000)throw new IOException("请选择10MB以内的图标。");
        using var stream=File.OpenRead(path);var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var frame=decoder.Frames.OrderByDescending(f=>f.PixelWidth).First();if(frame.PixelWidth>8192||frame.PixelHeight>8192)throw new IOException("图标尺寸过大。");
        var folder=Path.Combine(_root,"project","user-icons");Directory.CreateDirectory(folder);
        var name=id+"-"+DateTime.UtcNow.Ticks+".png";var url="user-icons/"+name;var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(IconGeometry.Normalize(frame,false)));
        using(var output=File.Create(Path.Combine(folder,name)))encoder.Save(output);
        lock(_gate){_icons[id]=url;Save();}return url;
    }
}
