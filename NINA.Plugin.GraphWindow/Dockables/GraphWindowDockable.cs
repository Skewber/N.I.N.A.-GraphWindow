using NINA.Core.Utility;
using NINA.Image.Interfaces;
using NINA.Plugin.GraphWindow.Plots;
using NINA.Plugin.GraphWindow.Plots.Fitting;
using NINA.Profile.Interfaces;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.WPF.Base.ViewModel;
using OxyPlot;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NINA.Plugin.GraphWindow.Dockables {

    [Export(typeof(IDockableVM))]
    public class GraphWindowDockable : DockableVM {
        private readonly IImageControlVM imageControlVM;

        [ImportingConstructor]
        public GraphWindowDockable(IProfileService profileService, IImageControlVM imageControlVM)
            : base(profileService) {

            this.imageControlVM = imageControlVM;
            Title = "Graph Window";
            CanClose = true;
            ImageGeometry = LoadHeaderIcon();

            // Hook into the main image control: when a new image is displayed,
            // refresh our overlay surface and raw-data reference.
            imageControlVM.PropertyChanged += OnImageControlPropertyChanged;
            PullCurrentImage();

            // Re-run the plot when the user toggles the fit overlay or picks a new fit
            // function on the plugin options page.
            GraphWindowSettings.Instance.PropertyChanged += OnSettingsChanged;

            SetModeCommand = new RelayCommand(p => {
                if (p is GraphMode m) Mode = m;
            });

            // Items for the toolbar dropdowns. Built once; the user-facing labels live
            // here so the XAML stays free of hard-coded strings.
            AllModes = new List<NamedItem<GraphMode>> {
                new("Line profile",   GraphMode.Line),
                new("Row profile",    GraphMode.RowCollapse),
                new("Column profile", GraphMode.ColumnCollapse),
                new("Heatmap",        GraphMode.Heatmap),
                new("3D surface",     GraphMode.Surface3D),
            };
            AllCollapseMethods = new List<NamedItem<CollapseMethod>> {
                new("Mean",    CollapseMethod.Mean),
                new("Median",  CollapseMethod.Median),
                new("Std dev", CollapseMethod.StdDeviation),
                new("Max",     CollapseMethod.Max),
                new("Min",     CollapseMethod.Min),
            };

            Mode = GraphMode.Line;
        }

        public IReadOnlyList<NamedItem<GraphMode>> AllModes { get; }
        public IReadOnlyList<NamedItem<CollapseMethod>> AllCollapseMethods { get; }

        // Exposed so the toolbar's "Fit" checkbox can two-way bind to the persisted
        // setting without the dockable needing its own duplicate property.
        public GraphWindowSettings Settings => GraphWindowSettings.Instance;

        // Pulls the GeometryGroup defined in GraphWindowDockableTemplates.xaml and
        // freezes it so DockableVM's ImageGeometry property is safe to share across
        // threads/visual trees.
        private static GeometryGroup LoadHeaderIcon() {
            try {
                var dict = new ResourceDictionary {
                    Source = new Uri(
                        "NINA.Plugin.GraphWindow;component/Dockables/GraphWindowDockableTemplates.xaml",
                        UriKind.RelativeOrAbsolute)
                };
                if (dict["GraphWindowIconGeometry"] is GeometryGroup g) {
                    if (g.CanFreeze) g.Freeze();
                    return g;
                }
            } catch (Exception ex) {
                Logger.Debug("Failed to load Graph Window header icon: " + ex.Message);
            }
            return null;
        }

        // DockableVM has no Dispose; nothing to override. Provided so the host can call
        // this if it ever holds a typed reference, and to unhook our event subscription.
        public void Dispose() {
            imageControlVM.PropertyChanged -= OnImageControlPropertyChanged;
            GraphWindowSettings.Instance.PropertyChanged -= OnSettingsChanged;
        }

        private void OnSettingsChanged(object sender, PropertyChangedEventArgs e) {
            // Only the fit-related settings affect the rendered plot.
            if (e.PropertyName == nameof(GraphWindowSettings.ShowFitOverlay)
                || e.PropertyName == nameof(GraphWindowSettings.FitFunction)
                || e.PropertyName == nameof(GraphWindowSettings.PolynomialDegree)) {
                RecomputePlot();
            }
        }

        // ─── Bindable state ────────────────────────────────────────────────────

        private BitmapSource displayImage;
        public BitmapSource DisplayImage {
            get => displayImage;
            private set { displayImage = value; RaisePropertyChanged(); RecomputePlot(); }
        }

        private IRenderedImage renderedImage;
        public IRenderedImage RenderedImage {
            get => renderedImage;
            private set { renderedImage = value; RaisePropertyChanged(); }
        }

        private GraphMode mode;
        public GraphMode Mode {
            get => mode;
            set {
                if (mode == value) return;
                mode = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(IsLineMode));
                RaisePropertyChanged(nameof(IsBoxMode));
                RaisePropertyChanged(nameof(IsCollapseMode));
                RaisePropertyChanged(nameof(IsFitMode));
                RecomputePlot();
            }
        }

        public bool IsLineMode => Mode == GraphMode.Line;
        public bool IsBoxMode => Mode.IsBox();
        public bool IsCollapseMode => Mode.IsCollapse();

        // Fitting only makes sense for the three 1-D profile modes; the toolbar
        // checkbox uses this to show/hide itself.
        public bool IsFitMode => IsLineMode || IsCollapseMode;

        private CollapseMethod collapseMethod = CollapseMethod.Mean;
        public CollapseMethod CollapseMethod {
            get => collapseMethod;
            set {
                if (collapseMethod == value) return;
                collapseMethod = value;
                RaisePropertyChanged();
                RecomputePlot();
            }
        }

        private bool useSigmaClipping;
        public bool UseSigmaClipping {
            get => useSigmaClipping;
            set {
                if (useSigmaClipping == value) return;
                useSigmaClipping = value;
                RaisePropertyChanged();
                RecomputePlot();
            }
        }

        private double sigmaClipValue = 3.0;
        public double SigmaClipValue {
            get => sigmaClipValue;
            set {
                if (sigmaClipValue == value) return;
                sigmaClipValue = value;
                RaisePropertyChanged();
                if (useSigmaClipping) RecomputePlot();
            }
        }

        // ROI coordinates are in *image pixel* space; the view translates from display space.
        private double roiX0, roiY0, roiX1, roiY1;
        private bool hasRoi;
        public bool HasRoi {
            get => hasRoi;
            private set { hasRoi = value; RaisePropertyChanged(); }
        }

        public void SetRoi(double x0, double y0, double x1, double y1) {
            roiX0 = x0; roiY0 = y0; roiX1 = x1; roiY1 = y1;
            HasRoi = true;
            RecomputePlot();
        }

        public void ClearRoi() {
            HasRoi = false;
            PlotModelFactory = null;
            Surface3D = null;
            StarMetrics = null;
        }

        // We hand the view a *factory* rather than a PlotModel because OxyPlot's
        // PlotModel can only be owned by a single PlotView. AvalonDock can keep
        // two visual trees of the same dockable alive across dock/float transitions,
        // and each one's PlotView would otherwise fight over the same model. Binding
        // to a Func via FuncInvokeConverter lets every PlotView build its own copy.
        private Func<PlotModel> plotModelFactory;
        public Func<PlotModel> PlotModelFactory {
            get => plotModelFactory;
            private set { plotModelFactory = value; RaisePropertyChanged(); }
        }

        private SurfacePackage surface3D;
        public SurfacePackage Surface3D {
            get => surface3D;
            private set {
                surface3D = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(AxisRanges));
            }
        }

        public AxisRanges AxisRanges => surface3D?.Ranges;

        private StarMetrics starMetrics;
        public StarMetrics StarMetrics {
            get => starMetrics;
            private set { starMetrics = value; RaisePropertyChanged(); }
        }

        // Exposed so the image-overlay view can redraw the ROI shape (line ↔ box) in
        // display space when the user switches graph mode.
        public double RoiX0Image => roiX0;
        public double RoiY0Image => roiY0;
        public double RoiX1Image => roiX1;
        public double RoiY1Image => roiY1;

        public ICommand SetModeCommand { get; }

        // ─── Internals ─────────────────────────────────────────────────────────

        private void OnImageControlPropertyChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(IImageControlVM.Image)
                || e.PropertyName == nameof(IImageControlVM.RenderedImage)) {
                Application.Current?.Dispatcher.Invoke(PullCurrentImage);
            }
        }

        private void PullCurrentImage() {
            try {
                DisplayImage = imageControlVM.Image;
                RenderedImage = imageControlVM.RenderedImage;
            } catch (Exception ex) {
                Logger.Error(ex);
            }
        }

        private bool recomputeQueued;
        private void RecomputePlot() {
            // Coalesce — many MouseMove events during an ROI drag would otherwise rebuild
            // the OxyPlot model dozens of times per second. We queue at Background priority
            // so the UI thread can drain other input first, and skip duplicate queues.
            if (recomputeQueued) return;
            recomputeQueued = true;
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null) {
                recomputeQueued = false;
                SafeRecomputePlot();
                return;
            }
            dispatcher.BeginInvoke(new Action(() => {
                recomputeQueued = false;
                SafeRecomputePlot();
            }), DispatcherPriority.Background);
        }

        private void SafeRecomputePlot() {
            try {
                RecomputePlotCore();
            } catch (Exception ex) {
                Logger.Error(ex);
            }
        }

        private void RecomputePlotCore() {
            if (!HasRoi || RenderedImage?.RawImageData?.Data?.FlatArray == null) {
                PlotModelFactory = null;
                Surface3D = null;
                StarMetrics = null;
                return;
            }
            var data = RenderedImage.RawImageData;
            int w = data.Properties.Width;
            int h = data.Properties.Height;
            var flat = data.Data.FlatArray;

            if (Mode == GraphMode.Line) {
                var profile = PixelSampler.LineProfile(flat, w, h, roiX0, roiY0, roiX1, roiY1);
                var fit = TryFit(profile);
                PlotModelFactory = () => PlotBuilder.Line(profile, fit);
                Surface3D = null;
                // The line ROI doesn't have a 2-D extent; no box metrics to show.
                StarMetrics = null;
                return;
            }

            int x0 = (int)Math.Round(roiX0);
            int y0 = (int)Math.Round(roiY0);
            int x1 = (int)Math.Round(roiX1);
            int y1 = (int)Math.Round(roiY1);
            var box = PixelSampler.BoxRegion(flat, w, h, x0, y0, x1, y1);
            // The box pixel sampler normalised the corners; use the same normalisation for
            // the 3D axis offsets so the labels show actual image coordinates.
            int boxX0 = Math.Min(x0, x1);
            int boxY0 = Math.Min(y0, y1);

            // Star metrics apply to every box mode; the strip is shared by all of them.
            StarMetrics = StarStats.Compute(box, boxX0, boxY0);

            switch (Mode) {
                case GraphMode.RowCollapse: {
                    var values = PixelSampler.CollapseRows(box, CollapseMethod, UseSigmaClipping, SigmaClipValue);
                    var label = MethodLabel(CollapseMethod, UseSigmaClipping, SigmaClipValue);
                    var fit = TryFit(values);
                    // Row collapse plots one value per row; the X axis is image Y.
                    PlotModelFactory = () => PlotBuilder.RowProfile(values, label, boxY0, fit);
                    Surface3D = null;
                    break;
                }
                case GraphMode.ColumnCollapse: {
                    var values = PixelSampler.CollapseColumns(box, CollapseMethod, UseSigmaClipping, SigmaClipValue);
                    var label = MethodLabel(CollapseMethod, UseSigmaClipping, SigmaClipValue);
                    var fit = TryFit(values);
                    // Column collapse plots one value per column; the X axis is image X.
                    PlotModelFactory = () => PlotBuilder.ColumnProfile(values, label, boxX0, fit);
                    Surface3D = null;
                    break;
                }
                case GraphMode.Heatmap:
                    var heatBox = box;
                    PlotModelFactory = () => PlotBuilder.Heatmap(heatBox);
                    Surface3D = null;
                    break;
                case GraphMode.Surface3D:
                    PlotModelFactory = null;
                    Surface3D = SurfaceBuilder.BuildSurface(box, boxX0, boxY0);
                    break;
            }
        }

        // Shared by all three 1-D profile modes (line / row collapse / column collapse).
        private static FitResult TryFit(double[] profile) {
            var s = GraphWindowSettings.Instance;
            if (!s.ShowFitOverlay || profile == null || profile.Length < 4) return null;
            try {
                var xs = new double[profile.Length];
                for (int i = 0; i < xs.Length; i++) xs[i] = i;
                return CurveFitter.Fit(s.FitFunction, xs, profile, s.PolynomialDegree);
            } catch (Exception ex) {
                Logger.Debug("Profile fit failed: " + ex.Message);
                return null;
            }
        }

        private static string MethodLabel(CollapseMethod m, bool clip, double sigma) {
            string baseLabel = m switch {
                CollapseMethod.Mean => "Mean",
                CollapseMethod.Median => "Median",
                CollapseMethod.StdDeviation => "Std deviation",
                CollapseMethod.Max => "Max",
                CollapseMethod.Min => "Min",
                _ => "Mean"
            };
            return clip && sigma > 0 ? $"{baseLabel} (σ-clip {sigma:0.##})" : baseLabel;
        }
    }
}
