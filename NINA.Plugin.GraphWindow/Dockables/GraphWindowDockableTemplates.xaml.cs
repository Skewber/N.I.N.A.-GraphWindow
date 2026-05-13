using System.ComponentModel.Composition;
using System.Windows;

namespace NINA.Plugin.GraphWindow.Dockables {

    [Export(typeof(ResourceDictionary))]
    public partial class GraphWindowDockableTemplates : ResourceDictionary {
        public GraphWindowDockableTemplates() {
            InitializeComponent();
        }
    }
}
