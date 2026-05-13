# N.I.N.A. Graph Window

A plugin for [N.I.N.A. (Nighttime Imaging 'N' Astronomy)](https://nighttime-imaging.eu/) that recreates the **Graph Window** feature from MaximDL.

## Features

Adds a dockable panel to the Imaging tab. Inside the panel you'll see a copy of the currently displayed image. On top of it you can:

- **Line profile** — drag a straight line; the plot on the right shows the pixel value along that line.
- **Box → Row mean** — drag a rectangle; the plot shows the mean pixel value per row.
- **Box → Column mean** — same, but per column.
- **Box → Heatmap** — 2-D color-mapped view of the box contents.
- **Box → 3D surface** — fully rotatable 3-D surface plot (HelixToolkit).

Switch modes via the buttons in the toolbar at the top of the dockable.

## Building

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).

```powershell
dotnet build NINA.Plugin.GraphWindow.sln -c Release
```

The post-build step copies the built DLL into `%localappdata%\NINA\Plugins\3.0.0\NINA.Plugin.GraphWindow\`, where N.I.N.A. will pick it up on its next start.

If N.I.N.A. is running, exit and restart it after the build.

## Project layout

```
NINA.Plugin.GraphWindow.sln
NINA.Plugin.GraphWindow/
├── NINA.Plugin.GraphWindow.csproj   .NET 8, references NINA.Plugin + HelixToolkit.Wpf
├── Properties/AssemblyInfo.cs       plugin metadata (GUID, version, author, …)
├── GraphWindowPlugin.cs             IPluginManifest export
├── Options.xaml / .xaml.cs          plugin-options page (read-only description)
├── Dockables/
│   ├── GraphWindowDockable.cs       IDockableVM — main view-model, ROI state, mode switching
│   └── GraphWindowDockableTemplates.xaml(.cs)   DataTemplate exported under the conventional key
├── Views/
│   └── ImageOverlayView.xaml(.cs)   image with mouse-drag overlay for line/box selection
└── Plots/
    ├── GraphMode.cs                 enum of plot modes
    ├── PixelSampler.cs              line-profile / box / row-mean / column-mean from raw pixels
    ├── PlotBuilder.cs               OxyPlot PlotModel builders (line, mean, heatmap)
    └── SurfaceBuilder.cs            HelixToolkit 3-D mesh builder
```

## Reference

Built from the [N.I.N.A. plugin template](https://github.com/isbeorn/nina.plugin.template) (its source was cloned into `template-ref/` during initial scaffolding and is not part of the build).
