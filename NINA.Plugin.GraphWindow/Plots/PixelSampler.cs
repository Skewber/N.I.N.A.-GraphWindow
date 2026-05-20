using System;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.GraphWindow.Plots {

    /// Pulls pixel values out of a raw mono 16-bit image buffer. The buffer is the
    /// FlatArray exposed by NINA's IImageData (row-major, width * height ushorts).
    public static class PixelSampler {

        public static double[] LineProfile(ushort[] flat, int width, int height,
                                           double x0, double y0, double x1, double y1) {
            double dx = x1 - x0;
            double dy = y1 - y0;
            int steps = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy));
            if (steps < 1) steps = 1;
            var result = new double[steps + 1];
            for (int i = 0; i <= steps; i++) {
                double t = (double)i / steps;
                int xi = (int)Math.Round(x0 + dx * t);
                int yi = (int)Math.Round(y0 + dy * t);
                result[i] = SampleSafe(flat, width, height, xi, yi);
            }
            return result;
        }

        public static ushort[,] BoxRegion(ushort[] flat, int width, int height,
                                          int x0, int y0, int x1, int y1) {
            NormalizeBox(ref x0, ref y0, ref x1, ref y1, width, height);
            int bw = x1 - x0 + 1;
            int bh = y1 - y0 + 1;
            var region = new ushort[bh, bw];
            for (int yy = 0; yy < bh; yy++) {
                int row = (y0 + yy) * width;
                for (int xx = 0; xx < bw; xx++) {
                    region[yy, xx] = flat[row + (x0 + xx)];
                }
            }
            return region;
        }

        /// Collapse a box along the column axis (one output per row). Each row's pixels
        /// are optionally sigma-clipped before the chosen aggregate is applied.
        public static double[] CollapseRows(ushort[,] box, CollapseMethod method,
                                            bool useSigmaClipping, double sigma) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);
            var result = new double[bh];
            var row = new double[bw];
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) row[x] = box[y, x];
                result[y] = AggregateWithOptionalClip(row, method, useSigmaClipping, sigma);
            }
            return result;
        }

        /// Collapse a box along the row axis (one output per column).
        public static double[] CollapseColumns(ushort[,] box, CollapseMethod method,
                                               bool useSigmaClipping, double sigma) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);
            var result = new double[bw];
            var col = new double[bh];
            for (int x = 0; x < bw; x++) {
                for (int y = 0; y < bh; y++) col[y] = box[y, x];
                result[x] = AggregateWithOptionalClip(col, method, useSigmaClipping, sigma);
            }
            return result;
        }

        // Legacy wrappers; still used by anyone that wants the plain mean.
        public static double[] RowMean(ushort[,] box) =>
            CollapseRows(box, CollapseMethod.Mean, false, 0);

        public static double[] ColumnMean(ushort[,] box) =>
            CollapseColumns(box, CollapseMethod.Mean, false, 0);

        private static double AggregateWithOptionalClip(double[] values, CollapseMethod method,
                                                        bool useSigmaClipping, double sigma) {
            if (values.Length == 0) return 0;
            IList<double> sample = useSigmaClipping && sigma > 0
                ? SigmaClip(values, sigma)
                : values;
            return Aggregate(sample, method);
        }

        private static double Aggregate(IList<double> values, CollapseMethod method) {
            if (values.Count == 0) return 0;
            switch (method) {
                case CollapseMethod.Mean: return values.Average();
                case CollapseMethod.Median: return Median(values);
                case CollapseMethod.StdDeviation: return Std(values);
                case CollapseMethod.Max: return values.Max();
                case CollapseMethod.Min: return values.Min();
                default: return values.Average();
            }
        }

        private static double Median(IList<double> values) {
            var sorted = values.OrderBy(v => v).ToArray();
            int n = sorted.Length;
            return n % 2 == 0 ? (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0 : sorted[n / 2];
        }

        private static double Std(IList<double> values) {
            if (values.Count < 2) return 0;
            double mean = values.Average();
            double sumSq = 0;
            foreach (var v in values) {
                double d = v - mean;
                sumSq += d * d;
            }
            return Math.Sqrt(sumSq / values.Count);
        }

        // Iterative sigma clipping: re-compute mean and std on the surviving set until
        // no further values are rejected (or after a small iteration cap). Returns the
        // unclipped input if std collapses to zero — nothing useful to clip.
        private static double[] SigmaClip(double[] values, double sigma, int maxIters = 8) {
            if (values.Length == 0) return values;
            var keep = new List<double>(values);
            for (int iter = 0; iter < maxIters; iter++) {
                double mean = keep.Average();
                double std = Std(keep);
                if (std < 1e-9) break;
                int before = keep.Count;
                keep = keep.Where(v => Math.Abs(v - mean) <= sigma * std).ToList();
                if (keep.Count == before) break;
                if (keep.Count == 0) return Array.Empty<double>();
            }
            return keep.ToArray();
        }

        private static double SampleSafe(ushort[] flat, int width, int height, int x, int y) {
            if (x < 0 || y < 0 || x >= width || y >= height) return 0;
            return flat[y * width + x];
        }

        private static void NormalizeBox(ref int x0, ref int y0, ref int x1, ref int y1,
                                         int width, int height) {
            if (x1 < x0) (x0, x1) = (x1, x0);
            if (y1 < y0) (y0, y1) = (y1, y0);
            x0 = Math.Max(0, Math.Min(width - 1, x0));
            x1 = Math.Max(0, Math.Min(width - 1, x1));
            y0 = Math.Max(0, Math.Min(height - 1, y0));
            y1 = Math.Max(0, Math.Min(height - 1, y1));
        }
    }
}
