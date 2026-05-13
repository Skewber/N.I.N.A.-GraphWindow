using System;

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

        public static double[] RowMean(ushort[,] box) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);
            var means = new double[bh];
            for (int y = 0; y < bh; y++) {
                double s = 0;
                for (int x = 0; x < bw; x++) s += box[y, x];
                means[y] = s / bw;
            }
            return means;
        }

        public static double[] ColumnMean(ushort[,] box) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);
            var means = new double[bw];
            for (int x = 0; x < bw; x++) {
                double s = 0;
                for (int y = 0; y < bh; y++) s += box[y, x];
                means[x] = s / bh;
            }
            return means;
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
