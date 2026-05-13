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
using System.Windows.Media.Media3D;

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
            Surface3DModel = null;
            AxisRanges = null;
        }

        private PlotModel plotModel;
        public PlotModel PlotModel {
            get => plotModel;
            private set { plotModel = value; RaisePropertyChanged(); }
        }

        private Model3D surface3DModel;
        public Model3D Surface3DModel {
            get => surface3DModel;
            private set { surface3DModel = value; RaisePropertyChanged(); }
        }

        private AxisRanges axisRanges;
        public AxisRanges AxisRanges {
            get => axisRanges;
            private set { axisRanges = value; RaisePropertyChanged(); }
        }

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

        private void RecomputePlot() {
            if (!HasRoi || RenderedImage?.RawImageData?.Data?.FlatArray == null) {
                PlotModel = null;
                Surface3DModel = null;
                return;
            }
            var data = RenderedImage.RawImageData;
            int w = data.Properties.Width;
            int h = data.Properties.Height;
            var flat = data.Data.FlatArray;

            if (Mode == GraphMode.Line) {
                var profile = PixelSampler.LineProfile(flat, w, h, roiX0, roiY0, roiX1, roiY1);
                PlotModel = PlotBuilder.Line(profile);
                Surface3DModel = null;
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
                    Surface3DModel = null;
                    AxisRanges = null;
                    break;
                case GraphMode.ColumnMean:
                    PlotModel = PlotBuilder.ColumnMean(PixelSampler.ColumnMean(box));
                    Surface3DModel = null;
                    AxisRanges = null;
                    break;
                case GraphMode.Heatmap:
                    PlotModel = PlotBuilder.Heatmap(box);
                    Surface3DModel = null;
                    AxisRanges = null;
                    break;
                case GraphMode.Surface3D:
                    PlotModel = null;
                    var pkg = SurfaceBuilder.BuildSurface(box, boxX0, boxY0);
                    Surface3DModel = pkg.Model;
                    AxisRanges = pkg.Ranges;
                    break;
            }
        }
    }
}
