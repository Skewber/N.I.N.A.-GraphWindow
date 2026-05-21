using NINA.Plugin.GraphWindow.Plots;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace NINA.Plugin.GraphWindow.Views {

    /// Minimal interactive 3-D viewport. Mouse drag orbits, wheel dollies. The view
    /// dynamically rebuilds tick marks on every camera change so they always sit on the
    /// front-facing edges of the box; numeric tick labels are projected from 3D to a
    /// 2-D Canvas overlay so they stay screen-aligned and readable.
    public partial class Surface3DView : UserControl {
        public static readonly DependencyProperty SurfaceDataProperty = DependencyProperty.Register(
            nameof(SurfaceData), typeof(SurfacePackage), typeof(Surface3DView),
            new PropertyMetadata(null, OnSurfaceDataChanged));

        public SurfacePackage SurfaceData {
            get => (SurfacePackage)GetValue(SurfaceDataProperty);
            set => SetValue(SurfaceDataProperty, value);
        }

        private bool dragging;
        private Point lastMouse;
        private double yaw;
        private double pitch;
        private double distance = 100;
        private Point3D target = new Point3D(0, 0, 0);

        public Surface3DView() {
            InitializeComponent();
        }

        private static void OnSurfaceDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
            var view = (Surface3DView)d;
            var pkg = e.NewValue as SurfacePackage;
            view.MeshVisual.Content = pkg?.BaseModel;
            if (pkg != null) view.FitCameraToData(pkg);
            view.UpdateTicksAndLabels();
        }

        private void FitCameraToData(SurfacePackage pkg) {
            target = new Point3D(pkg.XExtent / 2, pkg.YExtent / 2, pkg.ZExtent / 2);
            double diag = Math.Sqrt(pkg.XExtent * pkg.XExtent + pkg.YExtent * pkg.YExtent + pkg.ZExtent * pkg.ZExtent);
            distance = diag * 1.6;
            yaw = -Math.PI / 4;
            pitch = Math.PI / 5;
            UpdateCamera();
        }

        private void UpdateCamera() {
            double cp = Math.Cos(pitch);
            double sp = Math.Sin(pitch);
            double cy = Math.Cos(yaw);
            double sy = Math.Sin(yaw);
            var offset = new Vector3D(distance * cp * cy, distance * cp * sy, distance * sp);
            var position = target + offset;
            Camera.Position = position;
            Camera.LookDirection = (Point3D)target - position;
            Camera.UpDirection = new Vector3D(0, 0, 1);
            UpdateTicksAndLabels();
        }

        // ─── Mouse interaction ─────────────────────────────────────────────────

        private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
            dragging = true;
            lastMouse = e.GetPosition(Viewport);
            Viewport.CaptureMouse();
        }

        private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) {
            dragging = false;
            Viewport.ReleaseMouseCapture();
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e) {
            if (!dragging) return;
            var p = e.GetPosition(Viewport);
            var dx = p.X - lastMouse.X;
            var dy = p.Y - lastMouse.Y;
            lastMouse = p;
            yaw -= dx * 0.01;
            pitch += dy * 0.01;
            double limit = Math.PI / 2 - 0.05;
            if (pitch > limit) pitch = limit;
            if (pitch < -limit) pitch = -limit;
            UpdateCamera();
        }

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e) {
            double factor = e.Delta > 0 ? 0.9 : 1.1;
            distance = Math.Max(1.0, distance * factor);
            UpdateCamera();
        }

        private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) {
            UpdateTicksAndLabels();
        }

        // ─── Dynamic ticks and projected labels ────────────────────────────────

        private void UpdateTicksAndLabels() {
            LabelCanvas.Children.Clear();
            if (SurfaceData == null || Viewport.ActualWidth <= 0 || Viewport.ActualHeight <= 0) {
                TicksVisual.Content = null;
                return;
            }

            double xExt = SurfaceData.XExtent;
            double yExt = SurfaceData.YExtent;
            double zExt = SurfaceData.ZExtent;
            var ranges = SurfaceData.Ranges;

            // Project all 4 bottom corners; we'll use their screen positions to decide
            // which edges should carry tick marks.
            Point pBL = Project(new Point3D(0,    0,    0));      // back-left  (XY origin)
            Point pBR = Project(new Point3D(xExt, 0,    0));      // back-right
            Point pFL = Project(new Point3D(0,    yExt, 0));      // front-left
            Point pFR = Project(new Point3D(xExt, yExt, 0));      // front-right

            // X axis ticks go on the bottom edge running along X. Of the two candidates
            // (Y=0 vs Y=yExt), the "front" one (closer to the bottom of the screen, ie
            // larger screen-Y) is more visible — put the ticks there.
            bool xAxisAtYZero = (pBL.Y + pBR.Y) > (pFL.Y + pFR.Y);
            double xAxisY = xAxisAtYZero ? 0 : yExt;
            var xTickDir = new Vector3D(0, xAxisAtYZero ? -1 : 1, 0);

            // Y axis ticks: same logic on the X=0 vs X=xExt bottom edge.
            bool yAxisAtXZero = (pBL.Y + pFL.Y) > (pBR.Y + pFR.Y);
            double yAxisX = yAxisAtXZero ? 0 : xExt;
            var yTickDir = new Vector3D(yAxisAtXZero ? -1 : 1, 0, 0);

            // Z axis ticks: pick the bottom corner that projects furthest to the left,
            // and put the ticks on its vertical edge.
            var zCorners = new (Point3D world, double screenX)[] {
                (new Point3D(0,    0,    0), pBL.X),
                (new Point3D(xExt, 0,    0), pBR.X),
                (new Point3D(0,    yExt, 0), pFL.X),
                (new Point3D(xExt, yExt, 0), pFR.X),
            };
            var zCorner = zCorners.OrderBy(c => c.screenX).First().world;
            // Tick direction in the XY plane, pointing outward from the box centre.
            var zOut = new Vector3D(zCorner.X - xExt / 2, zCorner.Y - yExt / 2, 0);
            if (zOut.Length > 1e-9) zOut.Normalize();

            double maxDim = Math.Max(Math.Max(xExt, yExt), zExt);
            double thickness = maxDim * 0.0035;
            double tickLen = maxDim * 0.04;

            var mesh = new MeshGeometry3D();
            var labels = new List<(Point3D anchor, string text)>();

            // Data values map to mesh geometry proportionally. For the box surface the
            // value span equals the mesh extent so this is just (t − min); for the
            // oversampled PSF model the mesh is `oversampling`× wider than the value
            // span, so the scale factor is essential (otherwise all ticks bunch up in
            // one half of the cage).
            double xSpan = ranges.XMax - ranges.XMin;
            double ySpan = ranges.YMax - ranges.YMin;
            foreach (var t in SurfaceBuilder.NiceTicks(ranges.XMin, ranges.XMax, 5)) {
                double localX = xSpan > 1e-9 ? (t - ranges.XMin) / xSpan * xExt : 0;
                var start = new Point3D(localX, xAxisY, 0);
                var end = start + xTickDir * tickLen;
                SurfaceBuilder.AppendLineTube(mesh, start, end, thickness);
                labels.Add((end + xTickDir * (tickLen * 0.4), Format(t)));
            }
            foreach (var t in SurfaceBuilder.NiceTicks(ranges.YMin, ranges.YMax, 5)) {
                double localY = ySpan > 1e-9 ? (t - ranges.YMin) / ySpan * yExt : 0;
                var start = new Point3D(yAxisX, localY, 0);
                var end = start + yTickDir * tickLen;
                SurfaceBuilder.AppendLineTube(mesh, start, end, thickness);
                labels.Add((end + yTickDir * (tickLen * 0.4), Format(t)));
            }
            foreach (var t in SurfaceBuilder.NiceTicks(ranges.ZMin, ranges.ZMax, 5)) {
                double localZ = (t - ranges.ZMin) * SurfaceData.PixelToZ;
                var start = new Point3D(zCorner.X, zCorner.Y, localZ);
                var end = start + zOut * tickLen;
                SurfaceBuilder.AppendLineTube(mesh, start, end, thickness);
                labels.Add((end + zOut * (tickLen * 0.4), Format(t)));
            }

            var brush = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));
            brush.Freeze();
            var material = new DiffuseMaterial(brush);
            TicksVisual.Content = new GeometryModel3D(mesh, material) { BackMaterial = material };

            // Place 2-D number labels on the overlay canvas at the projected anchor positions.
            var labelBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0));
            labelBrush.Freeze();
            foreach (var (anchor, text) in labels) {
                var s = Project(anchor);
                if (double.IsNaN(s.X)) continue;
                var tb = new TextBlock {
                    Text = text,
                    Foreground = labelBrush,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10
                };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(tb, s.X - tb.DesiredSize.Width / 2);
                Canvas.SetTop(tb, s.Y - tb.DesiredSize.Height / 2);
                LabelCanvas.Children.Add(tb);
            }
        }

        private static string Format(double v) {
            // Image columns/rows are integers; pixel values are too for raw 16-bit data.
            return Math.Abs(v - Math.Round(v)) < 1e-6 ? Math.Round(v).ToString("0") : v.ToString("0.##");
        }

        // Project a world point to the Viewport3D's screen pixel coordinates. Returns
        // (NaN, NaN) if the point is behind the camera.
        private Point Project(Point3D world) {
            var forward = Camera.LookDirection;
            forward.Normalize();
            var right = Vector3D.CrossProduct(forward, Camera.UpDirection);
            right.Normalize();
            var up = Vector3D.CrossProduct(right, forward);

            var rel = world - Camera.Position;
            double xCam = Vector3D.DotProduct(rel, right);
            double yCam = Vector3D.DotProduct(rel, up);
            double zCam = Vector3D.DotProduct(rel, forward);
            if (zCam <= 0.001) return new Point(double.NaN, double.NaN);

            double w = Viewport.ActualWidth;
            double h = Viewport.ActualHeight;
            double aspect = w / h;
            double tanH = Math.Tan(Camera.FieldOfView * Math.PI / 360.0); // FOV/2 in radians
            double tanV = tanH / aspect;

            double ndcX = xCam / (zCam * tanH);
            double ndcY = yCam / (zCam * tanV);
            return new Point((ndcX + 1) * w / 2, (1 - ndcY) * h / 2);
        }
    }
}
