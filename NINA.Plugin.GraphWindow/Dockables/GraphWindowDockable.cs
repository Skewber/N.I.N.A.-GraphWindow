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
                new("PSF (2D + profiles)", GraphMode.PsfProfiles),
                new("PSF (3D surface)",    GraphMode.PsfSurface3D),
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
            // Fit and PSF settings both affect the rendered plot; settings changes are
            // user-driven and infrequent, so just recompute on any of them.
            RecomputePlot();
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
                RaisePropertyChanged(nameof(IsPsfMode));
                RaisePropertyChanged(nameof(ShowDragHint));
                RecomputePlot();
            }
        }

        public bool IsLineMode => Mode == GraphMode.Line;
        public bool IsBoxMode => Mode.IsBox();
        public bool IsCollapseMode => Mode.IsCollapse();
        public bool IsPsfMode => Mode.IsPsf();

        // Fitting applies to the 1-D profile modes and the PSF marginal cuts; the
        // toolbar "Show fit" checkbox uses this to show/hide itself.
        public bool IsFitMode => IsLineMode || IsCollapseMode || Mode == GraphMode.PsfProfiles;

        // The "drag a line or box" hint is only useful when no ROI is set and the
        // current mode actually needs one (PSF modes work on the whole frame).
        public bool ShowDragHint => !HasRoi && !Mode.IsPsf();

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
            private set { hasRoi = value; RaisePropertyChanged(); RaisePropertyChanged(nameof(ShowDragHint)); }
        }

        public void SetRoi(double x0, double y0, double x1, double y1) {
            roiX0 = x0; roiY0 = y0; roiX1 = x1; roiY1 = y1;
            HasRoi = true;
            RecomputePlot();
        }

        public void ClearRoi() {
            HasRoi = false;
            // Re-run: PSF modes fall back to whole-frame detection; the other modes
            // clear their plot and show the drag hint again.
            RecomputePlot();
        }

        // When set, PSF modes treat the drawn ROI as a region to EXCLUDE from star
        // detection (search the whole frame minus the box) instead of the region to
        // search within. Lets the user mask out a nebula / galaxy whose diffuse
        // structure would otherwise be picked up as spurious stars. Surfaced as a
        // toolbar toggle (next to "Show fit") that stays visible in PSF modes, so it's
        // an explicit, persistent preference rather than hidden state — toggling it with
        // no box drawn simply has no effect until one is.
        private bool psfRoiExclude;
        public bool PsfRoiExclude {
            get => psfRoiExclude;
            set {
                if (psfRoiExclude == value) return;
                psfRoiExclude = value;
                RaisePropertyChanged();
                RecomputePlot();
            }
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

        // ─── PSF mode state ────────────────────────────────────────────────────
        // Three separate factories so the 2-D PSF view can host three independent
        // PlotViews (heatmap + horizontal cut + vertical cut), each building its own
        // PlotModel — same single-owner reasoning as PlotModelFactory above.
        private Func<PlotModel> psfHeatmapFactory;
        public Func<PlotModel> PsfHeatmapFactory {
            get => psfHeatmapFactory;
            private set { psfHeatmapFactory = value; RaisePropertyChanged(); }
        }

        private Func<PlotModel> psfHProfileFactory;
        public Func<PlotModel> PsfHProfileFactory {
            get => psfHProfileFactory;
            private set { psfHProfileFactory = value; RaisePropertyChanged(); }
        }

        private Func<PlotModel> psfVProfileFactory;
        public Func<PlotModel> PsfVProfileFactory {
            get => psfVProfileFactory;
            private set { psfVProfileFactory = value; RaisePropertyChanged(); }
        }

        private bool psfProfilesVisible;
        public bool PsfProfilesVisible {
            get => psfProfilesVisible;
            private set { psfProfilesVisible = value; RaisePropertyChanged(); }
        }

        private string psfMessage;
        public string PsfMessage {
            get => psfMessage;
            private set {
                psfMessage = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(HasPsfMessage));
            }
        }
        public bool HasPsfMessage => !string.IsNullOrEmpty(psfMessage);

        // Stars used in the current ePSF; the image overlay marks each one.
        private IReadOnlyList<DetectedStar> psfStars;
        public IReadOnlyList<DetectedStar> PsfStars {
            get => psfStars;
            private set { psfStars = value; RaisePropertyChanged(); }
        }

        // Radius (image pixels) the overlay uses to draw the star markers.
        public double PsfMarkerRadius => GraphWindowSettings.Instance.PsfCutoutRadius;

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
            if (RenderedImage?.RawImageData?.Data?.FlatArray == null) {
                ClearPlots();
                return;
            }
            var data = RenderedImage.RawImageData;
            int w = data.Properties.Width;
            int h = data.Properties.Height;
            var flat = data.Data.FlatArray;

            // PSF modes detect their own stars (over the whole frame, or a drawn ROI),
            // so they run before the ROI-required guard below.
            if (Mode.IsPsf()) {
                RecomputePsf(flat, w, h);
                return;
            }

            if (!HasRoi) {
                ClearPlots();
                return;
            }

            // A 1-D / box mode is active; make sure no stale PSF overlay is showing.
            ClearPsfState();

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

        private void RecomputePsf(ushort[] flat, int w, int h) {
            // PSF modes don't use the 1-D/box plot or the box-stats strip.
            PlotModelFactory = null;
            StarMetrics = null;
            Surface3D = null;

            var s = GraphWindowSettings.Instance;

            // Detection region. With an ROI in the default (include) mode the search is
            // limited to the box; in exclude mode the search covers the whole frame but
            // the box is masked out (skips a nebula / galaxy). With no ROI it's the whole
            // frame either way.
            int rx0, ry0, rx1, ry1;
            int exX0 = -1, exY0 = -1, exX1 = -1, exY1 = -1;
            if (HasRoi && !PsfRoiExclude) {
                rx0 = (int)Math.Round(Math.Min(roiX0, roiX1));
                ry0 = (int)Math.Round(Math.Min(roiY0, roiY1));
                rx1 = (int)Math.Round(Math.Max(roiX0, roiX1));
                ry1 = (int)Math.Round(Math.Max(roiY0, roiY1));
            } else {
                rx0 = 0; ry0 = 0; rx1 = w - 1; ry1 = h - 1;
                if (HasRoi && PsfRoiExclude) {
                    exX0 = (int)Math.Round(Math.Min(roiX0, roiX1));
                    exY0 = (int)Math.Round(Math.Min(roiY0, roiY1));
                    exX1 = (int)Math.Round(Math.Max(roiX0, roiX1));
                    exY1 = (int)Math.Round(Math.Max(roiY0, roiY1));
                }
            }

            var stars = StarDetector.Detect(flat, w, h, rx0, ry0, rx1, ry1,
                                            s.PsfDetectionSigma, s.PsfCutoutRadius, s.PsfMaxStars,
                                            s.PsfMinConnectedPixels, s.PsfMinSeparation,
                                            exX0, exY0, exX1, exY1);
            if (stars.Count == 0) {
                PsfStars = null;
                PsfProfilesVisible = false;
                PsfHeatmapFactory = null;
                PsfHProfileFactory = null;
                PsfVProfileFactory = null;
                PsfMessage = "No suitable stars detected. Lower the detection threshold on the " +
                             "plugin Options page, or draw a box around well-sampled, unsaturated stars.";
                return;
            }

            var psf = EpsfBuilder.Build(flat, w, h, stars, s.PsfCutoutRadius, s.PsfOversampling,
                                        s.PsfCombineMethod, s.PsfSigmaClip, s.PsfSigmaClipValue);
            PsfStars = stars;
            PsfMessage = null;
            if (psf == null) {
                PsfProfilesVisible = false;
                return;
            }

            if (Mode == GraphMode.PsfSurface3D) {
                PsfProfilesVisible = false;
                PsfHeatmapFactory = null;
                PsfHProfileFactory = null;
                PsfVProfileFactory = null;
                Surface3D = SurfaceBuilder.BuildSurface(psf.Model, psf.CutoutRadius);
            } else {
                var hFit = TryFitProfile(psf.ProfileX, psf.HProfile);
                var vFit = TryFitProfile(psf.ProfileX, psf.VProfile);
                var model = psf.Model;
                var px = psf.ProfileX;
                var hp = psf.HProfile;
                var vp = psf.VProfile;
                double cr = psf.CutoutRadius;
                PsfHeatmapFactory = () => PlotBuilder.PsfHeatmap(model, cr);
                PsfHProfileFactory = () => PlotBuilder.PsfProfile(px, hp, hFit, false, cr);
                PsfVProfileFactory = () => PlotBuilder.PsfProfile(px, vp, vFit, true, cr);
                PsfProfilesVisible = true;
            }
        }

        private void ClearPlots() {
            PlotModelFactory = null;
            Surface3D = null;
            StarMetrics = null;
            ClearPsfState();
        }

        private void ClearPsfState() {
            PsfProfilesVisible = false;
            PsfStars = null;
            PsfMessage = null;
            PsfHeatmapFactory = null;
            PsfHProfileFactory = null;
            PsfVProfileFactory = null;
        }

        // Fit a PSF marginal cut. Mirrors TryFit but takes explicit (sub-pixel) x values.
        private static FitResult TryFitProfile(double[] xs, double[] ys) {
            var s = GraphWindowSettings.Instance;
            if (!s.ShowFitOverlay || xs == null || ys == null || ys.Length < 4) return null;
            try {
                return CurveFitter.Fit(s.FitFunction, xs, ys, s.PolynomialDegree);
            } catch (Exception ex) {
                Logger.Debug("PSF profile fit failed: " + ex.Message);
                return null;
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
