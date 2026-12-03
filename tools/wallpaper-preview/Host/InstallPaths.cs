using System.IO;
using Microsoft.Win32;
using System.Text.RegularExpressions;
namespace Seein.WallpaperPreview;
internal static class InstallPaths
{
    internal static string ModuleRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
    internal static string InstallRoot => Path.GetFullPath(Path.Combine(ModuleRoot,"..",".."));
    internal static IEnumerable<string> SteamLibraries()
    {
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in new[]{Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null),Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath",null)})
            if(value is string p&&Directory.Exists(p))roots.Add(Path.GetFullPath(p));
        foreach(var root in roots.ToArray()){
            var file=Path.Combine(root,"steamapps","libraryfolders.vdf");
            if(!File.Exists(file))continue;
            try{foreach(Match m in Regex.Matches(File.ReadAllText(file),"\"path\"\\s+\"([^\"]+)\"")){
                var p=m.Groups[1].Value.Replace(@"\\",@"\");if(Directory.Exists(p))roots.Add(Path.GetFullPath(p));
            }}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return roots;
    }
}
