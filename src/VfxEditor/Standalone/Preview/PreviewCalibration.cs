namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Conventions the preview has to guess (the files do not say what unit they use). Exposed in the preview's
    /// calibration popup so they can be matched against the game; defaults are the current best guesses.
    /// </summary>
    public static class PreviewCalibration {
        /// <summary>Line / Laser / Polyline width units -> metres.</summary>
        public static float RibbonWidth = 0.25f;
        /// <summary>DecalRing outer radius as a fraction of its scale.</summary>
        public static float DecalRingRadius = 0.5f;
        /// <summary>Quad / Windmill / Decal / Polygon size as a fraction of their scale.</summary>
        public static float PlaneSize = 1f;

        public static void Reset() {
            RibbonWidth = 0.25f;
            DecalRingRadius = 0.5f;
            PlaneSize = 1f;
        }
    }
}
