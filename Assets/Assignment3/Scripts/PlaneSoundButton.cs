using A3;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace A3Extras
{
    // A button (and a key) that turns the plane's engine sound off and on.
    // Other sounds, such as rain and thunder, are not changed.
    // Attach to an empty GameObject. The button is created automatically.
    public class PlaneSoundButton : MonoBehaviour
    {
        [SerializeField] private A3FlightGame game;
        [Tooltip("Key to use while flying, because the mouse pointer is hidden then.")]
        [SerializeField] private Key key = Key.V;
        [Tooltip("Distance from the corner: bottom left in the setup menu, top right while flying.")]
        [SerializeField] private Vector2 margin = new Vector2(24f, 24f);

        private GameObject canvasObject;
        private RectTransform buttonRect;
        private TextMeshProUGUI label;
        private bool muted;
        private float nextCheck;

        private void Start()
        {
            if (game == null)
            {
                Debug.LogWarning("PlaneSoundButton: assign the Game field.", this);
                enabled = false;
                return;
            }
            BuildButton();
            UpdateLabel();
        }

        private void Update()
        {
            bool show = game.CurrentState == A3FlightGame.State.Setup
                     || game.CurrentState == A3FlightGame.State.Flying;
            if (canvasObject.activeSelf != show) { canvasObject.SetActive(show); UpdateLabel(); }
            Place(game.CurrentState == A3FlightGame.State.Setup);

            if (show && Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame) Toggle();

            // The engine sound may be created later, so keep applying the choice.
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 0.5f;
                Apply();
            }
        }

        // Can also be called from another UI button.
        public void Toggle()
        {
            muted = !muted;
            Apply();
            UpdateLabel();
            // Otherwise Space or Enter would press the button again while flying.
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        private void Apply()
        {
            foreach (EngineAudio engine in FindObjectsByType<EngineAudio>(FindObjectsInactive.Exclude))
            {
                foreach (AudioSource source in engine.GetComponentsInChildren<AudioSource>(true))
                {
                    source.mute = muted;
                    // Sound that is generated in code is silenced here as well.
                    if (source.GetComponent<AudioListener>() != null) continue;
                    SoundSilencer silencer = source.GetComponent<SoundSilencer>();
                    if (silencer == null && muted) silencer = source.gameObject.AddComponent<SoundSilencer>();
                    if (silencer != null) silencer.silent = muted;
                }
            }
        }

        private void UpdateLabel()
        {
            label.text = (muted ? "Engine sound: OFF" : "Engine sound: ON") + (A3Levels.VR ? "" : "  [" + key + "]");   // no keyboard in the headset
        }

        // The top right corner of the setup menu has text, the bottom left of the flight screen has the instruments.
        private void Place(bool bottomLeft)
        {
            Vector2 corner = bottomLeft ? Vector2.zero : Vector2.one;
            buttonRect.anchorMin = buttonRect.anchorMax = buttonRect.pivot = corner;
            buttonRect.anchoredPosition = bottomLeft ? margin : new Vector2(-margin.x, -margin.y);
        }

        private void BuildButton()
        {
            canvasObject = new GameObject("Plane Sound UI");
            canvasObject.transform.SetParent(transform, false);
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;   // above the game menus (50)
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();

            GameObject buttonObject = new GameObject("Button");
            buttonObject.transform.SetParent(canvasObject.transform, false);
            Image image = buttonObject.AddComponent<Image>();
            image.color = new Color(0.03f, 0.04f, 0.06f, 0.7f);
            RectTransform rect = image.rectTransform;
            buttonRect = rect;
            Place(true);
            rect.sizeDelta = new Vector2(330f, 52f);

            Button button = buttonObject.AddComponent<Button>();
            button.targetGraphic = image;
            Navigation navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;
            button.onClick.AddListener(Toggle);

            GameObject textObject = new GameObject("Label");
            textObject.transform.SetParent(buttonObject.transform, false);
            label = textObject.AddComponent<TextMeshProUGUI>();
            label.fontSize = 24f;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
            label.raycastTarget = false;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            canvasObject.SetActive(false);
        }
    }

    // Added automatically next to the engine's AudioSource. Do not attach this yourself.
    public class SoundSilencer : MonoBehaviour
    {
        public volatile bool silent;

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (silent) System.Array.Clear(data, 0, data.Length);
        }
    }
}