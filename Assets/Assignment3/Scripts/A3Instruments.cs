using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace A3
{
    // Working cockpit instruments. A world-space canvas sits a hair in front of the modelled
    // gauge faces and draws live dials over them: airspeed, attitude, altimeter, turn coordinator,
    // heading, vertical speed, tachometer, clock, suction and fuel.
    public class A3Instruments : MonoBehaviour
    {
        public CessnaFlight flight;
        public CessnaParts parts;

        const float U = 10000f;               // canvas units per model metre (0.1 mm)
        const float PanelZ = 2.4232f;         // just in front of the modelled needles
        const float CanvasY = 1.32f;

        RectTransform canvas;
        // needles / moving parts
        Transform asi, altLong, altShort, vsi, tach, clockH, clockM, hdgCard, tcPlane, aiHorizon, aiRoll;
        RectTransform tcBall, aiPitch;
        float aiPxPerDeg;
        float sAsi, sAlt, sVs, sTach, sTurn, sSlip;

        static readonly Color FaceColor = new Color(0.07f, 0.07f, 0.08f);
        static readonly Color Ink = new Color(0.95f, 0.95f, 0.92f);

        void Start()
        {
            if (!flight) flight = GetComponent<CessnaFlight>();
            if (!parts) parts = GetComponent<CessnaParts>();
            Build();
        }

        void Build()
        {
            var go = new GameObject("A3_Instruments", typeof(RectTransform));
            canvas = (RectTransform)go.transform;
            canvas.SetParent(transform, false);
            var cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            canvas.sizeDelta = new Vector2(1.2f * U, 0.5f * U);
            canvas.localPosition = new Vector3(0f, CanvasY, PanelZ);
            canvas.localRotation = Quaternion.identity;
            canvas.localScale = Vector3.one / U;

            // Six-pack (model x, y), radius 0.038
            asi = Dial(-0.34f, 1.43f, 0.038f, "KNOTS", 0f, 200f, 320f, 0f, new[] { 40, 60, 80, 100, 120, 140, 160, 180 }, 10f,
                new[] { (50f, 129f, new Color(0.2f, 0.8f, 0.3f)), (129f, 163f, new Color(1f, 0.85f, 0.2f)), (40f, 85f, Color.white) });
            BuildAttitude(-0.24f, 1.43f, 0.038f);
            BuildAltimeter(-0.14f, 1.43f, 0.038f);
            BuildTurnCoordinator(-0.34f, 1.335f, 0.038f);
            BuildHeading(-0.24f, 1.335f, 0.038f);
            vsi = Dial(-0.14f, 1.335f, 0.038f, "VERT SPEED", -2000f, 2000f, 340f, 100f, null, 500f, null, labelsVsi: true);
            // Small gauges
            tach = Dial(-0.14f, 1.245f, 0.022f, "RPM", 0f, 3500f, 250f, -125f, new[] { 0, 5, 10, 15, 20, 25, 30, 35 }, 500f,
                new[] { (2100f, 2700f, new Color(0.2f, 0.8f, 0.3f)) }, labelScale: 0.01f);
            BuildClock(-0.415f, 1.44f, 0.022f);
            var suction = Dial(-0.415f, 1.36f, 0.022f, "SUCTION", 0f, 10f, 240f, -120f, new[] { 2, 4, 6, 8 }, 1f, new[] { (4.5f, 5.5f, new Color(0.2f, 0.8f, 0.3f)) });
            UIKit.SetAngle(suction, -120f + 5f / 10f * 240f);
            var fl = Dial(0.16f, 1.25f, 0.025f, "FUEL L", 0f, 1f, 180f, -90f, null, 0.25f, new[] { (0f, 0.1f, new Color(1f, 0.3f, 0.2f)) }, extraText: "E          F");
            UIKit.SetAngle(fl, -90f + 0.8f * 180f);
            var fr = Dial(0.26f, 1.25f, 0.025f, "FUEL R", 0f, 1f, 180f, -90f, null, 0.25f, new[] { (0f, 0.1f, new Color(1f, 0.3f, 0.2f)) }, extraText: "E          F");
            UIKit.SetAngle(fr, -90f + 0.78f * 180f);
        }

        RectTransform Face(string name, float x, float y, float r, out float R)
        {
            R = r * U;
            var face = UIKit.Img(name, canvas, new Vector2(0.5f, 0.5f), new Vector2(x * U, (y - CanvasY) * U), new Vector2(R * 2f, R * 2f), FaceColor, A3Sprites.Circle);
            return face.rectTransform;
        }

        static Image Needle(Transform parent, float R, float lengthK, float width, Color c)
        {
            var pivot = UIKit.Rect("NeedlePivot", parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var n = UIKit.Img("Needle", pivot, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(width, R * lengthK), c, null, new Vector2(0.5f, 0.08f));
            UIKit.Img("Hub", parent, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(width * 2.6f, width * 2.6f), new Color(0.15f, 0.15f, 0.15f), A3Sprites.Circle);
            return n;
        }

        // Generic round dial; returns the needle pivot (rotate with UIKit.SetAngle, degrees clockwise from 12 o'clock).
        Transform Dial(float x, float y, float r, string title, float min, float max, float sweep, float startDeg, int[] labels, float tickStep,
                       (float a, float b, Color c)[] arcs, bool labelsVsi = false, float labelScale = 1f, string extraText = null)
        {
            var face = Face(title, x, y, r, out float R);
            float Ang(float v) => startDeg + (v - min) / (max - min) * sweep;

            if (arcs != null)
                foreach (var (a, b, c) in arcs)
                {
                    var arc = UIKit.Img("Arc", face, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 1.86f, R * 1.86f), c, A3Sprites.Ring);
                    arc.type = Image.Type.Filled; arc.fillMethod = Image.FillMethod.Radial360; arc.fillOrigin = (int)Image.Origin360.Top; arc.fillClockwise = true;
                    arc.fillAmount = Mathf.Abs(Ang(b) - Ang(a)) / 360f;
                    UIKit.SetAngle(arc.transform, Ang(a));
                }

            for (float v = min; v <= max + 1e-3f; v += tickStep)
            {
                var piv = UIKit.Rect("Tick", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                UIKit.Img("T", piv, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.82f), new Vector2(R * 0.035f, R * 0.16f), Ink);
                UIKit.SetAngle(piv, Ang(v));
            }

            if (labels != null)
                foreach (var l in labels) Num(face, R, Ang(l), (l * labelScale).ToString("0"), 0.6f);
            if (labelsVsi)
            {
                foreach (var v in new[] { 500, 1000, 1500, 2000 }) { Num(face, R, Ang(v), (v / 100).ToString(), 0.6f); Num(face, R, Ang(-v), (v / 100).ToString(), 0.6f); }
                Num(face, R, Ang(0), "0", 0.6f);
                UIKit.Txt("Up", face, new Vector2(0.5f, 0.5f), new Vector2(-R * 0.25f, R * 0.32f), new Vector2(R, R * 0.3f), "UP", R * 0.16f, TextAlignmentOptions.Center, Ink);
                UIKit.Txt("Dn", face, new Vector2(0.5f, 0.5f), new Vector2(-R * 0.25f, -R * 0.32f), new Vector2(R, R * 0.3f), "DOWN", R * 0.16f, TextAlignmentOptions.Center, Ink);
            }
            UIKit.Txt("Title", face, new Vector2(0.5f, 0.5f), new Vector2(0, -R * 0.42f), new Vector2(R * 1.4f, R * 0.3f), title, R * 0.15f, TextAlignmentOptions.Center, new Color(1, 1, 1, 0.75f));
            if (extraText != null)
                UIKit.Txt("Extra", face, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.35f), new Vector2(R * 1.6f, R * 0.3f), extraText, R * 0.2f, TextAlignmentOptions.Center, Ink);

            var n = Needle(face, R, 0.8f, R * 0.06f, Ink);
            var pivot = n.transform.parent;
            UIKit.SetAngle(pivot, Ang(min));
            return pivot;
        }

        static void Num(Transform face, float R, float ang, string s, float k)
        {
            float a = ang * Mathf.Deg2Rad;
            UIKit.Txt("N" + s, face, new Vector2(0.5f, 0.5f), new Vector2(Mathf.Sin(a) * R * k, Mathf.Cos(a) * R * k), new Vector2(R * 0.5f, R * 0.25f), s, R * 0.19f, TextAlignmentOptions.Center, Ink, true);
        }

        void BuildAltimeter(float x, float y, float r)
        {
            var face = Face("ALT", x, y, r, out float R);
            for (int i = 0; i < 50; i++)
            {
                var piv = UIKit.Rect("Tick", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                bool major = i % 5 == 0;
                UIKit.Img("T", piv, new Vector2(0.5f, 0.5f), new Vector2(0, R * (major ? 0.82f : 0.86f)), new Vector2(R * (major ? 0.035f : 0.02f), R * (major ? 0.16f : 0.08f)), Ink);
                UIKit.SetAngle(piv, i * 7.2f);
            }
            for (int d = 0; d < 10; d++) Num(face, R, d * 36f, d.ToString(), 0.6f);
            UIKit.Txt("Title", face, new Vector2(0.5f, 0.5f), new Vector2(0, -R * 0.36f), new Vector2(R, R * 0.3f), "ALT  FT", R * 0.14f, TextAlignmentOptions.Center, new Color(1, 1, 1, 0.75f));
            altShort = Needle(face, R, 0.5f, R * 0.09f, Ink).transform.parent;
            altLong = Needle(face, R, 0.82f, R * 0.05f, Ink).transform.parent;
        }

        void BuildAttitude(float x, float y, float r)
        {
            var face = Face("ATT", x, y, r, out float R);
            face.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            face.localPosition += new Vector3(0, 0, -15f);   // in front of the modelled wings bar
            aiRoll = UIKit.Rect("Roll", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            aiPitch = UIKit.Rect("Pitch", aiRoll, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 4f, R * 8f));
            aiPxPerDeg = R / 30f;
            UIKit.Img("Sky", aiPitch, new Vector2(0.5f, 0.5f), new Vector2(0, R * 2f), new Vector2(R * 4f, R * 4f), new Color(0.25f, 0.55f, 0.9f));
            UIKit.Img("Ground", aiPitch, new Vector2(0.5f, 0.5f), new Vector2(0, -R * 2f), new Vector2(R * 4f, R * 4f), new Color(0.55f, 0.36f, 0.18f));
            UIKit.Img("Horizon", aiPitch, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 4f, R * 0.025f), Color.white);
            for (int p = -20; p <= 20; p += 5)
            {
                if (p == 0) continue;
                float w = (p % 10 == 0) ? R * 0.5f : R * 0.25f;
                UIKit.Img("P" + p, aiPitch, new Vector2(0.5f, 0.5f), new Vector2(0, p * aiPxPerDeg), new Vector2(w, R * 0.02f), Color.white);
            }
            // bank scale (fixed) and pointer (rolls)
            foreach (var b in new[] { -60, -45, -30, -20, -10, 10, 20, 30, 45, 60 })
            {
                var piv = UIKit.Rect("B", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                UIKit.Img("T", piv, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.86f), new Vector2(R * 0.03f, R * (b % 30 == 0 ? 0.16f : 0.09f)), Color.white);
                UIKit.SetAngle(piv, b);
            }
            UIKit.Img("Zero", face, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.8f), new Vector2(R * 0.14f, R * 0.12f), Color.white, A3Sprites.TriangleDown);
            var ptr = UIKit.Img("Ptr", aiRoll, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.68f), new Vector2(R * 0.13f, R * 0.11f), new Color(1f, 0.6f, 0.1f), A3Sprites.TriangleDown);
            ptr.transform.localRotation = Quaternion.Euler(0, 0, 180);
            // fixed aircraft symbol
            var orange = new Color(1f, 0.6f, 0.1f);
            UIKit.Img("WingL", face, new Vector2(0.5f, 0.5f), new Vector2(-R * 0.36f, 0), new Vector2(R * 0.42f, R * 0.06f), orange);
            UIKit.Img("WingR", face, new Vector2(0.5f, 0.5f), new Vector2(R * 0.36f, 0), new Vector2(R * 0.42f, R * 0.06f), orange);
            UIKit.Img("Dot", face, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 0.09f, R * 0.09f), orange, A3Sprites.Circle);
            aiHorizon = aiPitch;
        }

        void BuildTurnCoordinator(float x, float y, float r)
        {
            var face = Face("TC", x, y, r, out float R);
            foreach (var a in new[] { -90f, -70f, 70f, 90f })
            {
                var piv = UIKit.Rect("M", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                UIKit.Img("T", piv, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.78f), new Vector2(R * 0.05f, R * 0.18f), Ink);
                UIKit.SetAngle(piv, a);
            }
            UIKit.Txt("L", face, new Vector2(0.5f, 0.5f), new Vector2(-R * 0.6f, -R * 0.35f), new Vector2(R * 0.3f, R * 0.3f), "L", R * 0.2f, TextAlignmentOptions.Center, Ink, true);
            UIKit.Txt("R", face, new Vector2(0.5f, 0.5f), new Vector2(R * 0.6f, -R * 0.35f), new Vector2(R * 0.3f, R * 0.3f), "R", R * 0.2f, TextAlignmentOptions.Center, Ink, true);
            UIKit.Txt("Title", face, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.42f), new Vector2(R * 1.4f, R * 0.3f), "TURN COORDINATOR", R * 0.11f, TextAlignmentOptions.Center, new Color(1, 1, 1, 0.75f));
            tcPlane = UIKit.Rect("Plane", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            UIKit.Img("Wings", tcPlane, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 1.3f, R * 0.07f), Ink);
            UIKit.Img("Body", tcPlane, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.05f), new Vector2(R * 0.12f, R * 0.22f), Ink, A3Sprites.Circle);
            UIKit.Img("Fin", tcPlane, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.15f), new Vector2(R * 0.04f, R * 0.14f), Ink);
            var tube = UIKit.Img("Tube", face, new Vector2(0.5f, 0.5f), new Vector2(0, -R * 0.55f), new Vector2(R * 0.9f, R * 0.18f), new Color(0.85f, 0.85f, 0.75f), A3Sprites.Rounded);
            UIKit.Img("LineL", tube.transform, new Vector2(0.5f, 0.5f), new Vector2(-R * 0.1f, 0), new Vector2(R * 0.02f, R * 0.18f), Color.black);
            UIKit.Img("LineR", tube.transform, new Vector2(0.5f, 0.5f), new Vector2(R * 0.1f, 0), new Vector2(R * 0.02f, R * 0.18f), Color.black);
            tcBall = UIKit.Img("Ball", tube.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 0.15f, R * 0.15f), Color.black, A3Sprites.Circle).rectTransform;
        }

        void BuildHeading(float x, float y, float r)
        {
            var face = Face("HDG", x, y, r, out float R);
            hdgCard = UIKit.Rect("Card", face, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            for (int d = 0; d < 360; d += 5)
            {
                var piv = UIKit.Rect("T", hdgCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                bool major = d % 30 == 0, mid = d % 10 == 0;
                UIKit.Img("T", piv, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.86f), new Vector2(R * 0.025f, R * (major ? 0.16f : mid ? 0.11f : 0.06f)), Ink);
                UIKit.SetAngle(piv, d);
                if (major)
                {
                    string s = d == 0 ? "N" : d == 90 ? "E" : d == 180 ? "S" : d == 270 ? "W" : (d / 10).ToString();
                    var lp = UIKit.Rect("L", hdgCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                    UIKit.Txt(s, lp, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.6f), new Vector2(R * 0.4f, R * 0.25f), s, R * (d % 90 == 0 ? 0.22f : 0.17f), TextAlignmentOptions.Center, Ink, true);
                    UIKit.SetAngle(lp, d);
                }
            }
            var orange = new Color(1f, 0.6f, 0.1f);
            UIKit.Img("Lubber", face, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.9f), new Vector2(R * 0.14f, R * 0.14f), orange, A3Sprites.TriangleDown);
            UIKit.Img("Wings", face, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(R * 0.6f, R * 0.06f), orange);
            UIKit.Img("Body", face, new Vector2(0.5f, 0.5f), new Vector2(0, R * 0.05f), new Vector2(R * 0.06f, R * 0.5f), orange);
            UIKit.Img("Tail", face, new Vector2(0.5f, 0.5f), new Vector2(0, -R * 0.17f), new Vector2(R * 0.25f, R * 0.05f), orange);
        }

        void BuildClock(float x, float y, float r)
        {
            var face = Face("CLOCK", x, y, r, out float R);
            for (int h = 1; h <= 12; h++) Num(face, R, h * 30f, h.ToString(), 0.66f);
            clockH = Needle(face, R, 0.5f, R * 0.08f, Ink).transform.parent;
            clockM = Needle(face, R, 0.8f, R * 0.05f, Ink).transform.parent;
        }

        void LateUpdate()
        {
            if (!flight || canvas == null) return;
            var t = flight.transform;
            float dt = Time.deltaTime;
            float k = 1f - Mathf.Exp(-6f * dt);

            sAsi = Mathf.Lerp(sAsi, Mathf.Clamp(A3Options.ToKnots(flight.Airspeed), 0f, 200f), k);
            UIKit.SetAngle(asi, sAsi / 200f * 320f);

            float altFt = Mathf.Max(0f, A3Options.ToFeet(t.position.y - A3Options.Runway.start.y));
            sAlt = Mathf.Lerp(sAlt, altFt, k);
            UIKit.SetAngle(altLong, (sAlt % 1000f) / 1000f * 360f);
            UIKit.SetAngle(altShort, (sAlt % 10000f) / 10000f * 360f);

            float fpm = flight.VerticalSpeed / A3Options.WorldScale * 196.85f;
            sVs = Mathf.Lerp(sVs, Mathf.Clamp(fpm, -2000f, 2000f), k * 0.7f);
            UIKit.SetAngle(vsi, 100f + (sVs + 2000f) / 4000f * 340f);

            float rpm = parts ? 600f + parts.rpm01 * 2100f : 0f;
            if (parts && parts.rpm01 < 0.01f) rpm = 0f;
            sTach = Mathf.Lerp(sTach, rpm, k);
            UIKit.SetAngle(tach, -125f + sTach / 3500f * 250f);

            var now = System.DateTime.Now;
            UIKit.SetAngle(clockH, (now.Hour % 12 + now.Minute / 60f) * 30f);
            UIKit.SetAngle(clockM, (now.Minute + now.Second / 60f) * 6f);

            float hdg = t.eulerAngles.y;
            hdgCard.localRotation = Quaternion.Euler(0, 0, hdg);

            float pitch = -Mathf.DeltaAngle(0f, t.eulerAngles.x);
            float bank = -Mathf.DeltaAngle(0f, t.eulerAngles.z);
            aiRoll.localRotation = Quaternion.Euler(0, 0, bank);
            aiPitch.anchoredPosition = new Vector2(0, -Mathf.Clamp(pitch, -35f, 35f) * aiPxPerDeg);

            var rb = flight.GetComponent<Rigidbody>();
            float turnRate = rb ? rb.angularVelocity.y * Mathf.Rad2Deg : 0f;       // deg/s, + = right
            sTurn = Mathf.Lerp(sTurn, Mathf.Clamp(turnRate / 3f * 20f, -35f, 35f), k);
            tcPlane.localRotation = Quaternion.Euler(0, 0, -sTurn);
            sSlip = Mathf.Lerp(sSlip, Mathf.Clamp(-flight.Sideslip * 3f, -1f, 1f), k);
            float R = 0.038f * U;
            tcBall.anchoredPosition = new Vector2(sSlip * R * 0.36f, 0);
        }
    }
}
