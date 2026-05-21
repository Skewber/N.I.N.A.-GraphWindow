using System;
using System.Globalization;
using System.Windows.Data;

namespace NINA.Plugin.GraphWindow.Converters {

    /// Returns the smaller of the bound values (typically a container's ActualWidth and
    /// ActualHeight), optionally inset by a constant passed as ConverterParameter. Used
    /// to size the PSF 2-D panel as the largest square that fits its container, so
    /// dragging the image/plot splitter shrinks it uniformly instead of stretching the
    /// heatmap into a thin strip.
    public class MinDimensionConverter : IMultiValueConverter {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
            double min = double.PositiveInfinity;
            foreach (var v in values) {
                if (v is double d && !double.IsNaN(d) && !double.IsInfinity(d))
                    min = Math.Min(min, d);
            }
            if (double.IsInfinity(min) || min < 0) return 0.0;
            if (parameter != null && double.TryParse(parameter.ToString(),
                    NumberStyles.Any, CultureInfo.InvariantCulture, out double inset))
                min = Math.Max(0.0, min - inset);
            return min;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
