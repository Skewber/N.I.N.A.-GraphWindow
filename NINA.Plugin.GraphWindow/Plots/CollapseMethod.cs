namespace NINA.Plugin.GraphWindow.Plots {

    /// Aggregation applied when reducing a 2-D box to a 1-D row- or column-wise series.
    public enum CollapseMethod {
        Mean,
        Median,
        StdDeviation,
        Max,
        Min
    }
}
