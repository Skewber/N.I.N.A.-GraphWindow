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

        // Only the combine methods that make sense for stacking star cutouts.
        public IReadOnlyList<NamedItem<CollapseMethod>> AllPsfCombineMethods { get; } = new[] {
            new NamedItem<CollapseMethod>("Mean",   CollapseMethod.Mean),
            new NamedItem<CollapseMethod>("Median", CollapseMethod.Median),
            new NamedItem<CollapseMethod>("Max",    CollapseMethod.Max),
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

        // ─── PSF / ePSF model settings ─────────────────────────────────────────

        public CollapseMethod PsfCombineMethod {
            get {
                var s = accessor?.GetValueString(nameof(PsfCombineMethod), CollapseMethod.Median.ToString());
                return Enum.TryParse<CollapseMethod>(s, out var v) ? v : CollapseMethod.Median;
            }
            set {
                accessor?.SetValueString(nameof(PsfCombineMethod), value.ToString());
                RaisePropertyChanged();
            }
        }

        public bool PsfSigmaClip {
            get => accessor?.GetValueBoolean(nameof(PsfSigmaClip), true) ?? true;
            set {
                accessor?.SetValueBoolean(nameof(PsfSigmaClip), value);
                RaisePropertyChanged();
            }
        }

        public double PsfSigmaClipValue {
            get => accessor?.GetValueDouble(nameof(PsfSigmaClipValue), 3.0) ?? 3.0;
            set {
                value = Math.Max(0.5, Math.Min(10, value));
                accessor?.SetValueDouble(nameof(PsfSigmaClipValue), value);
                RaisePropertyChanged();
            }
        }

        // Detection threshold in σ above the background noise.
        public double PsfDetectionSigma {
            get => accessor?.GetValueDouble(nameof(PsfDetectionSigma), 5.0) ?? 5.0;
            set {
                value = Math.Max(1, Math.Min(50, value));
                accessor?.SetValueDouble(nameof(PsfDetectionSigma), value);
                RaisePropertyChanged();
            }
        }

        // Half-size of each star cutout, in original pixels (model spans ±this).
        public int PsfCutoutRadius {
            get => accessor?.GetValueInt32(nameof(PsfCutoutRadius), 8) ?? 8;
            set {
                value = Math.Max(3, Math.Min(40, value));
                accessor?.SetValueInt32(nameof(PsfCutoutRadius), value);
                RaisePropertyChanged();
            }
        }

        public int PsfOversampling {
            get => accessor?.GetValueInt32(nameof(PsfOversampling), 2) ?? 2;
            set {
                value = Math.Max(1, Math.Min(4, value));
                accessor?.SetValueInt32(nameof(PsfOversampling), value);
                RaisePropertyChanged();
            }
        }

        public int PsfMaxStars {
            get => accessor?.GetValueInt32(nameof(PsfMaxStars), 200) ?? 200;
            set {
                value = Math.Max(1, Math.Min(5000, value));
                accessor?.SetValueInt32(nameof(PsfMaxStars), value);
                RaisePropertyChanged();
            }
        }

        // Minimum number of connected pixels above the detection threshold for a
        // candidate to count as a star — rejects single hot pixels and tiny artifacts.
        public int PsfMinConnectedPixels {
            get => accessor?.GetValueInt32(nameof(PsfMinConnectedPixels), 4) ?? 4;
            set {
                value = Math.Max(1, Math.Min(100, value));
                accessor?.SetValueInt32(nameof(PsfMinConnectedPixels), value);
                RaisePropertyChanged();
            }
        }

        // Minimum separation (px) between two star centres — drops detections that land
        // too close together (e.g. one bright star whose blob got split).
        public int PsfMinSeparation {
            get => accessor?.GetValueInt32(nameof(PsfMinSeparation), 8) ?? 8;
            set {
                value = Math.Max(0, Math.Min(500, value));
                accessor?.SetValueInt32(nameof(PsfMinSeparation), value);
                RaisePropertyChanged();
            }
        }

        private void RaiseAllChanged() {
            RaisePropertyChanged(nameof(ShowFitOverlay));
            RaisePropertyChanged(nameof(FitFunction));
            RaisePropertyChanged(nameof(PolynomialDegree));
            RaisePropertyChanged(nameof(IsPolynomial));
            RaisePropertyChanged(nameof(PsfCombineMethod));
            RaisePropertyChanged(nameof(PsfSigmaClip));
            RaisePropertyChanged(nameof(PsfSigmaClipValue));
            RaisePropertyChanged(nameof(PsfDetectionSigma));
            RaisePropertyChanged(nameof(PsfCutoutRadius));
            RaisePropertyChanged(nameof(PsfOversampling));
            RaisePropertyChanged(nameof(PsfMaxStars));
            RaisePropertyChanged(nameof(PsfMinConnectedPixels));
            RaisePropertyChanged(nameof(PsfMinSeparation));
        }
    }
}
