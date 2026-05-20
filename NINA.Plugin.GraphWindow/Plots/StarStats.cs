using System;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.GraphWindow.Plots {

    public record StarMetrics(
        int PixelCount,
        double Peak,
        double PeakX, double PeakY,             // in image coordinates
        double CentroidX, double CentroidY,     // in image coordinates, sub-pixel
        double Background,                       // background median
        double BackgroundStd,                    // background noise estimate
        double Fwhm,                             // average of major/minor sigma → FWHM
        double FwhmMajor, double FwhmMinor,
        double Eccentricity,
        double Snr,
        double TotalFlux);                       // sum of background-subtracted pixels

    /// Moments-based star statistics on a box of raw pixels. Background is estimated
    /// from a sigma-clipped sample of the box's outer border so a bright peak in the
    /// middle doesn't bias it. FWHM and eccentricity come from the intensity-weighted
    /// covariance matrix of background-subtracted pixels (eigenvalues give the major
    /// and minor sigma).
    public static class StarStats {
        private const double Fwhm2Sigma = 2.3548200450309493; // 2·sqrt(2·ln 2)

        public static StarMetrics Compute(ushort[,] box, int xOffset, int yOffset) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);
            if (bw < 3 || bh < 3) {
                return new StarMetrics(bw * bh, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            }

            // ─── Background: σ-clipped median of the outer border ──────────────
            int borderWidth = Math.Max(1, Math.Min(bw, bh) / 8);
            var border = new List<double>();
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    bool onBorder = x < borderWidth || x >= bw - borderWidth ||
                                    y < borderWidth || y >= bh - borderWidth;
                    if (onBorder) border.Add(box[y, x]);
                }
            }
            var bgKept = SigmaClip(border, 3.0);
            double bg = Median(bgKept);
            double bgStd = Std(bgKept);
            if (bgStd < 1e-6) bgStd = 1e-6;

            // ─── Peak ─────────────────────────────────────────────────────────
            double peak = double.MinValue;
            int peakX = 0, peakY = 0;
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    if (box[y, x] > peak) { peak = box[y, x]; peakX = x; peakY = y; }
                }
            }

            // ─── Centroid + second moments (background-subtracted) ────────────
            double sumI = 0, sumIx = 0, sumIy = 0;
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    double v = box[y, x] - bg;
                    if (v < 0) continue;
                    sumI += v;
                    sumIx += v * x;
                    sumIy += v * y;
                }
            }
            double cx = sumI > 1e-9 ? sumIx / sumI : peakX;
            double cy = sumI > 1e-9 ? sumIy / sumI : peakY;

            double sumIxx = 0, sumIyy = 0, sumIxy = 0;
            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    double v = box[y, x] - bg;
                    if (v < 0) continue;
                    double dx = x - cx;
                    double dy = y - cy;
                    sumIxx += v * dx * dx;
                    sumIyy += v * dy * dy;
                    sumIxy += v * dx * dy;
                }
            }
            double mxx = sumI > 1e-9 ? sumIxx / sumI : 0;
            double myy = sumI > 1e-9 ? sumIyy / sumI : 0;
            double mxy = sumI > 1e-9 ? sumIxy / sumI : 0;

            // Eigenvalues of [[mxx, mxy], [mxy, myy]] → variances along major/minor.
            double trace = mxx + myy;
            double det = mxx * myy - mxy * mxy;
            double disc = Math.Max(0, trace * trace / 4 - det);
            double sqrtDisc = Math.Sqrt(disc);
            double lambdaMajor = Math.Max(0, trace / 2 + sqrtDisc);
            double lambdaMinor = Math.Max(0, trace / 2 - sqrtDisc);

            double sigmaMajor = Math.Sqrt(lambdaMajor);
            double sigmaMinor = Math.Sqrt(lambdaMinor);
            double fwhmMajor = Fwhm2Sigma * sigmaMajor;
            double fwhmMinor = Fwhm2Sigma * sigmaMinor;
            double fwhm = Fwhm2Sigma * Math.Sqrt((lambdaMajor + lambdaMinor) / 2);
            double ecc = lambdaMajor > 1e-9 ? Math.Sqrt(Math.Max(0, 1 - lambdaMinor / lambdaMajor)) : 0;
            double snr = (peak - bg) / bgStd;

            return new StarMetrics(
                bw * bh,
                peak,
                peakX + xOffset, peakY + yOffset,
                cx + xOffset, cy + yOffset,
                bg, bgStd,
                fwhm, fwhmMajor, fwhmMinor,
                ecc,
                snr,
                sumI);
        }

        private static double Median(IList<double> xs) {
            if (xs.Count == 0) return 0;
            var sorted = xs.OrderBy(v => v).ToArray();
            int n = sorted.Length;
            return n % 2 == 0 ? (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0 : sorted[n / 2];
        }

        private static double Std(IList<double> xs) {
            if (xs.Count < 2) return 0;
            double m = xs.Average();
            double s = 0;
            foreach (var v in xs) s += (v - m) * (v - m);
            return Math.Sqrt(s / xs.Count);
        }

        private static List<double> SigmaClip(IList<double> xs, double sigma, int maxIters = 6) {
            var keep = new List<double>(xs);
            for (int iter = 0; iter < maxIters; iter++) {
                if (keep.Count < 3) break;
                double m = keep.Average();
                double s = Std(keep);
                if (s < 1e-9) break;
                int before = keep.Count;
                keep = keep.Where(v => Math.Abs(v - m) <= sigma * s).ToList();
                if (keep.Count == before) break;
            }
            return keep;
        }
    }
}
