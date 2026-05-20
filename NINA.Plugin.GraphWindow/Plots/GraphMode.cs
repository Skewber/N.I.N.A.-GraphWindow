namespace NINA.Plugin.GraphWindow.Plots {

    public enum GraphMode {
        Line,
        RowCollapse,
        ColumnCollapse,
        Heatmap,
        Surface3D
    }

    public static class GraphModeExtensions {
        public static bool IsBox(this GraphMode m) =>
            m == GraphMode.RowCollapse || m == GraphMode.ColumnCollapse ||
            m == GraphMode.Heatmap || m == GraphMode.Surface3D;

        public static bool IsCollapse(this GraphMode m) =>
            m == GraphMode.RowCollapse || m == GraphMode.ColumnCollapse;
    }

    /// Used to populate ComboBox.ItemsSource with friendly display names while keeping a
    /// strongly-typed enum value behind SelectedValue.
    public record NamedItem<T>(string Name, T Value);
}
