using NINA.Plugin.GraphWindow.Dockables;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NINA.Plugin.GraphWindow.Views {

    public partial class ImageOverlayView : UserControl {
        private bool dragging;
        private Point dragStartDisplay;
        private Shape activeShape;

        private bool panning;
        private Point panLastOuter;

        public ImageOverlayView() {
            InitializeComponent();
        }

        private GraphWindowDockable Vm => DataContext as GraphWindowDockable;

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

        private Line NewLine(Point p) => new Line {
            X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y,
            Stroke = new SolidColorBrush(Color.FromArgb(220, 0xFF, 0xC1, 0x07)),
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 2 }
        };

        private Rectangle NewRect(Point p) {
            var r = new Rectangle {
                Stroke = new SolidColorBrush(Color.FromArgb(220, 0xFF, 0xC1, 0x07)),
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                Fill = new SolidColorBrush(Color.FromArgb(20, 0xFF, 0xC1, 0x07))
            };
            Canvas.SetLeft(r, p.X);
            Canvas.SetTop(r, p.Y);
            return r;
        }

        private void UpdateShape(Point p) {
            switch (activeShape) {
                case Line l:
                    l.X2 = p.X; l.Y2 = p.Y;
                    break;
                case Rectangle r:
                    var left = System.Math.Min(p.X, dragStartDisplay.X);
                    var top = System.Math.Min(p.Y, dragStartDisplay.Y);
                    Canvas.SetLeft(r, left);
                    Canvas.SetTop(r, top);
                    r.Width = System.Math.Abs(p.X - dragStartDisplay.X);
                    r.Height = System.Math.Abs(p.Y - dragStartDisplay.Y);
                    break;
            }
        }

        private void ApplyRoi(Point endDisplay) {
            if (Vm == null || ImageHost.Source == null) return;
            if (!TryDisplayToImage(dragStartDisplay, out var imgStart)) return;
            if (!TryDisplayToImage(endDisplay, out var imgEnd)) return;
            Vm.SetRoi(imgStart.X, imgStart.Y, imgEnd.X, imgEnd.Y);
        }

        // Map a point in OverlayCanvas display coordinates to source-image pixel
        // coordinates, accounting for Uniform stretch letterboxing. Independent of the
        // outer RenderTransform: OverlayCanvas-local coords are already pre-transform.
        private bool TryDisplayToImage(Point display, out Point image) {
            image = default;
            if (ImageHost.Source is not System.Windows.Media.Imaging.BitmapSource bmp) return false;
            double dispW = OverlayCanvas.ActualWidth;
            double dispH = OverlayCanvas.ActualHeight;
            double pixW = bmp.PixelWidth;
            double pixH = bmp.PixelHeight;
            if (dispW <= 0 || dispH <= 0 || pixW <= 0 || pixH <= 0) return false;

            double scale = System.Math.Min(dispW / pixW, dispH / pixH);
            double drawnW = scale * pixW;
            double drawnH = scale * pixH;
            double offsetX = (dispW - drawnW) / 2.0;
            double offsetY = (dispH - drawnH) / 2.0;

            double x = (display.X - offsetX) / scale;
            double y = (display.Y - offsetY) / scale;
            x = System.Math.Max(0, System.Math.Min(pixW - 1, x));
            y = System.Math.Max(0, System.Math.Min(pixH - 1, y));
            image = new Point(x, y);
            return true;
        }

        // ─── Zoom + pan + reset ────────────────────────────────────────────────

        private void Root_MouseWheel(object sender, MouseWheelEventArgs e) {
            // Zoom around the cursor: prepend a scale-at-center to keep the point
            // under the mouse stationary on the screen.
            var local = e.GetPosition(ContentGrid);
            double factor = e.Delta > 0 ? 1.2 : 1.0 / 1.2;
            var m = ContentTransform.Matrix;
            m.ScaleAtPrepend(factor, factor, local.X, local.Y);
            // Clamp combined scale to a sensible range; M11 is the X scale factor.
            if (m.M11 < 1.0) m = Matrix.Identity;
            else if (m.M11 > 40.0) return;
            ContentTransform.Matrix = m;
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
        }
    }
}
