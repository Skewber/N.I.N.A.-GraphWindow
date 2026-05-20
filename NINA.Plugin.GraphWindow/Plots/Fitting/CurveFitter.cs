using System;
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
            double C0 = ys.Min();
            double A0 = ys.Max() - C0;
            double mu0 = xs[ArgMax(ys)];
            double sigma0 = Math.Max(1.0, EstimateHalfWidth(xs, ys, C0 + A0 / 2) / Fwhm2Sigma * 2.0);
            var p0 = new[] { A0, mu0, sigma0, C0 };

            Func<double[], double, double> model = (p, x) =>
                p[0] * Math.Exp(-((x - p[1]) * (x - p[1])) / (2 * p[2] * p[2])) + p[3];

            var p = LevenbergMarquardt(model, xs, ys, p0) ?? p0;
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
            double C0 = ys.Min();
            double A0 = ys.Max() - C0;
            double mu0 = xs[ArgMax(ys)];
            double alpha0 = Math.Max(1.0, EstimateHalfWidth(xs, ys, C0 + A0 / 2));
            double beta0 = 2.5;
            var p0 = new[] { A0, mu0, alpha0, beta0, C0 };

            Func<double[], double, double> model = (p, x) => {
                double u = (x - p[1]) / Math.Max(p[2], 1e-9);
                double beta = Math.Max(p[3], 0.5);
                return p[0] * Math.Pow(1.0 + u * u, -beta) + p[4];
            };

            var p = LevenbergMarquardt(model, xs, ys, p0) ?? p0;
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

        // ─── Levenberg-Marquardt ──────────────────────────────────────────────

        private static double[] LevenbergMarquardt(Func<double[], double, double> model,
                                                   double[] xs, double[] ys, double[] p0,
                                                   int maxIters = 80, double tol = 1e-7) {
            int np = p0.Length;
            int nd = xs.Length;
            var p = (double[])p0.Clone();
            double lambda = 1e-3;
            double chi2 = Chi2(model, xs, ys, p);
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
                        for (int k = 0; k < nd; k++) s += J[k, i] * J[k, j];
                        H[i, j] = s;
                    }
                    double sg = 0;
                    for (int k = 0; k < nd; k++) sg += J[k, i] * residuals[k];
                    g[i] = sg;
                }
                // LM damping (Marquardt scaling).
                var Hd = (double[,])H.Clone();
                for (int i = 0; i < np; i++) Hd[i, i] *= 1 + lambda;

                var delta = SolveLinearSystem(Hd, g);
                if (delta == null) { lambda *= 10; if (lambda > 1e10) break; continue; }

                var pTry = new double[np];
                for (int i = 0; i < np; i++) pTry[i] = p[i] + delta[i];
                double chi2Try = Chi2(model, xs, ys, pTry);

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

        private static double Chi2(Func<double[], double, double> model, double[] xs, double[] ys, double[] p) {
            double s = 0;
            for (int i = 0; i < xs.Length; i++) {
                double d = ys[i] - model(p, xs[i]);
                s += d * d;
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

        private static int ArgMax(double[] ys) {
            int idx = 0;
            double m = ys[0];
            for (int i = 1; i < ys.Length; i++) if (ys[i] > m) { m = ys[i]; idx = i; }
            return idx;
        }

        // Rough half-width estimate: distance between the two outermost x-values whose
        // y exceeds the threshold. Used as a sigma/α seed for the LM optimiser.
        private static double EstimateHalfWidth(double[] xs, double[] ys, double threshold) {
            double xMin = double.PositiveInfinity, xMax = double.NegativeInfinity;
            for (int i = 0; i < xs.Length; i++) {
                if (ys[i] >= threshold) {
                    if (xs[i] < xMin) xMin = xs[i];
                    if (xs[i] > xMax) xMax = xs[i];
                }
            }
            if (double.IsInfinity(xMin) || double.IsInfinity(xMax)) return 1.0;
            return Math.Max(1.0, (xMax - xMin) / 2.0);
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
