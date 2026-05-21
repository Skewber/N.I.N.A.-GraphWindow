using System;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.GraphWindow.Plots.Fitting {

    /// Curve-fitting entry point. Polynomial uses linear least-squares (closed-form
    /// normal equations); Gaussian and Moffat use a small in-house Levenberg-Marquardt
    /// optimiser with numerical Jacobians. Initial parameter guesses come from simple
    /// data summaries (peak / min / centroid / half-max width) so the LM converges
    /// reliably for typical star profiles without external hints.
    public static class CurveFitter {

        private const double Fwhm2Sigma = 2.3548200450309493; // 2 * sqrt(2 * ln 2)
        private const int CurveSamples = 200;

        public static FitResult Fit(FitFunction f, double[] xs, double[] ys, int polyDegree) {
            if (xs == null || ys == null || xs.Length != ys.Length || xs.Length < 2) return null;
            return f switch {
                FitFunction.Gaussian => FitGaussian(xs, ys),
                FitFunction.Moffat => FitMoffat(xs, ys),
                FitFunction.Polynomial => FitPolynomial(xs, ys, polyDegree),
                _ => null
            };
        }

        // ─── Gaussian:  y = A·exp(−(x−μ)² / (2σ²)) + C ────────────────────────

        private static FitResult FitGaussian(double[] xs, double[] ys) {
            var bad = BadMask(ys);
            double C0 = ys.Min();
            double A0 = MaxGood(ys, bad) - C0;
            var (mu0, sigma0) = EstimateCenterWidth(xs, ys, bad);
            var p0 = new[] { A0, mu0, sigma0, C0 };

            Func<double[], double, double> model = (p, x) =>
                p[0] * Math.Exp(-((x - p[1]) * (x - p[1])) / (2 * p[2] * p[2])) + p[3];

            var p = FitRobust(model, xs, ys, p0, bad) ?? p0;
            // Force a sane sign on sigma so derived FWHM stays positive.
            p[2] = Math.Abs(p[2]);

            var (fx, fy) = SampleCurve(xs, model, p);
            double fwhm = Fwhm2Sigma * p[2];
            double r2 = ComputeR2(xs, ys, model, p);
            string summary = $"A={p[0]:0.##}  μ={p[1]:0.###}  σ={p[2]:0.###}  C={p[3]:0.##}";
            return new FitResult(FitFunction.Gaussian, p, fx, fy, r2, fwhm, summary);
        }

        // ─── Moffat:  y = A·(1 + ((x−μ)/α)²)^(−β) + C ────────────────────────

        private static FitResult FitMoffat(double[] xs, double[] ys) {
            var bad = BadMask(ys);
            double C0 = ys.Min();
            double A0 = MaxGood(ys, bad) - C0;
            var (mu0, sigma0) = EstimateCenterWidth(xs, ys, bad);
            double beta0 = 2.5;
            // Seed α so the Moffat's FWHM matches the moment width (FWHM_gauss ≈ 2.355σ,
            // FWHM_moffat = 2α√(2^(1/β)−1)); for β=2.5 that gives α ≈ 2.08σ.
            double alpha0 = Math.Max(1.0, 2.08 * sigma0);
            var p0 = new[] { A0, mu0, alpha0, beta0, C0 };

            Func<double[], double, double> model = (p, x) => {
                double u = (x - p[1]) / Math.Max(p[2], 1e-9);
                double beta = Math.Max(p[3], 0.5);
                return p[0] * Math.Pow(1.0 + u * u, -beta) + p[4];
            };

            var p = FitRobust(model, xs, ys, p0, bad) ?? p0;
            p[2] = Math.Abs(p[2]);
            if (p[3] < 0.5) p[3] = 0.5;

            var (fx, fy) = SampleCurve(xs, model, p);
            double fwhm = 2.0 * p[2] * Math.Sqrt(Math.Pow(2.0, 1.0 / p[3]) - 1.0);
            double r2 = ComputeR2(xs, ys, model, p);
            string summary = $"A={p[0]:0.##}  μ={p[1]:0.###}  α={p[2]:0.###}  β={p[3]:0.###}  C={p[4]:0.##}";
            return new FitResult(FitFunction.Moffat, p, fx, fy, r2, fwhm, summary);
        }

        // ─── Polynomial:  y = a₀ + a₁·x + ··· + a_N·x^N (linear LS) ──────────

        private static FitResult FitPolynomial(double[] xs, double[] ys, int degree) {
            degree = Math.Max(1, Math.Min(10, degree));
            int n = degree + 1;
            var XtX = new double[n, n];
            var Xty = new double[n];
            var row = new double[n];
            for (int k = 0; k < xs.Length; k++) {
                double xv = xs[k];
                row[0] = 1.0;
                for (int i = 1; i < n; i++) row[i] = row[i - 1] * xv;
                for (int i = 0; i < n; i++) {
                    Xty[i] += row[i] * ys[k];
                    for (int j = 0; j < n; j++) XtX[i, j] += row[i] * row[j];
                }
            }
            var coefs = SolveLinearSystem(XtX, Xty) ?? new double[n];

            double Model(double x) {
                double y = 0, p = 1;
                for (int i = 0; i < coefs.Length; i++) { y += coefs[i] * p; p *= x; }
                return y;
            }

            var (fx, fy) = SampleCurve(xs, (_, x) => Model(x), coefs);
            double r2 = ComputeR2(xs, ys, (_, x) => Model(x), coefs);
            string summary = "y = " + string.Join(" + ",
                coefs.Select((c, i) => i == 0 ? $"{c:0.##}" : $"{c:0.###}·x^{i}"));
            return new FitResult(FitFunction.Polynomial, coefs, fx, fy, r2, null, summary);
        }

        // ─── Robust driver: saturation masking + outlier reweighting ──────────
        //
        // Plain least-squares pins a star's fitted peak to the brightest sample.
        // A slightly saturated profile has a flat clipped top, and any model rising
        // above that plateau is penalised at every clipped sample, so the optimiser
        // keeps the amplitude at the cap. We therefore (1) drop a saturated plateau
        // from the fit entirely, letting the wings drive the amplitude above the cap,
        // and (2) down-weight gross outliers (e.g. a single hot / over-sensitive
        // pixel) with Tukey's biweight across a couple of IRLS passes.
        private static double[] FitRobust(Func<double[], double, double> model,
                                          double[] xs, double[] ys, double[] p0, bool[] bad) {
            int n = ys.Length;
            int np = p0.Length;

            // `bad` already flags saturated plateaus and isolated single-pixel spikes
            // (hot pixels). Pre-masking those — and seeding the initial guess from the
            // same clean set — keeps the very first fit out of a degenerate basin, which
            // matters most for the Moffat's β parameter.
            int kept = 0;
            for (int i = 0; i < n; i++) if (!bad[i]) kept++;
            // Need more surviving samples than free parameters or the fit is unstable.
            if (kept <= np) bad = new bool[n];

            var w = new double[n];
            for (int i = 0; i < n; i++) w[i] = bad[i] ? 0.0 : 1.0;

            var p = LevenbergMarquardt(model, xs, ys, p0, w) ?? p0;

            // Two IRLS passes are plenty for nighttime QC; more just adds latency. The
            // optimiser has already converged, so residual-based outlier identification
            // is reliable: a star's wings have small residuals and survive, while a lone
            // hot pixel has a large residual and is rejected.
            for (int pass = 0; pass < 2; pass++) {
                double scale = RobustScale(model, xs, ys, p, bad);
                if (scale <= 1e-9) break;
                for (int i = 0; i < n; i++) {
                    if (bad[i]) { w[i] = 0.0; continue; }
                    double r = (ys[i] - model(p, xs[i])) / scale;
                    w[i] = TukeyWeight(r);
                }
                p = LevenbergMarquardt(model, xs, ys, p, w) ?? p;
            }
            return p;
        }

        // Mark a flat, near-maximum plateau (>= 2 samples) as saturated. A lone peak
        // sample is treated as a real maximum (handled by robust reweighting instead),
        // so an unsaturated star is never masked.
        private static bool[] SaturationMask(double[] ys) {
            int n = ys.Length;
            var sat = new bool[n];
            double max = ys.Max(), min = ys.Min();
            double range = max - min;
            if (range <= 0) return sat;
            double tol = Math.Max(range * 0.005, 1e-9);
            int nearMax = 0;
            for (int i = 0; i < n; i++) if (ys[i] >= max - tol) nearMax++;
            if (nearMax >= 2) {
                for (int i = 0; i < n; i++) sat[i] = ys[i] >= max - tol;
            }
            return sat;
        }

        // Flags isolated single-sample positive spikes (hot / over-sensitive pixels). A
        // sample is a spike only if it exceeds BOTH neighbours by more than 6σ, where σ
        // is a robust noise estimate from consecutive differences. The both-sides test
        // means a well-sampled star core (one neighbour stays high) is never flagged, so
        // this won't clip a real — even smooth, peaked — profile.
        private static bool[] SpikeMask(double[] ys) {
            int n = ys.Length;
            var mask = new bool[n];
            if (n < 5) return mask;
            var diffs = new double[n - 1];
            for (int i = 0; i < n - 1; i++) diffs[i] = ys[i + 1] - ys[i];
            // median|Δ| ≈ 0.6745·√2·σ, so this recovers σ of the per-sample noise.
            double sigma = 1.4826 * MedianAbs(diffs) / Math.Sqrt(2.0);
            if (sigma <= 1e-9) return mask;
            double thr = 6.0 * sigma;
            double bg = MedianOf(ys);
            for (int i = 1; i < n - 1; i++) {
                double drop = Math.Min(ys[i] - ys[i - 1], ys[i] - ys[i + 1]);
                double height = ys[i] - bg;
                // Spike = significant AND confined to this one sample: both neighbours
                // fall most of the way back to background. A real star's nearer neighbour
                // stays elevated, so its drop is a small fraction of the peak height.
                if (drop > thr && height > 0 && drop > 0.6 * height) mask[i] = true;
            }
            return mask;
        }

        private static double MedianAbs(double[] xs) {
            var a = new double[xs.Length];
            for (int i = 0; i < xs.Length; i++) a[i] = Math.Abs(xs[i]);
            Array.Sort(a);
            int n = a.Length;
            return n % 2 == 0 ? (a[n / 2 - 1] + a[n / 2]) / 2.0 : a[n / 2];
        }

        // Robust 1-σ estimate from the median absolute deviation of the residuals
        // (excluding saturated samples). The 1.4826 factor makes MAD consistent with
        // the standard deviation for Gaussian noise.
        private static double RobustScale(Func<double[], double, double> model,
                                          double[] xs, double[] ys, double[] p, bool[] sat) {
            var res = new List<double>(xs.Length);
            for (int i = 0; i < xs.Length; i++) {
                if (!sat[i]) res.Add(ys[i] - model(p, xs[i]));
            }
            if (res.Count == 0) return 0;
            double med = Median(res);
            for (int i = 0; i < res.Count; i++) res[i] = Math.Abs(res[i] - med);
            return 1.4826 * Median(res);
        }

        // Tukey biweight: full weight near zero, redescending to zero past c≈4.685σ,
        // so a single gross outlier (hot pixel) is rejected outright.
        private static double TukeyWeight(double t) {
            const double c = 4.685;
            if (Math.Abs(t) >= c) return 0.0;
            double u = t / c;
            double s = 1.0 - u * u;
            return s * s;
        }

        private static double Median(List<double> v) {
            var a = v.ToArray();
            Array.Sort(a);
            int m = a.Length / 2;
            return (a.Length % 2 == 1) ? a[m] : 0.5 * (a[m - 1] + a[m]);
        }

        // ─── Levenberg-Marquardt ──────────────────────────────────────────────

        private static double[] LevenbergMarquardt(Func<double[], double, double> model,
                                                   double[] xs, double[] ys, double[] p0,
                                                   double[] weights = null,
                                                   int maxIters = 80, double tol = 1e-7) {
            int np = p0.Length;
            int nd = xs.Length;
            var p = (double[])p0.Clone();
            double lambda = 1e-3;
            double chi2 = Chi2(model, xs, ys, p, weights);
            var residuals = new double[nd];

            for (int iter = 0; iter < maxIters; iter++) {
                ComputeResiduals(model, xs, ys, p, residuals);
                var J = NumericalJacobian(model, xs, p);

                // Normal equations: H = JᵀJ, g = Jᵀ·r.
                var H = new double[np, np];
                var g = new double[np];
                for (int i = 0; i < np; i++) {
                    for (int j = 0; j < np; j++) {
                        double s = 0;
                        for (int k = 0; k < nd; k++) {
                            double wk = weights?[k] ?? 1.0;
                            s += wk * J[k, i] * J[k, j];
                        }
                        H[i, j] = s;
                    }
                    double sg = 0;
                    for (int k = 0; k < nd; k++) {
                        double wk = weights?[k] ?? 1.0;
                        sg += wk * J[k, i] * residuals[k];
                    }
                    g[i] = sg;
                }
                // LM damping (Marquardt scaling).
                var Hd = (double[,])H.Clone();
                for (int i = 0; i < np; i++) Hd[i, i] *= 1 + lambda;

                var delta = SolveLinearSystem(Hd, g);
                if (delta == null) { lambda *= 10; if (lambda > 1e10) break; continue; }

                // Gauss-Newton step. The Jacobian is dr/dp (= −d·model/dp) and g = Jᵀr,
                // so the descent step is p − H⁻¹g (delta solves H·delta = g).
                var pTry = new double[np];
                for (int i = 0; i < np; i++) pTry[i] = p[i] - delta[i];
                double chi2Try = Chi2(model, xs, ys, pTry, weights);

                if (chi2Try < chi2) {
                    bool small = (chi2 - chi2Try) < tol * Math.Max(1.0, chi2);
                    chi2 = chi2Try;
                    p = pTry;
                    lambda = Math.Max(lambda * 0.5, 1e-12);
                    if (small) break;
                } else {
                    lambda *= 2;
                    if (lambda > 1e10) break;
                }
            }
            return p;
        }

        private static double Chi2(Func<double[], double, double> model, double[] xs, double[] ys,
                                   double[] p, double[] weights = null) {
            double s = 0;
            for (int i = 0; i < xs.Length; i++) {
                double d = ys[i] - model(p, xs[i]);
                s += (weights?[i] ?? 1.0) * d * d;
            }
            return s;
        }

        private static void ComputeResiduals(Func<double[], double, double> model, double[] xs, double[] ys,
                                             double[] p, double[] residuals) {
            for (int i = 0; i < xs.Length; i++) residuals[i] = ys[i] - model(p, xs[i]);
        }

        private static double[,] NumericalJacobian(Func<double[], double, double> model,
                                                   double[] xs, double[] p) {
            int np = p.Length;
            int nd = xs.Length;
            var J = new double[nd, np];
            var pPlus = (double[])p.Clone();
            for (int j = 0; j < np; j++) {
                double eps = Math.Max(1e-6 * Math.Abs(p[j]), 1e-8);
                pPlus[j] = p[j] + eps;
                for (int i = 0; i < nd; i++) {
                    double yPlus = model(pPlus, xs[i]);
                    double y0 = model(p, xs[i]);
                    // dr/dp = d(y − ymodel)/dp = −dymodel/dp
                    J[i, j] = -(yPlus - y0) / eps;
                }
                pPlus[j] = p[j];
            }
            return J;
        }

        // Gauss-elimination with partial pivoting. Returns null on singular matrix.
        private static double[] SolveLinearSystem(double[,] A, double[] b) {
            int n = b.Length;
            var M = new double[n, n + 1];
            for (int i = 0; i < n; i++) {
                for (int j = 0; j < n; j++) M[i, j] = A[i, j];
                M[i, n] = b[i];
            }
            for (int k = 0; k < n; k++) {
                int piv = k;
                double maxAbs = Math.Abs(M[k, k]);
                for (int i = k + 1; i < n; i++) {
                    double v = Math.Abs(M[i, k]);
                    if (v > maxAbs) { maxAbs = v; piv = i; }
                }
                if (maxAbs < 1e-14) return null;
                if (piv != k) {
                    for (int j = k; j <= n; j++) {
                        (M[k, j], M[piv, j]) = (M[piv, j], M[k, j]);
                    }
                }
                for (int i = k + 1; i < n; i++) {
                    double f = M[i, k] / M[k, k];
                    for (int j = k; j <= n; j++) M[i, j] -= f * M[k, j];
                }
            }
            var x = new double[n];
            for (int i = n - 1; i >= 0; i--) {
                double s = M[i, n];
                for (int j = i + 1; j < n; j++) s -= M[i, j] * x[j];
                x[i] = s / M[i, i];
            }
            return x;
        }

        // ─── Helpers ──────────────────────────────────────────────────────────

        // Intensity-weighted centre and width (σ) from image moments. Uses the median
        // as the weighting floor so background noise nets out, then refines within a
        // ±3σ window so far-field noise can't inflate the width. Far more reliable than
        // counting integer samples above half-max, which undercounts sharp cores.
        private static (double mu, double sigma) EstimateCenterWidth(double[] xs, double[] ys, bool[] bad) {
            double floor = MedianOf(ys);
            int peak = ArgMaxGood(ys, bad);
            var (mu1, sig1) = Moments(xs, ys, bad, floor, double.PositiveInfinity, xs[peak]);
            var (mu2, sig2) = Moments(xs, ys, bad, floor, 3.0 * sig1, mu1);
            double sigma = sig2 > 0 ? sig2 : sig1;
            return (mu2, Math.Max(0.8, sigma));
        }

        private static (double mu, double sigma) Moments(double[] xs, double[] ys, bool[] bad,
                                                         double floor, double window, double center) {
            double sw = 0, swx = 0;
            for (int i = 0; i < xs.Length; i++) {
                if (bad[i] || Math.Abs(xs[i] - center) > window) continue;
                double w = ys[i] - floor;
                if (w > 0) { sw += w; swx += w * xs[i]; }
            }
            if (sw <= 1e-9) return (xs[ArgMaxGood(ys, bad)], 1.5);
            double mu = swx / sw;
            double sv = 0;
            for (int i = 0; i < xs.Length; i++) {
                if (bad[i] || Math.Abs(xs[i] - center) > window) continue;
                double w = ys[i] - floor;
                if (w > 0) { double d = xs[i] - mu; sv += w * d * d; }
            }
            return (mu, Math.Sqrt(Math.Max(sv / sw, 0)));
        }

        // Saturated plateau OR isolated single-pixel spike — samples excluded from both
        // the initial guess and the fit.
        private static bool[] BadMask(double[] ys) {
            int n = ys.Length;
            var sat = SaturationMask(ys);
            var spike = SpikeMask(ys);
            var bad = new bool[n];
            for (int i = 0; i < n; i++) bad[i] = sat[i] || spike[i];
            return bad;
        }

        private static double MaxGood(double[] ys, bool[] bad) {
            double m = double.NegativeInfinity;
            bool any = false;
            for (int i = 0; i < ys.Length; i++) {
                if (bad[i]) continue;
                if (ys[i] > m) { m = ys[i]; any = true; }
            }
            if (!any) for (int i = 0; i < ys.Length; i++) if (ys[i] > m) m = ys[i];
            return m;
        }

        private static int ArgMaxGood(double[] ys, bool[] bad) {
            int idx = -1;
            double m = double.NegativeInfinity;
            for (int i = 0; i < ys.Length; i++) {
                if (bad[i]) continue;
                if (ys[i] > m) { m = ys[i]; idx = i; }
            }
            return idx >= 0 ? idx : ArgMax(ys);
        }

        private static double MedianOf(double[] ys) {
            var a = (double[])ys.Clone();
            Array.Sort(a);
            int n = a.Length;
            return n % 2 == 0 ? (a[n / 2 - 1] + a[n / 2]) / 2.0 : a[n / 2];
        }

        private static int ArgMax(double[] ys) {
            int idx = 0;
            double m = ys[0];
            for (int i = 1; i < ys.Length; i++) if (ys[i] > m) { m = ys[i]; idx = i; }
            return idx;
        }

        private static (double[] fx, double[] fy) SampleCurve(double[] xs,
                                                              Func<double[], double, double> model, double[] p) {
            double minX = xs.Min(), maxX = xs.Max();
            var fx = new double[CurveSamples];
            var fy = new double[CurveSamples];
            for (int i = 0; i < CurveSamples; i++) {
                double t = (double)i / (CurveSamples - 1);
                fx[i] = minX + (maxX - minX) * t;
                fy[i] = model(p, fx[i]);
            }
            return (fx, fy);
        }

        private static double ComputeR2(double[] xs, double[] ys,
                                        Func<double[], double, double> model, double[] p) {
            double yMean = ys.Average();
            double ssRes = 0, ssTot = 0;
            for (int i = 0; i < xs.Length; i++) {
                double d = ys[i] - model(p, xs[i]);
                ssRes += d * d;
                double dt = ys[i] - yMean;
                ssTot += dt * dt;
            }
            return ssTot > 1e-12 ? 1.0 - ssRes / ssTot : 0;
        }
    }
}
