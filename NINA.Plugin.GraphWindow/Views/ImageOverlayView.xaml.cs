using NINA.Core.Utility;
using NINA.Plugin.GraphWindow.Dockables;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace NINA.Plugin.GraphWindow.Views {

    public partial class ImageOverlayView : UserControl {
        // Stroke metrics expressed in *screen* pixels; we scale them down by the current
        // zoom factor so that lines stay visually thin even when the image is zoomed in.
        private const double BaseStrokeThickness = 1.5;
        private static readonly double[] BaseDashArray = { 4, 2 };

        private bool dragging;
        private Point dragStartDisplay;
        private Shape activeShape;

        private bool panning;
        private Point panLastOuter;

        private GraphWindowDockable vm;

        public ImageOverlayView() {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private GraphWindowDockable Vm => DataContext as GraphWindowDockable;

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) {
            if (vm != null) vm.PropertyChanged -= VmPropertyChanged;
            vm = e.NewValue as GraphWindowDockable;
            if (vm != null) vm.PropertyChanged += VmPropertyChanged;
        }

        private void VmPropertyChanged(object sender, PropertyChangedEventArgs e) {
            if (e.PropertyName == nameof(GraphWindowDockable.Mode)) {
                Dispatcher.BeginInvoke(new Action(RedrawShapeForCurrentMode));
            }
        }

        // ─── ROI selection (left button) ───────────────────────────────────────

        private void OverlayCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
            if (Vm == null || ImageHost.Source == null) return;
            dragStartDisplay = e.GetPosition(OverlayCanvas);
            dragging = true;
            OverlayCanvas.Children.Clear();
            activeShape = Vm.IsLineMode ? (Shape)NewLine(dragStartDisplay) : NewRect(dragStartDisplay);
            OverlayCanvas.Children.Add(activeShape);
            OverlayCanvas.CaptureMouse();
        }

        private void OverlayCanvas_MouseMove(object sender, MouseEventArgs e) {
            if (!dragging || activeShape == null) return;
            var p = e.GetPosition(OverlayCanvas);
            UpdateShape(p);
            ApplyRoi(p);
        }

        private void OverlayCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) {
            if (!dragging) return;
            dragging = false;
            OverlayCanvas.ReleaseMouseCapture();
            ApplyRoi(e.GetPosition(OverlayCanvas));
        }

        private void OverlayCanvas_SizeChanged(object sender, SizeChangedEventArgs e) {
            // The shape is in canvas display-pixel coords, but the ROI in the VM is in
            // image-pixel coords. When the panel is resized (eg. dragging the splitter
            // between image and plot), re-project the ROI back to display space so the
            // overlay keeps tracking the pixels it was originally drawn around.
            RedrawShapeForCurrentMode();
        }

        private Line NewLine(Point p) {
            double s = CurrentScale();
            var l = new Line {
                X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y,
                Stroke = AccentBrush(),
                StrokeThickness = BaseStrokeThickness / s,
                StrokeDashArray = ScaledDashes(s)
            };
            return l;
        }

        private Rectangle NewRect(Point p) {
            double s = CurrentScale();
            var r = new Rectangle {
                Stroke = AccentBrush(),
                StrokeThickness = BaseStrokeThickness / s,
                StrokeDashArray = ScaledDashes(s),
                Fill = new SolidColorBrush(Color.FromArgb(20, 0xFF, 0xC1, 0x07))
            };
            Canvas.SetLeft(r, p.X);
            Canvas.SetTop(r, p.Y);
            return r;
        }

        private static Brush AccentBrush() =>
            new SolidColorBrush(Color.FromArgb(220, 0xFF, 0xC1, 0x07));

        private static DoubleCollection ScaledDashes(double scale) =>
            new DoubleCollection { BaseDashArray[0] / scale, BaseDashArray[1] / scale };

        private double CurrentScale() {
            double s = ContentTransform.Matrix.M11;
            return s > 0 ? s : 1.0;
        }

        private void UpdateOverlayStrokeMetrics() {
            double s = CurrentScale();
            double t = BaseStrokeThickness / s;
            var dashes = ScaledDashes(s);
            foreach (var child in OverlayCanvas.Children) {
                if (child is Shape sh) {
                    sh.StrokeThickness = t;
                    sh.StrokeDashArray = dashes;
                }
            }
        }

        private void UpdateShape(Point p) {
            switch (activeShape) {
                case Line l:
                    l.X2 = p.X; l.Y2 = p.Y;
                    break;
                case Rectangle r:
                    var left = Math.Min(p.X, dragStartDisplay.X);
                    var top = Math.Min(p.Y, dragStartDisplay.Y);
                    Canvas.SetLeft(r, left);
                    Canvas.SetTop(r, top);
                    r.Width = Math.Abs(p.X - dragStartDisplay.X);
                    r.Height = Math.Abs(p.Y - dragStartDisplay.Y);
                    break;
            }
        }

        private void ApplyRoi(Point endDisplay) {
            if (Vm == null || ImageHost.Source == null) return;
            if (!TryDisplayToImage(dragStartDisplay, out var imgStart)) return;
            if (!TryDisplayToImage(endDisplay, out var imgEnd)) return;
            // Defend against any downstream exception (e.g. an OxyPlot reattachment race
            // we couldn't catch deeper) so an inner failure can't propagate into the WPF
            // input pipeline and crash the host.
            try {
                Vm.SetRoi(imgStart.X, imgStart.Y, imgEnd.X, imgEnd.Y);
            } catch (Exception ex) {
                Logger.Error(ex);
            }
        }

        // ─── Mode-driven shape morphing ────────────────────────────────────────

        private void RedrawShapeForCurrentMode() {
            if (Vm == null || !Vm.HasRoi || dragging) return;
            if (ImageHost.Source is not BitmapSource) return;
            if (!TryImageToDisplay(new Point(Vm.RoiX0Image, Vm.RoiY0Image), out var ds)) return;
            if (!TryImageToDisplay(new Point(Vm.RoiX1Image, Vm.RoiY1Image), out var de)) return;

            OverlayCanvas.Children.Clear();
            if (Vm.IsLineMode) {
                var l = new Line {
                    X1 = ds.X, Y1 = ds.Y, X2 = de.X, Y2 = de.Y,
                    Stroke = AccentBrush()
                };
                OverlayCanvas.Children.Add(l);
                activeShape = l;
            } else {
                var r = new Rectangle {
                    Stroke = AccentBrush(),
                    Fill = new SolidColorBrush(Color.FromArgb(20, 0xFF, 0xC1, 0x07)),
                    Width = Math.Abs(de.X - ds.X),
                    Height = Math.Abs(de.Y - ds.Y)
                };
                Canvas.SetLeft(r, Math.Min(ds.X, de.X));
                Canvas.SetTop(r, Math.Min(ds.Y, de.Y));
                OverlayCanvas.Children.Add(r);
                activeShape = r;
                dragStartDisplay = ds; // so subsequent mid-drag math uses the right anchor
            }
            UpdateOverlayStrokeMetrics();
        }

        // ─── Coordinate conversion ─────────────────────────────────────────────

        // Map a point in OverlayCanvas display coordinates to source-image pixel
        // coordinates. Independent of the outer RenderTransform: OverlayCanvas-local
        // coords are already pre-transform.
        private bool TryDisplayToImage(Point display, out Point image) {
            image = default;
            if (ImageHost.Source is not BitmapSource bmp) return false;
            double dispW = OverlayCanvas.ActualWidth;
            double dispH = OverlayCanvas.ActualHeight;
            double pixW = bmp.PixelWidth;
            double pixH = bmp.PixelHeight;
            if (dispW <= 0 || dispH <= 0 || pixW <= 0 || pixH <= 0) return false;

            double scale = Math.Min(dispW / pixW, dispH / pixH);
            double drawnW = scale * pixW;
            double drawnH = scale * pixH;
            double offsetX = (dispW - drawnW) / 2.0;
            double offsetY = (dispH - drawnH) / 2.0;

            double x = (display.X - offsetX) / scale;
            double y = (display.Y - offsetY) / scale;
            x = Math.Max(0, Math.Min(pixW - 1, x));
            y = Math.Max(0, Math.Min(pixH - 1, y));
            image = new Point(x, y);
            return true;
        }

        private bool TryImageToDisplay(Point image, out Point display) {
            display = default;
            if (ImageHost.Source is not BitmapSource bmp) return false;
            double dispW = OverlayCanvas.ActualWidth;
            double dispH = OverlayCanvas.ActualHeight;
            double pixW = bmp.PixelWidth;
            double pixH = bmp.PixelHeight;
            if (dispW <= 0 || dispH <= 0 || pixW <= 0 || pixH <= 0) return false;

            double scale = Math.Min(dispW / pixW, dispH / pixH);
            double drawnW = scale * pixW;
            double drawnH = scale * pixH;
            double offsetX = (dispW - drawnW) / 2.0;
            double offsetY = (dispH - drawnH) / 2.0;

            display = new Point(image.X * scale + offsetX, image.Y * scale + offsetY);
            return true;
        }

        // ─── Zoom + pan + reset ────────────────────────────────────────────────

        private void Root_MouseWheel(object sender, MouseWheelEventArgs e) {
            var local = e.GetPosition(ContentGrid);
            double factor = e.Delta > 0 ? 1.2 : 1.0 / 1.2;
            var m = ContentTransform.Matrix;
            m.ScaleAtPrepend(factor, factor, local.X, local.Y);
            if (m.M11 < 1.0) m = Matrix.Identity;
            else if (m.M11 > 40.0) return;
            ContentTransform.Matrix = m;
            UpdateOverlayStrokeMetrics();
            e.Handled = true;
        }

        private void Root_MouseRightButtonDown(object sender, MouseButtonEventArgs e) {
            panning = true;
            panLastOuter = e.GetPosition(Root);
            Root.CaptureMouse();
            e.Handled = true;
        }

        private void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e) {
            if (!panning) return;
            panning = false;
            Root.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void Root_MouseMove(object sender, MouseEventArgs e) {
            if (!panning) return;
            var p = e.GetPosition(Root);
            var dx = p.X - panLastOuter.X;
            var dy = p.Y - panLastOuter.Y;
            panLastOuter = p;
            var m = ContentTransform.Matrix;
            m.Translate(dx, dy);
            ContentTransform.Matrix = m;
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e) {
            ContentTransform.Matrix = Matrix.Identity;
            UpdateOverlayStrokeMetrics();
        }
    }
}
