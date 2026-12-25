using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace A3
{
    // All screen UI for the desktop flight test: HUD, PUBG-style compass, waypoint marker,
    // setup and pause menus, fades, letterbox and messages. Built from code at start-up.
    public partial class A3UI : MonoBehaviour
    {
        public A3FlightGame game;
        [System.NonSerialized] public R44Flight heli;   // set while the R44 is being flown

        public Canvas Canvas { get; private set; }
        RectTransform root;

        // overlay
        Image fade, barTop, barBottom;
        TMP_Text caption, prompt, banner, warning, hint;
        float bannerUntil;

        // HUD
        GameObject hud;
        TMP_Text thrLbl, spdTxt, altTxt, vsTxt, gsTxt, aglTxt, flapsTxt, thrTxt, windTxt, wxTxt, lightsTxt, helpTxt, rwyTxt;
        Image thrFill, windArrow;
        bool showHelp = false;
        bool lastLand, lastNav, lastStrb, lastBcn, lightsInit;
        RectTransform yokeDot; TMP_Text yokeLbl;

        // compass
        RectTransform compass, compassWpt; TMP_Text hdgTxt, compassWptTxt;
        readonly List<(RectTransform rt, float deg)> compassItems = new List<(RectTransform, float)>();
        const float PxPerDeg = 3.4f, CompassHalf = 330f;

        // waypoint
        RectTransform wpt; TMP_Text wptTxt; Image wptIcon, wptArrow;

        // menus
        GameObject setupPanel, pausePanel;

        static readonly Color Panel = new Color(0.030f, 0.040f, 0.058f, 0.66f);   // dark glass, matches the menus
        static readonly Color HudGlass = new Color(0.020f, 0.040f, 0.080f, 0.52f); // in-flight panels: frosted smoked glass (blurred scene behind)
        static readonly Color HudCyan = new Color(0.36f, 0.84f, 1f);
        static readonly Color HudLabel = new Color(0.60f, 0.86f, 1f, 0.88f);   // small labels: light cyan, so the panel has a colour accent
        static readonly Color Accent = new Color(0.98f, 0.36f, 0.92f);   // GPS magenta: waypoint and course marks
        static readonly Color Cyan = new Color(0.45f, 0.9f, 1f);
        static readonly Color PinTeal = new Color(0.22f, 0.86f, 0.74f);    // waypoint pin, like the GTA map pin

        void Awake()
        {
            EnsureEventSystem();
            var go = new GameObject("A3 UI", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            Canvas = go.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = 50;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            root = (RectTransform)go.transform;

            BuildHud();
            BuildCompass();
            BuildWaypoint();
            BuildOverlay();
            BuildSetupMenu();
            BuildPauseMenu();
            BuildLevels();
            ShowHud(false);
        }

        // The character brings its own EventSystem back when you get out; two at once fill the console with warnings.
        static EventSystem spare;
        public static void DropSpareEventSystem()
        {
            if (A3VR.On) { A3VR.EventModules(); return; }
            if (!spare) return;
            foreach (var e in FindObjectsByType<EventSystem>(FindObjectsInactive.Exclude))
                if (e != spare) { spare.enabled = false; Destroy(spare.gameObject); spare = null; return; }
        }

        public static void EnsureEventSystem()
        {
            if (A3VR.On) { A3VR.EventModules(); return; }
            var es = FindFirstObjectByType<EventSystem>();      // active ones only
            if (!es) spare = es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            // The scene's EventSystem may be set up for VR controllers only; use a desktop mouse module instead.
            foreach (var m in es.GetComponents<BaseInputModule>())
                if (!(m is InputSystemUIInputModule)) m.enabled = false;
            var ui = es.GetComponent<InputSystemUIInputModule>();
            if (!ui) ui = es.gameObject.AddComponent<InputSystemUIInputModule>();
            if (ui.actionsAsset == null) ui.AssignDefaultActions();   // a module added from code has no mouse/keyboard actions yet
            ui.enabled = true;
            es.enabled = true;
        }

        // ------------------------------------------------------------ overlay
        void BuildOverlay()
        {
            var c = new Vector2(0.5f, 0.5f);
            prompt = UIKit.Txt("Prompt", root, new Vector2(0.5f, 0.32f), Vector2.zero, new Vector2(1200, 60), "", 40, TextAlignmentOptions.Center, Color.white, true);
            hint = UIKit.Txt("Hint", root, new Vector2(0.5f, 0f), new Vector2(0, 40), new Vector2(1600, 40), "", 24);
            banner = UIKit.Txt("Banner", root, new Vector2(0.5f, 0.62f), Vector2.zero, new Vector2(1000, 120), "", 40, TextAlignmentOptions.Center, Color.white, true);
            banner.textWrappingMode = TextWrappingModes.Normal;
            warning = UIKit.Txt("Warning", root, new Vector2(0.5f, 0.78f), Vector2.zero, new Vector2(800, 60), "", 44, TextAlignmentOptions.Center, new Color(1f, 0.25f, 0.2f), true);
            foreach (var t in new[] { prompt, banner, warning, hint }) AddShadow(t);

            barTop = UIKit.Img("LetterboxTop", root, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(4000, 0), Color.black, null, new Vector2(0.5f, 1f));
            barBottom = UIKit.Img("LetterboxBottom", root, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(4000, 0), Color.black, null, new Vector2(0.5f, 0f));
            caption = UIKit.Txt("Caption", root, new Vector2(0.5f, 0f), new Vector2(0, 60), new Vector2(1600, 60), "", 38, TextAlignmentOptions.Center, Color.white, false);

            var f = UIKit.Stretch("Fade", root);
            fade = f.gameObject.AddComponent<Image>(); fade.color = new Color(0, 0, 0, 0); fade.raycastTarget = false;
        }

        static void AddShadow(TMP_Text t) => UIKit.SoftShadow(t, 0.70f, 0.45f, -0.7f);   // soft drop shadow, no outline

        public float FadeAmount => fade.color.a;
        public void SetHelp(string s) { helpTxt.text = s; }
        public void SetFade(float a, Color c) { fade.color = new Color(c.r, c.g, c.b, a); fade.raycastTarget = a > 0.95f; }
        public void SetLetterbox(float k)
        {
            float h = 1080f * 0.11f * k;
            barTop.rectTransform.sizeDelta = new Vector2(4000, h);
            barBottom.rectTransform.sizeDelta = new Vector2(4000, h);
        }
        public void SetCaption(string s) { caption.text = s ?? ""; }
        public void SetPrompt(string s) { prompt.text = A3VR.Say(s) ?? ""; }
        public void SetHint(string s)
        {
            hint.text = A3VR.Say(s) ?? "";
            hint.rectTransform.anchoredPosition = new Vector2(0f, hud && hud.activeSelf ? 178f : 40f);      // clear of the stick indicator in flight
        }
        public void Banner(string s, float seconds) { banner.text = A3VR.Say(s); bannerUntil = Time.time + seconds; }

        // ------------------------------------------------------------ HUD
        void BuildHud()
        {
            hud = UIKit.Stretch("HUD", root).gameObject;
            var h = hud.transform;
            var a = new Vector2(0, 1);

            // Flight data (bottom left): airspeed and altitude big, one small row under them.
            var fd = UIKit.GlassPanel("FlightData", h, new Vector2(0, 0), new Vector2(24, 24), new Vector2(300, 122), HudGlass, new Vector2(0, 0));
            Small(fd.transform, "AIRSPEED  <alpha=#8C>KT", 20, -20, 13); Small(fd.transform, "ALTITUDE  <alpha=#8C>FT", 162, -20, 13);
            spdTxt = UIKit.Txt("Spd", fd.transform, a, new Vector2(18 + 65, -56), new Vector2(130, 50), "0", 46, TextAlignmentOptions.Left, Color.white, true);
            altTxt = UIKit.Txt("Alt", fd.transform, a, new Vector2(160 + 65, -56), new Vector2(130, 50), "0", 46, TextAlignmentOptions.Left, Color.white, true);
            spdTxt.characterSpacing = altTxt.characterSpacing = -1f;
            UIKit.SoftShadow(spdTxt, 0.35f, 0.6f, -0.5f); UIKit.SoftShadow(altTxt, 0.35f, 0.6f, -0.5f);
            UIKit.Img("Divider", fd.transform, new Vector2(0, 1), new Vector2(148, -52), new Vector2(1, 64), new Color(1, 1, 1, 0.14f), A3Sprites.White);
            UIKit.Img("Rule", fd.transform, new Vector2(0, 1), new Vector2(150, -88), new Vector2(264, 1), new Color(1, 1, 1, 0.12f), A3Sprites.LineFade);
            vsTxt = UIKit.Txt("VS", fd.transform, a, new Vector2(20 + 65, -105), new Vector2(130, 24), "", 15, TextAlignmentOptions.Left, Color.white);
            flapsTxt = UIKit.Txt("Flaps", fd.transform, a, new Vector2(162 + 65, -105), new Vector2(130, 24), "", 15, TextAlignmentOptions.Left, Color.white);
            if (UIKit.FontSemi) vsTxt.font = flapsTxt.font = UIKit.FontSemi;

            // Throttle: a slim bar beside the flight data.
            var tb = UIKit.GlassPanel("ThrottleBg", h, new Vector2(0, 0), new Vector2(332, 24), new Vector2(34, 122), HudGlass, new Vector2(0, 0));
            UIKit.Img("ThrottleTrack", tb.transform, new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(6, 74), new Color(1, 1, 1, 0.10f), A3Sprites.Rounded, new Vector2(0.5f, 0)).type = UnityEngine.UI.Image.Type.Sliced;
            thrFill = UIKit.Img("ThrottleFill", tb.transform, new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(6, 74), HudCyan, A3Sprites.White, new Vector2(0.5f, 0));
            thrTxt = UIKit.Txt("ThrPct", tb.transform, new Vector2(0.5f, 0), new Vector2(0, 12), new Vector2(40, 18), "0", 13, TextAlignmentOptions.Center, Color.white, true);
            thrLbl = UIKit.Label("ThrLbl", tb.transform, new Vector2(0.5f, 1), new Vector2(2, -12), new Vector2(44, 16), "THR", 12, HudLabel, 4f, TextAlignmentOptions.Center);

            // Yoke position (bottom centre): small and faint.
            var yk = yokeBox = UIKit.GlassPanel("Yoke", h, new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(76, 76), HudGlass, new Vector2(0.5f, 0));
            UIKit.Img("H", yk.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(60, 1), new Color(1, 1, 1, 0.22f));
            UIKit.Img("V", yk.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1, 60), new Color(1, 1, 1, 0.22f));
            yokeDot = UIKit.Img("Dot", yk.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(10, 10), HudCyan, A3Sprites.Circle).rectTransform;

            // Controls help (top right): hidden; H shows it.
            var hp = UIKit.GlassPanel("Help", h, new Vector2(1, 1), new Vector2(-24, -88), new Vector2(300, 380), HudGlass, new Vector2(1, 1));
            helpTxt = UIKit.Txt("HelpTxt", hp.transform, new Vector2(0, 1), new Vector2(150, -190), new Vector2(264, 360),
                "<b>Mouse</b>   fly (yoke)   <b>M</b> on/off\n<b>Right mouse</b>   look around\n<b>Wheel</b>   throttle\n<b>W / S</b>   nose down / up\n<b>A / D</b>   roll\n<b>Q / E</b>   rudder / steer\n<b>Shift / Ctrl</b>   throttle\n<b>F / V</b>   flaps\n<b>B</b>   brakes\n<b>L  N  K  J</b>   landing, nav,\n      strobe, beacon lights\n<b>C</b>   camera\n<b>Tab</b>   change weather\n<b>R</b>   reset     <b>Esc</b>   menu\n<b>H</b>   hide this help",
                17, TextAlignmentOptions.TopLeft, Color.white);
            helpTxt.lineSpacing = 4;
            hp.gameObject.SetActive(showHelp);
        }

        void Small(Transform p, string s, float x, float y, float size)
        {
            var t = UIKit.Label(s, p, new Vector2(0, 1), new Vector2(x, y), new Vector2(160, 20), s, size, HudLabel, 6f);   // tracked condensed caps, like avionics labels
            t.rectTransform.pivot = new Vector2(0, 0.5f); t.rectTransform.anchoredPosition = new Vector2(x, y);
        }

        void Label(Transform p, string s, Vector2 pos)
        {
            var t = UIKit.Txt(s, p, new Vector2(0, 1), pos, new Vector2(200, 24), s, 16, TextAlignmentOptions.Left, new Color(1, 1, 1, 0.6f));
            t.rectTransform.pivot = new Vector2(0, 0.5f); t.rectTransform.anchoredPosition = pos;
        }

        TMP_Text Row(Transform p, string label, float y)
        {
            Label(p, label, new Vector2(24, y));
            var t = UIKit.Txt(label + "Val", p, new Vector2(0, 1), new Vector2(300, y), new Vector2(220, 28), "", 22, TextAlignmentOptions.Right, Color.white, true);
            t.rectTransform.pivot = new Vector2(1, 0.5f); t.rectTransform.anchoredPosition = new Vector2(406, y);
            return t;
        }

        public void ShowHud(bool on)
        {
            hud.SetActive(on);
            compass.parent.gameObject.SetActive(on);
            wpt.gameObject.SetActive(on);
            if (!on) warning.text = "";
        }

        // ------------------------------------------------------------ compass
        // GTA-style compass: a thin line fading out at both ends, faint N/E/S/W letters sliding along it, a round
        // heading marker in the middle and a map pin for the waypoint with its distance underneath. No panel.
        void BuildCompass()
        {
            var holder = UIKit.Rect("Compass", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -34), new Vector2(CompassHalf * 2 + 60, 80));
            compass = UIKit.Rect("Strip", holder, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(CompassHalf * 2, 80));
            compass.gameObject.AddComponent<RectMask2D>().softness = new Vector2Int(90, 0);   // soft fade at both ends
            // a crisp hairline (solid sprite, 1.5 px; the mask fades its ends) with a faint dark line under it for contrast
            UIKit.Img("LineShadow", compass, new Vector2(0.5f, 1f), new Vector2(0, -21.5f), new Vector2(CompassHalf * 2, 1.5f), new Color(0, 0, 0, 0.28f), A3Sprites.White);
            UIKit.Img("Line", compass, new Vector2(0.5f, 1f), new Vector2(0, -20f), new Vector2(CompassHalf * 2, 1.5f), new Color(1, 1, 1, 0.78f), A3Sprites.White);
            // small ticks every 15 degrees (longer at 45)
            for (int d = 0; d < 360; d += 15)
            {
                if (d % 90 == 0) continue;
                bool major = d % 45 == 0;
                var tk = UIKit.Img("t" + d, compass, new Vector2(0.5f, 1f), new Vector2(0, -20f), new Vector2(1.5f, major ? 9f : 5f), new Color(1, 1, 1, major ? 0.7f : 0.45f), A3Sprites.White, new Vector2(0.5f, 1f));
                compassItems.Add((tk.rectTransform, d));
            }
            string[] card = { "N", "E", "S", "W" };
            for (int i = 0; i < 4; i++)
            {
                var t = UIKit.Txt("l" + card[i], compass, new Vector2(0.5f, 1f), new Vector2(0, -20), new Vector2(40, 26), card[i], 19,
                    TextAlignmentOptions.Center, i == 0 ? new Color(1f, 0.52f, 0.45f, 0.95f) : new Color(1, 1, 1, 0.85f), true);
                AddShadow(t);
                compassItems.Add((t.rectTransform, i * 90f));
            }
            // waypoint pin (tip on the line) and its distance under the line
            compassWpt = UIKit.Img("WptPin", compass, new Vector2(0.5f, 1f), new Vector2(0, -18), new Vector2(24, 24), PinTeal, A3Sprites.Pin, new Vector2(0.5f, 0f)).rectTransform;
            AddShadowImg(compassWpt.GetComponent<Image>());
            compassWptTxt = UIKit.Txt("WptDist", compass, new Vector2(0.5f, 1f), new Vector2(0, -40), new Vector2(160, 22), "", 18, TextAlignmentOptions.Center, Color.white, true);
            AddShadow(compassWptTxt);
            // heading marker: dark disc with a white arrow
            var disc = UIKit.Img("Heading", holder, new Vector2(0.5f, 1f), new Vector2(0, -20), new Vector2(24, 24), new Color(0.10f, 0.11f, 0.13f, 0.92f), A3Sprites.Circle);
            UIKit.Img("Arrow", disc.transform, new Vector2(0.5f, 0.5f), new Vector2(0, 1), new Vector2(10, 9), Color.white, A3Sprites.TriangleDown).transform.localRotation = Quaternion.Euler(0, 0, 180);
            hdgTxt = null;
        }

        static void AddShadowImg(Image img)
        {
            var sh = img.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0, 0, 0, 0.45f); sh.effectDistance = new Vector2(0, -1.5f);
        }

        // ------------------------------------------------------------ waypoint
        void BuildWaypoint()
        {
            wpt = UIKit.Rect("Waypoint", root, Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40, 40));
            wptIcon = UIKit.Img("Icon", wpt, new Vector2(0.5f, 0.5f), new Vector2(0, 2), new Vector2(26, 26), PinTeal, A3Sprites.Pin, new Vector2(0.5f, 0f));
            AddShadowImg(wptIcon);
            wptArrow = UIKit.Img("Arrow", wpt, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22, 16), PinTeal, A3Sprites.TriangleDown, new Vector2(0.5f, 1.6f));
            wptTxt = UIKit.Txt("Label", wpt, new Vector2(0.5f, 0.5f), new Vector2(0, -14), new Vector2(220, 40), "", 16, TextAlignmentOptions.Center, Color.white, true);
            AddShadow(wptTxt);
        }

        // ------------------------------------------------------------ menus
        // Flight-sim style menus: dark full-screen backdrop, top bar, tab column, picture tiles and a flight-plan panel.
        static readonly Color MBg = new Color(0.020f, 0.028f, 0.040f, 0.80f);
        static readonly Color MBar = new Color(0.012f, 0.018f, 0.028f, 0.90f);
        static readonly Color MPanel = new Color(0.070f, 0.085f, 0.110f, 0.94f);
        static readonly Color MTile = new Color(0.095f, 0.115f, 0.145f, 1f);
        static readonly Color MLine = new Color(1f, 1f, 1f, 0.09f);
        static readonly Color MText = new Color(0.95f, 0.96f, 0.98f);
        static readonly Color MText2 = new Color(0.60f, 0.66f, 0.73f);
        static Color MAccent => UIKit.Accent;
        const float Corner = 2.6f;   // rounded-sprite multiplier: bigger = tighter corners

        class Card { public Image ring, fill, badge; public TMP_Text title; public System.Func<bool> selected; }
        readonly List<Card> cards = new List<Card>();
        class Tab { public Image bg, bar; public TMP_Text label; }
        class Window
        {
            public GameObject root; public RectTransform frame, content, tabs;
            public Dictionary<string, GameObject> pages = new Dictionary<string, GameObject>();
            public Dictionary<string, Tab> tabItems = new Dictionary<string, Tab>();
            public RawImage planPic; public TMP_Text planTitle, planSub;
            public List<(TMP_Text val, System.Func<string> get)> rows = new List<(TMP_Text, System.Func<string>)>();
        }
        Window setupWin, pauseWin;

        // ---- small builders (top-left anchored, y measured downward)
        static RectTransform TL(string name, Transform parent, float x, float y, float w, float h)
            => UIKit.Rect(name, parent, new Vector2(0, 1), new Vector2(0, 1), new Vector2(x, -y), new Vector2(w, h));

        static Image Box(string name, Transform parent, float x, float y, float w, float h, Color c, Sprite s = null, float corner = Corner)
        {
            var img = TL(name, parent, x, y, w, h).gameObject.AddComponent<Image>();
            img.color = c; img.sprite = s; img.raycastTarget = false;
            if (s == A3Sprites.Rounded || s == A3Sprites.RoundedOutline) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = corner; }
            return img;
        }

        static TMP_Text MTxt(string name, Transform parent, float x, float y, float w, float h, string s, float size, Color c,
                             bool bold = false, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, float spacing = 0f)
        {
            var t = TL(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            var fa = bold ? UIKit.FontBold : UIKit.Font;
            if (fa) t.font = fa;
            t.text = s; t.fontSize = size; t.color = c; t.alignment = align; t.characterSpacing = spacing;
            t.fontStyle = FontStyles.Normal; t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Truncate;   // the font has no "…" glyph
            return t;
        }

        // ---- pictures: Resources/A3Menu/<key>.png when it exists, otherwise a placeholder landscape in random (stable) colours
        static readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();
        public static Texture2D Picture(string key)
        {
            if (pictures.TryGetValue(key, out var tex) && tex) return tex;
            tex = Resources.Load<Texture2D>("A3Menu/" + key);
            if (!tex)
            {
                uint hsh = 2166136261; foreach (char ch in key) { hsh ^= ch; hsh *= 16777619; }
                var rnd = new System.Random((int)(hsh & 0x7fffffff));
                float R() => (float)rnd.NextDouble();
                float hue = R();
                Color sky = Color.HSVToRGB(hue, 0.45f + 0.25f * R(), 0.80f + 0.15f * R());
                Color skyLow = Color.HSVToRGB((hue + 0.06f) % 1f, 0.30f, 0.95f);
                Color land = Color.HSVToRGB((hue + 0.35f + 0.2f * R()) % 1f, 0.55f, 0.35f + 0.15f * R());
                Color land2 = Color.Lerp(land, Color.black, 0.45f);
                float sunX = 0.15f + 0.7f * R(), sunY = 0.62f + 0.25f * R();
                float f1 = 3f + 4f * R(), f2 = 9f + 8f * R(), p1 = R() * 6.28f, p2 = R() * 6.28f;
                const int W = 192, H = 108;
                tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2, name = "Placeholder " + key };
                var px = new Color[W * H];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        float u = x / (W - 1f), v = y / (H - 1f);
                        Color c = Color.Lerp(skyLow, sky, Mathf.SmoothStep(0.25f, 1f, v));
                        float dx = (u - sunX) * 1.78f, dy = v - sunY;
                        c = Color.Lerp(c, Color.white, Mathf.Exp(-(dx * dx + dy * dy) * 30f) * 0.55f);
                        float far = 0.42f + 0.05f * Mathf.Sin(u * f1 + p1) + 0.02f * Mathf.Sin(u * f2 + p2);
                        float near = 0.26f + 0.06f * Mathf.Sin(u * f1 * 0.6f + p2) + 0.015f * Mathf.Sin(u * f2 * 1.7f + p1);
                        if (v < far) c = Color.Lerp(Color.Lerp(land, sky, 0.45f), c, Mathf.Clamp01((v - far + 0.01f) * 80f));
                        if (v < near) c = Color.Lerp(land2, land, v / near);
                        c.a = 1f; px[y * W + x] = c;
                    }
                tex.SetPixels(px); tex.Apply(true);
            }
            pictures[key] = tex;
            return tex;
        }

        Window MakeWindow(string name, string title, string subtitle, string hintRight)
        {
            var w = new Window();
            var bg = UIKit.Stretch(name, root);
            var dim = bg.gameObject.AddComponent<Image>(); dim.color = MBg; dim.raycastTarget = true;
            w.root = bg.gameObject;
            var f = w.frame = UIKit.Rect("Frame", bg, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1920, 1080));

            // top bar
            Box("TopBar", f, -400, 0, 2720, 96, MBar);
            Box("TopLine", f, -400, 96, 2720, 1, MLine);
            var logo = Box("Logo", f, 80, 24, 48, 48, MAccent, A3Sprites.Rounded, 3.2f);
            Box("LogoMark", logo.transform, 14, 14, 20, 20, Color.white, A3Sprites.Diamond);
            Box("LogoStripe", logo.transform, 8, 38, 32, 4, new Color(0.92f, 0.25f, 0.20f), A3Sprites.Rounded, 8f);
            MTxt("Title", f, 148, 20, 700, 34, title, 28, MText, true, TextAlignmentOptions.MidlineLeft, 6f);
            MTxt("Subtitle", f, 148, 54, 800, 22, subtitle, 15, MText2, false, TextAlignmentOptions.MidlineLeft, 3f);
            MTxt("HintRight", f, 1040, 34, 800, 28, hintRight, 16, MText2, false, TextAlignmentOptions.MidlineRight, 2f);

            w.tabs = TL("Tabs", f, 80, 140, 300, 400);
            w.content = TL("Content", f, 420, 140, 1000, 880);

            // flight plan panel
            var plan = Box("Plan", f, 1460, 140, 380, 880, MPanel, A3Sprites.Rounded);
            var pb = Box("PlanBorder", plan.transform, 0, 0, 380, 880, new Color(1, 1, 1, 0.10f), A3Sprites.RoundedOutline);
            MTxt("PlanHdr", plan.transform, 24, 18, 330, 26, "FLIGHT PLAN", 15, MText2, true, TextAlignmentOptions.MidlineLeft, 4f);
            Box("PicBack", plan.transform, 24, 56, 332, 187, Color.black, A3Sprites.Rounded);
            w.planPic = TL("PlanPic", plan.transform, 26, 58, 328, 183).gameObject.AddComponent<RawImage>();
            w.planPic.raycastTarget = false;
            w.planTitle = MTxt("PlanTitle", plan.transform, 24, 258, 332, 34, "", 26, MText, true);
            w.planSub = MTxt("PlanSub", plan.transform, 24, 292, 332, 22, "", 15, MText2);
            return w;
        }

        void PlanRow(Window w, int i, string label, System.Func<string> get)
        {
            var p = w.frame.Find("Plan");
            float y = 340 + i * 50;
            MTxt("L" + label, p, 24, y, 150, 40, label.ToUpper(), 13, MText2, true, TextAlignmentOptions.MidlineLeft, 3f);
            var v = MTxt("V" + label, p, 150, y, 206, 40, "", 17, MText, true, TextAlignmentOptions.MidlineRight);
            Box("Sep" + label, p, 24, y + 45, 332, 1, MLine);
            w.rows.Add((v, get));
        }

        void PrimaryButton(Window w, string label, UnityEngine.Events.UnityAction onClick)
        {
            var p = w.frame.Find("Plan");
            var img = Box("Primary", p, 24, 880 - 24 - 64, 332, 64, MAccent, A3Sprites.Rounded); img.raycastTarget = true;
            var b = img.gameObject.AddComponent<Button>();
            var cb = b.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f); cb.pressedColor = new Color(0.8f, 0.8f, 0.8f); cb.selectedColor = Color.white; cb.colorMultiplier = 1.3f; b.colors = cb;
            b.onClick.AddListener(onClick);
            var arrow = Box("Arrow", img.transform, 0, 0, 20, 20, Color.white, A3Sprites.TriangleDown).rectTransform;
            arrow.pivot = new Vector2(0.5f, 0.5f); arrow.anchoredPosition = new Vector2(300, -32); arrow.localRotation = Quaternion.Euler(0, 0, 90);
            MTxt("Label", img.transform, 28, 0, 260, 64, label, 20, Color.white, true, TextAlignmentOptions.MidlineLeft, 5f);
        }

        void TabItem(Window w, string page, string label)
        {
            float y = w.tabItems.Count * 62;
            var bg = Box("Tab" + page, w.tabs, 0, y, 300, 54, new Color(1, 1, 1, 0f), A3Sprites.Rounded); bg.raycastTarget = true;
            var bar = Box("Bar", bg.transform, 0, 11, 4, 32, MAccent, A3Sprites.Rounded, 12f);
            var lbl = MTxt("Label", bg.transform, 26, 0, 260, 54, label.ToUpper(), 17, MText2, true, TextAlignmentOptions.MidlineLeft, 3f);
            var b = bg.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => ShowPage(w, page));
            w.tabItems[page] = new Tab { bg = bg, bar = bar, label = lbl };
        }

        bool InHeli => heli && heli.Flying;
        void ShowPage(Window w, string page)
        {
            string shown = page == "Actions" && InHeli ? "Helicopter" : page == "Controls" && A3Levels.VR ? "VR Controls" : page;
            foreach (var kv in w.pages) kv.Value.SetActive(kv.Key == shown);
            foreach (var kv in w.tabItems)
            {
                bool on = kv.Key == page;
                kv.Value.bg.color = new Color(1, 1, 1, on ? 0.06f : 0f);
                kv.Value.bar.enabled = on;
                kv.Value.label.color = on ? MText : MText2;
            }
        }

        RectTransform Page(Window w, string name)
        {
            var p = TL(name, w.content, 0, 0, 1000, 880);
            w.pages[name] = p.gameObject;
            return p;
        }

        void Section(RectTransform page, string text, float y)
        {
            MTxt("Sec " + text, page, 0, y, 700, 24, text.ToUpper(), 15, MText2, true, TextAlignmentOptions.MidlineLeft, 4f);
            Box("SecLine " + text, page, 0, y + 32, 1000, 1, MLine);
        }

        // Picture tile: 16:9 picture, title and subtitle; blue ring + badge when selected.
        void Tile(RectTransform page, float x, float y, float w, string key, string title, string sub,
                  System.Func<bool> selected, UnityEngine.Events.UnityAction onClick)
        {
            float ih = Mathf.Round((w - 16) * 9f / 16f), h = ih + 16 + 62;
            var ring = Box("Ring " + title, page, x - 3, y - 3, w + 6, h + 6, MAccent, A3Sprites.Rounded, Corner * 0.92f);
            var fill = Box("Tile " + title, page, x, y, w, h, MTile, A3Sprites.Rounded); fill.raycastTarget = true;
            var btn = fill.gameObject.AddComponent<Button>();
            var cb = btn.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.45f, 1.45f, 1.5f); cb.pressedColor = new Color(0.85f, 0.85f, 0.85f); cb.selectedColor = Color.white; cb.colorMultiplier = 1.6f; btn.colors = cb;
            btn.onClick.AddListener(onClick);
            btn.onClick.AddListener(RefreshMenus);
            var pic = TL("Picture", fill.transform, 8, 8, w - 16, ih).gameObject.AddComponent<RawImage>();
            pic.texture = Picture(key); pic.raycastTarget = false;
            var shade = Box("Shade", pic.transform, 0, ih - 40, w - 16, 40, new Color(0, 0, 0, 0.35f), A3Sprites.Gradient);
            shade.rectTransform.localRotation = Quaternion.Euler(0, 0, 180); shade.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            shade.rectTransform.anchoredPosition = new Vector2((w - 16) / 2f, -(ih - 20));
            var t = MTxt("Title", fill.transform, 14, ih + 14, w - 28, 26, title, 18, MText, true);
            MTxt("Sub", fill.transform, 14, ih + 40, w - 28, 22, sub, 14, MText2);
            var badge = Box("Badge", fill.transform, w - 40, 16, 24, 24, MAccent, A3Sprites.Circle);
            Box("Dot", badge.transform, 7, 7, 10, 10, Color.white, A3Sprites.Circle);
            cards.Add(new Card { ring = ring, fill = fill, badge = badge, title = t, selected = selected });
        }

        void KeyRow(RectTransform page, float x, float y, string keys, string what)
        {
            float cx = x;
            foreach (var k in keys.Split(' '))
            {
                float kw = Mathf.Max(46f, 20f + 11f * k.Length);
                var chip = Box("Key " + k, page, cx, y, kw, 40, new Color(1, 1, 1, 0.08f), A3Sprites.Rounded, 3.4f);
                Box("KeyEdge", chip.transform, 0, 0, kw, 40, new Color(1, 1, 1, 0.14f), A3Sprites.RoundedOutline, 3.4f);
                MTxt("K", chip.transform, 0, 0, kw, 40, k, 15, MText, true, TextAlignmentOptions.Center, 1f);
                cx += kw + 8;
            }
            MTxt("What " + what, page, x + 200, y, 280, 40, what, 16, MText2);
        }

        static readonly string[] WeatherKeys = { "weather_auto", "weather_clear", "weather_rain", "weather_storm", "weather_hurricane" };
        static readonly string[] WeatherSub = { "Changes by itself", "Calm, light wind", "Showers and gusts", "Lightning, turbulence", "Extreme wind" };

        void RunwayTiles(RectTransform page, float y)
        {
            for (int i = 0; i < A3Options.Runways.Length; i++)
            {
                int idx = i; var r = A3Options.Runways[i];
                Tile(page, i * 256, y, 232, "runway_" + r.name, "Runway " + r.name, $"Heading {r.heading:000}°  ·  {(r.heading > 180 ? "west" : "east")}",
                    () => A3Options.runway == idx, () => A3Options.runway = idx);
            }
        }

        void ConditionTiles(RectTransform page)
        {
            Section(page, "Weather", 0);
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                Tile(page, i * 204, 52, 184, WeatherKeys[i], A3Options.WeatherChoiceNames[i].Split(' ')[0], WeatherSub[i],
                    () => A3Options.WeatherChoice == idx, () => { A3Options.WeatherChoice = idx; game.OnOptionsChanged(); });
            }
            Section(page, "Time of day", 280);
            string[] tk = { "time_day", "time_dusk", "time_night" };
            string[] tt = { "Day", "Dusk", "Night" };
            string[] ts = { "Bright sun, clear view", "Blue hour", "Runway and aircraft lights" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                Tile(page, i * 256, 332, 232, tk[i], tt[i], ts[i],
                    () => (int)A3Options.time == idx, () => { A3Options.time = (TimeOfDay)idx; game.OnOptionsChanged(); });
            }
        }

        void PlanRows(Window w)
        {
            PlanRow(w, 0, "Aircraft", () => InHeli ? "Robinson R44" : "Cessna 172");
            PlanRow(w, 1, "Takeoff", () => InHeli ? "Helipad" : new[] { "Cinematic", "On the runway", "From the apron" }[(int)A3Options.takeoff]);
            PlanRow(w, 2, "Weather", () => A3Options.WeatherChoiceNames[A3Options.WeatherChoice]);
            PlanRow(w, 3, "Time", () => A3Options.TimeNames[(int)A3Options.time]);
            PlanRow(w, 4, "Waypoint", () => "Runway " + A3Options.Runway.name);
        }

        void DesktopControls(RectTransform ctl)
        {
            Section(ctl, "Flying", 0);
            KeyRow(ctl, 0, 52, "Mouse", "Fly with the yoke");          KeyRow(ctl, 500, 52, "M", "Mouse / keyboard yoke");
            KeyRow(ctl, 0, 102, "W S", "Nose down / up");              KeyRow(ctl, 500, 102, "A D", "Roll left / right");
            KeyRow(ctl, 0, 152, "Q E", "Rudder and steering");         KeyRow(ctl, 500, 152, "Shift Ctrl", "Throttle");
            KeyRow(ctl, 0, 202, "Wheel", "Throttle");                  KeyRow(ctl, 500, 202, "F V", "Flaps down / up");
            KeyRow(ctl, 0, 252, "B", "Brakes");
            Section(ctl, "Aircraft", 320);
            KeyRow(ctl, 0, 372, "L", "Landing light");                 KeyRow(ctl, 500, 372, "N", "Navigation lights");
            KeyRow(ctl, 0, 422, "K", "Strobes");                       KeyRow(ctl, 500, 422, "J", "Beacon");
            Section(ctl, "Camera & menu", 490);
            KeyRow(ctl, 0, 542, "C", "Cockpit / chase camera");        KeyRow(ctl, 500, 542, "[ ]", "Chase zoom");
            KeyRow(ctl, 0, 592, "RMB", "Look around");                 KeyRow(ctl, 500, 592, "Tab", "Change weather");
            KeyRow(ctl, 0, 642, "R", "Reset in the air");              KeyRow(ctl, 500, 642, "H", "Show / hide help");
            KeyRow(ctl, 0, 692, "Esc", "Pause menu");                  KeyRow(ctl, 500, 692, "Space", "Skip cutscene");
        }

        void BuildSetupMenu()
        {
            var w = setupWin = MakeWindow("Setup", "FLIGHT SETUP", "CESSNA 172 SKYHAWK  ·  9M-XMU  ·  AIRCRAFT TRAINING CENTER", "Choose your departure, then start the flight");
            setupPanel = w.root;
            TabItem(w, "Departure", "Departure");
            TabItem(w, "Conditions", "Weather & time");
            TabItem(w, "Controls", "Controls");

            var dep = Page(w, "Departure");
            Section(dep, "Departure runway", 0);
            RunwayTiles(dep, 52);
            Section(dep, "Takeoff", 300);
            string[] keys = { "takeoff_cinematic", "takeoff_runway", "takeoff_taxi" };
            string[] titles = { "Cinematic", "Manual takeoff", "Taxi out" };
            string[] subs = { "Watch the takeoff", "Start lined up on the runway", "Start on the apron" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                Tile(dep, i * 256, 352, 232, keys[i], titles[i], subs[i], () => (int)A3Options.takeoff == idx, () => A3Options.takeoff = (TakeoffMode)idx);
            }

            ConditionTiles(Page(w, "Conditions"));

            var ctl = Page(w, "Controls");
            DesktopControls(ctl); VrControls(Page(w, "VR Controls"));

            PlanRows(w);
            PrimaryButton(w, "START FLIGHT", () => game.StartFlightFromMenu());
            ShowPage(w, "Departure");
            setupPanel.SetActive(false);
        }

        void BuildPauseMenu()
        {
            var w = pauseWin = MakeWindow("Pause", "PAUSED", "CESSNA 172 SKYHAWK  ·  9M-XMU", "Esc  ·  resume");
            pausePanel = w.root;
            TabItem(w, "Actions", "Flight");
            TabItem(w, "Conditions", "Weather & time");
            TabItem(w, "Target", "Waypoint runway");

            var act = Page(w, "Actions");
            Section(act, "Jump to", 0);
            Tile(act, 0, 52, 232, "action_final", "Final approach", "Lined up to land", () => false, () => game.GoToApproach());
            Tile(act, 256, 52, 232, "action_runway", "Restart on runway", "Ready for takeoff", () => false, () => game.RestartOnRunway());
            Tile(act, 512, 52, 232, "action_air", "Reset in the air", "Back to cruise", () => false, () => game.ResetInAir());
            Tile(act, 768, 52, 232, "action_cutscene", "Replay cutscene", "Takeoff from the apron", () => false, () => game.ReplayCutscene());

            Section(act, "Training", 300);
            Tile(act, 0, 352, 232, "level_menu", "Level menu", "Choose another level", () => false, () => A3Levels.Instance.OpenMenu());

            // the same tab while you fly the helicopter
            var fly = Page(w, "Helicopter");
            Section(fly, "Jump to", 0);
            Tile(fly, 0, 52, 232, "action_runway", "Restart on helipad", "Ready to lift off again", () => false, () => heli.BackToPad(false));
            Tile(fly, 256, 52, 232, "takeoff_taxi", "Get out at the airport", "Walk to the Cessna", () => false, () => heli.BackToPad(true));

            Section(fly, "Training", 300);
            Tile(fly, 0, 352, 232, "level_menu", "Level menu", "Choose another level", () => false, () => A3Levels.Instance.OpenMenu());

            ConditionTiles(Page(w, "Conditions"));

            var tgt = Page(w, "Target");
            Section(tgt, "The waypoint and compass point to this runway", 0);
            RunwayTiles(tgt, 52);

            PlanRows(w);
            PrimaryButton(w, "RESUME", () => game.SetPaused(false));
            ShowPage(w, "Actions");
            pausePanel.SetActive(false);
        }

        public void RefreshMenus()
        {
            foreach (var c in cards)
            {
                bool on = c.selected();
                c.ring.enabled = on;
                c.badge.enabled = on;
                c.badge.transform.GetChild(0).gameObject.SetActive(on);
            }
            foreach (var w in new[] { setupWin, pauseWin })
            {
                if (w == null) continue;
                var r = A3Options.Runway;
                w.planPic.texture = Picture("runway_" + r.name);
                w.planTitle.text = "Runway " + r.name;
                w.planSub.text = $"Heading {r.heading:000}°  ·  {(r.heading > 180 ? "towards the west" : "towards the east")}";
                foreach (var row in w.rows) row.val.text = row.get();
            }
            RefreshLevels();
        }

        public void ShowSetup(bool on) { setupPanel.SetActive(on); if (on) RefreshMenus(); }
        public void ShowPause(bool on) {
            // the engine sound button sits in the same corner as the menu's title bar (its key keeps working)
            var sound = GameObject.Find("Plane Sound UI"); var soundCanvas = sound ? sound.GetComponent<Canvas>() : null;
            if (soundCanvas) soundCanvas.enabled = !on;
            if (on) pauseWin.frame.Find("Subtitle").GetComponent<TMP_Text>().text = InHeli ? "ROBINSON R44 RAVEN II" : "CESSNA 172 SKYHAWK  ·  9M-XMU";
            if (A3VR.On) ShowHud(!on);        // instruments and help card would shine through the menu
            pausePanel.SetActive(on); if (on) { ShowPage(pauseWin, "Actions"); RefreshMenus(); } }
        Image yokeBox;
        // the little box that shows where the stick is
        public void ShowStick(bool on) { if (yokeBox && yokeBox.gameObject.activeSelf != on) yokeBox.gameObject.SetActive(on); }
        // Headset: small print in the menus grows as far as its own space allows.
        public void BiggerMenuText()
        {
            foreach (var w in new[] { setupWin, pauseWin, levelWin, doneWin })
            {
                if (w == null) continue;
                var back = w.root.GetComponent<Image>(); if (back) { var c = back.color; c.a = Mathf.Max(c.a, 0.93f); back.color = c; }
                foreach (var t in w.root.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (t.name == "HintRight") t.text = A3VR.Say(t.text);
                    if (t.enableAutoSizing) continue;
                    float size = t.fontSize; if (t.rectTransform.rect.height < size * 2.2f) t.textWrappingMode = TextWrappingModes.NoWrap;
                    t.fontSizeMin = size * 0.8f; t.fontSizeMax = size * (size < 20f ? 1.35f : 1.15f); t.enableAutoSizing = true;
                }
            }
        }
        public bool HelpShown => showHelp;
        public void ToggleHelp() { showHelp = !showHelp; helpTxt.transform.parent.gameObject.SetActive(showHelp); }

        // ------------------------------------------------------------ per-frame
        void LateUpdate()
        {
            if (Time.time > bannerUntil) banner.text = "";
            banner.enabled = !(game && game.Paused);      // not behind an open menu
            if (hud.activeSelf && heli && heli.Flying) { HeliHud(heli); return; }
            if (!hud.activeSelf || !game || !game.plane) return;
            if (thrLbl && thrLbl.text != "THR") thrLbl.text = "THR";

            var f = game.plane;
            var t = f.transform;
            var rw = A3Options.Runway;
            float alt = A3Options.ToFeet(t.position.y - rw.start.y);
            spdTxt.text = Mathf.RoundToInt(A3Options.ToKnots(f.Airspeed)).ToString();
            altTxt.text = Mathf.RoundToInt(alt).ToString("N0");
            float vs = f.VerticalSpeed / A3Options.WorldScale * 196.85f;
            int vsr = Mathf.RoundToInt(vs / 10f) * 10;
            vsTxt.text = "<color=#99DBFFE0><size=80%><cspace=2>V/S</cspace></size></color>  " + (vsr > 50 ? "<color=#7CF2A6>+" : vsr < -50 ? "<color=#FFB35C>" : "<color=#FFFFFF>") + (vsr > 0 && vsr <= 50 ? "+" : "") + vsr + "</color>";
            flapsTxt.text = "<color=#99DBFFE0><size=80%><cspace=2>FLAPS</cspace></size></color>  " + (f.flapStep == 0 ? "UP" : (f.flapStep * 10) + "°");
            thrFill.rectTransform.sizeDelta = new Vector2(6, 70 * f.throttle);
            thrTxt.text = Mathf.RoundToInt(f.throttle * 100).ToString();
            yokeDot.anchoredPosition = new Vector2(f.RollInput * 30f, -f.PitchInput * 30f);

            // lights: no panel, just a short message when one is switched
            var pl = game.lights;
            if (pl)
            {
                if (lightsInit)
                {
                    if (pl.landing != lastLand) Banner("Landing light " + (pl.landing ? "ON" : "OFF"), 1.4f);
                    if (pl.nav != lastNav) Banner("Nav lights " + (pl.nav ? "ON" : "OFF"), 1.4f);
                    if (pl.strobe != lastStrb) Banner("Strobes " + (pl.strobe ? "ON" : "OFF"), 1.4f);
                    if (pl.beacon != lastBcn) Banner("Beacon " + (pl.beacon ? "ON" : "OFF"), 1.4f);
                }
                lastLand = pl.landing; lastNav = pl.nav; lastStrb = pl.strobe; lastBcn = pl.beacon; lightsInit = true;
            }

            UpdateNav(t, rw.start, "RWY " + rw.name);

            // warnings
            float agl = f.HeightAboveGround;
            if (f.Stalling) warning.text = "STALL";
            else if (!f.Grounded && agl < 70f && f.VerticalSpeed < -12f) warning.text = "PULL UP";
            else if (A3Options.ToKnots(f.Airspeed) > 165f) warning.text = "OVERSPEED";
            else warning.text = "";
        }

        // Compass strip + waypoint marker, shared by the Cessna and the R44.
        void UpdateNav(Transform t, Vector3 target, string label)
        {
            // compass
            float hdg = Mathf.Repeat(t.eulerAngles.y, 360f);
            if (hdgTxt) hdgTxt.text = Mathf.RoundToInt(hdg) % 360 == 0 ? "360" : Mathf.RoundToInt(hdg).ToString("000");
            foreach (var (rt, deg) in compassItems)
            {
                float x = Mathf.DeltaAngle(hdg, deg) * PxPerDeg;
                bool vis = Mathf.Abs(x) < CompassHalf + 20;
                if (rt.gameObject.activeSelf != vis) rt.gameObject.SetActive(vis);
                if (vis) rt.anchoredPosition = (deg % 90f) != 0f ? new Vector2(x, rt.anchoredPosition.y)
                    : new Vector2(x, -20f - 22f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(14f, 34f, Mathf.Abs(x)))));   // letters slide under the heading mark
            }

            // waypoint (runway threshold or helipad)
            Vector3 to = target - t.position; to.y = 0;
            float dist = to.magnitude;
            float brg = Mathf.Repeat(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 360f);
            float cx = Mathf.Clamp(Mathf.DeltaAngle(hdg, brg) * PxPerDeg, -CompassHalf + 70f, CompassHalf - 70f);   // stays clear of the faded ends
            compassWpt.anchoredPosition = new Vector2(cx, compassWpt.anchoredPosition.y);
            string distStr = dist > 2400f ? $"{A3Options.ToKm(dist):0.0} km" : $"{Mathf.RoundToInt(dist / A3Options.WorldScale)} m";
            compassWptTxt.rectTransform.anchoredPosition = new Vector2(cx, compassWptTxt.rectTransform.anchoredPosition.y);
            compassWptTxt.text = distStr;
            UpdateWaypointMarker(target, label + "\n" + distStr, dist);
        }

        // R44 HUD: same panels as the Cessna. Collective in the slim bar, cyclic on the dot, rotor RPM in the small row.
        void HeliHud(R44Flight h)
        {
            var t = h.transform;
            if (thrLbl && thrLbl.text != "COL") thrLbl.text = "COL";
            spdTxt.text = Mathf.RoundToInt(Mathf.Max(0f, h.AirspeedKt)).ToString();
            altTxt.text = Mathf.RoundToInt(A3Options.ToFeet(t.position.y - h.PadPosition.y)).ToString("N0");
            int vsr = Mathf.RoundToInt(h.VerticalFpm / 10f) * 10;
            vsTxt.text = "<color=#99DBFFE0><size=80%><cspace=2>V/S</cspace></size></color>  " + (vsr > 50 ? "<color=#7CF2A6>+" : vsr < -50 ? "<color=#FFB35C>" : "<color=#FFFFFF>") + (vsr > 0 && vsr <= 50 ? "+" : "") + vsr + "</color>";
            int rpm = Mathf.RoundToInt(h.RotorRpm01 * 102f);
            flapsTxt.text = "<color=#99DBFFE0><size=80%><cspace=2>ROTOR</cspace></size></color>  " + (rpm >= 97 ? "<color=#7CF2A6>" : "<color=#FFB35C>") + rpm + "%</color>";
            thrFill.rectTransform.sizeDelta = new Vector2(6, 70 * h.Collective);
            thrTxt.text = Mathf.RoundToInt(h.Collective * 100).ToString();
            yokeDot.anchoredPosition = new Vector2(h.StickX * 30f, h.StickY * 30f);
            UpdateNav(t, h.PadPosition, "HELIPAD");
            if (!h.Grounded && h.RotorRpm01 < 0.9f) warning.text = "LOW ROTOR RPM";
            else if (!h.Grounded && h.HeightAglM < 25f && h.VerticalFpm < -900f) warning.text = "PULL UP";
            else if (h.AirspeedKt > 130f) warning.text = "VNE";
            else warning.text = "";
        }

        static string On(string s, bool on) => on ? $"<color=#7CFF9A>{s}</color>" : $"<color=#777777>{s}</color>";

        void UpdateWaypointMarker(Vector3 world, string label, float dist)
        {
            var cam = game.flightCam ? game.flightCam.Cam : null;
            if (A3VR.On || !cam || !cam.isActiveAndEnabled) { wpt.gameObject.SetActive(false); return; }
            bool show = dist > 60f;
            if (wpt.gameObject.activeSelf != show) wpt.gameObject.SetActive(show);
            if (!show) return;

            float s = Canvas.scaleFactor;
            Vector2 screen = new Vector2(Screen.width, Screen.height) / s;
            Vector3 sp = cam.WorldToScreenPoint(world + Vector3.up * 4f);
            Vector2 p = new Vector2(sp.x, sp.y) / s;
            bool behind = sp.z < 0f;
            if (behind) p = screen - p;
            Vector2 margin = new Vector2(60, 90);
            bool off = behind || p.x < margin.x || p.x > screen.x - margin.x || p.y < margin.y || p.y > screen.y - margin.y;
            if (off)
            {
                Vector2 c = screen * 0.5f, d = p - c;
                if (d.sqrMagnitude < 1f) d = Vector2.down;
                float k = Mathf.Min((c.x - margin.x) / Mathf.Max(Mathf.Abs(d.x), 1e-3f), (c.y - margin.y) / Mathf.Max(Mathf.Abs(d.y), 1e-3f));
                p = c + d * k;
                wptArrow.enabled = true;
                wptArrow.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg + 90f);
            }
            else wptArrow.enabled = false;
            wpt.anchoredPosition = p;
            wptTxt.text = label;
        }
    }
}
