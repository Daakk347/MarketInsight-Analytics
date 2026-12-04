using System.Text;
using System.Text.Json;

namespace WebApplication3.Services
{
    public class MonthlyData
    {
        public string Month { get; set; } = "";
        public decimal Revenue { get; set; }
        public decimal Cost { get; set; }
        public decimal Loss { get; set; }
        public decimal Profit { get; set; }
    }

    public class ChartResult
    {
        public string Base64 { get; set; } = "";
        public string Mime { get; set; } = "";
        public string Kind { get; set; } = "";
        public string SvgText { get; set; } = "";
        public string Error { get; set; } = "";
        public bool Ok => Error.Length == 0 && Base64.Length > 0;
    }

    public class ChartApiClient
    {
        private readonly HttpClient _httpClient;
        private readonly string _chartApiUrl;    // JSON-эндпоинт /generate
        private readonly string _chartImageUrl;  // байтовый эндпоинт /generate-image

        public ChartApiClient(HttpClient httpClient, IConfiguration configuration)
        {
            _httpClient = httpClient;
            _chartApiUrl = configuration["ChartApi:Url"]
                ?? "https://localhost:7271/api/chart/generate";

            _chartImageUrl = configuration["ChartApi:ImageUrl"]
                ?? (_chartApiUrl.EndsWith("/generate")
                    ? _chartApiUrl.Substring(0, _chartApiUrl.Length - "/generate".Length) + "/generate-image"
                    : _chartApiUrl);
        }

        public async Task<ChartResult> GetChartAsync(List<MonthlyData> monthly, string title)
        {
            var payload = new
            {
                Title = title,
                Data = monthly.Select(m => new { Month = m.Month, Value = m.Profit }).ToList()
            };
            var json = JsonSerializer.Serialize(payload);

            // 1) ОСНОВНОЙ ПУТЬ: скачиваем картинку напрямую байтами (generate-image)
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var resp = await _httpClient.PostAsync(_chartImageUrl, content, cts.Token);

                if (resp.IsSuccessStatusCode)
                {
                    var bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (bytes.Length > 0)
                    {
                        var r = FromBytes(bytes);
                        if (r.Ok) return r;
                    }
                }
            }
            catch { /* если байтовый путь недоступен — пробуем JSON ниже */ }

            // 2) РЕЗЕРВНЫЙ ПУТЬ: JSON /generate + распознавание формата
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var resp = await _httpClient.PostAsync(_chartApiUrl, content, cts.Token);
                var body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                    return new ChartResult { Error = $"ChartAPI вернул HTTP {(int)resp.StatusCode}" };

                string? b64 = null;
                using (var doc = JsonDocument.Parse(body))
                {
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var p in doc.RootElement.EnumerateObject())
                        {
                            if (p.Name.Equals("chartBase64", StringComparison.OrdinalIgnoreCase)
                                && p.Value.ValueKind == JsonValueKind.String)
                            { b64 = p.Value.GetString(); break; }
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(b64))
                    return new ChartResult { Error = "ChartAPI ответил 200, но chartBase64 пуст" };

                b64 = b64.Trim();
                var result = FromBytes(Convert.FromBase64String(b64));

                // если внутри оказался ещё один слой base64 — раскодируем его
                if (!result.Ok && result.Kind == "base64text")
                {
                    var inner = Encoding.UTF8.GetString(Convert.FromBase64String(b64)).Trim();
                    var second = FromBytes(Convert.FromBase64String(inner));
                    if (second.Ok) return second;
                }

                if (!result.Ok)
                    result.Error = "нераспознанный формат (префикс " + b64.Substring(0, Math.Min(12, b64.Length)) + "…)";

                return result;
            }
            catch (Exception ex)
            {
                return new ChartResult { Error = "не удалось получить график: " + ex.Message };
            }
        }

        // Определяем формат по «магическим» байтам и сами кодируем в base64
        private static ChartResult FromBytes(byte[] bytes)
        {
            string kind = "", mime = "";

            if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50) { kind = "png"; mime = "image/png"; }
            else if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8) { kind = "jpeg"; mime = "image/jpeg"; }
            else if (bytes.Length > 2 && bytes[0] == 0x42 && bytes[1] == 0x4D) { kind = "bmp"; mime = "image/bmp"; }
            else if (bytes.Length > 6 && bytes[0] == 0x47 && bytes[1] == 0x49) { kind = "gif"; mime = "image/gif"; }
            else
            {
                var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 300)).TrimStart();
                if (head.StartsWith("<svg") || head.StartsWith("<?xml")) { kind = "svg"; mime = "image/svg+xml"; }
                else if (head.StartsWith("iVBOR") || head.StartsWith("/9j/")) { kind = "base64text"; }
            }

            if (kind == "" || kind == "base64text")
                return new ChartResult { Kind = kind == "" ? "unknown" : "base64text" };

            var r = new ChartResult
            {
                Base64 = Convert.ToBase64String(bytes),
                Mime = mime,
                Kind = kind
            };
            if (kind == "svg") r.SvgText = Encoding.UTF8.GetString(bytes);
            return r;
        }
    }
}