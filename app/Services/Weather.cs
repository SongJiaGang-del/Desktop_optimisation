using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Droplet;

public sealed class WeatherData
{
    public string City { get; set; } = ""; public DateTime At { get; set; } public double Now { get; set; } public double Feels { get; set; } public int Code { get; set; } public bool Day { get; set; } = true;
    public List<double> Hours { get; set; } = []; public DateTime HoursFrom { get; set; } public List<DayWeather> Days { get; set; } = [];
}
public sealed class DayWeather { public DateTime Date { get; set; } public int Code { get; set; } public double Hi { get; set; } public double Lo { get; set; } }

/// <summary>Forecast from Open-Meteo. Only the city chosen in settings is sent, never a detected location.</summary>
public static class Weather
{
    static readonly HttpClient http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4) }) { Timeout = TimeSpan.FromSeconds(7) };
    // The first connection often stalls behind a proxy; a second try right away usually succeeds.
    static async Task<string> Get(string url) { try { return await http.GetStringAsync(url); } catch (Exception e) when (e is TaskCanceledException or HttpRequestException) { return await http.GetStringAsync(url); } }
    public static WeatherData? Data { get; private set; } public static string? Problem { get; private set; }
    public static event Action? Changed; static DateTime next; static bool busy; static int fails;

    public static void Start() { var d = Store.ReadJson<WeatherData>("weather.json"); if (d != null && d.City == Store.S.City?.Name) Data = d; }
    /// <summary>Called every few seconds; fetches when due.</summary>
    public static async void Pulse(bool force = false)
    {
        var c = Store.S.City; if (c == null || busy || (!force && DateTime.Now < next)) return; busy = true;
        try
        {
            string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);
            using var j = JsonDocument.Parse(await Get($"https://api.open-meteo.com/v1/forecast?latitude={F(c.Lat)}&longitude={F(c.Lon)}&current=temperature_2m,apparent_temperature,weather_code,is_day&hourly=temperature_2m&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=6"));
            var r = j.RootElement; var n = r.GetProperty("current"); var hr = r.GetProperty("hourly"); var dy = r.GetProperty("daily"); var now = DateTime.Parse(n.GetProperty("time").GetString()!, CultureInfo.InvariantCulture);
            var times = hr.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString()!, CultureInfo.InvariantCulture)).ToList(); int i0 = Math.Max(times.FindLastIndex(t => t <= now), 0); var temps = hr.GetProperty("temperature_2m").EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0).ToList();
            double[] A(string k) => dy.GetProperty(k).EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0).ToArray(); double[] hi = A("temperature_2m_max"), lo = A("temperature_2m_min"), co = A("weather_code");
            Data = new WeatherData
            {
                City = c.Name, At = DateTime.Now, Now = n.GetProperty("temperature_2m").GetDouble(), Feels = n.GetProperty("apparent_temperature").GetDouble(), Code = n.GetProperty("weather_code").GetInt32(), Day = n.GetProperty("is_day").GetInt32() == 1, HoursFrom = times[i0],
                Hours = Enumerable.Range(0, 8).Select(k => temps[Math.Min(i0 + k * 2, temps.Count - 1)]).ToList(), Days = dy.GetProperty("time").EnumerateArray().Select((x, k) => new DayWeather { Date = DateTime.Parse(x.GetString()!, CultureInfo.InvariantCulture), Code = (int)co[k], Hi = hi[k], Lo = lo[k] }).Take(5).ToList(),
            };
            Problem = null; fails = 0; next = DateTime.Now.AddMinutes(30); Store.WriteJson("weather.json", Data);
        }
        catch (Exception e) { if (++fails > 1) Problem = "天气暂时更新不了，稍后会自动重试"; next = DateTime.Now.AddSeconds(Math.Min(5 * Math.Pow(3, fails - 1), 300)); Log.Write("weather: " + e.Message); }
        finally { busy = false; }
        Changed?.Invoke();
    }
    public static void SetCity(City c) { Store.S.City = c; Data = null; Store.Touch(); Pulse(true); }
    public static async Task<List<(string label, City city)>> Find(string q)
    {
        using var j = JsonDocument.Parse(await Get("https://geocoding-api.open-meteo.com/v1/search?count=5&language=zh&name=" + Uri.EscapeDataString(q))); var l = new List<(string, City)>();
        if (j.RootElement.TryGetProperty("results", out var r)) foreach (var x in r.EnumerateArray())
            {
                string S(string k) => x.TryGetProperty(k, out var v) ? v.GetString() ?? "" : ""; var n = S("name"); l.Add((string.Join("，", new[] { n, S("admin1"), S("country") }.Where(s => s != "").Distinct()), new City { Name = n, Lat = x.GetProperty("latitude").GetDouble(), Lon = x.GetProperty("longitude").GetDouble() }));
            }
        return l;
    }
    public static (string text, string icon) Describe(int c, bool day = true) => c switch
    {
        0 => ("晴", day ? "sun" : "moon"), 1 => ("大部晴朗", day ? "sun" : "moon"), 2 => ("多云", day ? "cloudsun" : "cloud"), 3 => ("阴", "cloud"), 45 or 48 => ("雾", "fog"), >= 51 and <= 57 => ("毛毛雨", "rain"), 61 or 80 => ("小雨", "rain"), 63 or 81 => ("中雨", "rain"), 65 or 82 => ("大雨", "rain"), 66 or 67 => ("冻雨", "rain"), 71 or 77 or 85 => ("小雪", "snow"), 73 => ("中雪", "snow"), 75 or 86 => ("大雪", "snow"), >= 95 => ("雷雨", "storm"), _ => ("多云", "cloud"),
    };
}
