using NINA.Plugin.GraphWindow.Plots.Fitting;
using OxyPlot;
using OxyPlot.Annotations;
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

        public static PlotModel Line(double[] values, FitResult fit = null, string title = "Line profile") {
            var model = NewBaseModel(title, "Position along line", "Pixel value");
            model.Series.Add(NewLineSeries(values));
            if (fit != null) AddFitOverlay(model, fit);
            return model;
        }

        private static void AddFitOverlay(PlotModel model, FitResult fit, int axisOffset = 0) {
            // Cyan dashed curve over the raw profile.
            var overlay = new LineSeries {
                Color = OxyColor.FromRgb(0x00, 0xBC, 0xD4),
                StrokeThickness = 1.5,
                LineStyle = LineStyle.Dash
            };
            for (int i = 0; i < fit.FittedX.Length; i++) {
                overlay.Points.Add(new DataPoint(fit.FittedX[i] + axisOffset, fit.FittedY[i]));
            }
            model.Series.Add(overlay);

            // Top-right text annotation showing the fit summary + derived metrics.
            string text = fit.Summary + $"\nR² = {fit.RSquared:0.0000}";
            if (fit.Fwhm.HasValue) text += $"   FWHM = {fit.Fwhm.Value:0.##} px";
            model.Subtitle = $"{fit.Function} fit   ·   " + text.Replace("\n", "   ");
            model.SubtitleColor = OxyColor.FromRgb(0x00, 0xBC, 0xD4);
            model.SubtitleFontSize = 10;
        }

        // axisOffset is the image-coordinate index of values[0] (i.e. the top of the
        // box for row collapses, the left of the box for column collapses) so the X
        // axis reads as actual image pixels rather than 0..N-1. The fit overlay is
        // re-anchored by the same offset for consistency.
        public static PlotModel RowProfile(double[] values, string methodLabel,
                                           int axisOffset = 0, FitResult fit = null) {
            var model = NewBaseModel($"Row {methodLabel.ToLowerInvariant()} (box)",
                                     "Row (Y)", methodLabel);
            model.Series.Add(NewLineSeries(values, axisOffset));
            if (fit != null) AddFitOverlay(model, fit, axisOffset);
            return model;
        }

        public static PlotModel ColumnProfile(double[] values, string methodLabel,
                                              int axisOffset = 0, FitResult fit = null) {
            var model = NewBaseModel($"Column {methodLabel.ToLowerInvariant()} (box)",
                                     "Column (X)", methodLabel);
            model.Series.Add(NewLineSeries(values, axisOffset));
            if (fit != null) AddFitOverlay(model, fit, axisOffset);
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

        // Heatmap of an ePSF model. Values are already peak-normalised (~0..1). Axes are
        // labelled in original-pixel offsets from the centre so they line up with the
        // marginal cuts beside it. Interpolated for a smooth PSF appearance.
        public static PlotModel PsfHeatmap(double[,] model, double halfExtent) {
            int bh = model.GetLength(0);
            int bw = model.GetLength(1);
            var data = new double[bw, bh];
            double min = double.MaxValue, max = double.MinValue;
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    var v = model[y, x];
                    data[x, y] = v;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            }

            var plot = new PlotModel {
                Title = "ePSF model",
                Background = OxyColors.Transparent,
                PlotAreaBorderColor = MutedLine,
                TextColor = Foreground,
                TitleColor = Foreground,
                PlotAreaBorderThickness = new OxyThickness(1),
                TitleFontSize = 12
            };
            var xAxis = NewAxis(AxisPosition.Bottom, "Δx (px)");
            xAxis.Minimum = -halfExtent;
            xAxis.Maximum = halfExtent;
            plot.Axes.Add(xAxis);
            var yAxis = NewAxis(AxisPosition.Left, "Δy (px)");
            yAxis.Minimum = -halfExtent;
            yAxis.Maximum = halfExtent;
            yAxis.StartPosition = 1;
            yAxis.EndPosition = 0;
            plot.Axes.Add(yAxis);
            plot.Axes.Add(new LinearColorAxis {
                Position = AxisPosition.Right,
                Palette = OxyPalettes.Viridis(256),
                Minimum = min,
                Maximum = max <= min ? min + 1 : max,
                TextColor = Foreground,
                TitleColor = Foreground,
                TicklineColor = MutedLine,
                AxislineColor = MutedLine
            });
            plot.Series.Add(new HeatMapSeries {
                X0 = -halfExtent, X1 = halfExtent,
                Y0 = -halfExtent, Y1 = halfExtent,
                Data = data,
                Interpolate = true
            });
            return plot;
        }

        // A marginal cut through the ePSF. When vertical, the position runs along the Y
        // axis and the value along X (a 90°-rotated profile) so it lines up beside the
        // heatmap. The position axis is pinned to ±halfExtent to match the heatmap.
        public static PlotModel PsfProfile(double[] xs, double[] values, FitResult fit,
                                           bool vertical, double halfExtent) {
            var model = vertical
                ? NewBaseModel("Vertical cut", "PSF", "Δy (px)")
                : NewBaseModel("Horizontal cut", "Δx (px)", "PSF");

            // NewBaseModel adds Bottom (Axes[0]) then Left (Axes[1]).
            var posAxis = (LinearAxis)(vertical ? model.Axes[1] : model.Axes[0]);
            posAxis.Minimum = -halfExtent;
            posAxis.Maximum = halfExtent;
            if (vertical) {
                posAxis.StartPosition = 1;
                posAxis.EndPosition = 0;
                // Flop the value axis so the peak points away from the heatmap (to the
                // left), mirroring the horizontal cut above the heatmap.
                var valueAxis = (LinearAxis)model.Axes[0];
                valueAxis.StartPosition = 1;
                valueAxis.EndPosition = 0;
            }

            var series = new LineSeries { Color = Accent, StrokeThickness = 1.2 };
            for (int i = 0; i < xs.Length; i++) {
                series.Points.Add(vertical
                    ? new DataPoint(values[i], xs[i])
                    : new DataPoint(xs[i], values[i]));
            }
            model.Series.Add(series);

            if (fit != null) {
                var overlay = new LineSeries {
                    Color = OxyColor.FromRgb(0x00, 0xBC, 0xD4),
                    StrokeThickness = 1.5,
                    LineStyle = LineStyle.Dash
                };
                for (int i = 0; i < fit.FittedX.Length; i++) {
                    overlay.Points.Add(vertical
                        ? new DataPoint(fit.FittedY[i], fit.FittedX[i])
                        : new DataPoint(fit.FittedX[i], fit.FittedY[i]));
                }
                model.Series.Add(overlay);
                string text = $"{fit.Function}   R² = {fit.RSquared:0.000}";
                if (fit.Fwhm.HasValue) text += $"   FWHM = {fit.Fwhm.Value:0.##} px";
                model.Subtitle = text;
                model.SubtitleColor = OxyColor.FromRgb(0x00, 0xBC, 0xD4);
                model.SubtitleFontSize = 10;
            }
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

        private static LineSeries NewLineSeries(double[] values, int xOffset = 0) {
            var series = new LineSeries {
                Color = Accent,
                StrokeThickness = 1.2
            };
            for (int i = 0; i < values.Length; i++) {
                series.Points.Add(new DataPoint(i + xOffset, values[i]));
            }
            return series;
        }
    }
}
