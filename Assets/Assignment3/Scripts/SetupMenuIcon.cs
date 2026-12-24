using System.Collections.Generic;
using A3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace A3Extras
{
    // Icons for both menus:
    // - Flight Setup (before the flight): replaces the landscape pictures on the cards.
    // - Pause menu (Esc while flying): adds an icon to every button.
    // The icon is chosen from the text and drawn in code. A3UI is not changed.
    // Attach to an empty GameObject.
    public class SetupMenuIcons : MonoBehaviour
    {
        [System.Serializable]
        public class CustomIcon
        {
            [Tooltip("Part of the card's or button's text, for example: cinematic")]
            public string titleContains;
            public Sprite sprite;
        }

        private class Card
        {
            public Image icon;
            public string title;
        }

        [SerializeField] private A3FlightGame game;
        [SerializeField] private Color background = new Color(0.10f, 0.16f, 0.27f, 1f);
        [SerializeField] private Color iconColor = new Color(0.90f, 0.96f, 1f, 1f);
        [Tooltip("Icon size compared to the height of the picture.")]
        [Range(0.3f, 1f)] [SerializeField] private float iconSize = 0.68f;
        [Tooltip("Size of the icons in the pause menu, compared to the height of the button.")]
        [Range(0.2f, 1f)] [SerializeField] private float pauseIconSize = 0.5f;
        [Tooltip("Optional: use your own image for some cards or buttons.")]
        [SerializeField] private CustomIcon[] customIcons = new CustomIcon[0];

        private const string OverlayName = "Card Icon";
        private const string ButtonIconName = "Menu Icon";
        private readonly Dictionary<Graphic, Card> cards = new Dictionary<Graphic, Card>();
        private readonly Dictionary<CardIcon, Sprite> sprites = new Dictionary<CardIcon, Sprite>();
        private readonly Dictionary<PauseIcon, Sprite> pauseSprites = new Dictionary<PauseIcon, Sprite>();
        private readonly Vector3[] corners = new Vector3[4];
        private float nextRefresh;

        private void Start()
        {
            if (game != null && game.ui != null) return;
            Debug.LogWarning("SetupMenuIcons: assign the Game field.", this);
            enabled = false;
        }

        private void LateUpdate()
        {
            // Unscaled time, because the game clock stands still in the pause menu.
            bool setup = game.CurrentState == A3FlightGame.State.Setup;
            if ((!setup && !game.Paused) || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;   // the titles change when another page or card is chosen
            Refresh();
            if (game.Paused) AddButtonIcons();
        }

        private void Refresh()
        {
            Canvas canvas = game.ui.Canvas;
            float scale = canvas.scaleFactor;
            TMP_Text[] texts = canvas.GetComponentsInChildren<TMP_Text>(false);

            // For every title keep the picture that is drawn last, so the icon covers all layers.
            Dictionary<TMP_Text, Graphic> pictures = new Dictionary<TMP_Text, Graphic>();
            foreach (Graphic g in canvas.GetComponentsInChildren<Graphic>(false))
            {
                if (!IsPicture(g)) continue;
                Rect r = ScreenRect(g.rectTransform);
                float ratio = r.height > 0f ? r.width / r.height : 0f;
                if (r.width < 120f * scale || r.height < 70f * scale || ratio < 1.2f || ratio > 3f) continue;
                TMP_Text title = TitleBelow(r, texts);
                if (title != null) pictures[title] = g;
            }

            foreach (KeyValuePair<TMP_Text, Graphic> pair in pictures) SetIcon(pair.Value, pair.Key.text);
        }

        private static bool IsPicture(Graphic g)
        {
            if (g.name == OverlayName || (g.transform.parent != null && g.transform.parent.name == OverlayName)) return false;
            if (g is RawImage raw) return raw.texture != null;
            return g is Image image && image.sprite != null;
        }

        // The closest text under the picture. Panels that have text inside them are not pictures.
        private TMP_Text TitleBelow(Rect picture, TMP_Text[] texts)
        {
            TMP_Text best = null;
            float bestDistance = picture.height * 0.4f;
            foreach (TMP_Text t in texts)
            {
                if (string.IsNullOrWhiteSpace(t.text)) continue;
                Rect r = ScreenRect(t.rectTransform);
                if (picture.Contains(r.center)) return null;
                if (r.center.x < picture.xMin || r.center.x > picture.xMax) continue;
                float distance = picture.yMin - r.center.y;
                if (distance < 0f || distance >= bestDistance) continue;
                bestDistance = distance;
                best = t;
            }
            return best;
        }

        private Rect ScreenRect(RectTransform t)
        {
            t.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        private void SetIcon(Graphic picture, string title)
        {
            if (cards.TryGetValue(picture, out Card card) && card.icon != null && card.title == title) return;
            Sprite sprite = FindSprite(title);
            if (sprite == null) return;   // unknown title: keep the picture

            if (card == null || card.icon == null)
            {
                card = new Card { icon = CreateOverlay(picture) };
                cards[picture] = card;
            }
            card.title = title;
            card.icon.sprite = sprite;
        }

        private Image CreateOverlay(Graphic picture)
        {
            GameObject cover = new GameObject(OverlayName);
            cover.transform.SetParent(picture.transform, false);
            Image back = cover.AddComponent<Image>();
            back.color = background;
            back.raycastTarget = false;
            back.rectTransform.anchorMin = Vector2.zero;
            back.rectTransform.anchorMax = Vector2.one;
            back.rectTransform.offsetMin = back.rectTransform.offsetMax = Vector2.zero;

            GameObject go = new GameObject("Icon");
            go.transform.SetParent(cover.transform, false);
            Image icon = go.AddComponent<Image>();
            icon.color = iconColor;
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            float margin = (1f - iconSize) / 2f;
            icon.rectTransform.anchorMin = new Vector2(0f, margin);
            icon.rectTransform.anchorMax = new Vector2(1f, 1f - margin);
            icon.rectTransform.offsetMin = icon.rectTransform.offsetMax = Vector2.zero;
            return icon;
        }

        // ---------------------------------------------------------------- pause menu
        private void AddButtonIcons()
        {
            Canvas.ForceUpdateCanvases();
            foreach (Button button in game.ui.Canvas.GetComponentsInChildren<Button>(false))
            {
                TMP_Text label = button.GetComponentInChildren<TMP_Text>();
                if (((RectTransform)button.transform).rect.height < 1f) continue;   // layout is not ready yet
                if (label == null || string.IsNullOrWhiteSpace(label.text)) continue;
                if (HasOverlay(button.transform)) continue;   // a card that already has its icon
                if (button.transform.Find(ButtonIconName) == null) AddIcon(button, label);
            }
        }

        private void AddIcon(Button button, TMP_Text label)
        {
            RectTransform area = (RectTransform)button.transform;
            float size = area.rect.height * pauseIconSize;
            float gap = size * 0.4f;

            GameObject go = new GameObject(ButtonIconName);
            go.transform.SetParent(area, false);
            go.AddComponent<LayoutElement>().ignoreLayout = true;
            Image image = go.AddComponent<Image>();
            image.sprite = FindPauseSprite(label.text);
            image.color = label.color;
            image.preserveAspect = true;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(size, size);

            // Left edge of the text, measured from the middle of the button.
            Vector3 middle = area.InverseTransformPoint(label.rectTransform.TransformPoint(label.rectTransform.rect.center));
            middle.x -= area.rect.center.x;
            float width = Mathf.Min(label.preferredWidth, label.rectTransform.rect.width);
            bool left = label.horizontalAlignment == HorizontalAlignmentOptions.Left;
            float textLeft = left ? middle.x - label.rectTransform.rect.width / 2f + label.margin.x : middle.x - width / 2f;

            if (left)
            {
                // Move the text to the right and put the icon where it started.
                Vector4 margin = label.margin;
                margin.x += size + gap;
                label.margin = margin;
                rect.anchoredPosition = new Vector2(textLeft + size / 2f, 0f);
            }
            else
            {
                float x = textLeft - gap - size / 2f;
                float edge = -area.rect.width / 2f + size * 0.7f;
                rect.anchoredPosition = new Vector2(Mathf.Max(x, edge), 0f);
            }
        }

        private static bool HasOverlay(Transform t)
        {
            foreach (Transform child in t.GetComponentsInChildren<Transform>(true))
                if (child.name == OverlayName) return true;
            return false;
        }

        // ---------------------------------------------------------------- sprites
        private Sprite FindCustom(string lowerCaseText)
        {
            foreach (CustomIcon c in customIcons)
                if (c.sprite != null && !string.IsNullOrEmpty(c.titleContains) && lowerCaseText.Contains(c.titleContains.ToLowerInvariant()))
                    return c.sprite;
            return null;
        }

        private Sprite FindPauseSprite(string text)
        {
            string t = text.ToLowerInvariant();
            Sprite custom = FindCustom(t);
            if (custom != null) return custom;
            PauseIcon icon = PauseIconShapes.FromText(t);
            if (!pauseSprites.TryGetValue(icon, out Sprite sprite))
            {
                sprite = MakeSprite((x, y, size) => PauseIconShapes.Coverage(icon, x, y, size));
                pauseSprites.Add(icon, sprite);
            }
            return sprite;
        }

        private Sprite FindSprite(string title)
        {
            string t = title.ToLowerInvariant();
            Sprite custom = FindCustom(t);
            if (custom != null) return custom;

            CardIcon icon = CardIconShapes.FromText(t);
            if (icon == CardIcon.None)
                return game.Paused && PauseIconShapes.FromText(t) != PauseIcon.Dot ? FindPauseSprite(title) : null;
            if (!sprites.TryGetValue(icon, out Sprite sprite))
            {
                sprite = MakeSprite((x, y, size) => CardIconShapes.Coverage(icon, x, y, size));
                sprites.Add(icon, sprite);
            }
            return sprite;
        }

        private static Sprite MakeSprite(System.Func<int, int, int, float> coverage)
        {
            const int size = 256;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, coverage(x, y, size)));
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private void OnDestroy()
        {
            foreach (Sprite s in sprites.Values) DestroySprite(s);
            foreach (Sprite s in pauseSprites.Values) DestroySprite(s);
        }

        private static void DestroySprite(Sprite s)
        {
            if (s == null) return;
            Destroy(s.texture);
            Destroy(s);
        }
    }

    public enum CardIcon { None, RunwayWest, RunwayEast, Film, Takeoff, Plane, Auto, Sun, Rain, Storm, Hurricane, Day, Dusk, Night }

    // The icons as simple shapes. x and y go from -1 to 1; a negative distance is inside the shape.
    public static class CardIconShapes
    {
        // The first match wins, so "Manual - taxi from hangar" becomes the plane.
        private static readonly (string word, CardIcon icon)[] Words =
        {
            ("cinematic", CardIcon.Film), ("taxi", CardIcon.Plane), ("manual", CardIcon.Takeoff),
            ("runway 27", CardIcon.RunwayWest), ("runway 09", CardIcon.RunwayEast),
            ("auto", CardIcon.Auto), ("hurricane", CardIcon.Hurricane), ("thunder", CardIcon.Storm), ("storm", CardIcon.Storm),
            ("rain", CardIcon.Rain), ("clear", CardIcon.Sun), ("night", CardIcon.Night), ("dusk", CardIcon.Dusk), ("day", CardIcon.Day),
        };

        public static CardIcon FromText(string lowerCaseText)
        {
            foreach (var entry in Words)
                if (lowerCaseText.Contains(entry.word)) return entry.icon;
            return CardIcon.None;
        }

        public static float Coverage(CardIcon icon, int px, int py, int size)
        {
            float x = (px + 0.5f) / size * 2f - 1f, y = (py + 0.5f) / size * 2f - 1f;
            return Mathf.Clamp01(0.5f - Distance(icon, x, y) * size * 0.5f);
        }

        private static float Distance(CardIcon icon, float x, float y)
        {
            const float w = 0.075f;   // half line width
            switch (icon)
            {
                case CardIcon.RunwayWest: return Runway(-x, y);
                case CardIcon.RunwayEast: return Runway(x, y);
                case CardIcon.Film:
                {
                    float frame = Mathf.Max(Box(x, y, 0.9f, 0.68f), -Box(x, y, 0.75f, 0.42f));
                    float hole = Mathf.Abs(Mathf.Repeat(x + 0.15f, 0.3f) - 0.15f);
                    float holes = Mathf.Max(Box(hole, Mathf.Abs(y) - 0.55f, 0.07f, 0.06f), Mathf.Abs(x) - 0.75f);
                    return Mathf.Min(Mathf.Max(frame, -holes), Arrow(x + 0.05f, y, 1f, 0f, 0.15f));
                }
                case CardIcon.Takeoff:
                    return Mathf.Min(Line(x, y, -0.7f, -0.42f, 0.2f, 0.32f, w),
                        Mathf.Min(Arrow(x - 0.3f, y - 0.4f, 0.773f, 0.635f, 0.18f), Line(x, y, -0.8f, -0.78f, 0.8f, -0.78f, w)));
                case CardIcon.Plane:
                {
                    // Seen from above, nose to the upper right.
                    float across = Mathf.Abs(x - y) * 0.707f, along = (x + y) * 0.707f;
                    float wings = Line(across, along, 0f, 0.2f, 0.8f, -0.18f, 0.11f);
                    float tail = Line(across, along, 0f, -0.66f, 0.3f, -0.8f, 0.07f);
                    return Mathf.Min(Line(across, along, 0f, -0.72f, 0f, 0.8f, 0.13f), Mathf.Min(wings, tail));
                }
                case CardIcon.Auto:
                {
                    if (y < 0f) { x = -x; y = -y; }   // the same arrow twice
                    float angle = Mathf.Atan2(y, x) * Mathf.Rad2Deg;
                    float arc = angle < 22f || angle > 165f ? 1f : Mathf.Abs(Length(x, y) - 0.66f) - w;
                    return Mathf.Min(arc, Arrow(x - 0.63f, y - 0.2f, 0.3f, -0.954f, 0.15f));
                }
                case CardIcon.Sun: return Sun(x, y, 1f);
                case CardIcon.Rain:
                    return Mathf.Min(Cloud(x, y - 0.25f), Mathf.Min(Line(x, y, -0.35f, -0.35f, -0.5f, -0.75f, 0.06f),
                        Mathf.Min(Line(x, y, 0.05f, -0.35f, -0.1f, -0.75f, 0.06f), Line(x, y, 0.45f, -0.35f, 0.3f, -0.75f, 0.06f))));
                case CardIcon.Storm:
                    return Mathf.Min(Cloud(x, y - 0.25f), Mathf.Min(Line(x, y, 0.1f, -0.32f, -0.14f, -0.58f, 0.06f),
                        Mathf.Min(Line(x, y, -0.14f, -0.58f, 0.14f, -0.58f, 0.06f), Line(x, y, 0.14f, -0.58f, -0.08f, -0.88f, 0.06f))));
                case CardIcon.Hurricane:
                    return Mathf.Min(Mathf.Abs(Length(x, y) - 0.3f) - w, Mathf.Min(Arm(x, y), Arm(-x, -y)));
                case CardIcon.Day:
                    return Mathf.Min(Sun(x, y - 0.18f, 0.78f), Line(x, y, -0.8f, -0.8f, 0.8f, -0.8f, w));
                case CardIcon.Dusk:
                    return Mathf.Min(Mathf.Max(Sun(x, y + 0.3f, 1f), -0.2f - y), Line(x, y, -0.8f, -0.42f, 0.8f, -0.42f, w));
                case CardIcon.Night:
                    return Mathf.Max(Circle(x + 0.05f, y, 0.75f), -Circle(x - 0.33f, y - 0.22f, 0.62f));
                default:
                    return 1f;
            }
        }

        // A road seen in perspective, with an arrow for the direction of the runway.
        private static float Runway(float x, float y)
        {
            float rx = x + 0.3f;
            float road = Mathf.Max((Mathf.Abs(rx) - (0.4f - 0.2f * y)) * 0.98f, Mathf.Abs(y) - 0.85f);
            float dash = Mathf.Min(Box(rx, y - 0.52f, 0.05f, 0.16f), Mathf.Min(Box(rx, y, 0.06f, 0.17f), Box(rx, y + 0.53f, 0.07f, 0.17f)));
            float arrow = Mathf.Min(Line(x, y, 0.4f, 0.2f, 0.65f, 0.2f, 0.075f), Arrow(x - 0.7f, y - 0.2f, 1f, 0f, 0.13f));
            return Mathf.Min(Mathf.Max(road, -dash), arrow);
        }

        private static float Sun(float x, float y, float size)
        {
            x /= size; y /= size;
            float step = Mathf.PI / 4f;
            float angle = Mathf.Repeat(Mathf.Atan2(y, x) + step / 2f, step) - step / 2f;
            float r = Length(x, y);
            float rays = Line(r * Mathf.Cos(angle), r * Mathf.Sin(angle), 0.6f, 0f, 0.82f, 0f, 0.075f);
            return Mathf.Min(Circle(x, y, 0.38f), rays) * size;
        }

        private static float Cloud(float x, float y)
        {
            return Mathf.Min(Circle(x + 0.42f, y + 0.12f, 0.33f), Mathf.Min(Circle(x + 0.02f, y - 0.14f, 0.45f),
                Mathf.Min(Circle(x - 0.5f, y + 0.15f, 0.3f), Box(x - 0.04f, y + 0.27f, 0.48f, 0.18f))));
        }

        private static float Arm(float x, float y)
        {
            float angle = Mathf.Repeat(Mathf.Atan2(y, x), Mathf.PI * 2f);
            if (angle > 2.3f) return 1f;
            return Mathf.Abs(Length(x, y) - (0.3f + 0.24f * angle)) - 0.075f;
        }

        private static float Length(float x, float y) { return Mathf.Sqrt(x * x + y * y); }
        private static float Circle(float x, float y, float r) { return Length(x, y) - r; }

        private static float Box(float x, float y, float halfWidth, float halfHeight)
        {
            return Mathf.Max(Mathf.Abs(x) - halfWidth, Mathf.Abs(y) - halfHeight);
        }

        private static float Line(float x, float y, float ax, float ay, float bx, float by, float w)
        {
            float dx = bx - ax, dy = by - ay;
            float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
            return Length(x - ax - dx * t, y - ay - dy * t) - w;
        }

        // Triangle with equal sides that points in the direction (dx, dy).
        private static float Arrow(float x, float y, float dx, float dy, float size)
        {
            float along = x * dx + y * dy, across = Mathf.Abs(x * dy - y * dx);
            return Mathf.Max(-along, 0.866f * across + 0.5f * along) - size;
        }
    }

    public enum PauseIcon { Play, Restart, Film, Runway, Approach, Up, Exit, Home, Speaker, Cloud, Clock, Bulb, Camera, Info, Sliders, Dot }

    // Shapes for the pause menu. x and y go from -1 to 1; a negative distance is inside the shape.
    public static class PauseIconShapes
    {
        private static readonly (PauseIcon icon, string[] words)[] Words =
        {
            (PauseIcon.Play, new[] { "resume", "continue" }),
            (PauseIcon.Film, new[] { "cutscene", "replay", "watch" }),
            (PauseIcon.Approach, new[] { "approach", "landing" }),
            (PauseIcon.Restart, new[] { "restart", "again", "retry" }),
            (PauseIcon.Runway, new[] { "runway", "takeoff" }),
            (PauseIcon.Exit, new[] { "quit", "exit", "leave" }),
            (PauseIcon.Home, new[] { "airport", "hangar", "menu", "home" }),
            (PauseIcon.Up, new[] { "in air", "in the air", "reset", "respawn" }),
            (PauseIcon.Speaker, new[] { "sound", "audio", "volume", "mute" }),
            (PauseIcon.Cloud, new[] { "weather", "clear", "rain", "storm", "hurricane" }),
            (PauseIcon.Clock, new[] { "time", "day", "dusk", "night" }),
            (PauseIcon.Bulb, new[] { "light" }),
            (PauseIcon.Camera, new[] { "camera", "view" }),
            (PauseIcon.Info, new[] { "control", "help", "keys" }),
            (PauseIcon.Sliders, new[] { "option", "setting", "graphic", "quality" }),
        };

        public static PauseIcon FromText(string lowerCaseText)
        {
            foreach (var entry in Words)
                foreach (string word in entry.words)
                    if (lowerCaseText.Contains(word)) return entry.icon;
            return PauseIcon.Dot;
        }

        public static float Coverage(PauseIcon icon, int px, int py, int size)
        {
            float x = (px + 0.5f) / size * 2f - 1f, y = (py + 0.5f) / size * 2f - 1f;
            return Mathf.Clamp01(0.5f - Distance(icon, x, y) * size * 0.5f);
        }

        private static float Distance(PauseIcon icon, float x, float y)
        {
            const float w = 0.09f;   // half line width
            switch (icon)
            {
                case PauseIcon.Play:
                    return Arrow(x + 0.12f, y, 1f, 0f, 0.4f);
                case PauseIcon.Restart:
                {
                    float angle = Mathf.Atan2(y, x) * Mathf.Rad2Deg;
                    float ring = angle > 5f && angle < 65f ? 1f : Ring(x, y, 0.62f, w);
                    return Mathf.Min(ring, Arrow(x - 0.36f, y - 0.52f, 0.9f, -0.43f, 0.17f));
                }
                case PauseIcon.Film:
                    return Mathf.Min(Frame(x, y, 0.85f, 0.65f, w), Arrow(x + 0.06f, y, 1f, 0f, 0.18f));
                case PauseIcon.Runway:
                {
                    float side = (Mathf.Abs(x) - (0.5f - 0.27f * y)) * 0.96f;
                    float road = Mathf.Max(side, Mathf.Abs(y) - 0.85f);
                    float dash = Mathf.Min(Box(x, y - 0.5f, 0.06f, 0.17f), Mathf.Min(Box(x, y, 0.07f, 0.17f), Box(x, y + 0.52f, 0.08f, 0.17f)));
                    return Mathf.Max(road, -dash);
                }
                case PauseIcon.Approach:
                    return Mathf.Min(Line(x, y, -0.7f, 0.75f, 0.1f, -0.05f, w),
                        Mathf.Min(Arrow(x - 0.2f, y + 0.15f, 0.707f, -0.707f, 0.19f), Line(x, y, -0.8f, -0.75f, 0.8f, -0.75f, w)));
                case PauseIcon.Up:
                    return Mathf.Min(Line(x, y, 0f, -0.45f, 0f, 0.3f, w),
                        Mathf.Min(Arrow(x, y - 0.42f, 0f, 1f, 0.21f), Line(x, y, -0.55f, -0.78f, 0.55f, -0.78f, w)));
                case PauseIcon.Exit:
                {
                    float door = Mathf.Min(Line(x, y, -0.75f, -0.75f, -0.75f, 0.75f, w),
                        Mathf.Min(Line(x, y, -0.75f, 0.75f, -0.1f, 0.75f, w), Line(x, y, -0.75f, -0.75f, -0.1f, -0.75f, w)));
                    return Mathf.Min(door, Mathf.Min(Line(x, y, -0.3f, 0f, 0.4f, 0f, w), Arrow(x - 0.48f, y, 1f, 0f, 0.18f)));
                }
                case PauseIcon.Home:
                {
                    float house = Mathf.Min(Mathf.Max(Mathf.Abs(x) * 0.7f + (y - 0.85f) * 0.72f, 0.05f - y), Box(x, y + 0.36f, 0.6f, 0.44f));
                    return Mathf.Max(house, -Box(x, y + 0.5f, 0.17f, 0.32f));
                }
                case PauseIcon.Speaker:
                {
                    float cone = Mathf.Max(Mathf.Abs(y) - (0.62f + (x + 0.05f) * 0.75f), Mathf.Abs(x + 0.3f) - 0.27f);
                    float waves = x < 0.2f || Mathf.Abs(y) > x + 0.1f ? 1f : Mathf.Min(Ring(x, y, 0.45f, 0.07f), Ring(x, y, 0.78f, 0.07f));
                    return Mathf.Min(Mathf.Min(cone, Box(x + 0.65f, y, 0.2f, 0.25f)), waves);
                }
                case PauseIcon.Cloud:
                    return Mathf.Min(Circle(x + 0.42f, y + 0.12f, 0.33f), Mathf.Min(Circle(x + 0.02f, y - 0.14f, 0.45f),
                        Mathf.Min(Circle(x - 0.5f, y + 0.15f, 0.3f), Box(x - 0.04f, y + 0.27f, 0.48f, 0.18f))));
                case PauseIcon.Clock:
                    return Mathf.Min(Ring(x, y, 0.75f, w), Mathf.Min(Line(x, y, 0f, 0f, 0f, 0.45f, 0.08f), Line(x, y, 0f, 0f, 0.32f, -0.12f, 0.08f)));
                case PauseIcon.Bulb:
                    return Mathf.Min(Circle(x, y - 0.25f, 0.55f), Mathf.Min(Box(x, y + 0.4f, 0.27f, 0.14f), Line(x, y, -0.18f, -0.76f, 0.18f, -0.76f, 0.07f)));
                case PauseIcon.Camera:
                {
                    float body = Mathf.Min(Box(x, y + 0.08f, 0.85f, 0.52f), Box(x, y - 0.5f, 0.3f, 0.16f));
                    return Mathf.Min(Mathf.Max(body, -Circle(x, y + 0.08f, 0.36f)), Circle(x, y + 0.08f, 0.2f));
                }
                case PauseIcon.Info:
                    return Mathf.Min(Ring(x, y, 0.78f, w), Mathf.Min(Circle(x, y - 0.38f, 0.12f), Line(x, y, 0f, 0.05f, 0f, -0.4f, w)));
                case PauseIcon.Sliders:
                    return Mathf.Min(Slider(x, y - 0.55f, 0.35f), Mathf.Min(Slider(x, y, -0.35f), Slider(x, y + 0.55f, 0.15f)));
                default:
                    return Circle(x, y, 0.3f);
            }
        }

        private static float Length(float x, float y) { return Mathf.Sqrt(x * x + y * y); }
        private static float Circle(float x, float y, float r) { return Length(x, y) - r; }
        private static float Ring(float x, float y, float r, float w) { return Mathf.Abs(Length(x, y) - r) - w; }
        private static float Slider(float x, float y, float knob) { return Mathf.Min(Line(x, y, -0.8f, 0f, 0.8f, 0f, 0.07f), Circle(x - knob, y, 0.2f)); }

        private static float Box(float x, float y, float halfWidth, float halfHeight)
        {
            return Mathf.Max(Mathf.Abs(x) - halfWidth, Mathf.Abs(y) - halfHeight);
        }

        private static float Frame(float x, float y, float halfWidth, float halfHeight, float w)
        {
            return Mathf.Max(Box(x, y, halfWidth, halfHeight), -Box(x, y, halfWidth - 2f * w, halfHeight - 2f * w));
        }

        private static float Line(float x, float y, float ax, float ay, float bx, float by, float w)
        {
            float dx = bx - ax, dy = by - ay;
            float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
            return Length(x - ax - dx * t, y - ay - dy * t) - w;
        }

        // Triangle with equal sides that points in the direction (dx, dy).
        private static float Arrow(float x, float y, float dx, float dy, float size)
        {
            float along = x * dx + y * dy, across = Mathf.Abs(x * dy - y * dx);
            return Mathf.Max(-along, 0.866f * across + 0.5f * along) - size;
        }
    }
}