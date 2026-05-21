using System;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.GraphWindow.Plots {

    /// Builds an approximate effective-PSF by stacking recentred, peak-normalised star
    /// cutouts onto an oversampled grid and combining them per cell (mean / median / max,
    /// with optional sigma clipping). Sub-pixel recentring uses bilinear interpolation
    /// around each star's centroid. This is an empirical "what does a star look like"
    /// model for quick inspection — deliberately simpler than an iterative ePSF.
    public static class EpsfBuilder {

        public static PsfModel Build(
                ushort[] flat, int width, int height,
                IReadOnlyList<DetectedStar> stars,
                int cutoutRadius, int oversampling,
                CollapseMethod combine, bool sigmaClip, double sigmaClipValue) {

            if (flat == null || stars == null || stars.Count == 0 || cutoutRadius < 2) return null;
            int os = Math.Max(1, oversampling);
            int half = cutoutRadius * os;
            int n = 2 * half + 1;                  // model grid is n×n, centre at index `half`
            double inv = 1.0 / os;

            // Per-cell list of each star's normalised contribution.
            var cells = new List<double>[n, n];
            for (int gy = 0; gy < n; gy++)
                for (int gx = 0; gx < n; gx++)
                    cells[gy, gx] = new List<double>(stars.Count);

            foreach (var s in stars) {
                double norm = s.Peak - s.Background;
                if (norm <= 1e-6) continue;
                for (int gy = 0; gy < n; gy++) {
                    double sy = s.Y + (gy - half) * inv;
                    for (int gx = 0; gx < n; gx++) {
                        double sx = s.X + (gx - half) * inv;
                        double v = BilinearSample(flat, width, height, sx, sy);
                        cells[gy, gx].Add((v - s.Background) / norm);
                    }
                }
            }

            var model = new double[n, n];
            for (int gy = 0; gy < n; gy++)
                for (int gx = 0; gx < n; gx++)
                    model[gy, gx] = Combine(cells[gy, gx], combine, sigmaClip, sigmaClipValue);

            // Renormalise so the model peak is exactly 1 — stable for display and fits.
            double peak = 0;
            foreach (var v in model) if (v > peak) peak = v;
            if (peak > 1e-9) {
                for (int gy = 0; gy < n; gy++)
                    for (int gx = 0; gx < n; gx++)
                        model[gy, gx] /= peak;
            }

            // Central marginal cuts through the model centre.
            var px = new double[n];
            var hp = new double[n];
            var vp = new double[n];
            for (int i = 0; i < n; i++) {
                px[i] = (i - half) * inv;
                hp[i] = model[half, i];
                vp[i] = model[i, half];
            }

            return new PsfModel(model, os, cutoutRadius, px, hp, vp, stars.Count, stars);
        }

        private static double BilinearSample(ushort[] flat, int w, int h, double x, double y) {
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x > w - 1) x = w - 1;
            if (y > h - 1) y = h - 1;
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            int x1 = Math.Min(x0 + 1, w - 1);
            int y1 = Math.Min(y0 + 1, h - 1);
            double fx = x - x0;
            double fy = y - y0;
            double v00 = flat[y0 * w + x0];
            double v10 = flat[y0 * w + x1];
            double v01 = flat[y1 * w + x0];
            double v11 = flat[y1 * w + x1];
            double a = v00 + (v10 - v00) * fx;
            double b = v01 + (v11 - v01) * fx;
            return a + (b - a) * fy;
        }

        private static double Combine(List<double> vals, CollapseMethod m, bool clip, double sigma) {
            if (vals.Count == 0) return 0;
            double[] arr = clip && sigma > 0 && vals.Count >= 4 ? SigmaClip(vals, sigma) : vals.ToArray();
            if (arr.Length == 0) arr = vals.ToArray();
            switch (m) {
                case CollapseMethod.Median: return Median(arr);
                case CollapseMethod.Max: return arr.Max();
                case CollapseMethod.Min: return arr.Min();
                default: return arr.Average();
            }
        }

        private static double[] SigmaClip(List<double> values, double sigma, int maxIters = 5) {
            var keep = new List<double>(values);
            for (int iter = 0; iter < maxIters; iter++) {
                if (keep.Count < 4) break;
                double mean = keep.Average();
                double std = Std(keep);
                if (std < 1e-9) break;
                int before = keep.Count;
                keep = keep.Where(v => Math.Abs(v - mean) <= sigma * std).ToList();
                if (keep.Count == before) break;
            }
            return keep.ToArray();
        }

        private static double Median(double[] xs) {
            if (xs.Length == 0) return 0;
            var a = (double[])xs.Clone();
            Array.Sort(a);
            int n = a.Length;
            return n % 2 == 0 ? (a[n / 2 - 1] + a[n / 2]) / 2.0 : a[n / 2];
        }

        private static double Std(IList<double> xs) {
            if (xs.Count < 2) return 0;
            double m = xs.Average();
            double s = 0;
            foreach (var v in xs) s += (v - m) * (v - m);
            return Math.Sqrt(s / xs.Count);
        }
    }
}
