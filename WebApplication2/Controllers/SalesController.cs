using Microsoft.AspNetCore.Mvc;
using WebApplication2.Models;
using WebApplication2.Services;
using System.Collections.Generic;
using System.IO;
using ClosedXML.Excel;
using System;

namespace WebApplication2.Controllers
{
    [ApiExplorerSettings(IgnoreApi = true)]
    [ApiController]
    public class SalesController : ControllerBase
    {
        private readonly ChartService _chartService;
        private static List<SaleRecord> _records = new List<SaleRecord>();

        private static readonly string[] MonthNames = { "", "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь", "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь" };

        public SalesController(ChartService chartService)
        {
            _chartService = chartService;
        }

            [HttpGet("index")]
        public IActionResult GetHtml()
        {
            var html = "<!DOCTYPE html><html lang='ru'><head><meta charset='utf-8'><title>MarketInsight ChartAPI</title></head><body style='font-family:Segoe UI,Arial;background:#0b1220;color:#e2e8f0;padding:40px'><h1>MarketInsight ChartAPI</h1><p>Сервис работает. Swagger: <a style='color:#22d3ee' href='/swagger'>/swagger</a></p></body></html>";
            return Content(html, "text/html; charset=utf-8");
        }

        [HttpPost("api/sales")]
        public IActionResult Post([FromBody] SaleRecord record)
        {
            record.Id = _records.Count + 1;
            record.MonthIndex = System.Array.FindIndex(MonthNames, m => m.Equals(record.Month, System.StringComparison.OrdinalIgnoreCase));

            if (record.MonthIndex == -1)
                return BadRequest("Некорректное название месяца");

            _records.Add(record);
            return Ok(record);
        }

        [HttpPost("api/sales/upload")]
        public IActionResult UploadExcel(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest("Файл не выбран");

            if (!file.FileName.EndsWith(".xlsx"))
                return BadRequest("Поддерживаются только файлы .xlsx");

            try
            {
                using var stream = new MemoryStream();
                file.CopyTo(stream);
                stream.Position = 0;

                using var workbook = new XLWorkbook(stream);
                var worksheet = workbook.Worksheet(1);

                int row = 2; // Пропускаем заголовки
                int addedCount = 0;

                while (!worksheet.Cell(row, 1).IsEmpty())
                {
                    string monthName = worksheet.Cell(row, 1).GetString().Trim();
                    int monthIndex = System.Array.FindIndex(MonthNames, m => m.Equals(monthName, System.StringComparison.OrdinalIgnoreCase));

                    if (monthIndex == -1)
                        return BadRequest($"Ошибка в строке {row}: Месяц '{monthName}' не распознан. Используйте названия от Января до Декабря.");

                    var record = new SaleRecord
                    {
                        Id = _records.Count + 1,
                        Month = MonthNames[monthIndex],
                        MonthIndex = monthIndex,
                        Category = worksheet.Cell(row, 2).GetString(),
                        ProductName = worksheet.Cell(row, 3).GetString(),
                        SalePrice = worksheet.Cell(row, 4).GetValue<decimal>(),
                        CostPrice = worksheet.Cell(row, 5).GetValue<decimal>(),
                        Quantity = worksheet.Cell(row, 6).GetValue<int>(),
                        Expenses = worksheet.Cell(row, 7).GetValue<decimal>()
                    };

                    _records.Add(record);
                    addedCount++;
                    row++;
                }

                return Ok(new { message = $"Успешно загружено {addedCount} записей!" });
            }
            catch (Exception ex)
            {
                return BadRequest($"Ошибка при чтении файла: {ex.Message}");
            }
        }

        [HttpGet("api/sales/chart")]
        public IActionResult GetChart(int startMonth = 1, int endMonth = 12)
        {
            if (_records.Count == 0) return BadRequest("Нет данных для построения графика");
            if (startMonth > endMonth) return BadRequest("Начальный месяц не может быть позже конечного");

            var imageBytes = _chartService.GenerateChart(_records, startMonth, endMonth);
            return File(imageBytes, "image/png");
        }

        [HttpGet("/")]
        public IActionResult GetHtml()
        {
            Response.Headers.Append("Cache-Control", "no-cache, no-store, must-revalidate");
            Response.Headers.Append("Pragma", "no-cache");
            Response.Headers.Append("Expires", "0");

            var filePath = Path.Combine(Directory.GetCurrentDirectory(), "index.html");
            if (!System.IO.File.Exists(filePath))
                return Content("Ошибка: Файл index.html не найден в корне проекта!");

            return Content(System.IO.File.ReadAllText(filePath), "text/html");
        }
    }
}
