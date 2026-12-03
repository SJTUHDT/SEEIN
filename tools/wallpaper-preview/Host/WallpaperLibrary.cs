using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Seein.WallpaperPreview;
internal sealed record WallpaperEntry(string Id,string Name,string Kind,string File,string Preview,string Project,DateTime AddedAt,DateTime ImportedAt,string Source);
internal sealed class WallpaperLibrary
{
    private readonly string _root;
    private readonly object _gate=new();
    private readonly List<WallpaperEntry> _entries=[];
    private readonly List<string> _errors=[];
    private static readonly HashSet<string> Images=[".jpg",".jpeg",".png",".webp",".bmp",".gif"];
    private static readonly HashSet<string> Videos=[".mp4",".webm",".m4v",".mov"];
    internal WallpaperLibrary(string root){_root=root;}
    internal void Initialize()
    {
        var path=Path.Combine(_root,"user","wallpapers.json");
        if(System.IO.File.Exists(path))try{_entries.AddRange(JsonSerializer.Deserialize<WallpaperEntry[]>(System.IO.File.ReadAllText(path),PreviewBridge.Json)??[]);}catch(JsonException){}
        if(!_entries.Any(e=>e.Id=="default"))_entries.Insert(0,new("default","默认背景","image",Path.Combine(_root,"project","assets","background.jpg"),Path.Combine(_root,"project","assets","background.jpg"),"",DateTime.MinValue,DateTime.UtcNow,"内置"));
        if(_entries.Count==1)ScanRecent();else Save();
    }
    internal WallpaperEntry Get(string id){lock(_gate)return _entries.FirstOrDefault(e=>e.Id==id)??_entries.First(e=>e.Id=="default");}
    internal object Snapshot(string current)
    {
        lock(_gate)return new{current,items=_entries.Where(e=>e.Id!="default"||System.IO.File.Exists(e.File)).OrderByDescending(e=>e.ImportedAt).ThenByDescending(e=>e.AddedAt).Select(e=>new{e.Id,e.Name,e.Kind,e.Source,e.AddedAt,e.ImportedAt,available=System.IO.File.Exists(e.File),hasPreview=System.IO.File.Exists(e.Preview),native=e.Kind is "scene" or "web"}).ToArray(),errors=_errors.ToArray()};
    }
    internal int ScanRecent()
    {
        var roots=InstallPaths.SteamLibraries().Select(p=>Path.Combine(p,"steamapps","workshop","content","431960"));
        var discovered=new List<WallpaperEntry>();var errors=new List<string>();
        foreach(var root in roots.Where(Directory.Exists))foreach(var dir in Directory.EnumerateDirectories(root)){
            var project=Path.Combine(dir,"project.json");if(!System.IO.File.Exists(project))continue;
            try{discovered.Add(Read(project,"Wallpaper Engine"));}catch(Exception e)when(e is IOException or JsonException or InvalidDataException){errors.Add(Path.GetFileName(dir)+"："+e.Message);}
        }
        if(discovered.Count==0){lock(_gate){_errors.Clear();_errors.AddRange(errors);}return 0;}
        var day=discovered.Max(e=>e.AddedAt.ToLocalTime().Date);
        var recent=discovered.Where(e=>e.AddedAt.ToLocalTime().Date==day).OrderByDescending(e=>e.AddedAt).ToArray();
        lock(_gate){_errors.Clear();_errors.AddRange(errors);var added=0;var stamp=DateTime.UtcNow;foreach(var entry in recent)if(!_entries.Any(e=>e.Id==entry.Id)){_entries.Add(entry with{ImportedAt=stamp});added++;}Save();return added;}
    }
    private void Save()
    {
        Directory.CreateDirectory(Path.Combine(_root,"user"));var file=Path.Combine(_root,"user","wallpapers.json");
        System.IO.File.WriteAllText(file+".tmp",JsonSerializer.Serialize(_entries,PreviewBridge.Json));System.IO.File.Move(file+".tmp",file,true);
    }
    internal WallpaperEntry? Import(Window owner)
    {
        var picker=new OpenFileDialog{Title="导入壁纸",Filter="图片、视频或Wallpaper Engine项目|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.mp4;*.webm;*.m4v;*.mov;project.json;*.pkg"};
        if(picker.ShowDialog(owner)!=true)return null;
        var entry=Read(picker.FileName,"本机文件");lock(_gate){var stored=Store(entry);Save();return stored;}
    }
    private WallpaperEntry Store(WallpaperEntry entry)
    {
        var index=_entries.FindIndex(e=>e.Id==entry.Id||string.Equals(e.File,entry.File,StringComparison.OrdinalIgnoreCase));
        if(index<0){_entries.Add(entry);return entry;}
        var old=_entries[index];var stored=entry with{Id=old.Id,ImportedAt=old.ImportedAt};_entries[index]=stored;return stored;
    }
    internal object? ImportDirectory(Window owner,string? path)
    {
        if(string.IsNullOrWhiteSpace(path)){
            var picker=new OpenFolderDialog{Title="导入壁纸文件夹"};if(picker.ShowDialog(owner)!=true)return null;path=picker.FolderName;
        }
        path=Path.GetFullPath(path);if(!Directory.Exists(path))throw new DirectoryNotFoundException("壁纸文件夹不存在。");
        var files=Directory.EnumerateFiles(path,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}).ToArray();
        var projects=files.Where(f=>Path.GetFileName(f).Equals("project.json",StringComparison.OrdinalIgnoreCase)).ToArray();
        var projectDirs=projects.Select(f=>Path.GetDirectoryName(f)!+Path.DirectorySeparatorChar).ToArray();
        var candidates=projects.Concat(files.Where(f=>(Images.Contains(Path.GetExtension(f).ToLowerInvariant())||Videos.Contains(Path.GetExtension(f).ToLowerInvariant()))&&!projectDirs.Any(d=>f.StartsWith(d,StringComparison.OrdinalIgnoreCase))));
        var added=0;var updated=0;var skipped=0;var errors=new List<string>();
        lock(_gate){foreach(var file in candidates)try{
            var entry=Read(file,"本机文件夹");var existing=_entries.Any(e=>e.Id==entry.Id||string.Equals(e.File,entry.File,StringComparison.OrdinalIgnoreCase));Store(entry);if(existing)updated++;else added++;
        }catch(Exception e)when(e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException){skipped++;errors.Add(Path.GetFileName(file)+"："+e.Message);}
        _errors.Clear();_errors.AddRange(errors);Save();}
        return new{added,updated,skipped};
    }
    internal void Forget(string id)
    {
        if(id=="default")return;lock(_gate){_entries.RemoveAll(e=>e.Id==id);Save();}
    }
    internal static WallpaperEntry Read(string file,string source)
    {
        file=Path.GetFullPath(file);var ext=Path.GetExtension(file).ToLowerInvariant();var project="";var preview=file;var name=Path.GetFileNameWithoutExtension(file);var kind=Images.Contains(ext)?"image":Videos.Contains(ext)?"video":"";
        var added=System.IO.File.GetCreationTimeUtc(file);
        if(ext is ".json" or ".pkg"){
            project=ext==".pkg"?Path.Combine(Path.GetDirectoryName(file)!,"project.json"):file;
            var dir=Path.GetDirectoryName(project)!;using var doc=JsonDocument.Parse(System.IO.File.ReadAllText(project));var j=doc.RootElement;
            string Text(string key)=>j.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
            name=Text("title");if(string.IsNullOrWhiteSpace(name))name=Path.GetFileName(dir);
            kind=Text("type").ToLowerInvariant();file=Within(dir,Text("file"));preview=Within(dir,Text("preview"));
            if(kind=="scene"&&System.IO.File.Exists(Path.Combine(dir,"scene.pkg")))file=Path.Combine(dir,"scene.pkg");
            if(kind==""&&System.IO.File.Exists(Path.Combine(dir,"index.html"))){kind="web";file=Path.Combine(dir,"index.html");}
            if(!System.IO.File.Exists(preview)){preview=Directory.EnumerateFiles(dir,"preview.*").FirstOrDefault()??"";}
            added=Directory.GetCreationTimeUtc(dir);
        }
        if(kind is not ("image" or "video" or "scene" or "web"))throw new InvalidDataException("无法识别的壁纸类型。");
        if(!System.IO.File.Exists(file))throw new FileNotFoundException("壁纸主文件不存在。",file);
        if(kind=="video"&&preview==file)preview="";
        var id="wp-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((project.Length>0?project:file).ToUpperInvariant())))[..24];
        return new(id,name,kind,file,preview,project,added,DateTime.UtcNow,source);
    }
    private static string Within(string root,string relative)
    {
        if(string.IsNullOrWhiteSpace(relative))return "";
        var path=Path.GetFullPath(Path.Combine(root,relative));return path.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)?path:"";
    }
    internal string Asset(string id,bool thumbnail)
    {
        var e=Get(id);if(!thumbnail)return e.File;
        if(!System.IO.File.Exists(e.Preview))throw new FileNotFoundException("没有可用缩略图。");
        var dir=Path.Combine(_root,"project","wallpaper-thumbnails");Directory.CreateDirectory(dir);var target=Path.Combine(dir,e.Id+".png");if(System.IO.File.Exists(target))return target;
        using var input=System.IO.File.OpenRead(e.Preview);var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);BitmapSource image=decoder.Frames[0];var factor=Math.Min(1,320d/Math.Max(image.PixelWidth,image.PixelHeight));if(factor<1)image=new TransformedBitmap(image,new ScaleTransform(factor,factor));var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var output=System.IO.File.Create(target);png.Save(output);return target;
    }
}
