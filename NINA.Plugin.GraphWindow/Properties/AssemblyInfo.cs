using System.Reflection;
using System.Runtime.InteropServices;

[assembly: Guid("68a69b02-e126-42ad-8522-cf8ca5291e2d")]

[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

[assembly: AssemblyTitle("Graph Window")]
[assembly: AssemblyDescription("MaximDL-style graph window for N.I.N.A. — line profile, row/column mean, and 3D surface plot of an image region.")]

[assembly: AssemblyCompany("Jeremia")]
[assembly: AssemblyProduct("Graph Window")]
[assembly: AssemblyCopyright("Copyright © 2026 Jeremia")]

[assembly: AssemblyMetadata("MinimumApplicationVersion", "3.0.0.2017")]

[assembly: AssemblyMetadata("License", "MPL-2.0")]
[assembly: AssemblyMetadata("LicenseURL", "https://www.mozilla.org/en-US/MPL/2.0/")]
[assembly: AssemblyMetadata("Repository", "https://github.com/Jeremia/nina.plugin.graphwindow")]

[assembly: AssemblyMetadata("Homepage", "https://github.com/Jeremia/nina.plugin.graphwindow")]
[assembly: AssemblyMetadata("Tags", "image-analysis,profile,graph,maximdl")]
[assembly: AssemblyMetadata("ChangelogURL", "https://github.com/Jeremia/nina.plugin.graphwindow/blob/main/CHANGELOG.md")]

[assembly: AssemblyMetadata("FeaturedImageURL", "https://raw.githubusercontent.com/Jeremia/nina.plugin.graphwindow/main/assets/icon.png")]
[assembly: AssemblyMetadata("ScreenshotURL", "")]
[assembly: AssemblyMetadata("AltScreenshotURL", "")]
[assembly: AssemblyMetadata("LongDescription", @"Recreates the MaximDL Graph Window inside N.I.N.A.

Drag a straight line across the current image to see a 1-D pixel-value profile along that line. Drag a rectangle to switch between alternate views of the box contents: mean along rows, mean along columns, a 2-D heatmap, or a fully rotatable 3-D surface plot. Useful for inspecting focus, gradient, satellite trails, and similar features at a glance.")]

[assembly: ComVisible(false)]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]
