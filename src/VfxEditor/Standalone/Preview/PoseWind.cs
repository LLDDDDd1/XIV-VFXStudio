using System;
using System.Numerics;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Controllable 3D wind field for the pose editor: steady directional wind, multi-wave gusts, and spatial turbulence.
    /// Drives both <see cref="PhysicsSway"/> (.phyb hair/skirt chains) and <see cref="PoseRigidBody"/> chains, and stays
    /// deterministic by frame time so baking reproduces the preview exactly.
    /// </summary>
    public static class PoseWind {
        public static bool Enabled { get; set; }
        /// <summary>Horizontal direction the wind blows towards, in degrees (0 = +Z, 90 = +X).</summary>
        public static float YawDeg { get; set; } = 35f;
        /// <summary>Vertical tilt in degrees (+ = updraft, - = downdraft).</summary>
        public static float PitchDeg { get; set; } = 5f;
        /// <summary>Steady wind speed in m/s.</summary>
        public static float Strength { get; set; } = 4.0f;
        /// <summary>Gust amplitude in m/s on top of steady wind.</summary>
        public static float GustStrength { get; set; } = 2.0f;
        /// <summary>Primary gust frequency in Hz.</summary>
        public static float GustFrequency { get; set; } = 0.8f;
        /// <summary>Spatial/directional turbulence (0 = uniform sheet, 1 = swirling eddies).</summary>
        public static float Turbulence { get; set; } = 0.35f;
        /// <summary>Draws animated wind direction streamlines in the 3D preview.</summary>
        public static bool ShowArrows { get; set; } = true;

        /// <summary>Unit vector of the primary wind direction.</summary>
        public static Vector3 Direction {
            get {
                float yaw = YawDeg * ( MathF.PI / 180f );
                float pitch = Math.Clamp( PitchDeg, -85f, 85f ) * ( MathF.PI / 180f );
                float cp = MathF.Cos( pitch );
                return Vector3.Normalize( new Vector3( MathF.Sin( yaw ) * cp, MathF.Sin( pitch ), MathF.Cos( yaw ) * cp ) );
            }
        }

        /// <summary>Global wind velocity (m/s) at time <paramref name="timeSec"/>.</summary>
        public static Vector3 Sample( float timeSec ) {
            if( !Enabled ) return Vector3.Zero;
            float w = MathF.Tau * Math.Max( 0.05f, GustFrequency ) * timeSec;
            float gust = ( 0.6f * MathF.Sin( w ) + 0.3f * MathF.Sin( w * 2.17f + 1.3f ) + 0.1f * MathF.Cos( w * 3.71f ) ) * GustStrength;
            return Direction * Math.Max( 0f, Strength + gust );
        }

        /// <summary>Spatially varying turbulent wind velocity (m/s) at model-space position <paramref name="pos"/> and time <paramref name="timeSec"/>.</summary>
        public static Vector3 SampleAt( Vector3 pos, float timeSec ) {
            if( !Enabled ) return Vector3.Zero;
            var baseWind = Sample( timeSec );
            if( Turbulence <= 0.001f ) return baseWind;
            float speed = baseWind.Length();
            if( speed < 1e-4f ) return Vector3.Zero;
            float phase = timeSec * ( 1.8f + GustFrequency * 2.5f );
            float sx = MathF.Sin( pos.Y * 4.3f + pos.Z * 3.1f + phase );
            float sy = MathF.Cos( pos.X * 3.7f + pos.Z * 2.9f + phase * 1.27f );
            float sz = MathF.Sin( pos.X * 4.1f - pos.Y * 3.5f + phase * 0.89f );
            var eddy = new Vector3( sx, sy * 0.55f, sz ) * ( speed * Turbulence * 0.55f );
            return baseWind + eddy;
        }

        public static void ApplyPreset( string preset ) {
            switch( preset ) {
                case "off":
                    Enabled = false;
                    break;
                case "breeze":
                    Enabled = true; Strength = 2.5f; GustStrength = 1.2f; GustFrequency = 0.6f; Turbulence = 0.25f; PitchDeg = 3f;
                    break;
                case "strong":
                    Enabled = true; Strength = 8.0f; GustStrength = 3.5f; GustFrequency = 1.1f; Turbulence = 0.45f; PitchDeg = 6f;
                    break;
                case "storm":
                    Enabled = true; Strength = 16.0f; GustStrength = 7.0f; GustFrequency = 1.8f; Turbulence = 0.7f; PitchDeg = 10f;
                    break;
                case "updraft":
                    Enabled = true; Strength = 7.5f; GustStrength = 2.5f; GustFrequency = 1.0f; Turbulence = 0.4f; PitchDeg = 75f;
                    break;
            }
        }
    }
}
