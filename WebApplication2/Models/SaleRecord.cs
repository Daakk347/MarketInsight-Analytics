using System;

namespace WebApplication2.Models
{
    public class SaleRecord
    {
        public int Id { get; set; }
        public string Month { get; set; } = string.Empty;
        public int MonthIndex { get; set; }
        public string Category { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;

        public decimal SalePrice { get; set; } // Цена продажи (было Price)
        public decimal CostPrice { get; set; } // Себестоимость (закупка)
        public int Quantity { get; set; }
        public decimal Expenses { get; set; } // Расходы (аренда, реклама за этот месяц)

        public DateTime Date { get; set; } = DateTime.Now;
    }
}