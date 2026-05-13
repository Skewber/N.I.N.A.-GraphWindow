using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace NINA.Plugin.GraphWindow.Plots {

    /// Builds the 3-D surface mesh for HelixToolkit. Each pixel becomes a vertex,
    /// height = pixel value (normalized), color via a viridis-ish gradient.
    public static class SurfaceBuilder {

        public static GeometryModel3D BuildSurface(ushort[,] box) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);

            ushort min = ushort.MaxValue, max = 0;
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++) {
                    var v = box[y, x];
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            double range = max - min;
            if (range < 1) range = 1;

            // Target depth-axis range ≈ half of the longer XY dimension, so the
            // surface is rendered with sensible aspect even for huge pixel values.
            double zScale = System.Math.Max(bw, bh) * 0.5 / range;

            var positions = new Point3DCollection(bw * bh);
            var indices = new Int32Collection((bw - 1) * (bh - 1) * 6);
            var texCoords = new PointCollection(bw * bh);

            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    double v = (box[y, x] - min) / range;
                    positions.Add(new Point3D(x, y, v * range * zScale));
                    texCoords.Add(new System.Windows.Point(v, 0.5));
                }
            }

            for (int y = 0; y < bh - 1; y++) {
                for (int x = 0; x < bw - 1; x++) {
                    int i0 = y * bw + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + bw;
                    int i3 = i2 + 1;
                    indices.Add(i0); indices.Add(i2); indices.Add(i1);
                    indices.Add(i1); indices.Add(i2); indices.Add(i3);
                }
            }

            var mesh = new MeshGeometry3D {
                Positions = positions,
                TriangleIndices = indices,
                TextureCoordinates = texCoords
            };

            var brush = BuildViridisGradient();
            var material = new DiffuseMaterial(brush);
            return new GeometryModel3D(mesh, material) {
                BackMaterial = material
            };
        }

        private static Brush BuildViridisGradient() {
            // Compact viridis approximation — good enough for surface coloring.
            var gradient = new LinearGradientBrush {
                StartPoint = new System.Windows.Point(0, 0.5),
                EndPoint = new System.Windows.Point(1, 0.5)
            };
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0x44, 0x01, 0x54), 0.00));
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0x3b, 0x52, 0x8b), 0.25));
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0x21, 0x91, 0x8c), 0.50));
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0x5e, 0xc9, 0x62), 0.75));
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xfd, 0xe7, 0x25), 1.00));
            gradient.Freeze();
            return gradient;
        }
    }
}
