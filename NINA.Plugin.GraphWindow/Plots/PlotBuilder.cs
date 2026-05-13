using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using System.Collections.Generic;

namespace NINA.Plugin.GraphWindow.Plots {

    /// Builds OxyPlot PlotModels for the 2-D graph modes (line / row-mean / col-mean / heatmap).
    public static class PlotBuilder {

        public static PlotModel Line(double[] values, string title = "Line profile") {
            var model = NewBaseModel(title, "Position along line", "Pixel value");
            var series = new LineSeries { StrokeThickness = 1.2 };
            for (int i = 0; i < values.Length; i++) series.Points.Add(new DataPoint(i, values[i]));
            model.Series.Add(series);
            return model;
        }

        public static PlotModel RowMean(double[] values) {
            var model = NewBaseModel("Row mean (box)", "Row (Y)", "Mean pixel value");
            var series = new LineSeries { StrokeThickness = 1.2 };
            for (int i = 0; i < values.Length; i++) series.Points.Add(new DataPoint(i, values[i]));
            model.Series.Add(series);
            return model;
        }

        public static PlotModel ColumnMean(double[] values) {
            var model = NewBaseModel("Column mean (box)", "Column (X)", "Mean pixel value");
            var series = new LineSeries { StrokeThickness = 1.2 };
            for (int i = 0; i < values.Length; i++) series.Points.Add(new DataPoint(i, values[i]));
            model.Series.Add(series);
            return model;
        }

        public static PlotModel Heatmap(ushort[,] box) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);
            var data = new double[bw, bh];
            ushort min = ushort.MaxValue, max = 0;
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    var v = box[y, x];
                    data[x, y] = v;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            }
            var model = NewBaseModel("Heatmap (box)", "Column (X)", "Row (Y)");
            model.Axes.Add(new LinearColorAxis {
                Position = AxisPosition.Right,
                Palette = OxyPalettes.Viridis(256),
                Minimum = min,
                Maximum = max == min ? min + 1 : max
            });
            var hm = new HeatMapSeries {
                X0 = 0, X1 = bw - 1,
                Y0 = 0, Y1 = bh - 1,
                Data = data,
                Interpolate = false
            };
            model.Series.Add(hm);
            return model;
        }

        private static PlotModel NewBaseModel(string title, string xLabel, string yLabel) {
            var model = new PlotModel {
                Title = title,
                PlotAreaBorderThickness = new OxyThickness(1),
                TitleFontSize = 12
            };
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = xLabel });
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = yLabel });
            return model;
        }
    }
}
