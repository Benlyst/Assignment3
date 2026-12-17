using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace A3
{
    // Tiny helpers to build uGUI from code.
    public static class UIKit
    {
        // Barlow (SIL Open Font License, Resources/A3Fonts): a clean, slightly technical grotesk that reads well on a HUD
        // (Medium for text, SemiBold/Bold for numbers and headings, Condensed SemiBold for small tracked labels).
        // Inter stays as the first fallback, LiberationSans after it. TMP font assets are made from the TTFs at runtime.
        static TMP_FontAsset font, fontSemi, fontBold, fontLabel, inter, fallback;
        public static TMP_FontAsset Font => font ? font : font = Make("A3Fonts/Barlow-Medium");
        public static TMP_FontAsset FontSemi => fontSemi ? fontSemi : fontSemi = Make("A3Fonts/Barlow-SemiBold");
        public static TMP_FontAsset FontBold => fontBold ? fontBold : fontBold = Make("A3Fonts/Barlow-Bold");
        public static TMP_FontAsset FontLabel => fontLabel ? fontLabel : fontLabel = Make("A3Fonts/BarlowCondensed-SemiBold");

        static TMP_FontAsset Make(string path, bool isFallback = false)
        {
            if (!fallback) fallback = TMP_Settings.defaultFontAsset ? TMP_Settings.defaultFontAsset : Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            if (!isFallback && !inter) inter = Make("A3Fonts/Inter-Medium", true);
            var ttf = Resources.Load<UnityEngine.Font>(path);
            if (!ttf) return isFallback ? fallback : (inter ? inter : fallback);
            var fa = TMP_FontAsset.CreateFontAsset(ttf, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic);
            if (!fa) return isFallback ? fallback : (inter ? inter : fallback);
            fa.name = ttf.name + " (runtime SDF)";
            var chain = new System.Collections.Generic.List<TMP_FontAsset>();
            if (!isFallback && inter && inter != fa) chain.Add(inter);
            if (fallback) chain.Add(fallback);
            fa.fallbackFontAssetTable = chain;
            return fa;
        }

        // Soft drop shadow under the glyphs (TMP underlay): keeps white text crisp over bright sky without the heavy
        // outline look. Gives each text its own material instance.
        public static void SoftShadow(TMP_Text t, float alpha = 0.55f, float softness = 0.55f, float offsetY = -0.6f)
        {
            var m = t.fontMaterial;
            m.EnableKeyword("UNDERLAY_ON");
            m.SetColor("_UnderlayColor", new Color(0f, 0.02f, 0.06f, alpha));
            m.SetFloat("_UnderlaySoftness", softness);
            m.SetFloat("_UnderlayDilate", 0.15f);
            m.SetFloat("_UnderlayOffsetX", 0f);
            m.SetFloat("_UnderlayOffsetY", offsetY);
            t.fontMaterial = m;
        }

        // Small tracked caps label (avionics style).
        public static TMP_Text Label(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, string text, float fontSize, Color color, float tracking = 7f,
                                     TextAlignmentOptions align = TextAlignmentOptions.Left)
        {
            var t = Txt(name, parent, anchor, pos, size, text, fontSize, align, color);
            if (FontLabel) t.font = FontLabel;
            t.characterSpacing = tracking;
            return t;
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static RectTransform Stretch(string name, Transform parent)
        {
            var rt = Rect(name, parent, Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        public static Image Img(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, Sprite sprite = null, Vector2? pivot = null)
        {
            var rt = Rect(name, parent, anchor, pivot ?? new Vector2(0.5f, 0.5f), pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = false;
            if (sprite == A3Sprites.Rounded || sprite == A3Sprites.RoundedOutline) img.type = Image.Type.Sliced;
            return img;
        }

        public static TMP_Text Txt(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, string text, float fontSize,
                                   TextAlignmentOptions align = TextAlignmentOptions.Center, Color? color = null, bool bold = false)
        {
            var rt = Rect(name, parent, anchor, new Vector2(0.5f, 0.5f), pos, size);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            var f = bold ? FontBold : Font;
            if (f) t.font = f;
            t.text = text; t.fontSize = fontSize; t.alignment = align; t.color = color ?? Color.white;
            t.raycastTarget = false; t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            if (bold && f == fallback) t.fontStyle = FontStyles.Bold;
            return t;
        }

        static Material glassMat;
        public static Material GlassMaterial
        {
            get
            {
                if (glassMat) return glassMat;
                var sh = Shader.Find("A3/UIGlass");
                return glassMat = sh ? new Material(sh) { name = "A3 UI Glass" } : null;
            }
        }

        // Frosted-glass look (like visionOS): translucent fill + thin light border.
        public static readonly Color Glass = new Color(0.78f, 0.80f, 0.86f, 0.22f);
        public static readonly Color GlassDark = new Color(0.10f, 0.11f, 0.15f, 0.45f);
        public static readonly Color GlassHi = new Color(1f, 1f, 1f, 0.28f);
        public static readonly Color Accent = new Color(0.20f, 0.56f, 1.00f);   // aviation blue (menus, selection, buttons)

        // cornerScale < 1 makes the corners rounder (pills).
        public static Image GlassPanel(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color fill, Vector2? pivot = null, float cornerScale = 1f)
        {
            var img = Img(name, parent, anchor, pos, size, fill, A3Sprites.Rounded, pivot);
            if (GlassMaterial) img.material = GlassMaterial;       // frosted: the blurred scene behind, tinted by fill
            cornerScale *= 2.4f;                                   // tighter, more professional corners
            img.pixelsPerUnitMultiplier = cornerScale;
            var border = Img("Border", img.transform, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(1, 1, 1, 0.16f), A3Sprites.RoundedOutline);
            var brt = border.rectTransform; brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one; brt.offsetMin = brt.offsetMax = Vector2.zero;
            border.pixelsPerUnitMultiplier = cornerScale;
            // glass edge highlight: a bright hairline along the top edge that fades out at both ends (light catching the rim)
            if (size.x > 60f)
            {
                var sheen = Img("Sheen", img.transform, new Vector2(0.5f, 1f), new Vector2(0, -1f), new Vector2(size.x - 18f, 1.2f), new Color(1, 1, 1, 0.55f), A3Sprites.LineFade, new Vector2(0.5f, 1f));
                sheen.type = Image.Type.Simple;
            }
            return img;
        }

        public static Button Btn(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, string label, float fontSize, UnityAction onClick)
        {
            var img = GlassPanel(name, parent, anchor, pos, size, new Color(1f, 1f, 1f, 0.16f), null, 64f / Mathf.Max(size.y, 1f));   // pill
            img.raycastTarget = true;
            var b = img.gameObject.AddComponent<Button>();
            var cb = b.colors;
            cb.normalColor = Color.white; cb.highlightedColor = new Color(1.8f, 1.8f, 1.8f); cb.pressedColor = new Color(0.7f, 0.7f, 0.8f);
            cb.colorMultiplier = 2f;
            b.colors = cb;
            b.onClick.AddListener(onClick);
            Txt("Label", img.transform, new Vector2(0.5f, 0.5f), Vector2.zero, size, label, fontSize, TextAlignmentOptions.Center, Color.white, true);
            return b;
        }

        public static void SetAngle(Transform t, float clockwiseDeg) => t.localRotation = Quaternion.Euler(0, 0, -clockwiseDeg);
    }
}
