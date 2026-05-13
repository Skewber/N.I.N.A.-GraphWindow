using System.ComponentModel.Composition;
using System.Windows;

namespace NINA.Plugin.GraphWindow {

    [Export(typeof(ResourceDictionary))]
    public partial class Options : ResourceDictionary {
        public Options() {
            InitializeComponent();
        }
    }
}
