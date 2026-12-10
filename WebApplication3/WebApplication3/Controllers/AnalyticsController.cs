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
        private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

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
            public string Source = "", Note = "", Diag = "", Format = "";
            public List<MonthRow> Monthly { get; set; } = new();
            public List<SalesRecordInput> Records { get; set; } = new();
            public DateTime CreatedAt { get; set; } = DateTime.Now;
        }

        private static readonly List<ReportState> History = new();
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
                Monthly = monthly,
                Records = records
            };

            await FetchChartAsync(report, monthly);
            History.Add(report);

            return Ok(new
            {
                reportIndex = History.Count - 1,
                message = "Отчёт создан. Используйте GET /api/Analytics/report/{index} для просмотра."
            });
        }

        [HttpGet("report/{index}")]
        public IActionResult Report(int index)
        {
            if (index < 0 || index >= History.Count) return NotFound("Отчёт не найден.");
            var r = History[index];

            const decimal growth = 1.15m;
            var dataJson = JsonSerializer.Serialize(new
            {
                months = r.Monthly.Select(m => new
                {
                    month = m.Month,
                    revenue = m.Revenue,
                    cost = m.Cost,
                    loss = m.Loss,
                    profit = m.Profit,
                    margin = m.Revenue > 0 ? Math.Round(m.Profit / m.Revenue * 100, 1) : 0
                }),
                records = r.Records.Select(x => new
                {
                    month = x.Month,
                    product = x.ProductName,
                    category = x.Category,
                    quantity = x.Quantity,
                    salePrice = x.SalePriceRub,
                    purchaseForeign = x.PurchasePriceForeign,
                    rate = x.CurrencyRateAtPurchase,
                    revenue = x.Quantity * x.SalePriceRub,
                    cost = x.Quantity * x.PurchasePriceForeign * x.CurrencyRateAtPurchase,
                    loss = (x.CurrencyRateAtPurchase * growth - x.CurrencyRateAtPurchase) * x.Quantity * x.PurchasePriceForeign,
                    profit = x.Quantity * x.SalePriceRub
                             - x.Quantity * x.PurchasePriceForeign * x.CurrencyRateAtPurchase
                             - (x.CurrencyRateAtPurchase * growth - x.CurrencyRateAtPurchase) * x.Quantity * x.PurchasePriceForeign
                }),
                totals = new { revenue = r.TotalRevenue, cost = r.TotalCost, loss = r.TotalLoss, profit = r.TotalProfit },
                image = new { mime = r.ChartMime, base64 = r.ChartBase64, svg = r.ChartSvg, format = r.Format }
            });

            string extPanel = r.ChartSvg.Length > 0
                ? "<div class='ext-frame ext-svg'>" + r.ChartSvg + "</div>"
                : r.ChartBase64.Length > 0
                    ? "<div class='ext-frame'><img id='extImg' alt='График внешнего ChartAPI' src='data:" + r.ChartMime + ";base64," + r.ChartBase64 + "' /></div>"
                    : "<div class='ext-frame ext-empty'>Внешний ChartAPI не вернул изображение — данные доступны в интерактивном графике ниже.</div>";

            string extToolbar = r.ChartBase64.Length > 0 || r.ChartSvg.Length > 0
                ? "<div class='toolbar'><span class='tb-left'><button class='btn' id='dlPng'>⬇ Скачать PNG</button><button class='btn ghost' id='dlRaw'>⬇ Исходник (" + (r.Format.Length > 0 ? r.Format.ToUpper() : "SVG") + ")</button></span><span class='src'>Источник: " + r.Source + "</span></div>"
                : "<div class='toolbar'><span class='src'>Источник: " + r.Source + "</span></div>";

            string note = r.Note.Length > 0
                ? "<div class='note'>⚠ " + System.Net.WebUtility.HtmlEncode(r.Note) + "</div>"
                : "";

            string html = $$"""
<!DOCTYPE html>
<html lang='ru'>
<head>
<meta charset='utf-8'/>
<meta name='viewport' content='width=device-width,initial-scale=1'/>
<title>MarketInsight · Отчёт #{{index}}</title>
<style>
:root{
  --ink:#070d1a; --surface:#0e1626; --surface2:#111a2e; --overlay:#16233a; --line:#1e293b;
  --text:#e2e8f0; --muted:#94a3b8; --dim:#64748b;
  --dom:#6366f1; --acc:#22d3ee; --lime:#a3e635; --amber:#fbbf24; --magenta:#f472b6;
  --ok:#34d399; --warn:#fbbf24; --bad:#f87171; --info:#38bdf8;
}
*{ box-sizing:border-box }
html,body{ margin:0 }
body{
  font-family:'Segoe UI',system-ui,Arial,sans-serif; color:var(--text); min-height:100vh;
  padding:30px 20px 70px; position:relative;
  background:
    radial-gradient(1100px 520px at 10% -10%, rgba(99,102,241,.22), transparent 62%),
    radial-gradient(900px 460px at 92% 2%, rgba(34,211,238,.16), transparent 60%),
    radial-gradient(760px 520px at 55% 112%, rgba(244,114,182,.10), transparent 62%),
    linear-gradient(180deg,#0b1220,var(--ink));
}
body::before{
  content:''; position:fixed; inset:0; pointer-events:none; opacity:.05; mix-blend-mode:overlay;
  background-image:url("data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='140' height='140'><filter id='n'><feTurbulence type='fractalNoise' baseFrequency='0.9' numOctaves='2'/></filter><rect width='140' height='140' filter='url(%23n)' opacity='0.6'/></svg>");
}
::-webkit-scrollbar{ width:11px; height:11px }
::-webkit-scrollbar-track{ background:var(--surface) }
::-webkit-scrollbar-thumb{ background:linear-gradient(180deg,var(--dom),var(--acc)); border-radius:9px; border:2px solid var(--surface) }
::-webkit-scrollbar-thumb:hover{ background:linear-gradient(180deg,var(--acc),var(--magenta)) }
*{ scrollbar-width:thin; scrollbar-color:var(--dom) var(--surface) }
.wrap{ max-width:1240px; margin:0 auto; position:relative }
header{ display:flex; flex-wrap:wrap; gap:16px; align-items:flex-end; justify-content:space-between; margin-bottom:24px; animation:rise .6s ease both }
h1{ font-size:28px; margin:0; letter-spacing:.2px }
h1 .idx{ color:var(--acc) }
.sub{ color:var(--muted); font-size:13px; margin-top:7px }
.badges{ display:flex; gap:8px; flex-wrap:wrap }
.badge{ font-size:12px; padding:7px 13px; border-radius:999px; border:1px solid var(--line); background:linear-gradient(135deg,rgba(99,102,241,.20),rgba(34,211,238,.14)); color:var(--text) }
.badge.fmt{ background:linear-gradient(135deg,rgba(163,230,53,.16),rgba(251,191,36,.12)); border-color:rgba(163,230,53,.35) }
.kpis{ display:grid; grid-template-columns:repeat(4,1fr); gap:14px; margin-bottom:20px }
.kpi{ background:linear-gradient(180deg,var(--surface2),var(--surface)); border:1px solid var(--line); border-radius:16px; padding:17px 16px 15px; position:relative; overflow:hidden; transition:transform .18s ease,border-color .18s ease,box-shadow .18s ease; animation:rise .6s ease both }
.kpi:nth-child(1){ animation-delay:.05s }
.kpi:nth-child(2){ animation-delay:.10s }
.kpi:nth-child(3){ animation-delay:.15s }
.kpi:nth-child(4){ animation-delay:.20s }
.kpi:hover{ transform:translateY(-4px); border-color:#31435f; box-shadow:0 14px 34px -18px rgba(99,102,241,.55) }
.kpi::before{ content:''; position:absolute; inset:0 auto 0 0; width:4px; background:var(--kc) }
.kpi::after{ content:''; position:absolute; right:-30px; top:-30px; width:110px; height:110px; border-radius:50%; background:radial-gradient(circle,var(--kc),transparent 70%); opacity:.14 }
.kpi .lbl{ color:var(--muted); font-size:12px; text-transform:uppercase; letter-spacing:.7px }
.kpi .val{ font-size:25px; font-weight:700; margin-top:9px; color:var(--kc) }
.kpi .hint{ color:var(--dim); font-size:12px; margin-top:7px }
.panel{ background:linear-gradient(180deg,var(--surface2),var(--surface)); border:1px solid var(--line); border-radius:18px; padding:22px; margin-bottom:20px; animation:rise .7s ease both }
.panel h2{ margin:0 0 6px; font-size:18px }
.panel .desc{ color:var(--muted); font-size:13px; margin:0 0 14px }
.ext-frame{ background:#fff; border-radius:14px; border:1px solid var(--line); padding:10px; overflow:auto; max-height:520px }
.ext-frame img{ width:100%; display:block; border-radius:8px }
.ext-frame.ext-svg svg{ width:100%; height:auto; display:block }
.ext-empty{ background:var(--overlay); color:var(--muted); padding:26px; text-align:center; font-size:14px }
.diag{ margin-top:12px; font-size:12px; color:var(--dim); font-family:Consolas,monospace; word-break:break-all; background:var(--overlay); border:1px dashed var(--line); border-radius:10px; padding:9px 12px }
.note{ margin-top:12px; padding:11px 14px; border-radius:10px; font-size:13px; background:rgba(251,191,36,.10); border:1px solid rgba(251,191,36,.35); color:#fde68a }
.toolbar{ display:flex; justify-content:space-between; align-items:center; gap:12px; flex-wrap:wrap; margin-top:14px }
.tb-left{ display:flex; gap:10px; flex-wrap:wrap }
.btn{ display:inline-flex; align-items:center; gap:7px; padding:9px 16px; border-radius:11px; text-decoration:none; font-size:13.5px; font-weight:600; color:#06121f; background:linear-gradient(135deg,var(--acc),#67e8f9); border:none; cursor:pointer; transition:filter .15s,transform .15s; font-family:inherit }
.btn:hover{ filter:brightness(1.1); transform:translateY(-1px) }
.btn:active{ transform:translateY(0) }
.btn.ghost{ background:transparent; color:var(--text); border:1px solid var(--line) }
.btn.ghost:hover{ border-color:var(--acc); color:var(--acc) }
.btn.warm{ background:linear-gradient(135deg,var(--amber),#fde68a) }
.btn:focus-visible, select:focus-visible, input:focus-visible{ outline:2px solid var(--acc); outline-offset:2px }
.src{ color:var(--dim); font-size:12.5px }
.controls{ display:grid; grid-template-columns:repeat(auto-fit,minmax(150px,1fr)); gap:12px; background:var(--overlay); border:1px solid var(--line); border-radius:14px; padding:14px; margin-bottom:16px }
.ctl{ display:flex; flex-direction:column; gap:6px }
.ctl label{ font-size:11.5px; color:var(--muted); text-transform:uppercase; letter-spacing:.6px }
.ctl select{ width:100%; background:var(--surface); color:var(--text); border:1px solid var(--line); border-radius:9px; padding:7px 8px; font-family:inherit; font-size:13px }
.ctl input[type=range]{ width:100%; accent-color:var(--acc) }
.ctl .row{ display:flex; align-items:center; gap:8px; font-size:13px; color:var(--text) }
.ctl input[type=checkbox]{ width:16px; height:16px; accent-color:var(--kc,var(--acc)); cursor:pointer }
.ctl output{ font-size:12px; color:var(--acc); font-family:Consolas,monospace }
.chart-box{ position:relative; background:#0b1220; border:1px solid var(--line); border-radius:14px; padding:10px; overflow:hidden }
.chart-box canvas{ width:100%; display:block; cursor:crosshair }
.tip{ position:absolute; pointer-events:none; background:rgba(14,22,38,.96); border:1px solid var(--acc); border-radius:10px; padding:9px 12px; font-size:12.5px; line-height:1.55; color:var(--text); box-shadow:0 10px 30px -12px rgba(34,211,238,.5); opacity:0; transition:opacity .12s; white-space:nowrap; z-index:5 }
.tip b{ color:var(--acc) }
.legend{ display:flex; gap:14px; flex-wrap:wrap; margin:12px 2px 0; font-size:12.5px; color:var(--muted) }
.legend span{ display:inline-flex; align-items:center; gap:7px }
.legend i{ width:12px; height:12px; border-radius:3px; display:inline-block }
.legend .off{ opacity:.35; text-decoration:line-through }
.table-wrap{ overflow:auto; max-height:440px; border:1px solid var(--line); border-radius:12px }
table{ width:100%; border-collapse:collapse; font-size:13.5px; min-width:640px }
table.wide{ min-width:1180px }
th{ position:sticky; top:0; background:var(--overlay); text-align:left; color:var(--muted); font-weight:600; font-size:11.5px; text-transform:uppercase; letter-spacing:.6px; padding:11px 13px; border-bottom:1px solid var(--line); cursor:pointer; user-select:none; white-space:nowrap; z-index:2 }
th:hover{ color:var(--acc) }
th .arrow{ color:var(--acc) }
td{ padding:10px 13px; border-bottom:1px solid #16233a; white-space:nowrap }
tbody tr{ transition:background .12s }
tbody tr:hover td{ background:rgba(99,102,241,.08) }
.mono{ font-family:Consolas,monospace; color:var(--muted) }
.loss{ color:var(--bad) }
.profit{ color:var(--ok); font-weight:600 }
.pill{ background:rgba(52,211,153,.12); color:var(--ok); border:1px solid rgba(52,211,153,.3); padding:3px 10px; border-radius:999px; font-size:12px }
.pill.low{ background:rgba(251,191,36,.12); color:var(--warn); border-color:rgba(251,191,36,.35) }
.tag{ background:rgba(56,189,248,.12); color:var(--info); border:1px solid rgba(56,189,248,.3); padding:3px 9px; border-radius:999px; font-size:12px }
footer{ color:var(--dim); font-size:12px; margin-top:10px; text-align:center }
@keyframes rise{ from{ opacity:0; transform:translateY(14px) } to{ opacity:1; transform:none } }
@media (max-width:900px){
  .kpis{ grid-template-columns:repeat(2,1fr) }
}
@media (max-width:540px){
  .kpis{ grid-template-columns:1fr }
  body{ padding:20px 12px 50px }
  h1{ font-size:22px }
}
</style>
</head>
<body>
<div class='wrap'>
  <header>
    <div>
      <h1>MarketInsight Analytics · отчёт <span class='idx'>#{{index}}</span></h1>
      <div class='sub'>Сформирован {{r.CreatedAt.ToString("dd.MM.yyyy HH:mm", Ru)}} · период: {{(r.Monthly.Count > 0 ? r.Monthly.First().Month + " — " + r.Monthly.Last().Month : "—")}} · записей: {{r.Records.Count}}</div>
    </div>
    <div class='badges'>
      <span class='badge'>{{r.Source}}</span>
      <span class='badge fmt'>формат: {{(r.Format.Length > 0 ? r.Format.ToUpper() : "INTERNAL")}}</span>
    </div>
  </header>

  <div class='kpis'>
    <div class='kpi' style='--kc:var(--dom)'><div class='lbl'>Общая выручка</div><div class='val'>{{r.TotalRevenue.ToString("N0", Ru)}} ₽</div><div class='hint'>все продажи за период</div></div>
    <div class='kpi' style='--kc:var(--muted)'><div class='lbl'>Себестоимость</div><div class='val'>{{r.TotalCost.ToString("N0", Ru)}} ₽</div><div class='hint'>закупка по курсу покупки</div></div>
    <div class='kpi' style='--kc:var(--bad)'><div class='lbl'>Валютные потери</div><div class='val'>−{{r.TotalLoss.ToString("N0", Ru)}} ₽</div><div class='hint'>рост курса +15%</div></div>
    <div class='kpi' style='--kc:var(--ok)'><div class='lbl'>Реальная прибыль</div><div class='val'>{{r.TotalProfit.ToString("N0", Ru)}} ₽</div><div class='hint'>выручка − себестоимость − потери</div></div>
  </div>

  <div class='panel'>
    <h2>Официальный график внешнего ChartAPI</h2>
    <p class='desc'>Изображение получено сервером напрямую из внешнего сервиса визуализации и встроено в отчёт без изменений.</p>
    {{extPanel}}
    <div class='diag'>Диагностика: {{r.Diag}}</div>
    {{note}}
    {{extToolbar}}
  </div>

  <div class='panel'>
    <h2>Интерактивный исследователь данных</h2>
    <p class='desc'>Те же месяцы, что ушли во внешний ChartAPI. Наведите курсор на график для деталей; все переключатели применяются мгновенно.</p>
    <div class='controls'>
      <div class='ctl'><label for='cType'>Тип графика</label>
        <select id='cType'><option value='line'>Линии</option><option value='area'>Области</option><option value='bars'>Столбцы</option></select></div>
      <div class='ctl'><label>Серии</label>
        <div class='row'><input type='checkbox' id='sRev' checked style='--kc:var(--dom)'> Выручка</div>
        <div class='row'><input type='checkbox' id='sCost' style='--kc:var(--muted)'> Себестоимость</div>
        <div class='row'><input type='checkbox' id='sLoss' style='--kc:var(--bad)'> Потери</div>
        <div class='row'><input type='checkbox' id='sProfit' checked style='--kc:var(--acc)'> Прибыль</div></div>
      <div class='ctl'><label for='cWidth'>Толщина линии</label><input type='range' id='cWidth' min='1' max='6' step='0.5' value='3'><output id='oWidth'>3</output></div>
      <div class='ctl'><label for='cPoint'>Радиус точек</label><input type='range' id='cPoint' min='0' max='9' step='1' value='5'><output id='oPoint'>5</output></div>
      <div class='ctl'><label>Оформление</label>
        <div class='row'><input type='checkbox' id='cGrid' checked> Сетка</div>
        <div class='row'><input type='checkbox' id='cLabels' checked> Подписи значений</div>
        <div class='row'><input type='checkbox' id='cSmooth' checked> Сглаживание</div></div>
      <div class='ctl'><label for='cAccent'>Акцент прибыли</label>
        <select id='cAccent'><option value='#22d3ee'>Электрик-циан</option><option value='#a3e635'>Кислотный лайм</option><option value='#fbbf24'>Янтарь</option><option value='#f472b6'>Магента</option></select></div>
      <div class='ctl'><label>Действия</label>
        <div class='row' style='flex-wrap:wrap'>
          <button class='btn ghost' id='bReplay'>▶ Анимация</button>
          <button class='btn ghost' id='bReset'>⟲ Сброс</button>
        </div>
        <div class='row' style='flex-wrap:wrap'>
          <button class='btn' id='bPng'>PNG</button>
          <button class='btn warm' id='bSvg'>SVG</button>
          <button class='btn ghost' id='bCsv'>CSV</button>
        </div></div>
    </div>
    <div class='chart-box' id='chartBox'>
      <canvas id='cv' height='420'></canvas>
      <div class='tip' id='tip'></div>
    </div>
    <div class='legend' id='legend'></div>
  </div>

  <div class='panel'>
    <h2>Помесячная детализация</h2>
    <p class='desc'>Нажмите на заголовок столбца для сортировки.</p>
    <div class='table-wrap'>
      <table id='tbl'>
        <thead><tr>
          <th data-k='month'>Месяц <span class='arrow'></span></th>
          <th data-k='revenue'>Выручка <span class='arrow'></span></th>
          <th data-k='cost'>Себестоимость <span class='arrow'></span></th>
          <th data-k='loss'>Валютные потери <span class='arrow'></span></th>
          <th data-k='profit'>Прибыль <span class='arrow'></span></th>
          <th data-k='margin'>Маржа <span class='arrow'></span></th>
        </tr></thead>
        <tbody id='tbody'></tbody>
      </table>
    </div>
  </div>

  <div class='panel'>
    <h2>Исходные записи · все атрибуты</h2>
    <p class='desc'>Каждая отправленная запись со всеми полями запроса и посчитанными по ней метриками. Горизонтальная прокрутка — колесом или полосой ниже; сортировка по клику на заголовок.</p>
    <div class='table-wrap'>
      <table id='rtbl' class='wide'>
        <thead><tr>
          <th data-k='month'>Месяц <span class='arrow'></span></th>
          <th data-k='product'>Товар <span class='arrow'></span></th>
          <th data-k='category'>Категория <span class='arrow'></span></th>
          <th data-k='quantity'>Кол-во <span class='arrow'></span></th>
          <th data-k='salePrice'>Цена продажи, ₽ <span class='arrow'></span></th>
          <th data-k='purchaseForeign'>Цена закупки, вал. <span class='arrow'></span></th>
          <th data-k='rate'>Курс покупки <span class='arrow'></span></th>
          <th data-k='revenue'>Выручка, ₽ <span class='arrow'></span></th>
          <th data-k='cost'>Себестоимость, ₽ <span class='arrow'></span></th>
          <th data-k='loss'>Потери, ₽ <span class='arrow'></span></th>
          <th data-k='profit'>Прибыль, ₽ <span class='arrow'></span></th>
        </tr></thead>
        <tbody id='rtbody'></tbody>
      </table>
    </div>
  </div>

  <footer>MarketInsight Analytics · основной API → внешний ChartAPI · ASP.NET Core</footer>
</div>

<script>
(function(){
  'use strict';
  var DATA = {{dataJson}};
  var nf = new Intl.NumberFormat('ru-RU');
  var nf2 = new Intl.NumberFormat('ru-RU', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  function money(v){ return nf.format(Math.round(v)) + ' ₽'; }
  var SERIES = [
    { id:'sRev',    key:'revenue', name:'Выручка',         color:'#6366f1' },
    { id:'sCost',   key:'cost',    name:'Себестоимость',   color:'#94a3b8' },
    { id:'sLoss',   key:'loss',    name:'Валютные потери', color:'#f87171' },
    { id:'sProfit', key:'profit',  name:'Реальная прибыль',color:'#22d3ee' }
  ];
  var state = { type:'line', width:3, point:5, grid:true, labels:true, smooth:true, accent:'#22d3ee', progress:1, hover:-1 };
  var cv = document.getElementById('cv');
  var ctx = cv.getContext('2d');
  var box = document.getElementById('chartBox');
  var tip = document.getElementById('tip');
  var raf = 0;
  var W = 0, H = 420;
  var DPR = Math.min(window.devicePixelRatio || 1, 2);
  var PAD = { l:76, r:26, t:30, b:52 };

  function visible(){
    var out = [];
    for (var i = 0; i < SERIES.length; i++){
      var s = SERIES[i];
      var el = document.getElementById(s.id);
      if (el && el.checked){
        out.push({ key:s.key, name:s.name, color: s.key === 'profit' ? state.accent : s.color });
      }
    }
    return out;
  }

  function resize(){
    W = Math.max(320, box.clientWidth - 20);
    cv.width = Math.round(W * DPR);
    cv.height = Math.round(H * DPR);
    cv.style.width = W + 'px';
    cv.style.height = H + 'px';
    ctx.setTransform(DPR, 0, 0, DPR, 0, 0);
    draw();
  }

  function bounds(vis){
    var maxV = 0, minV = 0;
    for (var i = 0; i < DATA.months.length; i++){
      var m = DATA.months[i];
      for (var j = 0; j < vis.length; j++){
        var v = m[vis[j].key];
        if (v > maxV) maxV = v;
        if (v < minV) minV = v;
      }
    }
    if (maxV <= minV) maxV = minV + 1;
    return { max: maxV * 1.14, min: minV * 1.14 };
  }

  function xPos(i, n){
    var inner = W - PAD.l - PAD.r;
    return n === 1 ? PAD.l + inner / 2 : PAD.l + i * inner / (n - 1);
  }
  function yPos(v, b){
    return PAD.t + (b.max - v) / (b.max - b.min) * (H - PAD.t - PAD.b);
  }

  function pathFor(pts, smooth){
    if (!pts.length) return '';
    var d = 'M ' + pts[0][0] + ' ' + pts[0][1];
    if (smooth && pts.length > 2){
      for (var i = 0; i < pts.length - 1; i++){
        var p0 = pts[i === 0 ? 0 : i - 1], p1 = pts[i], p2 = pts[i + 1], p3 = pts[i + 2 < pts.length ? i + 2 : i + 1];
        var c1x = p1[0] + (p2[0] - p0[0]) / 6, c1y = p1[1] + (p2[1] - p0[1]) / 6;
        var c2x = p2[0] - (p3[0] - p1[0]) / 6, c2y = p2[1] - (p3[1] - p1[1]) / 6;
        d += ' C ' + c1x + ' ' + c1y + ', ' + c2x + ' ' + c2y + ', ' + p2[0] + ' ' + p2[1];
      }
    } else {
      for (var j = 1; j < pts.length; j++) d += ' L ' + pts[j][0] + ' ' + pts[j][1];
    }
    return d;
  }

  function draw(){
    var vis = visible();
    var n = DATA.months.length;
    var b = bounds(vis.length ? vis : SERIES);
    var p = state.progress;
    ctx.clearRect(0, 0, W, H);

    var bg = ctx.createLinearGradient(0, 0, 0, H);
    bg.addColorStop(0, 'rgba(99,102,241,0.07)');
    bg.addColorStop(1, 'rgba(11,18,32,0)');
    ctx.fillStyle = bg;
    ctx.fillRect(0, 0, W, H);

    ctx.font = '12px Segoe UI, Arial';
    if (state.grid){
      for (var g = 0; g <= 4; g++){
        var gv = b.min + (b.max - b.min) * g / 4;
        var gy = yPos(gv, b);
        ctx.strokeStyle = '#1e293b'; ctx.lineWidth = 1;
        ctx.beginPath(); ctx.moveTo(PAD.l, gy); ctx.lineTo(W - PAD.r, gy); ctx.stroke();
        ctx.fillStyle = '#64748b'; ctx.textAlign = 'right';
        ctx.fillText(nf.format(Math.round(gv / 1000)) + 'k', PAD.l - 10, gy + 4);
      }
    }
    var y0 = yPos(0, b);
    ctx.strokeStyle = '#334155'; ctx.lineWidth = 1.5;
    ctx.beginPath(); ctx.moveTo(PAD.l, y0); ctx.lineTo(W - PAD.r, y0); ctx.stroke();

    ctx.textAlign = 'center'; ctx.fillStyle = '#94a3b8';
    for (var i = 0; i < n; i++) ctx.fillText(DATA.months[i].month, xPos(i, n), H - 20);

    if (state.hover >= 0 && state.hover < n){
      var hx = xPos(state.hover, n);
      ctx.strokeStyle = 'rgba(34,211,238,0.35)'; ctx.lineWidth = 1;
      ctx.setLineDash([4, 4]);
      ctx.beginPath(); ctx.moveTo(hx, PAD.t); ctx.lineTo(hx, H - PAD.b); ctx.stroke();
      ctx.setLineDash([]);
    }

    if (!vis.length){
      ctx.fillStyle = '#64748b'; ctx.font = '14px Segoe UI, Arial';
      ctx.fillText('Включите хотя бы одну серию', W / 2, H / 2);
      renderLegend(vis);
      return;
    }

    if (state.type === 'bars'){
      var step = n > 1 ? (W - PAD.l - PAD.r) / (n - 1) : (W - PAD.l - PAD.r);
      var group = Math.min(step * 0.72, 120);
      var bw = group / vis.length;
      for (var bi = 0; bi < n; bi++){
        var m = DATA.months[bi];
        var cx = xPos(bi, n);
        for (var si = 0; si < vis.length; si++){
          var s = vis[si];
          var v = m[s.key] * p;
          var y = yPos(v, b);
          var x = cx - group / 2 + si * bw;
          var h = Math.max(0, y0 - y);
          var grad = ctx.createLinearGradient(0, y, 0, y0);
          grad.addColorStop(0, s.color);
          grad.addColorStop(1, s.color + '33');
          ctx.fillStyle = grad;
          ctx.beginPath();
          if (ctx.roundRect) ctx.roundRect(x + 1, y, Math.max(2, bw - 2), h, 4); else ctx.rect(x + 1, y, Math.max(2, bw - 2), h);
          ctx.fill();
          if (state.labels && p > 0.98){
            ctx.fillStyle = '#e2e8f0'; ctx.font = '11px Segoe UI, Arial';
            ctx.fillText(nf.format(Math.round(m[s.key])), x + bw / 2, y - 6);
          }
        }
      }
    } else {
      for (var li = 0; li < vis.length; li++){
        var ls = vis[li];
        var pts = [];
        for (var pi = 0; pi < n; pi++) pts.push([xPos(pi, n), yPos(DATA.months[pi][ls.key] * p, b)]);
        var d = pathFor(pts, state.smooth);
        if (state.type === 'area' && pts.length){
          var area = d + ' L ' + pts[pts.length - 1][0] + ' ' + y0 + ' L ' + pts[0][0] + ' ' + y0 + ' Z';
          var ag = ctx.createLinearGradient(0, PAD.t, 0, y0);
          ag.addColorStop(0, ls.color + '59');
          ag.addColorStop(1, ls.color + '05');
          ctx.fillStyle = ag;
          ctx.fill(new Path2D(area));
        }
        ctx.strokeStyle = ls.color;
        ctx.lineWidth = state.width;
        ctx.lineJoin = 'round'; ctx.lineCap = 'round';
        ctx.stroke(new Path2D(d));
        for (var qi = 0; qi < pts.length; qi++){
          var pt = pts[qi];
          if (state.point > 0){
            ctx.beginPath();
            ctx.arc(pt[0], pt[1], state.point, 0, Math.PI * 2);
            ctx.fillStyle = '#0b1220'; ctx.fill();
            ctx.strokeStyle = ls.color; ctx.lineWidth = Math.max(2, state.width - 0.5); ctx.stroke();
          }
          if (state.labels && p > 0.98){
            ctx.fillStyle = '#e2e8f0'; ctx.font = '600 12px Segoe UI, Arial';
            ctx.fillText(nf.format(Math.round(DATA.months[qi][ls.key])), pt[0], pt[1] - state.point - 9);
          }
        }
      }
    }
    renderLegend(vis);
  }

  function renderLegend(vis){
    var el = document.getElementById('legend');
    var out = [];
    for (var i = 0; i < SERIES.length; i++){
      var s = SERIES[i];
      var on = false;
      for (var j = 0; j < vis.length; j++) if (vis[j].key === s.key) on = true;
      var c = s.key === 'profit' ? state.accent : s.color;
      out.push('<span class="' + (on ? '' : 'off') + '"><i style="background:' + c + '"></i>' + s.name + '</span>');
    }
    el.innerHTML = out.join('');
  }

  function animate(){
    cancelAnimationFrame(raf);
    var t0 = performance.now(), dur = 900;
    function tick(t){
      var k = Math.min(1, (t - t0) / dur);
      state.progress = 1 - Math.pow(1 - k, 3);
      draw();
      if (k < 1) raf = requestAnimationFrame(tick);
    }
    raf = requestAnimationFrame(tick);
  }

  function svgExport(){
    var vis = visible();
    var n = DATA.months.length;
    var b = bounds(vis.length ? vis : SERIES);
    var out = [];
    out.push("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 " + W + " " + H + "' font-family='Segoe UI, Arial'>");
    out.push("<rect width='" + W + "' height='" + H + "' fill='#0b1220'/>");
    if (state.grid){
      for (var g = 0; g <= 4; g++){
        var gv = b.min + (b.max - b.min) * g / 4, gy = yPos(gv, b);
        out.push("<line x1='" + PAD.l + "' y1='" + gy + "' x2='" + (W - PAD.r) + "' y2='" + gy + "' stroke='#1e293b'/>");
        out.push("<text x='" + (PAD.l - 10) + "' y='" + (gy + 4) + "' text-anchor='end' font-size='12' fill='#64748b'>" + nf.format(Math.round(gv / 1000)) + "k</text>");
      }
    }
    var y0 = yPos(0, b);
    out.push("<line x1='" + PAD.l + "' y1='" + y0 + "' x2='" + (W - PAD.r) + "' y2='" + y0 + "' stroke='#334155' stroke-width='1.5'/>");
    for (var i = 0; i < n; i++){
      out.push("<text x='" + xPos(i, n) + "' y='" + (H - 20) + "' text-anchor='middle' font-size='12' fill='#94a3b8'>" + DATA.months[i].month + "</text>");
    }
    if (state.type === 'bars'){
      var step = n > 1 ? (W - PAD.l - PAD.r) / (n - 1) : (W - PAD.l - PAD.r);
      var group = Math.min(step * 0.72, 120), bw = group / Math.max(1, vis.length);
      for (var bi = 0; bi < n; bi++){
        var m = DATA.months[bi];
        var cx = xPos(bi, n);
        for (var si = 0; si < vis.length; si++){
          var s = vis[si];
          var y = yPos(m[s.key], b);
          var x = cx - group / 2 + si * bw;
          out.push("<rect x='" + (x + 1) + "' y='" + y + "' width='" + Math.max(2, bw - 2) + "' height='" + Math.max(0, y0 - y) + "' rx='4' fill='" + s.color + "' opacity='0.85'/>");
          if (state.labels) out.push("<text x='" + (x + bw / 2) + "' y='" + (y - 6) + "' text-anchor='middle' font-size='11' fill='#e2e8f0'>" + nf.format(Math.round(m[s.key])) + "</text>");
        }
      }
    } else {
      for (var li = 0; li < vis.length; li++){
        var ls = vis[li];
        var pts = [];
        for (var pi = 0; pi < n; pi++) pts.push([xPos(pi, n), yPos(DATA.months[pi][ls.key], b)]);
        var d = pathFor(pts, state.smooth);
        if (state.type === 'area' && pts.length){
          out.push("<path d='" + d + " L " + pts[pts.length - 1][0] + " " + y0 + " L " + pts[0][0] + " " + y0 + " Z' fill='" + ls.color + "' opacity='0.22'/>");
        }
        out.push("<path d='" + d + "' fill='none' stroke='" + ls.color + "' stroke-width='" + state.width + "' stroke-linejoin='round' stroke-linecap='round'/>");
        for (var qi = 0; qi < pts.length; qi++){
          var pt = pts[qi];
          if (state.point > 0) out.push("<circle cx='" + pt[0] + "' cy='" + pt[1] + "' r='" + state.point + "' fill='#0b1220' stroke='" + ls.color + "' stroke-width='2'/>");
          if (state.labels) out.push("<text x='" + pt[0] + "' y='" + (pt[1] - state.point - 9) + "' text-anchor='middle' font-size='12' font-weight='600' fill='#e2e8f0'>" + nf.format(Math.round(DATA.months[qi][ls.key])) + "</text>");
        }
      }
    }
    out.push("</svg>");
    return out.join('');
  }

  function download(name, href){
    var a = document.createElement('a');
    a.href = href; a.download = name;
    document.body.appendChild(a); a.click(); a.remove();
  }

  cv.addEventListener('mousemove', function(e){
    var rect = cv.getBoundingClientRect();
    var x = e.clientX - rect.left;
    var n = DATA.months.length;
    var best = -1, bd = 1e9;
    for (var i = 0; i < n; i++){
      var d = Math.abs(xPos(i, n) - x);
      if (d < bd){ bd = d; best = i; }
    }
    state.hover = best;
    draw();
    if (best >= 0 && bd < 60){
      var m = DATA.months[best];
      tip.innerHTML = '<b>' + m.month + '</b><br>Выручка: ' + money(m.revenue) +
        '<br>Себестоимость: ' + money(m.cost) +
        '<br>Потери: −' + money(m.loss) +
        '<br>Прибыль: ' + money(m.profit) +
        '<br>Маржа: ' + nf.format(m.margin) + '%';
      tip.style.opacity = 1;
      var tx = Math.min(W - 190, Math.max(6, xPos(best, n) + 14));
      tip.style.left = tx + 'px';
      tip.style.top = '14px';
    } else {
      tip.style.opacity = 0;
    }
  });
  cv.addEventListener('mouseleave', function(){
    state.hover = -1; tip.style.opacity = 0; draw();
  });

  function bind(id, fn){
    var el = document.getElementById(id);
    el.addEventListener('input', fn);
    el.addEventListener('change', fn);
  }
  bind('cType', function(e){ state.type = e.target.value; draw(); });
  bind('cWidth', function(e){ state.width = parseFloat(e.target.value); document.getElementById('oWidth').textContent = e.target.value; draw(); });
  bind('cPoint', function(e){ state.point = parseInt(e.target.value, 10); document.getElementById('oPoint').textContent = e.target.value; draw(); });
  bind('cGrid', function(e){ state.grid = e.target.checked; draw(); });
  bind('cLabels', function(e){ state.labels = e.target.checked; draw(); });
  bind('cSmooth', function(e){ state.smooth = e.target.checked; draw(); });
  bind('cAccent', function(e){
    state.accent = e.target.value;
    document.documentElement.style.setProperty('--acc', state.accent);
    draw();
  });
  ['sRev','sCost','sLoss','sProfit'].forEach(function(id){ bind(id, function(){ draw(); }); });

  document.getElementById('bReplay').addEventListener('click', animate);
  document.getElementById('bReset').addEventListener('click', function(){
    state.type = 'line'; state.width = 3; state.point = 5;
    state.grid = true; state.labels = true; state.smooth = true; state.accent = '#22d3ee';
    document.getElementById('cType').value = 'line';
    document.getElementById('cWidth').value = 3; document.getElementById('oWidth').textContent = '3';
    document.getElementById('cPoint').value = 5; document.getElementById('oPoint').textContent = '5';
    document.getElementById('cGrid').checked = true;
    document.getElementById('cLabels').checked = true;
    document.getElementById('cSmooth').checked = true;
    document.getElementById('cAccent').value = '#22d3ee';
    document.getElementById('sRev').checked = true;
    document.getElementById('sCost').checked = false;
    document.getElementById('sLoss').checked = false;
    document.getElementById('sProfit').checked = true;
    document.documentElement.style.setProperty('--acc', '#22d3ee');
    animate();
  });
  document.getElementById('bPng').addEventListener('click', function(){
    var keep = state.progress; state.progress = 1; draw();
    download('marketinsight-explorer.png', cv.toDataURL('image/png'));
    state.progress = keep; draw();
  });
  document.getElementById('bSvg').addEventListener('click', function(){
    download('marketinsight-explorer.svg', 'data:image/svg+xml;utf8,' + encodeURIComponent(svgExport()));
  });
  document.getElementById('bCsv').addEventListener('click', function(){
    var rows = [['month','product','category','quantity','salePriceRub','purchasePriceForeign','currencyRateAtPurchase','revenue','cost','loss','profit']];
    for (var i = 0; i < DATA.records.length; i++){
      var x = DATA.records[i];
      rows.push([x.month, x.product, x.category, x.quantity, x.salePrice, x.purchaseForeign, x.rate, x.revenue, x.cost, x.loss, x.profit]);
    }
    var csv = rows.map(function(r){ return r.join(';'); }).join('\n');
    download('marketinsight-records.csv', 'data:text/csv;charset=utf-8,' + encodeURIComponent('\ufeff' + csv));
  });

  var dlPng = document.getElementById('dlPng');
  if (dlPng){
    dlPng.addEventListener('click', function(){
      if (DATA.image.svg){
        download('marketinsight-chart.svg', 'data:image/svg+xml;utf8,' + encodeURIComponent(DATA.image.svg));
        return;
      }
      if (!DATA.image.base64) return;
      var img = new Image();
      img.onload = function(){
        var c = document.createElement('canvas');
        c.width = img.naturalWidth || 800; c.height = img.naturalHeight || 400;
        var cx = c.getContext('2d');
        cx.fillStyle = '#ffffff'; cx.fillRect(0, 0, c.width, c.height);
        cx.drawImage(img, 0, 0);
        try { download('marketinsight-chart.png', c.toDataURL('image/png')); }
        catch (err) { download('marketinsight-chart.' + (DATA.image.format || 'png'), 'data:' + DATA.image.mime + ';base64,' + DATA.image.base64); }
      };
      img.onerror = function(){
        download('marketinsight-chart.' + (DATA.image.format || 'png'), 'data:' + DATA.image.mime + ';base64,' + DATA.image.base64);
      };
      img.src = 'data:' + DATA.image.mime + ';base64,' + DATA.image.base64;
    });
  }
  var dlRaw = document.getElementById('dlRaw');
  if (dlRaw){
    dlRaw.addEventListener('click', function(){
      if (DATA.image.svg){
        download('marketinsight-chart.svg', 'data:image/svg+xml;utf8,' + encodeURIComponent(DATA.image.svg));
      } else if (DATA.image.base64){
        download('marketinsight-chart.' + (DATA.image.format || 'png'), 'data:' + DATA.image.mime + ';base64,' + DATA.image.base64);
      }
    });
  }

  function makeSortable(tableId, bodyId, getRows, renderRow){
    var sortKey = null, sortDir = 1;
    var table = document.getElementById(tableId);
    function render(){
      var rows = getRows().slice();
      if (sortKey){
        rows.sort(function(a, b){
          var va = a[sortKey], vb = b[sortKey];
          if (typeof va === 'string') return String(va).localeCompare(String(vb)) * sortDir;
          return (va - vb) * sortDir;
        });
      }
      var out = [];
      for (var i = 0; i < rows.length; i++) out.push(renderRow(rows[i]));
      document.getElementById(bodyId).innerHTML = out.join('');
      var ths = table.querySelectorAll('th');
      for (var t = 0; t < ths.length; t++){
        ths[t].querySelector('.arrow').textContent = ths[t].dataset.k === sortKey ? (sortDir > 0 ? '↑' : '↓') : '';
      }
    }
    var ths = table.querySelectorAll('th');
    for (var t = 0; t < ths.length; t++){
      ths[t].addEventListener('click', function(){
        var k = this.dataset.k;
        if (sortKey === k) sortDir = -sortDir; else { sortKey = k; sortDir = 1; }
        render();
      });
    }
    render();
  }

  makeSortable('tbl', 'tbody', function(){ return DATA.months; }, function(m){
    var low = m.margin < 38;
    return '<tr><td class="mono">' + m.month + '</td><td>' + money(m.revenue) + '</td><td>' + money(m.cost) +
      '</td><td class="loss">−' + money(m.loss) + '</td><td class="profit">' + money(m.profit) +
      '</td><td><span class="pill' + (low ? ' low' : '') + '">' + nf.format(m.margin) + '%</span></td></tr>';
  });

  makeSortable('rtbl', 'rtbody', function(){ return DATA.records; }, function(x){
    return '<tr><td class="mono">' + x.month + '</td><td>' + x.product + '</td><td><span class="tag">' + x.category + '</span></td>' +
      '<td>' + nf.format(x.quantity) + '</td><td>' + nf2.format(x.salePrice) + '</td><td>' + nf2.format(x.purchaseForeign) + '</td>' +
      '<td>' + nf2.format(x.rate) + '</td><td>' + money(x.revenue) + '</td><td>' + money(x.cost) +
      '</td><td class="loss">−' + money(x.loss) + '</td><td class="profit">' + money(x.profit) + '</td></tr>';
  });

  if (window.ResizeObserver){
    new ResizeObserver(function(){ resize(); }).observe(box);
  } else {
    window.addEventListener('resize', resize);
  }
  resize();
  animate();
})();
</script>
</body>
</html>
""";

            return Content(html, "text/html; charset=utf-8");
        }

        private async Task FetchChartAsync(ReportState report, List<MonthRow> monthly)
        {
            var jsonUrl = _cfg["ChartApi:Url"] ?? "https://localhost:7271/api/chart/generate";
            var imageUrl = _cfg["ChartApi:ImageUrl"]
                ?? (jsonUrl.EndsWith("/generate")
                    ? jsonUrl.Substring(0, jsonUrl.Length - "/generate".Length) + "/generate-image"
                    : jsonUrl);

            string hostLabel;
            try
            {
                var u = new Uri(jsonUrl);
                hostLabel = u.IsDefaultPort ? u.Host : u.Host + ":" + u.Port;
            }
            catch { hostLabel = "external"; }

            var payload = JsonSerializer.Serialize(new
            {
                Title = "Динамика реальной прибыли",
                Data = monthly.Select(m => new { Month = m.Month, Value = m.Profit }).ToList()
            });

            var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(25);
            var diag = new StringBuilder();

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
                        report.Format = "svg";
                        report.Source = $"Внешний ChartAPI · {hostLabel} (SVG)";
                        report.Diag = diag.ToString();
                        return;
                    }
                    if (kind != "unknown")
                    {
                        report.ChartBase64 = Convert.ToBase64String(bytes);
                        report.ChartMime = mime;
                        report.Format = kind;
                        report.Source = $"Внешний ChartAPI · {hostLabel} ({kind.ToUpper()})";
                        report.Diag = diag.ToString();
                        return;
                    }
                }
            }
            catch (Exception ex) { diag.Append($"[image] ошибка: {ex.Message}"); }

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
                            if (head.StartsWith("iVBOR") || head.StartsWith("/9j/") || head.StartsWith("Qk0"))
                            {
                                bytes = Convert.FromBase64String(head);
                                (kind, mime) = Sniff(bytes);
                            }
                        }
                        if (kind == "svg")
                        {
                            report.ChartSvg = Encoding.UTF8.GetString(bytes);
                            report.Format = "svg";
                            report.Source = $"Внешний ChartAPI · {hostLabel} (SVG)";
                            report.Diag = diag.ToString();
                            return;
                        }
                        if (kind != "unknown")
                        {
                            report.ChartBase64 = Convert.ToBase64String(bytes);
                            report.ChartMime = mime;
                            report.Format = kind;
                            report.Source = $"Внешний ChartAPI · {hostLabel} ({kind.ToUpper()})";
                            report.Diag = diag.ToString();
                            return;
                        }
                    }
                }
            }
            catch (Exception ex) { diag.Append($" [json] ошибка: {ex.Message}"); }

            report.Source = "Резервный рендер · встроенные данные";
            report.Format = "internal";
            report.Note = "Внешний ChartAPI не отдал распознаваемое изображение — интерактивный график построен по тем же данным.";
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
    }
}
