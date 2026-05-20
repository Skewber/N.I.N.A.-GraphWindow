namespace NINA.Plugin.GraphWindow.Plots.Fitting {

    /// Outcome of fitting a 1-D function to a series.
    /// FittedX/FittedY are a dense sampling of the fitted curve suitable for plotting.
    /// Fwhm is null when the chosen function has no natural width (e.g. polynomial).
    public record FitResult(
        FitFunction Function,
        double[] Parameters,
        double[] FittedX,
        double[] FittedY,
        double RSquared,
        double? Fwhm,
        string Summary);
}
