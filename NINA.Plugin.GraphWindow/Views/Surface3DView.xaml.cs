using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Media3D;

namespace NINA.Plugin.GraphWindow.Views {

    /// Minimal interactive 3-D viewport. Wraps WPF's built-in Viewport3D so we don't need
    /// the HelixToolkit dependency. Mouse drag orbits around the model centroid; the wheel
    /// dollies the camera in and out.
    public partial class Surface3DView : UserControl {
        public static readonly DependencyProperty Model3DProperty = DependencyProperty.Register(
            nameof(Model3D), typeof(Model3D), typeof(Surface3DView),
            new PropertyMetadata(null, OnModelChanged));

        public Model3D Model3D {
            get => (Model3D)GetValue(Model3DProperty);
            set => SetValue(Model3DProperty, value);
        }

        private bool dragging;
        private Point lastMouse;
        private double yaw;        // radians, rotation around world up (Y)
        private double pitch;      // radians, rotation around camera right
        private double distance = 100;
        private Point3D target = new Point3D(0, 0, 0);

        public Surface3DView() {
            InitializeComponent();
        }

        private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
            var view = (Surface3DView)d;
            view.MeshVisual.Content = e.NewValue as Model3D;
            view.FitCameraToModel();
        }

        private void FitCameraToModel() {
            if (MeshVisual.Content is null) return;
            var b = MeshVisual.Content.Bounds;
            if (b.IsEmpty) return;
            target = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            double diag = Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ);
            distance = diag * 1.6;
            yaw = -Math.PI / 4;
            pitch = Math.PI / 5;
            UpdateCamera();
        }

        private void UpdateCamera() {
            // Spherical → cartesian, in a Z-up convention so peaks rise out of the plane.
            double cp = Math.Cos(pitch);
            double sp = Math.Sin(pitch);
            double cy = Math.Cos(yaw);
            double sy = Math.Sin(yaw);
            var offset = new Vector3D(distance * cp * cy, distance * cp * sy, distance * sp);
            var position = target + offset;
            Camera.Position = position;
            Camera.LookDirection = (Point3D)target - position;
            Camera.UpDirection = new Vector3D(0, 0, 1);
        }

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
            // Clamp pitch so the camera never crosses the poles.
            double limit = Math.PI / 2 - 0.05;
            if (pitch > limit) pitch = limit;
            if (pitch < -limit) pitch = -limit;
            UpdateCamera();
        }

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e) {
            // 10 % per wheel notch.
            double factor = e.Delta > 0 ? 0.9 : 1.1;
            distance = Math.Max(1.0, distance * factor);
            UpdateCamera();
        }
    }
}
