namespace VfxEditor.Spawn {
    /// <summary>
    /// Standalone stand-in for upstream's in-game VFX spawning. Spawning happens in the standalone preview
    /// renderer (and, optionally, through the bridge plugin), so these calls are no-ops here.
    /// </summary>
    public static class VfxSpawn {
        public static bool IsActive => false;
        public static void OnSelf( string path, bool canLoop ) { }
        public static void OnGround( string path, bool canLoop ) { }
        public static void OnTarget( string path, bool canLoop ) { }
        public static void Clear() { }
        public static void Tick() { }
        public static void Dispose() { }
        public static void InteropRemoved() { }
        public static void DrawPopup( string path, bool loop ) { }
    }
}
