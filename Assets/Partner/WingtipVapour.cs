using UnityEngine;
using UnityEngine.Rendering;

namespace A3
{
    // Short-lived condensation, not exhaust. Sample the actual wing path in world space.
    public sealed class WingtipVapour : MonoBehaviour
    {
        CessnaFlight flight;
        CessnaParts parts;
        WeatherSystem weather;
        TrailRenderer left, right;
        Material vapour;
        Vector3 previous;
        float opacity;
        static readonly int Tint = Shader.PropertyToID("_Tint");

        void Start()
        {
            flight = GetComponent<CessnaFlight>();
            parts = GetComponent<CessnaParts>();
            weather = FindAnyObjectByType<WeatherSystem>();
            var shader = Resources.Load<Shader>("A3Shaders/A3WingtipVapour");
            if (!flight || !parts || !shader || !shader.isSupported) { enabled = false; return; }
            vapour = new Material(shader) { name = "A3 wingtip condensation" };
            left = Make(-1f);
            right = Make(1f);
            previous = transform.position;
        }

        TrailRenderer Make(float side)
        {
            var go = new GameObject(side < 0 ? "Left wing wake" : "Right wing wake");
            go.transform.SetParent(transform, false);
            // Wingtip lamps sit at +/-6.09. Start inboard of the cap at the trailing edge.
            go.transform.localPosition = new Vector3(side * 5.97f, 2.10f, 0.40f);
            var trail = go.AddComponent<TrailRenderer>();
            trail.emitting = false;
            trail.time = 0.62f;
            trail.minVertexDistance = 1.1f;
            trail.widthCurve = AnimationCurve.Linear(0f, 0.16f, 1f, 0.72f);
            trail.textureMode = LineTextureMode.Stretch;
            trail.alignment = LineAlignment.View;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.lightProbeUsage = LightProbeUsage.Off;
            trail.reflectionProbeUsage = ReflectionProbeUsage.Off;
            trail.sharedMaterial = vapour;
            return trail;
        }

        void LateUpdate()
        {
            float distance = (transform.position - previous).sqrMagnitude;
            previous = transform.position;
            float speed = Mathf.Max(flight.Airspeed, flight.GroundSpeed);
            float maxStep = 12f + speed * Time.deltaTime * 2f;
            if (distance > maxStep * maxStep || parts.onGround)
            {
                ResetTrails();
                return;
            }
            // No humidity sensor in the sim. Use cloud cover and proximity as moisture cues.
            var clouds = weather ? weather.clouds : null;
            float wet = clouds ? Mathf.Max(Mathf.InverseLerp(0.3f, 0.95f, clouds.cover), clouds.InsideAmount) : 0f;
            float lift = Mathf.Clamp01(Mathf.Abs(transform.right.y) + Mathf.Max(0f, flight.AngleOfAttack - 4f) * 0.06f);
            float moving = Mathf.InverseLerp(28f, 66f, speed);
            float target = moving * (0.16f + 0.17f * wet + 0.14f * lift);
            opacity = Mathf.Lerp(opacity, target, 1f - Mathf.Exp(-7f * Time.deltaTime));
            bool emit = opacity > 0.002f;
            if (left.emitting != emit) left.emitting = right.emitting = emit;
            var sun = RenderSettings.sun;
            float light = sun ? Mathf.Clamp01(sun.intensity) : 1f;
            Color colour = sun ? Color.Lerp(Color.white, sun.color, 0.48f) : Color.white;
            colour *= 0.04f + light;
            colour.a = opacity;
            vapour.SetColor(Tint, colour);
        }

        void ResetTrails()
        {
            if (!left || !right || (!left.emitting && left.positionCount == 0)) return;
            left.emitting = right.emitting = false;
            left.Clear();
            right.Clear();
            opacity = 0f;
        }

        void OnDisable() => ResetTrails();
        void OnDestroy() { if (vapour) Destroy(vapour); }
    }
}
