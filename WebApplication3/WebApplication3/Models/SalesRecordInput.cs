namespace WebApplication3.Models
{
    public class SalesRecordInput
    {
        public string Month { get; set; } = "";
        public string ProductName { get; set; } = "";
        public string Category { get; set; } = "";
        public int Quantity { get; set; }
        public decimal SalePriceRub { get; set; }
        public decimal PurchasePriceForeign { get; set; }
        public decimal CurrencyRateAtPurchase { get; set; }
    }
}