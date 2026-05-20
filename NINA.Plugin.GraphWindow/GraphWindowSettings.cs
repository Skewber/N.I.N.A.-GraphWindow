using NINA.Core.Utility;
using NINA.Plugin.GraphWindow.Plots;
using NINA.Plugin.GraphWindow.Plots.Fitting;
using NINA.Profile;
using NINA.Profile.Interfaces;
using System;
using System.Collections.Generic;

namespace NINA.Plugin.GraphWindow {

    /// Singleton holding the plugin's persisted settings. The plugin manifest initialises
    /// it with the profileService + plugin GUID at startup; thereafter both the
    /// options-page bindings and the dockable VM read from the same instance. Properties
    /// raise PropertyChanged so views update reactively.
    public class GraphWindowSettings : BaseINPC {
        private static GraphWindowSettings instance;
        public static GraphWindowSettings Instance => instance ??= new GraphWindowSettings();

        private IPluginOptionsAccessor accessor;

        public IReadOnlyList<NamedItem<FitFunction>> AllFitFunctions { get; } = new[] {
            new NamedItem<FitFunction>("Gaussian",   FitFunction.Gaussian),
            new NamedItem<FitFunction>("Moffat",     FitFunction.Moffat),
            new NamedItem<FitFunction>("Polynomial", FitFunction.Polynomial),
        };

        public void Initialize(IProfileService profileService, Guid pluginId) {
            accessor = new PluginOptionsAccessor(profileService, pluginId);
            profileService.ProfileChanged += (_, __) => RaiseAllChanged();
        }

        public bool ShowFitOverlay {
            get => accessor?.GetValueBoolean(nameof(ShowFitOverlay), false) ?? false;
            set {
                accessor?.SetValueBoolean(nameof(ShowFitOverlay), value);
                RaisePropertyChanged();
            }
        }

        public FitFunction FitFunction {
            get {
                var s = accessor?.GetValueString(nameof(FitFunction), FitFunction.Gaussian.ToString());
                return Enum.TryParse<FitFunction>(s, out var v) ? v : FitFunction.Gaussian;
            }
            set {
                accessor?.SetValueString(nameof(FitFunction), value.ToString());
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(IsPolynomial));
            }
        }

        public int PolynomialDegree {
            get => accessor?.GetValueInt32(nameof(PolynomialDegree), 3) ?? 3;
            set {
                value = Math.Max(1, Math.Min(10, value));
                accessor?.SetValueInt32(nameof(PolynomialDegree), value);
                RaisePropertyChanged();
            }
        }

        public bool IsPolynomial => FitFunction == FitFunction.Polynomial;

        private void RaiseAllChanged() {
            RaisePropertyChanged(nameof(ShowFitOverlay));
            RaisePropertyChanged(nameof(FitFunction));
            RaisePropertyChanged(nameof(PolynomialDegree));
            RaisePropertyChanged(nameof(IsPolynomial));
        }
    }
}
