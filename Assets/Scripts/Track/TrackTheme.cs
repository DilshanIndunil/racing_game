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
                // TRACK 1: Long Mountain Valley Circuit (~2.5 km — Alpine Daylight -> Sunset progression)
                new TrackPreset
                {
                    TrackId = 0,
                    Theme = TrackTheme.MountainValley,
                    ShortName = "1: MOUNTAIN",
                    FullName = "ALPINE MOUNTAIN VALLEY",
                    Description = "2.5 km alpine mountain pass with pine forests, valley peaks & crisp daylight",
                    ControlPoints = new Vector3[]
                    {
                        new Vector3(0f,   0.3f,  40f),
                        new Vector3(0f,   0.3f, 290f),
                        new Vector3(85f,  3.5f, 445f),
                        new Vector3(260f, 8.2f, 495f),
                        new Vector3(445f, 5.8f, 410f),
                        new Vector3(520f, 2.4f, 240f),
                        new Vector3(390f, 1.0f,  95f),
                        new Vector3(470f, 1.8f, -65f),
                        new Vector3(520f, 4.2f, -250f),
                        new Vector3(365f, 2.8f, -390f),
                        new Vector3(165f, 1.2f, -360f),
                        new Vector3(25f,  0.4f, -245f),
                        new Vector3(0f,   0.3f, -100f),
                    }
                },

                // TRACK 2: Long Metro City Street Circuit (~2.7 km — Neon Midnight Night)
                new TrackPreset
                {
                    TrackId = 1,
                    Theme = TrackTheme.MetroCity,
                    ShortName = "2: CITY",
                    FullName = "METRO CITY STREET CIRCUIT",
                    Description = "2.7 km downtown night circuit with skyscrapers, streetlamps & glowing chicanes",
                    ControlPoints = new Vector3[]
                    {
                        new Vector3(0f,   0.3f,  40f),
                        new Vector3(0f,   0.3f, 340f),
                        new Vector3(110f, 0.5f, 485f),
                        new Vector3(360f, 0.6f, 490f),
                        new Vector3(545f, 0.5f, 400f),
                        new Vector3(585f, 0.3f, 180f),
                        new Vector3(455f, 0.3f,  25f),
                        new Vector3(575f, 0.3f, -160f),
                        new Vector3(525f, 0.4f, -370f),
                        new Vector3(305f, 0.4f, -430f),
                        new Vector3(85f,  0.3f, -365f),
                        new Vector3(0f,   0.3f, -130f),
                    }
                },

                // TRACK 3: Long Hybrid GP Circuit (~2.75 km — Golden Sunset Dusk, Buildings + Mountains + Pro GP Curbs)
                new TrackPreset
                {
                    TrackId = 2,
                    Theme = TrackTheme.HybridCircuit,
                    ShortName = "3: HYBRID GP",
                    FullName = "SKYLINE MOUNTAIN GP",
                    Description = "2.75 km sunset GP circuit combining city skyscrapers, alpine peaks & racing curbs",
                    ControlPoints = new Vector3[]
                    {
                        new Vector3(0f,   0.3f,  40f),
                        new Vector3(0f,   0.3f, 330f),
                        new Vector3(105f, 3.8f, 505f),
                        new Vector3(315f, 8.6f, 540f),
                        new Vector3(530f, 5.4f, 440f),
                        new Vector3(615f, 2.0f, 245f),
                        new Vector3(495f, 1.0f,  80f),
                        new Vector3(595f, 2.2f, -95f),
                        new Vector3(535f, 4.0f, -315f),
                        new Vector3(345f, 2.6f, -435f),
                        new Vector3(150f, 1.4f, -395f),
                        new Vector3(30f,  0.4f, -260f),
                        new Vector3(0f,   0.3f, -110f),
                    }
                }
            };
        }
    }
}
