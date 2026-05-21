using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace NINA.Plugin.GraphWindow.Plots {

    public record AxisRanges(double XMin, double XMax, double YMin, double YMax, double ZMin, double ZMax);

    /// Bundle returned by SurfaceBuilder. The view consumes Extents/PixelToZ/Ranges to
    /// build the tick marks and labels dynamically as the camera orbits.
    public record SurfacePackage(
        Model3DGroup BaseModel,
        double XExtent,
        double YExtent,
        double ZExtent,
        double PixelToZ,
        AxisRanges Ranges);

    /// Builds a 3-D representation of an image box: a coloured surface mesh inside a
    /// wireframe cage. Tick marks and numeric labels are not generated here — they live
    /// in the view so they can re-orient when the user rotates the camera.
    public static class SurfaceBuilder {

        public static SurfacePackage BuildSurface(ushort[,] box, int xOffset, int yOffset) {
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
            // Target depth-axis range ≈ half of the longer XY dimension so the surface is
            // rendered with sensible aspect even for huge pixel values.
            double zMax = Math.Max(bw, bh) * 0.5;
            double pixelToZ = zMax / range;

            var group = new Model3DGroup();
            group.Children.Add(BuildSurfaceMesh(box, min, range, zMax));
            group.Children.Add(BuildCage(bw - 1, bh - 1, zMax));

            var ranges = new AxisRanges(
                xOffset, xOffset + bw - 1,
                yOffset, yOffset + bh - 1,
                min, max);
            return new SurfacePackage(group, bw - 1, bh - 1, zMax, pixelToZ, ranges);
        }

        // Overload for a floating-point model grid (the ePSF). Values are typically
        // peak-normalised to ~0..1; axes are reported in original-pixel offsets (±half).
        public static SurfacePackage BuildSurface(double[,] model, double halfExtent) {
            int bh = model.GetLength(0);
            int bw = model.GetLength(1);
            double min = double.MaxValue, max = double.MinValue;
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++) {
                    var v = model[y, x];
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            double range = max - min;
            if (range < 1e-9) range = 1e-9;
            double zMax = Math.Max(bw, bh) * 0.5;
            double pixelToZ = zMax / range;

            var group = new Model3DGroup();
            group.Children.Add(BuildSurfaceMeshD(model, min, range, zMax));
            group.Children.Add(BuildCage(bw - 1, bh - 1, zMax));

            var ranges = new AxisRanges(
                -halfExtent, halfExtent,
                -halfExtent, halfExtent,
                min, max);
            return new SurfacePackage(group, bw - 1, bh - 1, zMax, pixelToZ, ranges);
        }

        private static GeometryModel3D BuildSurfaceMeshD(double[,] box, double min, double range, double zMax) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);

            var positions = new Point3DCollection(bw * bh);
            var indices = new Int32Collection((bw - 1) * (bh - 1) * 6);
            var texCoords = new PointCollection(bw * bh);

            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    double v = (box[y, x] - min) / range;
                    positions.Add(new Point3D(x, y, v * zMax));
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
            return new GeometryModel3D(mesh, material) { BackMaterial = material };
        }

        private static GeometryModel3D BuildSurfaceMesh(ushort[,] box, ushort min, double range, double zMax) {
            int bh = box.GetLength(0);
            int bw = box.GetLength(1);

            var positions = new Point3DCollection(bw * bh);
            var indices = new Int32Collection((bw - 1) * (bh - 1) * 6);
            var texCoords = new PointCollection(bw * bh);

            for (int y = 0; y < bh; y++) {
                for (int x = 0; x < bw; x++) {
                    double v = (box[y, x] - min) / range;
                    positions.Add(new Point3D(x, y, v * zMax));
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
            return new GeometryModel3D(mesh, material) { BackMaterial = material };
        }

        private static GeometryModel3D BuildCage(double xExtent, double yExtent, double zExtent) {
            double thickness = Math.Max(Math.Max(xExtent, yExtent), zExtent) * 0.004;

            var c = new[] {
                new Point3D(0,       0,       0),
                new Point3D(xExtent, 0,       0),
                new Point3D(xExtent, yExtent, 0),
                new Point3D(0,       yExtent, 0),
                new Point3D(0,       0,       zExtent),
                new Point3D(xExtent, 0,       zExtent),
                new Point3D(xExtent, yExtent, zExtent),
                new Point3D(0,       yExtent, zExtent)
            };
            int[,] edges = {
                {0,1},{1,2},{2,3},{3,0},
                {4,5},{5,6},{6,7},{7,4},
                {0,4},{1,5},{2,6},{3,7}
            };

            var mesh = new MeshGeometry3D();
            for (int i = 0; i < edges.GetLength(0); i++)
                AppendLineTube(mesh, c[edges[i, 0]], c[edges[i, 1]], thickness);

            var brush = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
            brush.Freeze();
            var material = new DiffuseMaterial(brush);
            return new GeometryModel3D(mesh, material) { BackMaterial = material };
        }

        // 1-2-5 "nice number" tick sequence within [min, max]. Used both by this builder
        // and by the view's dynamic tick re-orientation.
        public static IEnumerable<double> NiceTicks(double min, double max, int target) {
            if (max <= min) yield break;
            double range = max - min;
            double rough = range / target;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(rough)));
            double norm = rough / mag;
            double step = norm < 1.5 ? mag : norm < 3 ? 2 * mag : norm < 7 ? 5 * mag : 10 * mag;
            double first = Math.Ceiling(min / step) * step;
            for (double v = first; v <= max + step * 1e-9; v += step) yield return v;
        }

        // Adds a thin rectangular prism between two points to the mesh, approximating a line.
        public static void AppendLineTube(MeshGeometry3D mesh, Point3D a, Point3D b, double thickness) {
            var dir = b - a;
            var len = dir.Length;
            if (len < 1e-9) return;
            dir.Normalize();
            var helper = Math.Abs(dir.Z) < 0.99 ? new Vector3D(0, 0, 1) : new Vector3D(0, 1, 0);
            var u = Vector3D.CrossProduct(dir, helper);
            u.Normalize();
            var v = Vector3D.CrossProduct(dir, u);
            v.Normalize();
            var hu = u * (thickness / 2);
            var hv = v * (thickness / 2);
            int baseIdx = mesh.Positions.Count;
            mesh.Positions.Add(a - hu - hv);
            mesh.Positions.Add(a + hu - hv);
            mesh.Positions.Add(a + hu + hv);
            mesh.Positions.Add(a - hu + hv);
            mesh.Positions.Add(b - hu - hv);
            mesh.Positions.Add(b + hu - hv);
            mesh.Positions.Add(b + hu + hv);
            mesh.Positions.Add(b - hu + hv);
            void Tri(int i, int j, int k) {
                mesh.TriangleIndices.Add(baseIdx + i);
                mesh.TriangleIndices.Add(baseIdx + j);
                mesh.TriangleIndices.Add(baseIdx + k);
            }
            Tri(0, 2, 1); Tri(0, 3, 2);
            Tri(4, 5, 6); Tri(4, 6, 7);
            Tri(0, 1, 5); Tri(0, 5, 4);
            Tri(1, 2, 6); Tri(1, 6, 5);
            Tri(2, 3, 7); Tri(2, 7, 6);
            Tri(3, 0, 4); Tri(3, 4, 7);
        }

        private static Brush BuildViridisGradient() {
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
