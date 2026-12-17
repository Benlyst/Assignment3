using UnityEngine;

namespace A3
{
    public enum TakeoffMode { Cinematic, ManualRunway, ManualHangar }
    public enum WeatherKind { Clear, Rain, Thunderstorm, Hurricane }
    public enum TimeOfDay { Day, Dusk, Night }

    [System.Serializable]
    public class RunwayInfo
    {
        public string name;
        public Vector3 start;      // threshold, on the centre line (y is refined with a raycast)
        public float heading;      // degrees
        public float length;
        public RunwayInfo(string n, Vector3 s, float h, float l) { name = n; start = s; heading = h; length = l; }
        public Vector3 Forward => Quaternion.Euler(0, heading, 0) * Vector3.forward;
    }

    // Choices from the flight setup menu.
    public static class A3Options
    {
        // Two parallel runways (south z = 147.4, north z = 366.9), usable both ways.
        public static readonly RunwayInfo[] Runways =
        {
            new RunwayInfo("27L", new Vector3(455f, 0.18f, 147.4f), 270f, 540f),
            new RunwayInfo("09R", new Vector3(-60f, 0.18f, 147.4f), 90f, 540f),
            new RunwayInfo("27R", new Vector3(455f, 0.18f, 366.9f), 270f, 540f),
            new RunwayInfo("09L", new Vector3(-60f, 0.18f, 366.9f), 90f, 540f),
        };

        public static int runway;
        public static TakeoffMode takeoff = TakeoffMode.Cinematic;
        public static WeatherKind weather = WeatherKind.Clear;      // what it is right now
        public static bool autoWeather = false;                    // Auto: the weather changes by itself (pick AUTO in the menu)
        public static readonly string[] WeatherChoiceNames = { "Auto (changes by itself)", "Clear", "Rain", "Thunderstorm", "Hurricane" };
        public static int WeatherChoice
        {
            get => autoWeather ? 0 : (int)weather + 1;
            set { autoWeather = value == 0; if (value > 0) weather = (WeatherKind)(value - 1); }
        }
        public static TimeOfDay time = TimeOfDay.Day;

        public static RunwayInfo Runway => Runways[Mathf.Clamp(runway, 0, Runways.Length - 1)];

        public static readonly string[] TakeoffNames = { "Cinematic (cutscene)", "Manual - start on runway", "Manual - taxi from hangar" };
        public static readonly string[] WeatherNames = { "Clear", "Rain", "Thunderstorm", "Hurricane" };
        public static readonly string[] TimeNames = { "Day", "Dusk", "Night" };

        public const float WorldScale = 2.4f;    // the airport is built 2.4x real size
        public static float ToKnots(float unitsPerSec) => unitsPerSec / WorldScale * 1.944f;
        public static float ToFeet(float units) => units / WorldScale * 3.281f;
        public static float ToKm(float units) => units / WorldScale / 1000f;

        // Height of whatever solid surface is under (x, z), ignoring one rigidbody (the plane).
        public static float SurfaceY(float x, float z, Rigidbody ignore = null, float fallback = 0.18f)
        {
            var hits = Physics.RaycastAll(new Vector3(x, 60f, z), Vector3.down, 120f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            foreach (var h in hits)
            {
                if (ignore && h.rigidbody == ignore) continue;
                if (h.point.y > best) best = h.point.y;
            }
            return float.IsNegativeInfinity(best) ? fallback : best;
        }
    }

    // Small procedural sprites for the UI (no texture assets needed).
    public static class A3Sprites
    {
        static Sprite circle, ring, diamond, rounded, white, tri;
        public static Sprite Circle => circle ? circle : circle = Make(256, (x, y) => Disc(x, y, 1f));
        public static Sprite Ring => ring ? ring : ring = Make(512, (x, y) => Mathf.Min(Disc(x, y, 1f), 1f - Disc(x, y, 0.84f)));
        public static Sprite Diamond => diamond ? diamond : diamond = Make(128, (x, y) => Mathf.Clamp01((1f - (Mathf.Abs(x) + Mathf.Abs(y))) * 40f));
        public static Sprite TriangleDown => tri ? tri : tri = Make(128, (x, y) => Mathf.Clamp01(((y + 1f) * 0.5f - Mathf.Abs(x)) * 40f));
        public static Sprite White => white ? white : white = Make(4, (x, y) => 1f);
        static Sprite outline, gradient, pin, lineFade;
        // Map pin: round head with a hole, pointed tail (tip at the bottom centre of the sprite).
        public static Sprite Pin => pin ? pin : pin = MakePin(128);
        // Thin horizontal line that fades out at both ends (compass).
        public static Sprite LineFade
        {
            get
            {
                if (lineFade) return lineFade;
                var tex = new Texture2D(256, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                for (int i = 0; i < 256; i++)
                {
                    float u = i / 255f, a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.22f));
                    for (int j = 0; j < 4; j++) tex.SetPixel(i, j, new Color(1, 1, 1, a));
                }
                tex.Apply();
                return lineFade = Sprite.Create(tex, new Rect(0, 0, 256, 4), new Vector2(0.5f, 0.5f));
            }
        }

        static Sprite MakePin(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            Vector2 c = new Vector2(0f, 0.30f); const float R = 0.62f;
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    float x = (i + 0.5f) / size * 2f - 1f, y = (j + 0.5f) / size * 2f - 1f;
                    float head = (R - Vector2.Distance(new Vector2(x, y), c)) * 64f;
                    float tail = y < c.y && y > -1f ? (R * 0.9f * (y + 1f) / (c.y + 1f) - Mathf.Abs(x)) * 64f : -1f;
                    float a = Mathf.Clamp01(Mathf.Max(head, tail));
                    a *= Mathf.Clamp01((Vector2.Distance(new Vector2(x, y), c) - 0.24f) * 64f);   // the hole
                    tex.SetPixel(i, j, new Color(1, 1, 1, a));
                }
            tex.Apply(true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0f), 100f);
        }
        // 9-sliced rounded rectangle (32 px corners) and its 2 px outline, for the glass panels.
        public static Sprite Rounded => rounded ? rounded : rounded = RoundRect(false);
        public static Sprite RoundedOutline => outline ? outline : outline = RoundRect(true);
        // White at the top fading out: a soft sheen over card art.
        public static Sprite Gradient
        {
            get
            {
                if (gradient) return gradient;
                var tex = new Texture2D(4, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int j = 0; j < 64; j++) for (int i = 0; i < 4; i++) tex.SetPixel(i, j, new Color(1, 1, 1, Mathf.Pow(j / 63f, 1.6f)));
                tex.Apply();
                return gradient = Sprite.Create(tex, new Rect(0, 0, 4, 64), new Vector2(0.5f, 0.5f));
            }
        }

        static Sprite RoundRect(bool outlineOnly)
        {
            const int s = 96, r = 32;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int j = 0; j < s; j++)
                for (int i = 0; i < s; i++)
                {
                    float dx = Mathf.Max(0, Mathf.Abs(i + 0.5f - s / 2f) - (s / 2f - r)), dy = Mathf.Max(0, Mathf.Abs(j + 0.5f - s / 2f) - (s / 2f - r));
                    float d = r - Mathf.Sqrt(dx * dx + dy * dy);        // distance inside the edge
                    float a = Mathf.Clamp01(d);
                    if (outlineOnly) a *= Mathf.Clamp01(2.5f - d);
                    tex.SetPixel(i, j, new Color(1, 1, 1, a));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r + 2, r + 2, r + 2, r + 2));
        }

        static float Disc(float x, float y, float r) => Mathf.Clamp01((r - Mathf.Sqrt(x * x + y * y)) * 128f);

        static Sprite Make(int size, System.Func<float, float, float> alpha)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    float x = (i + 0.5f) / size * 2f - 1f, y = (j + 0.5f) / size * 2f - 1f;
                    tex.SetPixel(i, j, new Color(1, 1, 1, alpha(x, y)));
                }
            tex.Apply(true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
