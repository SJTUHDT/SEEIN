using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Seein.WallpaperPreview;

internal sealed record WallpaperOptions
{
    public double Rate { get; init; } = 100;
    public double Volume { get; init; }
    public int Alignment { get; init; }
    public bool Flip { get; init; }
    public bool AudioProcessing { get; init; } = true;
    public string SchemeColor { get; init; } = "#000000";
    public bool ColorEnabled { get; init; }
    public double Brightness { get; init; } = 50;
    public double Contrast { get; init; } = 50;
    public double Saturation { get; init; } = 50;
    public double Hue { get; init; } = 50;
    public string Filter { get; init; } = "none";

    internal WallpaperOptions Sanitize() => this with
    {
        Rate = Layout.Clamp(Rate, 10, 200, 100), Volume = Layout.Clamp(Volume, 0, 100, 0),
        Alignment = Math.Clamp(Alignment, 0, 3),
        SchemeColor = Regex.IsMatch(SchemeColor ?? "", "^#[0-9a-fA-F]{6}$") ? SchemeColor! : "#000000",
        Brightness = Layout.Clamp(Brightness, 0, 100, 50), Contrast = Layout.Clamp(Contrast, 0, 100, 50),
        Saturation = Layout.Clamp(Saturation, 0, 100, 50), Hue = Layout.Clamp(Hue, 0, 100, 50),
        Filter = new[] { "none", "grayscale", "warm", "cool" }.Contains(Filter) ? Filter : "none"
    };

    internal static WallpaperOptions Read(Dictionary<string, JsonElement> values)
    {
        double N(string key, double fallback) => values.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : fallback;
        bool B(string key, bool fallback) => values.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
        var color = "#000000";
        if (values.TryGetValue("schemecolor", out var c) && c.ValueKind == JsonValueKind.String)
        {
            var parts = (c.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && parts.All(p => double.TryParse(p, CultureInfo.InvariantCulture, out _)))
                color = "#" + string.Concat(parts.Select(p => ((int)Math.Round(Math.Clamp(double.Parse(p, CultureInfo.InvariantCulture), 0, 1) * 255)).ToString("X2")));
        }
        return new WallpaperOptions { Rate = N("rate", 100), Volume = N("volume", 0), Alignment = (int)N("alignment", 0), Flip = B("alignmentfliph", false), AudioProcessing = B("audioprocessing", true), SchemeColor = color, ColorEnabled = B("wec_e", false), Brightness = N("wec_brs", 50), Contrast = N("wec_con", 50), Saturation = N("wec_sa", 50), Hue = N("wec_hue", 50) }.Sanitize();
    }

    internal Dictionary<string, object> EngineProperties(string kind, bool scheme)
    {
        var result = new Dictionary<string, object>();
        if (kind is "scene" or "video")
        {
            result["rate"] = Rate; result["alignment"] = Alignment; result["alignmentfliph"] = Flip;
            result["wec_e"] = ColorEnabled; result["wec_brs"] = Brightness; result["wec_con"] = Contrast;
            result["wec_sa"] = Saturation; result["wec_hue"] = Hue;
        }
        if (kind == "video") result["volume"] = Volume;
        if (kind is "scene" or "web") result["audioprocessing"] = AudioProcessing;
        if (scheme) result["schemecolor"] = string.Join(" ", Enumerable.Range(0, 3).Select(i => (Convert.ToInt32(SchemeColor.Substring(1 + i * 2, 2), 16) / 255d).ToString("0.######", CultureInfo.InvariantCulture)));
        return result;
    }
}

internal sealed class WallpaperOptionStore(string root)
{
    private readonly object _gate = new();
    private readonly string _file = Path.Combine(root, "user", "wallpaper-options.json");
    private Dictionary<string, WallpaperOptions> _values = [];
    internal void Initialize()
    {
        if (File.Exists(_file)) try { _values = JsonSerializer.Deserialize<Dictionary<string, WallpaperOptions>>(File.ReadAllText(_file), PreviewBridge.Json) ?? []; } catch (JsonException) { }
    }
    internal WallpaperOptions? Get(string id) { lock (_gate) return _values.GetValueOrDefault(id)?.Sanitize(); }
    internal void Save(string id, WallpaperOptions options)
    {
        lock (_gate)
        {
            _values[id] = options.Sanitize(); Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_values, PreviewBridge.Json)); File.Move(_file + ".tmp", _file, true);
        }
    }
}
