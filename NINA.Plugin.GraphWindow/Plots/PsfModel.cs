using System.Collections.Generic;

namespace NINA.Plugin.GraphWindow.Plots {

    /// A star found by StarDetector. Coordinates are sub-pixel, in full-image space.
    public record DetectedStar(double X, double Y, double Peak, double Background);

    /// An approximate effective-PSF: an oversampled, recentred and normalised stack of
    /// star cutouts plus its central marginal cuts. Built by EpsfBuilder. Intended for
    /// visual quality inspection during a session, not for photometry.
    public record PsfModel(
        double[,] Model,            // [n, n], peak-normalised to ~0..1
        int Oversampling,
        int CutoutRadius,           // original-pixel half-extent the model spans
        double[] ProfileX,          // sample positions in original-pixel units, centred at 0
        double[] HProfile,          // central horizontal cut through the model
        double[] VProfile,          // central vertical cut through the model
        int StarCount,
        IReadOnlyList<DetectedStar> StarsUsed);
}
