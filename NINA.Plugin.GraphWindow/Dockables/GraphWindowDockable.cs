using NINA.Core.Utility;
using NINA.Image.Interfaces;
using NINA.Plugin.GraphWindow.Plots;
using NINA.Profile.Interfaces;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.WPF.Base.ViewModel;
using OxyPlot;
using System;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Windows;
using System.Windows.Input;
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

            // Hook into the main image control: when a new image is displayed,
            // refresh our overlay surface and raw-data reference.
            imageControlVM.PropertyChanged += OnImageControlPropertyChanged;
            PullCurrentImage();

            SetModeCommand = new RelayCommand(p => {
                if (p is GraphMode m) Mode = m;
            });

            Mode = GraphMode.Line;
        }

        // DockableVM has no Dispose; nothing to override. Provided so the host can call
        // this if it ever holds a typed reference, and to unhook our event subscription.
        public void Dispose() {
            imageControlVM.PropertyChanged -= OnImageControlPropertyChanged;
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
                RecomputePlot();
            }
        }

        public bool IsLineMode => Mode == GraphMode.Line;
        public bool IsBoxMode => Mode.IsBox();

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
            PlotModel = null;
            Surface3D = null;
        }

        private PlotModel plotModel;
        public PlotModel PlotModel {
            get => plotModel;
            private set {
                plotModel = value;
                // The PropertyChanged invocation pushes synchronously through to the
                // bound oxy:PlotView, which calls OxyPlot's PlotModel.AttachPlotView.
                // OxyPlot throws if a different PlotView already owns the same model.
                // That can happen when AvalonDock briefly keeps two visual trees alive
                // for the same dockable (e.g., across a dock/float transition). The
                // currently-visible PlotView still renders fine — swallow the conflict
                // so it doesn't crash the host.
                try {
                    RaisePropertyChanged();
                } catch (InvalidOperationException ex)
                    when (ex.Message?.Contains("already in use") == true) {
                    Logger.Debug("OxyPlot reattachment ignored: " + ex.Message);
                }
            }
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
                PlotModel = null;
                Surface3D = null;
                return;
            }
            var data = RenderedImage.RawImageData;
            int w = data.Properties.Width;
            int h = data.Properties.Height;
            var flat = data.Data.FlatArray;

            if (Mode == GraphMode.Line) {
                var profile = PixelSampler.LineProfile(flat, w, h, roiX0, roiY0, roiX1, roiY1);
                PlotModel = PlotBuilder.Line(profile);
                Surface3D = null;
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

            switch (Mode) {
                case GraphMode.RowMean:
                    PlotModel = PlotBuilder.RowMean(PixelSampler.RowMean(box));
                    Surface3D = null;
                    break;
                case GraphMode.ColumnMean:
                    PlotModel = PlotBuilder.ColumnMean(PixelSampler.ColumnMean(box));
                    Surface3D = null;
                    break;
                case GraphMode.Heatmap:
                    PlotModel = PlotBuilder.Heatmap(box);
                    Surface3D = null;
                    break;
                case GraphMode.Surface3D:
                    PlotModel = null;
                    Surface3D = SurfaceBuilder.BuildSurface(box, boxX0, boxY0);
                    break;
            }
        }
    }
}
