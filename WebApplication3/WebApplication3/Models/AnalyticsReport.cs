using WebApplication3.Services;

namespace WebApplication3.Models
{
    public class AnalyticsReport
    {
        public decimal TotalRevenue { get; set; }
        public decimal TotalCostRub { get; set; }
        public decimal CurrencyImpactLoss { get; set; }
        public decimal RealProfit { get; set; }

        public string ChartBase64 { get; set; } = "";
        public string ChartMimeType { get; set; } = "image/png";
        public string ChartSource { get; set; } = "";
        public string ChartNote { get; set; } = "";

        public List<MonthlyData> Monthly { get; set; } = new();
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }
}