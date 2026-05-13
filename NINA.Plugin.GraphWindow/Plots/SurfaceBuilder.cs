using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace NINA.Plugin.GraphWindow.Plots {

    public record AxisRanges(double XMin, double XMax, double YMin, double YMax, double ZMin, double ZMax);

    public record SurfacePackage(Model3DGroup Model, AxisRanges Ranges);

    /// Builds a 3-D representation of an image box: a coloured surface mesh wrapped in
    /// a wireframe axis cage with nice-number tick marks. Numeric labels are not drawn
    /// in the scene — the view-model surfaces AxisRanges separately so the dockable can
    /// render a small 2-D HUD on top of the viewport.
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
            group.Children.Add(BuildTicks(bw - 1, bh - 1, zMax, xOffset, yOffset, min, max, pixelToZ));

            var ranges = new AxisRanges(
                xOffset, xOffset + bw - 1,
                yOffset, yOffset + bh - 1,
                min, max);
            return new SurfacePackage(group, ranges);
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
                new Point3D(0,       0,       0),         // 0
                new Point3D(xExtent, 0,       0),         // 1
                new Point3D(xExtent, yExtent, 0),         // 2
                new Point3D(0,       yExtent, 0),         // 3
                new Point3D(0,       0,       zExtent),   // 4
                new Point3D(xExtent, 0,       zExtent),   // 5
                new Point3D(xExtent, yExtent, zExtent),   // 6
                new Point3D(0,       yExtent, zExtent)    // 7
            };
            int[,] edges = {
                {0,1},{1,2},{2,3},{3,0},
                {4,5},{5,6},{6,7},{7,4},
                {0,4},{1,5},{2,6},{3,7}
            };

            var mesh = new MeshGeometry3D();
            for (int i = 0; i < edges.GetLength(0); i++)
                AppendLineTube(mesh, c[edges[i, 0]], c[edges[i, 1]], thickness);

            var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0)) { Opacity = 0.85 });
            material.Brush.Freeze();
            return new GeometryModel3D(mesh, material) { BackMaterial = material };
        }

        private static GeometryModel3D BuildTicks(double xExtent, double yExtent, double zExtent,
                                                  int xOffset, int yOffset, ushort min, ushort max,
                                                  double pixelToZ) {
            double maxDim = Math.Max(Math.Max(xExtent, yExtent), zExtent);
            double thickness = maxDim * 0.0035;
            double tickLen = maxDim * 0.035;

            var mesh = new MeshGeometry3D();

            // X axis: tick marks on the bottom-front edge (y=0, z=0) pointing in −Y.
            foreach (var t in NiceTicks(xOffset, xOffset + xExtent, 5)) {
                double localX = t - xOffset;
                AppendLineTube(mesh,
                    new Point3D(localX, 0, 0),
                    new Point3D(localX, -tickLen, 0),
                    thickness);
            }
            // Y axis: tick marks on the bottom-left edge (x=0, z=0) pointing in −X.
            foreach (var t in NiceTicks(yOffset, yOffset + yExtent, 5)) {
                double localY = t - yOffset;
                AppendLineTube(mesh,
                    new Point3D(0, localY, 0),
                    new Point3D(-tickLen, localY, 0),
                    thickness);
            }
            // Z axis: tick marks on the front-left vertical edge (x=0, y=0) pointing in −X.
            foreach (var t in NiceTicks(min, max, 5)) {
                double localZ = (t - min) * pixelToZ;
                AppendLineTube(mesh,
                    new Point3D(0, 0, localZ),
                    new Point3D(-tickLen, 0, localZ),
                    thickness);
            }

            var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)));
            material.Brush.Freeze();
            return new GeometryModel3D(mesh, material) { BackMaterial = material };
        }

        // 1-2-5 "nice number" tick sequence within [min, max].
        private static IEnumerable<double> NiceTicks(double min, double max, int target) {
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
        private static void AppendLineTube(MeshGeometry3D mesh, Point3D a, Point3D b, double thickness) {
            var dir = b - a;
            var len = dir.Length;
            if (len < 1e-9) return;
            dir.Normalize();
            // Pick a helper vector that is not parallel to dir, then derive two perpendiculars.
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
