using Microsoft.AspNetCore.Mvc;
using WebApplication2.Models;
using ScottPlot;

namespace WebApplication2.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ChartController : ControllerBase
    {
        [HttpPost("generate")]
        public IActionResult GenerateChart([FromBody] ChartDataRequest request)
        {
            if (request?.Data == null || request.Data.Count == 0)
                return BadRequest("Данные для графика пусты.");

            byte[] png = RenderPlot(request);

            return Ok(new ChartResponse
            {
                ChartBase64 = Convert.ToBase64String(png),
                MimeType = "image/png",
                Width = 800,
                Height = 400
            });
        }

        [HttpPost("generate-image")]
        public IActionResult GenerateChartImage([FromBody] ChartDataRequest request)
        {
            if (request?.Data == null || request.Data.Count == 0)
                return BadRequest("Данные для графика пусты.");

            return File(RenderPlot(request), "image/png");
        }

        private static byte[] RenderPlot(ChartDataRequest request)
        {
            var plot = new Plot();

            double[] xs = new double[request.Data.Count];
            double[] ys = new double[request.Data.Count];
            string[] labels = new string[request.Data.Count];

            for (int i = 0; i < request.Data.Count; i++)
            {
                xs[i] = i;
                ys[i] = (double)request.Data[i].Value;
                labels[i] = request.Data[i].Month;
            }

            var line = plot.Add.Scatter(xs, ys);
            line.MarkerSize = 10;
            line.LineWidth = 3;
            line.Color = ScottPlot.Color.FromHex("#2196F3");

            var tickGen = new ScottPlot.TickGenerators.NumericManual();
            for (int i = 0; i < labels.Length; i++)
                tickGen.AddMajor(i, labels[i]);
            plot.Axes.Bottom.TickGenerator = tickGen;

            plot.Axes.Left.Label.Text = "Прибыль (руб.)";
            plot.Axes.Bottom.Label.Text = "Месяц";
            plot.Title(request.Title);

            return plot.GetImageBytes(800, 400);
        }
    }
}