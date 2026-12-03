using System.Text.RegularExpressions;

namespace Seein.WallpaperPreview;

internal sealed record WidgetSpec
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Kind { get; init; } = "cpu";
    public string Size { get; init; } = "small";
    public string Style { get; init; } = "glass";
    public double X { get; init; } = 14;
    public double Y { get; init; } = 30;
    internal WidgetSpec Sanitize() => this with {
        Id = Regex.IsMatch(Id ?? "", "^[a-zA-Z0-9-]{1,48}$") ? Id! : Guid.NewGuid().ToString("N"),
        Kind = new[]{"cpu","gpu","memory","power","energy","network"}.Contains(Kind) ? Kind : "cpu",
        Size = Size == "medium" ? "medium" : "small",
        Style = new[]{"glass","light","clear"}.Contains(Style) ? Style : "glass",
        X = Layout.Clamp(X, 0, 100, 14), Y = Layout.Clamp(Y, 0, 100, 30)
    };
}

internal sealed record ApplicationFolder
{
    public string Id {get;init;} = "folder-"+Guid.NewGuid().ToString("N");
    public string Name {get;init;} = "文件夹";
    public string[] Items {get;init;} = [];
}

internal sealed record Layout
{
    public int DockRevision {get;init;}
    public int DockRevealRevision {get;init;}
    public string WallpaperId {get;init;} = "default";
    public bool WallpaperEnabled {get;init;} = true;

    public double Size { get; init; } = 40;
    public double Zoom { get; init; } = 1.18;
    public double Radius { get; init; } = 76;
    public double Gap { get; init; } = 9;
    public double X { get; init; } = 50;
    public double Bottom { get; init; } = 80;
    public double Opacity { get; init; } = .6;
    public double Blur { get; init; } = 20;
    public bool Hover { get; init; } = true;
    public bool AutoHide { get; init; } = true;
    public bool Labels { get; init; } = true;
    public bool Clock { get; init; } = true;
    public double ClockX { get; init; } = 50;
    public double ClockY { get; init; } = 12;
    public double ClockSize { get; init; } = 68;
    public string ClockFont { get; init; } = "segoe";
    public string ClockColor { get; init; } = "#FFFFFF";
    public bool Clock24 { get; init; }
    public bool ClockSeconds { get; init; }
    public bool ClockDate { get; init; }
    public string[] Items { get; init; } = ["allapps","seein","files","pdf","browser","steam","downloads","trash"];
    public string[]? Applications { get; init; }
    public string[] AppOrder { get; init; } = [];
    public ApplicationFolder[] Folders {get;init;} = [];
    public WidgetSpec[] Widgets { get; init; } = [
        new(){Id="cpu",Kind="cpu",X=12,Y=32}, new(){Id="gpu",Kind="gpu",X=12,Y=58},
        new(){Id="memory",Kind="memory",X=28,Y=32},new(){Id="energy",Kind="energy",X=28,Y=58}
    ];
    internal static double Clamp(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value,min,max) : fallback;
    internal Layout Sanitize()
    {
      var clean=this with {
        DockRevealRevision=1,AutoHide=DockRevealRevision<1||AutoHide,
        Size=Clamp(Size,24,72,40),Zoom=Clamp(Zoom,1,1.6,1.18),Radius=Clamp(Radius,20,180,76),Gap=Clamp(Gap,2,32,9),
        X=Clamp(X,0,100,50),Bottom=Clamp(Bottom,16,400,80),Opacity=Clamp(Opacity,.15,.9,.6),Blur=Clamp(Blur,0,32,20),
        ClockX=Clamp(ClockX,0,100,50),ClockY=Clamp(ClockY,0,90,12),ClockSize=Clamp(ClockSize,24,180,68),
        ClockColor=Regex.IsMatch(ClockColor??"","^#[0-9a-fA-F]{6}$")?ClockColor!:"#FFFFFF",
        ClockFont=Regex.IsMatch(ClockFont??"","^[a-zA-Z0-9-]{1,64}$")?ClockFont!:"segoe",
        Items=(Items??[]).Select(id=>id=="launcher"?"allapps":id).Where(id=>id is not ("clipboard" or "settings")&&(PreviewBridge.Actions.Contains(id)||Regex.IsMatch(id??"","^app-[0-9A-F]{24}$"))).Distinct().Take(18).ToArray(),
        Applications=Applications?.Where(id=>Regex.IsMatch(id??"","^app-[0-9A-F]{24}$")).Distinct().Take(2000).ToArray(),
        AppOrder=(AppOrder??[]).Where(id=>Regex.IsMatch(id??"","^(app-[0-9A-F]{24}|folder-[a-f0-9]{32})$")).Distinct().Take(2000).ToArray(),
        Folders=SanitizeFolders(),
        Widgets=(Widgets??[]).Where(w=>w is not null).Take(16).Select(w=>w.Sanitize()).DistinctBy(w=>w.Id).ToArray()
      };
      if(clean.DockRevision<1){var migrated=clean.Items.ToList();foreach(var id in new[]{"downloads","trash"})if(migrated.Count<18&&!migrated.Contains(id))migrated.Add(id);clean=clean with{DockRevision=1,Items=migrated.ToArray()};}
      var byId=clean.Folders.ToDictionary(f=>f.Id);
      return clean with {Folders=clean.Folders.Where(f=>f.Items.Length>=2).ToArray(),
        AppOrder=clean.AppOrder.SelectMany(id=>byId.TryGetValue(id,out var f)?(f.Items.Length==1?f.Items:new[]{id}):id.StartsWith("folder-",StringComparison.Ordinal)?Array.Empty<string>():new[]{id}).Distinct().ToArray()};
    }
    private ApplicationFolder[] SanitizeFolders()
    {
        var seen=new HashSet<string>();
        return (Folders??[]).Where(f=>f is not null&&Regex.IsMatch(f.Id??"","^folder-[a-f0-9]{32}$")).DistinctBy(f=>f.Id).Take(64)
            .Select(f=>f with{Name=string.IsNullOrWhiteSpace(f.Name)?"文件夹":new string(f.Name.Where(c=>!char.IsControl(c)).Take(30).ToArray()),
                Items=(f.Items??[]).Where(id=>Regex.IsMatch(id??"","^app-[0-9A-F]{24}$")&&(Applications is null||Applications.Contains(id!))&&seen.Add(id!)).Take(2000).ToArray()})
            .Where(f=>f.Items.Length>0).ToArray();
    }
}
