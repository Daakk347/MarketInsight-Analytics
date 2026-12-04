namespace WebApplication2.Models
{
    public class ChartResponse
    {
        public string ChartBase64 { get; set; } = "";
        public string MimeType { get; set; } = "image/png";
        public int Width { get; set; }
        public int Height { get; set; }
    }
}