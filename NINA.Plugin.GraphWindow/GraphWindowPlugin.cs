using NINA.Plugin;
using NINA.Plugin.Interfaces;
using NINA.Profile.Interfaces;
using System;
using System.ComponentModel.Composition;

namespace NINA.Plugin.GraphWindow {

    [Export(typeof(IPluginManifest))]
    public class GraphWindowPlugin : PluginBase {

        [ImportingConstructor]
        public GraphWindowPlugin(IProfileService profileService) {
            // Wire up the singleton settings store with the user's active profile so the
            // options-page controls + dockable VM read/write through the same accessor.
            GraphWindowSettings.Instance.Initialize(profileService, Guid.Parse(Identifier));
        }

        // Exposed for binding from the options-page DataTemplate (NINA sets this plugin
        // instance as the DataContext when rendering the options page).
        public GraphWindowSettings Settings => GraphWindowSettings.Instance;
    }
}
