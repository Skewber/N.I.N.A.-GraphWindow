using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace NINA.Plugin.GraphWindow.Plots {

    /// Builds OxyPlot PlotModels for the 2-D graph modes (line / row-mean / col-mean / heatmap).
    /// All models share a dark colour scheme so they sit naturally inside N.I.N.A.'s UI.
    public static class PlotBuilder {

        // Palette tuned to match N.I.N.A.'s default dark theme without being too noisy.
        private static readonly OxyColor Foreground = OxyColor.FromRgb(0xC8, 0xC8, 0xC8);
        private static readonly OxyColor MutedLine  = OxyColor.FromArgb(0x60, 0xC8, 0xC8, 0xC8);
        private static readonly OxyColor SubtleLine = OxyColor.FromArgb(0x20, 0xC8, 0xC8, 0xC8);
        private static readonly OxyColor Accent     = OxyColor.FromRgb(0xFF, 0xC1, 0x07);

        public static PlotModel Line(double[] values, string title = "Line profile") {
            var model = NewBaseModel(title, "Position along line", "Pixel value");
            model.Series.Add(NewLineSeries(values));
            return model;
        }

        public static PlotModel RowProfile(double[] values, string methodLabel) {
            var model = NewBaseModel($"Row {methodLabel.ToLowerInvariant()} (box)",
                                     "Row (Y)", methodLabel);
            model.Series.Add(NewLineSeries(values));
            return model;
        }

        public static PlotModel ColumnProfile(double[] values, string methodLabel) {
            var model = NewBaseModel($"Column {methodLabel.ToLowerInvariant()} (box)",
                                     "Column (X)", methodLabel);
            model.Series.Add(NewLineSeries(values));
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

            var model = new PlotModel {
                Title = "Heatmap (box)",
                Background = OxyColors.Transparent,
                PlotAreaBorderColor = MutedLine,
                TextColor = Foreground,
                TitleColor = Foreground,
                PlotAreaBorderThickness = new OxyThickness(1),
                TitleFontSize = 12
            };
            model.Axes.Add(NewAxis(AxisPosition.Bottom, "Column (X)"));
            // Image rows count downward from the top; flip the Y axis so row 0 sits at the
            // top of the plot instead of the bottom (matches the image orientation).
            var yAxis = NewAxis(AxisPosition.Left, "Row (Y)");
            yAxis.StartPosition = 1;
            yAxis.EndPosition = 0;
            model.Axes.Add(yAxis);
            model.Axes.Add(new LinearColorAxis {
                Position = AxisPosition.Right,
                Palette = OxyPalettes.Viridis(256),
                Minimum = min,
                Maximum = max == min ? min + 1 : max,
                TextColor = Foreground,
                TitleColor = Foreground,
                TicklineColor = MutedLine,
                AxislineColor = MutedLine
            });
            model.Series.Add(new HeatMapSeries {
                X0 = 0, X1 = bw - 1,
                Y0 = 0, Y1 = bh - 1,
                Data = data,
                Interpolate = false
            });
            return model;
        }

        private static PlotModel NewBaseModel(string title, string xLabel, string yLabel) {
            var model = new PlotModel {
                Title = title,
                Background = OxyColors.Transparent,
                PlotAreaBorderColor = MutedLine,
                TextColor = Foreground,
                TitleColor = Foreground,
                PlotAreaBorderThickness = new OxyThickness(1),
                TitleFontSize = 12
            };
            model.Axes.Add(NewAxis(AxisPosition.Bottom, xLabel));
            model.Axes.Add(NewAxis(AxisPosition.Left, yLabel));
            return model;
        }

        private static LinearAxis NewAxis(AxisPosition position, string title) => new LinearAxis {
            Position = position,
            Title = title,
            TextColor = Foreground,
            TitleColor = Foreground,
            TicklineColor = MutedLine,
            AxislineColor = MutedLine,
            MinorTicklineColor = SubtleLine,
            MajorGridlineColor = SubtleLine,
            MinorGridlineColor = SubtleLine,
            MajorGridlineStyle = LineStyle.Solid,
            MinorGridlineStyle = LineStyle.None
        };

        private static LineSeries NewLineSeries(double[] values) {
            var series = new LineSeries {
                Color = Accent,
                StrokeThickness = 1.2
            };
            for (int i = 0; i < values.Length; i++) series.Points.Add(new DataPoint(i, values[i]));
            return series;
        }
    }
}
