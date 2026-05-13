namespace NINA.Plugin.GraphWindow.Plots {

    public enum GraphMode {
        Line,
        RowMean,
        ColumnMean,
        Heatmap,
        Surface3D
    }

    public static class GraphModeExtensions {
        public static bool IsBox(this GraphMode m) =>
            m == GraphMode.RowMean || m == GraphMode.ColumnMean ||
            m == GraphMode.Heatmap || m == GraphMode.Surface3D;
    }
}
