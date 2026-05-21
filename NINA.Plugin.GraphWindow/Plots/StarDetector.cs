using System;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.GraphWindow.Plots {

    /// Lightweight star finder. Estimates a background level + noise, thresholds at
    /// N·σ above it, takes local maxima, rejects saturated (flat-topped) / edge /
    /// crowded candidates, refines each centre with an intensity-weighted centroid and
    /// returns the brightest up to a cap. Good enough to seed an approximate ePSF for
    /// nighttime quality inspection — it is not a substitute for a real extractor.
    public static class StarDetector {

        public static List<DetectedStar> Detect(
                ushort[] flat, int width, int height,
                int rx0, int ry0, int rx1, int ry1,
                double detectionSigma, int cutoutRadius, int maxStars,
                int minConnectedPixels, int minSeparation,
                int exX0 = -1, int exY0 = -1, int exX1 = -1, int exY1 = -1) {

            var stars = new List<DetectedStar>();
            if (flat == null || width < 8 || height < 8) return stars;

            // Keep a margin so every accepted star's cutout stays fully in-frame.
            int margin = cutoutRadius + 1;
            int x0 = Math.Max(margin, Math.Min(rx0, rx1));
            int y0 = Math.Max(margin, Math.Min(ry0, ry1));
            int x1 = Math.Min(width - 1 - margin, Math.Max(rx0, rx1));
            int y1 = Math.Min(height - 1 - margin, Math.Max(ry0, ry1));
            if (x1 - x0 < 3 || y1 - y0 < 3) return stars;

            // Optional exclusion box (image-pixel coords). Stars whose centre falls inside
            // it are skipped — used to mask out a nebula / galaxy whose diffuse structure
            // would otherwise be mistaken for stars. exX0 < 0 means "no exclusion".
            bool hasExclusion = exX0 >= 0 && exX1 >= 0;
            int eX0 = Math.Min(exX0, exX1), eX1 = Math.Max(exX0, exX1);
            int eY0 = Math.Min(exY0, exY1), eY1 = Math.Max(exY0, exY1);

            var (bg, noise) = EstimateBackground(flat, width, x0, y0, x1, y1);
            double threshold = bg + Math.Max(0.5, detectionSigma) * noise;

            // ─── Local-maxima candidates above threshold ────────────────────────
            var cands = new List<(double bright, int x, int y)>();
            for (int y = y0; y <= y1; y++) {
                int rowOff = y * width;
                for (int x = x0; x <= x1; x++) {
                    if (hasExclusion && x >= eX0 && x <= eX1 && y >= eY0 && y <= eY1) continue;
                    double v = flat[rowOff + x];
                    if (v < threshold) continue;
                    if (!IsLocalMax(flat, width, x, y, v)) continue;
                    if (IsSaturated(flat, width, x, y)) continue;
                    cands.Add((v, x, y));
                }
            }

            // Brightest first. Each accepted star claims its whole connected blob above
            // threshold, so a single bright star with several local maxima resolves to
            // ONE detection (centred on the blob's intensity-weighted centroid), and any
            // fainter maximum inside that blob is skipped. A separation guard then drops
            // centres that still land too close (e.g. blobs split by a noisy dip).
            cands.Sort((a, b) => b.bright.CompareTo(a.bright));
            int maxBlob = (4 * cutoutRadius + 1) * (4 * cutoutRadius + 1);
            double minSep2 = (double)minSeparation * minSeparation;
            var claimed = new HashSet<int>();
            var centers = new List<(double x, double y)>();
            foreach (var c in cands) {
                if (claimed.Contains(c.y * width + c.x)) continue;
                var blob = FloodBlob(flat, width, height, c.x, c.y, threshold, maxBlob);
                foreach (var idx in blob) claimed.Add(idx);
                // Require a connected blob of at least N pixels — rejects lone hot pixels.
                if (blob.Count < minConnectedPixels) continue;

                var (cx, cy, peak) = BlobCentroid(flat, width, blob, bg);
                if (hasExclusion && cx >= eX0 && cx <= eX1 && cy >= eY0 && cy <= eY1) continue;
                bool tooClose = false;
                foreach (var ctr in centers) {
                    double dx = cx - ctr.x, dy = cy - ctr.y;
                    if (dx * dx + dy * dy < minSep2) { tooClose = true; break; }
                }
                if (tooClose) continue;

                centers.Add((cx, cy));
                stars.Add(new DetectedStar(cx, cy, peak, bg));
                if (stars.Count >= maxStars) break;
            }
            return stars;
        }

        // Background level (median) and noise (std) from a sampled, sigma-clipped subset
        // of the region so a few bright stars don't bias either estimate.
        private static (double bg, double noise) EstimateBackground(
                ushort[] flat, int width, int x0, int y0, int x1, int y1) {
            long area = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
            int step = (int)Math.Max(1, Math.Sqrt(area / 40000.0));
            var samples = new List<double>();
            for (int y = y0; y <= y1; y += step) {
                int off = y * width;
                for (int x = x0; x <= x1; x += step) samples.Add(flat[off + x]);
            }
            if (samples.Count == 0) return (0, 1);
            for (int it = 0; it < 5; it++) {
                double m = samples.Average();
                double sd = Std(samples);
                if (sd < 1e-9) break;
                int before = samples.Count;
                samples = samples.Where(v => Math.Abs(v - m) <= 3 * sd).ToList();
                if (samples.Count == before || samples.Count < 8) break;
            }
            double med = Median(samples);
            double std = Std(samples);
            if (std < 1e-6) std = 1e-6;
            return (med, std);
        }

        private static bool IsLocalMax(ushort[] flat, int width, int x, int y, double v) {
            for (int dy = -1; dy <= 1; dy++) {
                int off = (y + dy) * width;
                for (int dx = -1; dx <= 1; dx++) {
                    if (dx == 0 && dy == 0) continue;
                    if (flat[off + (x + dx)] > v) return false;
                }
            }
            return true;
        }

        // Flat-topped peaks (the central pixel and several neighbours all but identical)
        // indicate a clipped / saturated star, which would distort the PSF. Detected by
        // shape, so it works regardless of the camera's actual bit depth.
        private static bool IsSaturated(ushort[] flat, int width, int x, int y) {
            double c = flat[y * width + x];
            double eps = Math.Max(1.0, c * 0.002);
            int flatN = 0;
            for (int dy = -1; dy <= 1; dy++) {
                int off = (y + dy) * width;
                for (int dx = -1; dx <= 1; dx++) {
                    if (dx == 0 && dy == 0) continue;
                    if (Math.Abs(flat[off + (x + dx)] - c) <= eps) flatN++;
                }
            }
            return flatN >= 4;
        }

        // 8-connected flood fill from the peak over pixels ≥ threshold, returning the
        // blob's pixel indices (bounded by maxPixels). The whole blob of a bright star is
        // returned, so all of its local maxima collapse to a single detection.
        private static List<int> FloodBlob(ushort[] flat, int width, int height,
                                           int sx, int sy, double threshold, int maxPixels) {
            var blob = new List<int>();
            var seen = new HashSet<int>();
            var stack = new Stack<int>();
            int start = sy * width + sx;
            seen.Add(start);
            stack.Push(start);
            while (stack.Count > 0) {
                int idx = stack.Pop();
                blob.Add(idx);
                if (blob.Count >= maxPixels) break;
                int cx = idx % width;
                int cy = idx / width;
                for (int dy = -1; dy <= 1; dy++) {
                    int ny = cy + dy;
                    if (ny < 0 || ny >= height) continue;
                    for (int dx = -1; dx <= 1; dx++) {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx;
                        if (nx < 0 || nx >= width) continue;
                        int nidx = ny * width + nx;
                        if (seen.Contains(nidx)) continue;
                        if (flat[nidx] < threshold) continue;
                        seen.Add(nidx);
                        stack.Push(nidx);
                    }
                }
            }
            return blob;
        }

        // Intensity-weighted centroid (and peak) of a blob's pixels.
        private static (double cx, double cy, double peak) BlobCentroid(
                ushort[] flat, int width, List<int> blob, double bg) {
            double sw = 0, sx = 0, sy = 0, peak = double.MinValue;
            foreach (int idx in blob) {
                double val = flat[idx];
                if (val > peak) peak = val;
                double w = val - bg;
                if (w <= 0) continue;
                int x = idx % width;
                int y = idx / width;
                sw += w; sx += w * x; sy += w * y;
            }
            if (sw <= 1e-9) {
                int i0 = blob[0];
                return (i0 % width, i0 / width, peak);
            }
            return (sx / sw, sy / sw, peak);
        }

        private static double Median(IList<double> xs) {
            if (xs.Count == 0) return 0;
            var a = xs.ToArray();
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
