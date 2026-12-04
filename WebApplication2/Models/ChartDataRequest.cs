namespace WebApplication2.Models
{
    public class ChartDataRequest
    {
        public string Title { get; set; } = "Динамика прибыли";
        public List<MonthData> Data { get; set; } = new();
    }

    public class MonthData
    {
        public string Month { get; set; } = "";
        public decimal Value { get; set; }
    }
}