using System;
using System.Globalization;
using System.Windows.Data;

namespace NINA.Plugin.GraphWindow.Converters {

    /// Invokes the bound delegate on every binding evaluation. Each binding subscriber
    /// therefore receives a freshly-constructed value, which is what we need for
    /// OxyPlot's PlotModel — that object can only be owned by one PlotView at a time,
    /// so if AvalonDock has two visual trees of the same dockable alive at once we
    /// must hand each PlotView its own instance.
    [ValueConversion(typeof(Delegate), typeof(object))]
    public class FuncInvokeConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            return (value as Delegate)?.DynamicInvoke();
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) {
            return Binding.DoNothing;
        }
    }
}
