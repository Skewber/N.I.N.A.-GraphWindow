using NINA.Plugin;
using NINA.Plugin.Interfaces;
using System.ComponentModel.Composition;

namespace NINA.Plugin.GraphWindow {

    [Export(typeof(IPluginManifest))]
    public class GraphWindowPlugin : PluginBase {
        [ImportingConstructor]
        public GraphWindowPlugin() {
        }
    }
}
