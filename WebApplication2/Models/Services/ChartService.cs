using System.IO;
using System.Collections.Generic;
using System.Linq;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.ImageSharp;
using WebApplication2.Models;

namespace WebApplication2.Services
{
    public class ChartService
    {
        private static readonly string[] MonthNames = { "", "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь", "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь" };

        public byte[] GenerateChart(List<SaleRecord> records, int startMonth, int endMonth)
        {
            // 1. Фильтруем записи по выбранному периоду
            var filteredRecords = records
                .Where(r => r.MonthIndex >= startMonth && r.MonthIndex <= endMonth)
                .ToList();

            // 2. Считаем итоговую маржу для заголовка
            decimal totalRevenue = filteredRecords.Sum(r => r.SalePrice * r.Quantity);
            decimal totalCosts = filteredRecords.Sum(r => (r.CostPrice * r.Quantity) + r.Expenses);
            decimal totalMargin = totalRevenue - totalCosts;

            // 3. Создаем модель графика с итоговой маржой в заголовке
            var plotModel = new PlotModel
            {
                Title = $"Финансовый анализ ({MonthNames[startMonth]} - {MonthNames[endMonth]})\nИтоговая маржа: {totalMargin:N0} руб.",
                TitleFontSize = 16,
                TitleFontWeight = FontWeights.Bold,
                Background = OxyColors.White,
                PlotAreaBorderColor = OxyColors.LightGray,
                DefaultFontSize = 14
            };

            // Ось X: Месяцы
            var xAxis = new CategoryAxis
            {
                Position = AxisPosition.Bottom,
                Title = "Месяц",
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineColor = OxyColor.FromArgb(30, 0, 0, 0),
                FontSize = 14
            };

            // Ось Y: Денежные суммы
            var yAxis = new LinearAxis
            {
                Position = AxisPosition.Left,
                Title = "Сумма (руб.)",
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineColor = OxyColor.FromArgb(30, 0, 0, 0),
                MinimumPadding = 0.15, // Отступ снизу, чтобы график не прилипал к краю
                MaximumPadding = 0.15, // Отступ сверху
                FontSize = 14,
                StringFormat = "N0"
            };

            plotModel.Axes.Add(xAxis);
            plotModel.Axes.Add(yAxis);

            // 4. Группируем данные по месяцам для построения линий
            var groupedData = filteredRecords
                .GroupBy(r => new { r.MonthIndex, r.Month })
                .OrderBy(g => g.Key.MonthIndex)
                .Select(g => new
                {
                    MonthName = g.Key.Month,
                    Revenue = g.Sum(r => r.SalePrice * r.Quantity),
                    Cost = g.Sum(r => r.CostPrice * r.Quantity),
                    Expenses = g.Sum(r => r.Expenses)
                })
                .ToList();

            // 5. Создаем три линии
            var revenueSeries = new LineSeries { Title = "Выручка", Color = OxyColors.DodgerBlue, StrokeThickness = 3, MarkerType = MarkerType.Circle, MarkerSize = 6 };
            var costSeries = new LineSeries { Title = "Затраты (Себестоимость + Расходы)", Color = OxyColors.OrangeRed, StrokeThickness = 2, MarkerType = MarkerType.Square, MarkerSize = 5 };
            var marginSeries = new LineSeries { Title = "Чистая прибыль (Маржа)", Color = OxyColors.SeaGreen, StrokeThickness = 3, MarkerType = MarkerType.Diamond, MarkerSize = 6 };

            int index = 0;

            foreach (var item in groupedData)
            {
                decimal totalCost = item.Cost + item.Expenses;
                decimal margin = item.Revenue - totalCost;

                revenueSeries.Points.Add(new DataPoint(index, (double)item.Revenue));
                costSeries.Points.Add(new DataPoint(index, (double)totalCost));
                marginSeries.Points.Add(new DataPoint(index, (double)margin));

                xAxis.Labels.Add(item.MonthName);
                index++;
            }

            plotModel.Series.Add(revenueSeries);
            plotModel.Series.Add(costSeries);
            plotModel.Series.Add(marginSeries);

            // 6. Экспортируем в PNG
            using var stream = new MemoryStream();
            var exporter = new PngExporter(1000, 650, 96);
            exporter.Export(plotModel, stream);

            return stream.ToArray();
        }
    }
}