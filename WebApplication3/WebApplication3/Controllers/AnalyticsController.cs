// WebApplication3/Controllers/AnalyticsController.cs
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using WebApplication3.Models;

namespace WebApplication3.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AnalyticsController : ControllerBase
    {
        private sealed class MonthRow
        {
            public string Month { get; set; } = "";
            public decimal Revenue { get; set; }
            public decimal Cost { get; set; }
            public decimal Loss { get; set; }
            public decimal Profit { get; set; }
        }

        private sealed class ReportState
        {
            public decimal TotalRevenue, TotalCost, TotalLoss, TotalProfit;
            public string ChartBase64 = "", ChartMime = "", ChartSvg = "";
            public string Source = "", Note = "", Diag = "";
            public List<MonthRow> Monthly { get; set; } = new();
            public DateTime CreatedAt { get; set; } = DateTime.Now;
        }

        private static readonly List<ReportState> _history = new();
        private readonly IHttpClientFactory _factory;
        private readonly IConfiguration _cfg;

        public AnalyticsController(IHttpClientFactory factory, IConfiguration cfg)
        {
            _factory = factory;
            _cfg = cfg;
        }

        [HttpPost("calculate")]
        public async Task<IActionResult> Calculate([FromBody] List<SalesRecordInput> records)
        {
            if (records == null || records.Count == 0)
                return BadRequest("Список записей о продажах пуст.");

            var monthly = records.GroupBy(r => r.Month).OrderBy(g => g.Key).Select(g =>
            {
                decimal rev = 0, cost = 0, loss = 0;
                const decimal growth = 1.15m;
                foreach (var r in g)
                {
                    rev += r.Quantity * r.SalePriceRub;
                    cost += r.Quantity * r.PurchasePriceForeign * r.CurrencyRateAtPurchase;
                    loss += (r.CurrencyRateAtPurchase * growth - r.CurrencyRateAtPurchase)
                            * r.Quantity * r.PurchasePriceForeign;
                }
                return new MonthRow { Month = g.Key, Revenue = rev, Cost = cost, Loss = loss, Profit = rev - cost - loss };
            }).ToList();

            var report = new ReportState
            {
                TotalRevenue = monthly.Sum(m => m.Revenue),
                TotalCost = monthly.Sum(m => m.Cost),
                TotalLoss = monthly.Sum(m => m.Loss),
                TotalProfit = monthly.Sum(m => m.Profit),
                Monthly = monthly
            };

            await FetchChartAsync(report, monthly);

            _history.Add(report);
            return Ok(new
            {
                reportIndex = _history.Count - 1,
                message = "Отчёт создан. Используйте GET /api/Analytics/report/{index} для просмотра."
            });
        }

        [HttpGet("report/{index}")]
        public IActionResult Report(int index)
        {
            if (index < 0 || index >= _history.Count) return NotFound("Отчёт не найден.");
            var r = _history[index];

            bool extSvg = r.ChartSvg.Length > 0;
            bool extRaster = r.ChartBase64.Length > 0;
            string fallback = BuildSvg(r.Monthly);

            string chartBlock = extSvg
                ? $"<div class='chart-svg'>{r.ChartSvg}</div>"
                : extRaster
                    ? $"<img class='chart-img' src='data:{r.ChartMime};base64,{r.ChartBase64}' alt='График прибыли' />"
                    : $"<div class='chart-svg'>{fallback}</div>";

            string download = extSvg
                ? $"<a class='btn' download='chart.svg' href='data:image/svg+xml;utf8,{Uri.EscapeDataString(r.ChartSvg)}'>⬇ Скачать SVG</a>"
                : extRaster
                    ? $"<a class='btn' download='chart.png' href='data:{r.ChartMime};base64,{r.ChartBase64}'>⬇ Скачать PNG</a>"
                    : $"<a class='btn' download='chart.svg' href='data:image/svg+xml;utf8,{Uri.EscapeDataString(fallback)}'>⬇ Скачать SVG</a>";

            string note = r.Note.Length > 0
                ? $"<div class='note'>⚠ {System.Net.WebUtility.HtmlEncode(r.Note)}</div>" : "";

            var rows = new StringBuilder();
            foreach (var m in r.Monthly)
            {
                decimal margin = m.Revenue > 0 ? m.Profit / m.Revenue * 100 : 0;
                rows.Append($@"<tr><td class='mono'>{m.Month}</td><td>{m.Revenue:N0} ₽</td><td>{m.Cost:N0} ₽</td>
                    <td class='loss'>−{m.Loss:N0} ₽</td><td class='profit'>{m.Profit:N0} ₽</td>
                    <td><span class='pill'>{margin:0.0}%</span></td></tr>");
            }

            string html = $@"<!DOCTYPE html>
<html lang='ru'><head><meta charset='utf-8'/><meta name='viewport' content='width=device-width,initial-scale=1'/>
<title>MarketInsight · Отчёт #{index}</title>
<style>
:root{{--ink:#0b1220;--panel:#111a2e;--panel2:#0e1626;--line:#1e293b;--text:#e2e8f0;--muted:#94a3b8;--dim:#64748b;--cyan:#22d3ee;--indigo:#6366f1;--green:#34d399;--red:#f87171}}
*{{box-sizing:border-box}}html,body{{margin:0}}
body{{font-family:'Segoe UI',system-ui,Arial,sans-serif;color:var(--text);min-height:100vh;padding:34px 20px 60px;
background:radial-gradient(900px 480px at 12% -8%,rgba(99,102,241,.20),transparent 60%),radial-gradient(800px 420px at 92% 4%,rgba(34,211,238,.14),transparent 60%),var(--ink)}}
::-webkit-scrollbar{{width:10px}}::-webkit-scrollbar-track{{background:var(--panel2)}}
::-webkit-scrollbar-thumb{{background:#27364f;border-radius:8px}}::-webkit-scrollbar-thumb:hover{{background:var(--indigo)}}
.wrap{{max-width:1080px;margin:0 auto}}
header{{display:flex;flex-wrap:wrap;gap:14px;align-items:center;justify-content:space-between;margin-bottom:22px}}
h1{{font-size:26px;margin:0}}h1 .idx{{color:var(--cyan)}}
.sub{{color:var(--muted);font-size:13px;margin-top:6px}}
.badge{{font-size:12px;padding:7px 12px;border-radius:999px;border:1px solid var(--line);background:linear-gradient(135deg,rgba(99,102,241,.18),rgba(34,211,238,.12))}}
.kpis{{display:grid;grid-template-columns:repeat(4,1fr);gap:14px;margin-bottom:18px}}
.kpi{{background:linear-gradient(180deg,var(--panel),var(--panel2));border:1px solid var(--line);border-radius:14px;padding:16px;position:relative;overflow:hidden;transition:transform .18s,border-color .18s}}
.kpi:hover{{transform:translateY(-3px);border-color:#31435f}}
.kpi::before{{content:'';position:absolute;inset:0 auto 0 0;width:4px;background:var(--acc)}}
.kpi .lbl{{color:var(--muted);font-size:12.5px;text-transform:uppercase;letter-spacing:.6px}}
.kpi .val{{font-size:24px;font-weight:700;margin-top:8px;color:var(--acc)}}
.kpi .hint{{color:var(--dim);font-size:12px;margin-top:6px}}
.panel{{background:linear-gradient(180deg,var(--panel),var(--panel2));border:1px solid var(--line);border-radius:16px;padding:20px;margin-bottom:18px}}
.panel h2{{margin:0 0 4px;font-size:17px}}
.legend{{display:flex;gap:16px;flex-wrap:wrap;color:var(--muted);font-size:12.5px;margin:8px 0 14px}}
.legend i{{display:inline-block;width:12px;height:12px;border-radius:3px;margin-right:6px;vertical-align:-2px}}
.chart-img{{width:100%;border-radius:12px;border:1px solid var(--line);background:#fff}}
.chart-svg svg{{width:100%;height:auto;display:block}}
.note{{margin-top:12px;padding:10px 14px;border-radius:10px;font-size:13px;background:rgba(251,191,36,.10);border:1px solid rgba(251,191,36,.35);color:#fde68a}}
.diag{{margin-top:10px;font-size:12px;color:var(--dim);font-family:Consolas,monospace;word-break:break-all}}
.toolbar{{display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap;margin-top:14px}}
.btn{{display:inline-block;padding:9px 16px;border-radius:10px;text-decoration:none;font-size:13.5px;font-weight:600;color:#0b1220;background:linear-gradient(135deg,var(--cyan),#67e8f9);transition:filter .15s,transform .15s}}
.btn:hover{{filter:brightness(1.08);transform:translateY(-1px)}}
.src{{color:var(--dim);font-size:12.5px}}
table{{width:100%;border-collapse:collapse;font-size:14px}}
th{{text-align:left;color:var(--muted);font-weight:600;font-size:12px;text-transform:uppercase;letter-spacing:.6px;padding:10px 12px;border-bottom:1px solid var(--line)}}
td{{padding:11px 12px;border-bottom:1px solid #16233a}}
tr:hover td{{background:rgba(99,102,241,.07)}}
.mono{{font-family:Consolas,monospace;color:var(--muted)}}
.loss{{color:var(--red)}}.profit{{color:var(--green);font-weight:600}}
.pill{{background:rgba(52,211,153,.12);color:var(--green);border:1px solid rgba(52,211,153,.3);padding:3px 9px;border-radius:999px;font-size:12px}}
footer{{color:var(--dim);font-size:12px;margin-top:8px;text-align:center}}
@media(max-width:860px){{.kpis{{grid-template-columns:repeat(2,1fr)}}}}
@media(max-width:520px){{.kpis{{grid-template-columns:1fr}}body{{padding:20px 12px 40px}}}}
</style></head><body><div class='wrap'>
<header><div><h1>MarketInsight Analytics · отчёт <span class='idx'>#{index}</span></h1>
<div class='sub'>Сформирован {r.CreatedAt:dd.MM.yyyy HH:mm} · период: {r.Monthly.First().Month} — {r.Monthly.Last().Month}</div></div>
<span class='badge'>{r.Source}</span></header>
<div class='kpis'>
<div class='kpi' style='--acc:var(--indigo)'><div class='lbl'>Общая выручка</div><div class='val'>{r.TotalRevenue:N0} ₽</div><div class='hint'>все продажи за период</div></div>
<div class='kpi' style='--acc:var(--muted)'><div class='lbl'>Себестоимость</div><div class='val'>{r.TotalCost:N0} ₽</div><div class='hint'>закупка по курсу покупки</div></div>
<div class='kpi' style='--acc:var(--red)'><div class='lbl'>Валютные потери</div><div class='val'>−{r.TotalLoss:N0} ₽</div><div class='hint'>рост курса +15%</div></div>
<div class='kpi' style='--acc:var(--green)'><div class='lbl'>Реальная прибыль</div><div class='val'>{r.TotalProfit:N0} ₽</div><div class='hint'>выручка − себестоимость − потери</div></div>
</div>
<div class='panel'><h2>График динамики прибыли</h2>
<div class='legend'><span><i style='background:var(--indigo)'></i>Выручка по месяцам</span><span><i style='background:var(--cyan)'></i>Реальная прибыль</span><span><i style='background:var(--red)'></i>Валютные потери (в таблице)</span></div>
{chartBlock}{note}
<div class='diag'>Диагностика: {System.Net.WebUtility.HtmlEncode(r.Diag)}</div>
<div class='toolbar'>{download}<span class='src'>Источник графика: {r.Source}</span></div></div>
<div class='panel'><h2>Помесячная детализация</h2>
<table><thead><tr><th>Месяц</th><th>Выручка</th><th>Себестоимость</th><th>Валютные потери</th><th>Прибыль</th><th>Маржа</th></tr></thead>
<tbody>{rows}</tbody></table></div>
<footer>MarketInsight Analytics · основной API :7270 → внешний ChartAPI :7271 · ASP.NET Core</footer>
</div></body></html>";

            return Content(html, "text/html; charset=utf-8");
        }

        // ---- Получение графика из ВНЕШНЕГО ChartAPI ----
        private async Task FetchChartAsync(ReportState report, List<MonthRow> monthly)
        {
            var jsonUrl = _cfg["ChartApi:Url"] ?? "https://localhost:7271/api/chart/generate";
            var imageUrl = _cfg["ChartApi:ImageUrl"]
                ?? (jsonUrl.EndsWith("/generate")
                    ? jsonUrl.Substring(0, jsonUrl.Length - "/generate".Length) + "/generate-image"
                    : jsonUrl);

            var payload = JsonSerializer.Serialize(new
            {
                Title = "Динамика реальной прибыли",
                Data = monthly.Select(m => new { Month = m.Month, Value = m.Profit }).ToList()
            });

            var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(25);
            var diag = new StringBuilder();

            // Путь 1: сырые байты картинки
            try
            {
                using var c1 = new StringContent(payload, Encoding.UTF8, "application/json");
                var resp = await client.PostAsync(imageUrl, c1);
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                diag.Append($"[image] HTTP {(int)resp.StatusCode}, {bytes.Length} байт");
                if (resp.IsSuccessStatusCode && bytes.Length > 0)
                {
                    var (kind, mime) = Sniff(bytes);
                    diag.Append($", формат {kind}");
                    if (kind == "svg")
                    {
                        report.ChartSvg = Encoding.UTF8.GetString(bytes);
                        report.Source = "Внешний ChartAPI · WebApplication2 :7271 (SVG)";
                        report.Diag = diag.ToString();
                        return;
                    }
                    if (kind != "unknown")
                    {
                        report.ChartBase64 = Convert.ToBase64String(bytes);
                        report.ChartMime = mime;
                        report.Source = $"Внешний ChartAPI · WebApplication2 :7271 ({kind.ToUpper()})";
                        report.Diag = diag.ToString();
                        return;
                    }
                }
            }
            catch (Exception ex) { diag.Append($"[image] ошибка: {ex.Message}"); }

            // Путь 2: JSON base64
            try
            {
                using var c2 = new StringContent(payload, Encoding.UTF8, "application/json");
                var resp = await client.PostAsync(jsonUrl, c2);
                var body = await resp.Content.ReadAsStringAsync();
                diag.Append($" | [json] HTTP {(int)resp.StatusCode}");
                if (resp.IsSuccessStatusCode)
                {
                    string? b64 = null;
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                        foreach (var p in doc.RootElement.EnumerateObject())
                            if (p.Name.Equals("chartBase64", StringComparison.OrdinalIgnoreCase)
                                && p.Value.ValueKind == JsonValueKind.String)
                            { b64 = p.Value.GetString(); break; }

                    if (!string.IsNullOrWhiteSpace(b64))
                    {
                        b64 = b64.Trim();
                        diag.Append($", префикс {b64.Substring(0, Math.Min(10, b64.Length))}…");
                        var bytes = Convert.FromBase64String(b64);
                        var (kind, mime) = Sniff(bytes);
                        if (kind == "unknown")
                        {
                            var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 64)).Trim();
                            if (head.StartsWith("iVBOR") || head.StartsWith("/9j/"))
                            {
                                bytes = Convert.FromBase64String(head);
                                (kind, mime) = Sniff(bytes);
                            }
                        }
                        if (kind == "svg")
                        {
                            report.ChartSvg = Encoding.UTF8.GetString(bytes);
                            report.Source = "Внешний ChartAPI · WebApplication2 :7271 (SVG)";
                            report.Diag = diag.ToString();
                            return;
                        }
                        if (kind != "unknown")
                        {
                            report.ChartBase64 = Convert.ToBase64String(bytes);
                            report.ChartMime = mime;
                            report.Source = $"Внешний ChartAPI · WebApplication2 :7271 ({kind.ToUpper()})";
                            report.Diag = diag.ToString();
                            return;
                        }
                    }
                }
            }
            catch (Exception ex) { diag.Append($" [json] ошибка: {ex.Message}"); }

            report.Source = "Резервный SVG · встроенный рендер";
            report.Note = "Внешний ChartAPI не отдал распознаваемую картинку — показан резервный график по тем же данным.";
            report.Diag = diag.ToString();
        }

        private static (string kind, string mime) Sniff(byte[] b)
        {
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50) return ("png", "image/png");
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return ("jpeg", "image/jpeg");
            if (b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D) return ("bmp", "image/bmp");
            if (b.Length > 6 && b[0] == 0x47 && b[1] == 0x49) return ("gif", "image/gif");
            var head = Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 300)).TrimStart();
            if (head.StartsWith("<svg") || head.StartsWith("<?xml")) return ("svg", "image/svg+xml");
            return ("unknown", "");
        }

        // ---- Резервный SVG ----
        private static string BuildSvg(List<MonthRow> m)
        {
            const int W = 960, H = 400, L = 78, R = 24, T = 34, B = 56;
            var inv = CultureInfo.InvariantCulture;
            if (m.Count == 0) m = new List<MonthRow> { new MonthRow { Month = "—" } };
            double maxV = (double)m.Max(x => Math.Max(x.Revenue, x.Profit));
            double minV = Math.Min(0, (double)m.Min(x => x.Profit));
            double yMax = maxV * 1.12, yMin = minV * 1.15;
            if (yMax <= yMin) yMax = yMin + 1;
            double Y(double v) => T + (yMax - v) / (yMax - yMin) * (H - T - B);
            double X(int i) => m.Count == 1 ? L + (W - L - R) / 2.0 : L + i * (W - L - R) / (double)(m.Count - 1);

            var sb = new StringBuilder();
            sb.Append($"<svg viewBox='0 0 {W} {H}' xmlns='http://www.w3.org/2000/svg'>");
            sb.Append("<defs><linearGradient id='ga' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='#22d3ee' stop-opacity='0.35'/><stop offset='1' stop-color='#22d3ee' stop-opacity='0.02'/></linearGradient><linearGradient id='gb' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='#6366f1' stop-opacity='0.75'/><stop offset='1' stop-color='#6366f1' stop-opacity='0.25'/></linearGradient></defs>");
            for (int g = 0; g <= 4; g++)
            {
                double v = yMin + (yMax - yMin) * g / 4.0, y = Y(v);
                sb.Append($"<line x1='{L}' y1='{y.ToString(inv)}' x2='{W - R}' y2='{y.ToString(inv)}' stroke='#1e293b'/>");
                sb.Append($"<text x='{L - 10}' y='{(y + 4).ToString(inv)}' text-anchor='end' font-size='12' fill='#64748b'>{(v / 1000).ToString("0", inv)}k</text>");
            }
            sb.Append($"<line x1='{L}' y1='{Y(0).ToString(inv)}' x2='{W - R}' y2='{Y(0).ToString(inv)}' stroke='#334155' stroke-width='1.5'/>");
            double step = m.Count > 1 ? (W - L - R) / (double)(m.Count - 1) : (W - L - R);
            double bw = Math.Min(46, step * 0.4);
            for (int i = 0; i < m.Count; i++)
            {
                double x = X(i), yRev = Y((double)m[i].Revenue), y0 = Y(0);
                sb.Append($"<rect x='{(x - bw / 2).ToString(inv)}' y='{yRev.ToString(inv)}' width='{bw.ToString(inv)}' height='{Math.Max(0, y0 - yRev).ToString(inv)}' rx='4' fill='url(#gb)'/>");
            }
            var line = new StringBuilder(); var area = new StringBuilder();
            area.Append($"M {X(0).ToString(inv)} {Y(0).ToString(inv)} ");
            for (int i = 0; i < m.Count; i++)
            {
                line.Append((i == 0 ? "M " : " L ") + X(i).ToString(inv) + " " + Y((double)m[i].Profit).ToString(inv) + " ");
                area.Append("L " + X(i).ToString(inv) + " " + Y((double)m[i].Profit).ToString(inv) + " ");
            }
            area.Append($"L {X(m.Count - 1).ToString(inv)} {Y(0).ToString(inv)} Z");
            sb.Append($"<path d='{area}' fill='url(#ga)'/>");
            sb.Append($"<path d='{line}' fill='none' stroke='#22d3ee' stroke-width='3' stroke-linejoin='round' stroke-linecap='round'/>");
            for (int i = 0; i < m.Count; i++)
            {
                double x = X(i), y = Y((double)m[i].Profit);
                sb.Append($"<circle cx='{x.ToString(inv)}' cy='{y.ToString(inv)}' r='5.5' fill='#0b1220' stroke='#22d3ee' stroke-width='3'/>");
                sb.Append($"<text x='{x.ToString(inv)}' y='{(y - 14).ToString(inv)}' text-anchor='middle' font-size='12.5' font-weight='600' fill='#e2e8f0'>{m[i].Profit.ToString("N0", inv)}</text>");
                sb.Append($"<text x='{x.ToString(inv)}' y='{H - 22}' text-anchor='middle' font-size='12.5' fill='#94a3b8'>{m[i].Month}</text>");
            }
            sb.Append("</svg>");
            return sb.ToString();
        }
    }
}
