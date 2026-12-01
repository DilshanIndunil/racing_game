using UnityEngine;

namespace RacingGame
{
    public enum TrackTheme
    {
        MountainValley = 0, // Track 1: Pine trees along both sides + close & 360° mountain range (clean natural edges)
        MetroCity = 1,      // Track 2: Downtown skyscrapers along both sides + city skyline (clean street edges)
        HybridCircuit = 2   // Track 3: Combination of Buildings + Mountains + Pro GP red/white curbs & red-trimmed barriers
    }

    public class TrackPreset
    {
        public int TrackId;
        public TrackTheme Theme;
        public string ShortName;
        public string FullName;
        public string Description;
        public Vector3[] ControlPoints;

        public static TrackPreset[] CreateAllPresets()
        {
            return new[]
            {
                // TRACK 1: Extended Alpine Mountain Pass (~3.6 km — Steepest uphill climbs & thrilling downhill pallam drops!)
                new TrackPreset
                {
                    TrackId = 0,
                    Theme = TrackTheme.MountainValley,
                    ShortName = "1: MOUNTAIN",
                    FullName = "ALPINE MOUNTAIN VALLEY",
                    Description = "3.6 km alpine pass with steep mountain climbs, deep downhill drops & pine forests",
                    ControlPoints = new Vector3[]
                    {
                        new Vector3(0f,    0.3f,   45f),  // Flat start/finish straight
                        new Vector3(0f,    0.3f,  310f),  // Start straight end (level launch)
                        new Vector3(115f, 19.0f,  535f),  // Steep Uphill Climb #1
                        new Vector3(345f, 46.0f,  660f),  // High Alpine Summit #1 (+46m)
                        new Vector3(585f, 22.0f,  580f),  // Steep Downhill Drop (Pallam) #1
                        new Vector3(730f, -15.0f, 345f),  // Deep Valley Dip (-15m)
                        new Vector3(575f, 24.0f,  120f),  // Steep Mountain Climb #2
                        new Vector3(710f, 58.0f, -105f),  // Hero Mountain Peak (+58m!)
                        new Vector3(735f, 18.0f, -355f),  // Thrilling Steep Downhill Pallam #2
                        new Vector3(520f, -18.0f,-555f),  // Deep Southern Gorge (-18m!)
                        new Vector3(250f, 22.0f, -530f),  // Rolling Ridge Climb #3 (+22m)
                        new Vector3(50f,   7.5f, -345f),  // Fast Downhill Sweep into Final Straight
                        new Vector3(0f,    0.3f, -145f),  // Level entry back to Start/Finish
                    }
                },

                // TRACK 2: Extended Metro City Street Circuit (~3.7 km — Gentle urban overpasses & smooth avenue dips!)
                new TrackPreset
                {
                    TrackId = 1,
                    Theme = TrackTheme.MetroCity,
                    ShortName = "2: CITY",
                    FullName = "METRO CITY STREET CIRCUIT",
                    Description = "3.7 km downtown night circuit with gentle highway overpasses, dips & neon skyscrapers",
                    ControlPoints = new Vector3[]
                    {
                        new Vector3(0f,    0.3f,   45f),  // Flat start straight
                        new Vector3(0f,    0.3f,  380f),  // Long fast downtown straight
                        new Vector3(145f, 10.5f,  625f),  // Gentle highway overpass climb
                        new Vector3(445f, 17.5f,  660f),  // Elevated expressway crest (+17.5m)
                        new Vector3(720f,  8.5f,  545f),  // Gentle downhill ramp
                        new Vector3(795f, -4.5f,  245f),  // Smooth downtown underpass dip (-4.5m)
                        new Vector3(625f,  7.5f,   35f),  // Gentle bridge rise
                        new Vector3(785f, 18.5f, -210f),  // Elevated south viaduct (+18.5m)
                        new Vector3(725f,  5.5f, -495f),  // Smooth downhill descent
                        new Vector3(425f, -5.0f, -585f),  // Low riverside avenue (-5m)
                        new Vector3(120f,  6.0f, -495f),  // Gentle climb back toward city center
                        new Vector3(0f,    0.3f, -170f),  // Level return to Start/Finish
                    }
                },

                // TRACK 3: Extended Hybrid GP Circuit (~3.8 km — Gentle-to-moderate rolling GP climbs & downhill sweeps!)
                new TrackPreset
                {
                    TrackId = 2,
                    Theme = TrackTheme.HybridCircuit,
                    ShortName = "3: HYBRID GP",
                    FullName = "SKYLINE MOUNTAIN GP",
                    Description = "3.8 km sunset GP circuit with gentle rolling hills, city skyscrapers & alpine peaks",
                    ControlPoints = new Vector3[]
                    {
                        new Vector3(0f,    0.3f,   45f),  // Flat GP start straight
                        new Vector3(0f,    0.3f,  375f),  // Main straight
                        new Vector3(135f, 11.0f,  635f),  // Gentle city climb
                        new Vector3(410f, 18.0f,  695f),  // North skyline ridge (+18m)
                        new Vector3(690f,  6.5f,  570f),  // Smooth downhill transition into alpine zone
                        new Vector3(815f, -6.0f,  310f),  // Gentle valley sweep (-6m)
                        new Vector3(655f, 13.5f,  105f),  // Moderate alpine climb
                        new Vector3(795f, 27.5f, -125f),  // Alpine GP crest (+27.5m — gentler than Track 1)
                        new Vector3(725f,  8.0f, -415f),  // Flowing downhill drop
                        new Vector3(465f, -6.5f, -575f),  // South hairpin valley (-6.5m)
                        new Vector3(200f, 10.5f, -525f),  // Gentle rolling rise
                        new Vector3(40f,   4.0f, -345f),  // Smooth descent into final straight
                        new Vector3(0f,    0.3f, -145f),  // Level entry to Start/Finish
                    }
                }
            };
        }
    }
}
