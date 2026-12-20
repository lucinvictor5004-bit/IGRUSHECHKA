using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using ZaoLastCatch.Audio;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// Stylized Sea of Thieves / Dredge / post-Soviet ZAO color palette.
    /// </summary>
    public static class ZaoPalette
    {
        public static readonly Color PanelDark = new Color(0.102f, 0.125f, 0.149f, 0.93f);      // #1A2026
        public static readonly Color PanelDarker = new Color(0.067f, 0.086f, 0.106f, 0.96f);    // #11161B
        public static readonly Color PanelCard = new Color(0.133f, 0.165f, 0.196f, 0.94f);      // #222A32
        public static readonly Color PanelCardHover = new Color(0.176f, 0.216f, 0.255f, 0.96f); // #2D3741
        public static readonly Color Backdrop = new Color(0.03f, 0.045f, 0.06f, 0.72f);

        public static readonly Color ZaoOrange = new Color(1.0f, 0.420f, 0.102f, 1f);           // #FF6B1A
        public static readonly Color ZaoOrangeHover = new Color(1.0f, 0.518f, 0.239f, 1f);      // #FF843D
        public static readonly Color ZaoOrangePressed = new Color(0.851f, 0.325f, 0.055f, 1f);  // #D9530E

        public static readonly Color WarningYellow = new Color(0.949f, 0.788f, 0.141f, 1f);     // #F2C924
        public static readonly Color PaperWhite = new Color(0.937f, 0.925f, 0.902f, 1f);        // #EFECE6
        public static readonly Color MutedText = new Color(0.620f, 0.663f, 0.710f, 1f);         // #9EA9B5
        public static readonly Color QuotaGreen = new Color(0.388f, 0.831f, 0.443f, 1f);        // #63D471
        public static readonly Color DangerRed = new Color(0.902f, 0.224f, 0.275f, 1f);         // #E63946
        public static readonly Color CyanAccent = new Color(0.224f, 0.824f, 0.910f, 1f);        // #39D2E8
        public static readonly Color BorderSubtle = new Color(1f, 1f, 1f, 0.14f);
        public static readonly Color BarTrack = new Color(0.06f, 0.08f, 0.10f, 0.95f);
    }

    /// <summary>
    /// Smooth procedural scale punch and audio feedback on hover/select/press for ZAO uGUI buttons.
    /// Uses Time.unscaledDeltaTime so animations work seamlessly when solo-paused.
    /// </summary>
    public class ZaoButtonAnimator : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler,
        ISelectHandler, IDeselectHandler
    {
        [SerializeField] private float hoverScale = 1.035f;
        [SerializeField] private float pressedScale = 0.965f;
        [SerializeField] private float lerpSpeed = 16f;

        private bool _hovered;
        private bool _pressed;
        private bool _selected;
        private Vector3 _baseScale = Vector3.one;
        private Selectable _selectable;

        private void Awake()
        {
            _baseScale = transform.localScale;
            _selectable = GetComponent<Selectable>();
        }

        private void OnDisable()
        {
            _hovered = false;
            _pressed = false;
            _selected = false;
            transform.localScale = _baseScale;
        }

        private void Update()
        {
            bool interactable = _selectable == null || _selectable.IsInteractable();
            float targetMult = 1f;
            if (interactable)
            {
                if (_pressed) targetMult = pressedScale;
                else if (_hovered || _selected) targetMult = hoverScale;
            }

            Vector3 target = _baseScale * targetMult;
            float t = 1f - Mathf.Exp(-lerpSpeed * Time.unscaledDeltaTime);
            transform.localScale = Vector3.Lerp(transform.localScale, target, t);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_selectable != null && !_selectable.IsInteractable()) return;
            _hovered = true;
            UguiFactory.PlayHoverSfx();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            _pressed = false;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_selectable != null && !_selectable.IsInteractable()) return;
            _pressed = true;
            UguiFactory.PlayClickSfx();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _pressed = false;
        }

        public void OnSelect(BaseEventData eventData)
        {
            if (_selectable != null && !_selectable.IsInteractable()) return;
            _selected = true;
            if (!_hovered)
            {
                UguiFactory.PlayHoverSfx();
            }
        }

        public void OnDeselect(BaseEventData eventData)
        {
            _selected = false;
            _pressed = false;
        }
    }

    /// <summary>
    /// Shared pure-uGUI builder factory for «ЗАО ПОСЛЕДНИЙ УЛОВ».
    /// Creates adaptive 1920x1080 (MatchWidthOrHeight=0.5) canvases, InputSystem EventSystem,
    /// styled rounded panels, animated sound-enabled buttons, sliders, toggles, inputs, scroll views,
    /// and procedural 64x64 Cyrillic-friendly icons.
    /// </summary>
    public static class UguiFactory
    {
        private static Font _cachedFont;
        private static Sprite _whiteSprite;
        private static Sprite _roundedSprite;
        private static Sprite _circleSprite;
        private static Sprite _iconRod;
        private static Sprite _iconFlashlight;
        private static Sprite _iconDefib;
        private static Sprite _iconHands;
        private static Sprite _iconSpeaker;
        private static Sprite _iconMic;

        #region Audio Helpers

        public static void PlayHoverSfx()
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx2D(SfxId.UiClick, 0.22f, 1.32f, 1.44f, 0.02f);
            }
        }

        public static void PlayClickSfx()
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx2D(SfxId.UiClick, 0.65f, 0.94f, 1.04f, 0.03f);
            }
        }

        #endregion

        #region Font, EventSystem & Canvas

        public static Font GetFont()
        {
            if (_cachedFont != null)
            {
                return _cachedFont;
            }

            _cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_cachedFont == null)
            {
                _cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }
            if (_cachedFont == null)
            {
                _cachedFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "DejaVu Sans" }, 18);
            }

            return _cachedFont;
        }

        public static void EnsureEventSystem()
        {
            EventSystem es = EventSystem.current;
            if (es == null)
            {
                es = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            }

            if (es == null)
            {
                GameObject esObj = new GameObject("EventSystem");
                es = esObj.AddComponent<EventSystem>();
                esObj.AddComponent<InputSystemUIInputModule>();
                return;
            }

            InputSystemUIInputModule newModule = es.GetComponent<InputSystemUIInputModule>();
            if (newModule == null)
            {
                StandaloneInputModule legacy = es.GetComponent<StandaloneInputModule>();
                if (legacy != null)
                {
                    legacy.enabled = false;
                }
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
        }

        public static Canvas CreateAdaptiveCanvas(string name, Transform parent, int sortingOrder, out CanvasScaler scaler)
        {
            EnsureEventSystem();

            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);

            Canvas canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            canvas.pixelPerfect = false;

            scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        #endregion

        #region RectTransform Helpers

        public static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        public static void SetAnchors(
            RectTransform rt,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 sizeDelta)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
        }

        public static void Stretch(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        #endregion

        #region Core Widgets

        public static Image CreatePanel(
            string name,
            Transform parent,
            Color bgColor,
            Color? borderColor = null,
            bool raycastTarget = true)
        {
            RectTransform rt = CreateRect(name, parent);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = GetRoundedSprite();
            img.type = Image.Type.Sliced;
            img.color = bgColor;
            img.raycastTarget = raycastTarget;

            if (borderColor.HasValue)
            {
                Outline outline = rt.gameObject.AddComponent<Outline>();
                outline.effectColor = borderColor.Value;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }

            return img;
        }

        public static Image CreateAccentStripe(Transform parent, Color color, float height = 4f, bool atTop = true)
        {
            RectTransform rt = CreateRect("AccentStripe", parent);
            if (atTop)
            {
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(0f, height);
            }
            else
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(height, 0f);
            }

            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = GetWhiteSprite();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        public static Text CreateText(
            string name,
            Transform parent,
            string content,
            int fontSize,
            TextAnchor alignment,
            Color color,
            FontStyle style = FontStyle.Normal,
            bool addShadow = true)
        {
            RectTransform rt = CreateRect(name, parent);
            Text txt = rt.gameObject.AddComponent<Text>();
            txt.font = GetFont();
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.alignment = alignment;
            txt.color = color;
            txt.supportRichText = true;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            txt.raycastTarget = false;

            if (addShadow)
            {
                Shadow shadow = rt.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
                shadow.effectDistance = new Vector2(1.2f, -1.2f);
            }

            return txt;
        }

        public static Button CreateButton(
            string name,
            Transform parent,
            string label,
            Action onClick,
            bool isPrimary = false,
            int fontSize = 18,
            Color? overrideNormalColor = null)
        {
            RectTransform rt = CreateRect(name, parent);
            Image bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = GetRoundedSprite();
            bg.type = Image.Type.Sliced;

            Color normalCol = overrideNormalColor ?? (isPrimary ? ZaoPalette.ZaoOrange : ZaoPalette.PanelCard);
            Color hoverCol = isPrimary ? ZaoPalette.ZaoOrangeHover : ZaoPalette.PanelCardHover;
            Color pressCol = isPrimary ? ZaoPalette.ZaoOrangePressed : ZaoPalette.PanelDarker;

            bg.color = Color.white;

            Button btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            ColorBlock cb = btn.colors;
            cb.normalColor = normalCol;
            cb.highlightedColor = hoverCol;
            cb.selectedColor = hoverCol;
            cb.pressedColor = pressCol;
            cb.disabledColor = new Color(normalCol.r * 0.45f, normalCol.g * 0.45f, normalCol.b * 0.45f, 0.55f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            Outline outline = rt.gameObject.AddComponent<Outline>();
            outline.effectColor = isPrimary ? new Color(1f, 0.85f, 0.65f, 0.45f) : ZaoPalette.BorderSubtle;
            outline.effectDistance = new Vector2(1.2f, -1.2f);

            rt.gameObject.AddComponent<ZaoButtonAnimator>();

            Text txt = CreateText(
                "Label",
                rt,
                label,
                fontSize,
                TextAnchor.MiddleCenter,
                isPrimary ? ZaoPalette.PanelDarker : ZaoPalette.PaperWhite,
                FontStyle.Bold,
                addShadow: !isPrimary);
            Stretch(txt.rectTransform, 10f, 4f, 10f, 4f);

            if (onClick != null)
            {
                btn.onClick.AddListener(() => onClick());
            }

            return btn;
        }

        public static Slider CreateSlider(
            string name,
            Transform parent,
            float min,
            float max,
            float value,
            Action<float> onValueChanged)
        {
            RectTransform rt = CreateRect(name, parent);
            rt.sizeDelta = new Vector2(260f, 28f);

            // Track background
            RectTransform bgRt = CreateRect("Background", rt);
            bgRt.anchorMin = new Vector2(0f, 0.32f);
            bgRt.anchorMax = new Vector2(1f, 0.68f);
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            Image bgImg = bgRt.gameObject.AddComponent<Image>();
            bgImg.sprite = GetRoundedSprite();
            bgImg.type = Image.Type.Sliced;
            bgImg.color = ZaoPalette.BarTrack;

            // Fill Area
            RectTransform fillArea = CreateRect("Fill Area", rt);
            fillArea.anchorMin = new Vector2(0f, 0.32f);
            fillArea.anchorMax = new Vector2(1f, 0.68f);
            fillArea.offsetMin = new Vector2(2f, 0f);
            fillArea.offsetMax = new Vector2(-2f, 0f);

            RectTransform fillRt = CreateRect("Fill", fillArea);
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            Image fillImg = fillRt.gameObject.AddComponent<Image>();
            fillImg.sprite = GetRoundedSprite();
            fillImg.type = Image.Type.Sliced;
            fillImg.color = ZaoPalette.ZaoOrange;

            // Handle Slide Area
            RectTransform handleArea = CreateRect("Handle Slide Area", rt);
            Stretch(handleArea, 10f, 0f, 10f, 0f);

            RectTransform handleRt = CreateRect("Handle", handleArea);
            handleRt.sizeDelta = new Vector2(22f, 22f);
            Image handleImg = handleRt.gameObject.AddComponent<Image>();
            handleImg.sprite = GetCircleSprite();
            handleImg.color = ZaoPalette.PaperWhite;

            Slider slider = rt.gameObject.AddComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(Mathf.Clamp(value, min, max));

            ColorBlock cb = slider.colors;
            cb.normalColor = ZaoPalette.PaperWhite;
            cb.highlightedColor = ZaoPalette.WarningYellow;
            cb.pressedColor = ZaoPalette.ZaoOrange;
            cb.selectedColor = ZaoPalette.WarningYellow;
            slider.colors = cb;

            if (onValueChanged != null)
            {
                slider.onValueChanged.AddListener(v => onValueChanged(v));
            }

            return slider;
        }

        public static Toggle CreateToggle(
            string name,
            Transform parent,
            string label,
            bool initialValue,
            Action<bool> onValueChanged)
        {
            RectTransform rt = CreateRect(name, parent);
            rt.sizeDelta = new Vector2(300f, 34f);

            // Box background
            RectTransform boxRt = CreateRect("Box", rt);
            SetAnchors(boxRt, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(28f, 28f));
            Image boxImg = boxRt.gameObject.AddComponent<Image>();
            boxImg.sprite = GetRoundedSprite();
            boxImg.type = Image.Type.Sliced;
            boxImg.color = ZaoPalette.BarTrack;
            Outline outline = boxRt.gameObject.AddComponent<Outline>();
            outline.effectColor = ZaoPalette.BorderSubtle;
            outline.effectDistance = new Vector2(1.2f, -1.2f);

            // Checkmark
            RectTransform checkRt = CreateRect("Checkmark", boxRt);
            Stretch(checkRt, 5f, 5f, 5f, 5f);
            Image checkImg = checkRt.gameObject.AddComponent<Image>();
            checkImg.sprite = GetRoundedSprite();
            checkImg.type = Image.Type.Sliced;
            checkImg.color = ZaoPalette.ZaoOrange;

            // Label
            Text txt = CreateText("Label", rt, label, 18, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite);
            txt.rectTransform.anchorMin = new Vector2(0f, 0f);
            txt.rectTransform.anchorMax = new Vector2(1f, 1f);
            txt.rectTransform.offsetMin = new Vector2(40f, 0f);
            txt.rectTransform.offsetMax = Vector2.zero;

            Toggle toggle = rt.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = checkImg;
            toggle.SetIsOnWithoutNotify(initialValue);
            rt.gameObject.AddComponent<ZaoButtonAnimator>();

            if (onValueChanged != null)
            {
                toggle.onValueChanged.AddListener(v =>
                {
                    PlayClickSfx();
                    onValueChanged(v);
                });
            }

            return toggle;
        }

        public static InputField CreateInputField(
            string name,
            Transform parent,
            string placeholder,
            string initialText = "",
            int characterLimit = 24)
        {
            Image bg = CreatePanel(name, parent, ZaoPalette.BarTrack, ZaoPalette.BorderSubtle, raycastTarget: true);

            Text textComp = CreateText("Text", bg.transform, initialText, 18, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Normal, false);
            textComp.supportRichText = false;
            Stretch(textComp.rectTransform, 12f, 4f, 12f, 4f);

            Text phComp = CreateText("Placeholder", bg.transform, placeholder, 17, TextAnchor.MiddleLeft, ZaoPalette.MutedText, FontStyle.Italic, false);
            Stretch(phComp.rectTransform, 12f, 4f, 12f, 4f);

            InputField input = bg.gameObject.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = textComp;
            input.placeholder = phComp;
            input.characterLimit = characterLimit;
            input.selectionColor = new Color(ZaoPalette.ZaoOrange.r, ZaoPalette.ZaoOrange.g, ZaoPalette.ZaoOrange.b, 0.35f);
            input.caretColor = ZaoPalette.ZaoOrange;
            input.text = initialText;

            return input;
        }

        public static Image CreateFilledBar(
            string name,
            Transform parent,
            Color fillColor,
            out Image bgImage,
            Color? trackColor = null)
        {
            bgImage = CreatePanel(name + "_Track", parent, trackColor ?? ZaoPalette.BarTrack, ZaoPalette.BorderSubtle, false);

            RectTransform fillRt = CreateRect(name + "_Fill", bgImage.transform);
            Stretch(fillRt, 2f, 2f, 2f, 2f);
            Image fill = fillRt.gameObject.AddComponent<Image>();
            fill.sprite = GetWhiteSprite();
            fill.color = fillColor;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 1f;
            fill.raycastTarget = false;
            return fill;
        }

        public static ScrollRect CreateScrollView(string name, Transform parent, out RectTransform contentRect)
        {
            RectTransform root = CreateRect(name, parent);
            Image bg = root.gameObject.AddComponent<Image>();
            bg.sprite = GetRoundedSprite();
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.06f, 0.08f, 0.10f, 0.55f);

            ScrollRect scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.elasticity = 0.08f;
            scroll.scrollSensitivity = 36f;

            RectTransform viewport = CreateRect("Viewport", root);
            Stretch(viewport, 6f, 6f, 6f, 6f);
            viewport.gameObject.AddComponent<RectMask2D>();
            Image vpImg = viewport.gameObject.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            vpImg.raycastTarget = true;

            contentRect = CreateRect("Content", viewport);
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0f, 0f);

            scroll.viewport = viewport;
            scroll.content = contentRect;
            return scroll;
        }

        #endregion

        #region Procedural Sprites & 64x64 Icons

        public static Sprite GetWhiteSprite()
        {
            if (_whiteSprite != null) return _whiteSprite;
            Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Color[] cols = new Color[16];
            for (int i = 0; i < 16; i++) cols[i] = Color.white;
            tex.SetPixels(cols);
            tex.Apply();
            _whiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
            return _whiteSprite;
        }

        public static Sprite GetRoundedSprite()
        {
            if (_roundedSprite != null) return _roundedSprite;
            const int size = 32;
            const float radius = 6f;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float cx = Mathf.Clamp(px, radius, size - radius);
                    float cy = Mathf.Clamp(py, radius, size - radius);
                    float dist = Vector2.Distance(new Vector2(px, py), new Vector2(cx, cy));
                    float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply();
            _roundedSprite = Sprite.Create(
                tex,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                new Vector4(8f, 8f, 8f, 8f));
            return _roundedSprite;
        }

        public static Sprite GetCircleSprite()
        {
            if (_circleSprite != null) return _circleSprite;
            const int size = 32;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            float half = size * 0.5f;
            float r = half - 1.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half));
                    float a = Mathf.Clamp01(r - d + 0.8f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _circleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            return _circleSprite;
        }

        public static Sprite GetHotbarIcon(int slotIndex)
        {
            return slotIndex switch
            {
                0 => GetRodIcon(),
                1 => GetFlashlightIcon(),
                2 => GetDefibIcon(),
                _ => GetHandsIcon()
            };
        }

        public static Sprite GetRodIcon()
        {
            if (_iconRod != null) return _iconRod;
            Texture2D tex = CreateBlankIcon(64);
            // Curved diagonal rod
            DrawLine(tex, 10, 10, 48, 52, 3.2f, ZaoPalette.PaperWhite);
            // Reel circle
            DrawFilledCircle(tex, 20, 20, 5.5f, ZaoPalette.ZaoOrange);
            // Hanging line + hook
            DrawLine(tex, 48, 52, 52, 22, 1.6f, ZaoPalette.CyanAccent);
            DrawLine(tex, 52, 22, 46, 16, 2.0f, ZaoPalette.WarningYellow);
            DrawLine(tex, 46, 16, 42, 21, 2.0f, ZaoPalette.WarningYellow);
            tex.Apply();
            _iconRod = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return _iconRod;
        }

        public static Sprite GetFlashlightIcon()
        {
            if (_iconFlashlight != null) return _iconFlashlight;
            Texture2D tex = CreateBlankIcon(64);
            // Flashlight handle
            DrawLine(tex, 14, 18, 34, 38, 6.5f, ZaoPalette.PaperWhite);
            // Head
            DrawLine(tex, 32, 36, 40, 44, 9.5f, ZaoPalette.ZaoOrange);
            // Light rays
            DrawLine(tex, 44, 48, 56, 56, 2.2f, ZaoPalette.WarningYellow);
            DrawLine(tex, 46, 40, 58, 44, 2.2f, ZaoPalette.WarningYellow);
            DrawLine(tex, 38, 50, 44, 58, 2.2f, ZaoPalette.WarningYellow);
            tex.Apply();
            _iconFlashlight = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return _iconFlashlight;
        }

        public static Sprite GetDefibIcon()
        {
            if (_iconDefib != null) return _iconDefib;
            Texture2D tex = CreateBlankIcon(64);
            // Pads frame
            DrawRect(tex, 12, 14, 40, 34, ZaoPalette.PaperWhite);
            DrawRect(tex, 16, 18, 32, 26, ZaoPalette.PanelDarker);
            // Lightning bolt
            DrawLine(tex, 35, 44, 25, 31, 3.2f, ZaoPalette.WarningYellow);
            DrawLine(tex, 25, 31, 37, 31, 3.0f, ZaoPalette.WarningYellow);
            DrawLine(tex, 37, 31, 27, 18, 3.2f, ZaoPalette.ZaoOrange);
            tex.Apply();
            _iconDefib = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return _iconDefib;
        }

        public static Sprite GetHandsIcon()
        {
            if (_iconHands != null) return _iconHands;
            Texture2D tex = CreateBlankIcon(64);
            // Palm
            DrawFilledCircle(tex, 32, 24, 12f, ZaoPalette.PaperWhite);
            // 4 fingers + thumb
            DrawLine(tex, 22, 32, 20, 50, 3.2f, ZaoPalette.PaperWhite);
            DrawLine(tex, 29, 34, 29, 54, 3.2f, ZaoPalette.PaperWhite);
            DrawLine(tex, 36, 34, 37, 53, 3.2f, ZaoPalette.PaperWhite);
            DrawLine(tex, 42, 30, 45, 46, 3.0f, ZaoPalette.PaperWhite);
            DrawLine(tex, 21, 22, 12, 31, 3.4f, ZaoPalette.ZaoOrange);
            tex.Apply();
            _iconHands = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return _iconHands;
        }

        public static Sprite GetSpeakerIcon()
        {
            if (_iconSpeaker != null) return _iconSpeaker;
            Texture2D tex = CreateBlankIcon(64);
            // Speaker body
            DrawRect(tex, 10, 24, 12, 16, Color.white);
            DrawLine(tex, 22, 24, 36, 14, 3.5f, Color.white);
            DrawLine(tex, 22, 40, 36, 50, 3.5f, Color.white);
            DrawLine(tex, 36, 14, 36, 50, 3.5f, Color.white);
            // Sound waves
            DrawArc(tex, 38, 32, 10f, -45f, 45f, 2.5f, Color.white);
            DrawArc(tex, 38, 32, 18f, -50f, 50f, 2.5f, Color.white);
            tex.Apply();
            _iconSpeaker = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return _iconSpeaker;
        }

        public static Sprite GetMicIcon()
        {
            if (_iconMic != null) return _iconMic;
            Texture2D tex = CreateBlankIcon(64);
            // Capsule
            DrawFilledCircle(tex, 32, 44, 9f, Color.white);
            DrawRect(tex, 23, 28, 18, 16, Color.white);
            DrawFilledCircle(tex, 32, 28, 9f, Color.white);
            // Stand
            DrawArc(tex, 32, 28, 15f, 180f, 360f, 2.8f, Color.white);
            DrawLine(tex, 32, 13, 32, 8, 3f, Color.white);
            DrawLine(tex, 22, 8, 42, 8, 3f, Color.white);
            tex.Apply();
            _iconMic = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
            return _iconMic;
        }

        private static Texture2D CreateBlankIcon(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Color[] clear = new Color[size * size];
            tex.SetPixels(clear);
            return tex;
        }

        private static void DrawFilledCircle(Texture2D tex, float cx, float cy, float r, Color col)
        {
            int minX = Mathf.Max(0, Mathf.FloorToInt(cx - r - 1));
            int maxX = Mathf.Min(tex.width - 1, Mathf.CeilToInt(cx + r + 1));
            int minY = Mathf.Max(0, Mathf.FloorToInt(cy - r - 1));
            int maxY = Mathf.Min(tex.height - 1, Mathf.CeilToInt(cy + r + 1));

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                    float a = Mathf.Clamp01(r - d + 0.6f) * col.a;
                    if (a > 0.01f)
                    {
                        BlendPixel(tex, x, y, new Color(col.r, col.g, col.b, a));
                    }
                }
            }
        }

        private static void DrawRect(Texture2D tex, int x0, int y0, int w, int h, Color col)
        {
            int x1 = Mathf.Min(tex.width, x0 + w);
            int y1 = Mathf.Min(tex.height, y0 + h);
            for (int y = Mathf.Max(0, y0); y < y1; y++)
            {
                for (int x = Mathf.Max(0, x0); x < x1; x++)
                {
                    BlendPixel(tex, x, y, col);
                }
            }
        }

        private static void DrawLine(Texture2D tex, float x0, float y0, float x1, float y1, float thickness, Color col)
        {
            float dist = Vector2.Distance(new Vector2(x0, y0), new Vector2(x1, y1));
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist * 1.5f));
            float r = thickness * 0.5f;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                DrawFilledCircle(tex, Mathf.Lerp(x0, x1, t), Mathf.Lerp(y0, y1, t), r, col);
            }
        }

        private static void DrawArc(Texture2D tex, float cx, float cy, float radius, float startDeg, float endDeg, float thickness, Color col)
        {
            int steps = 28;
            float r = thickness * 0.5f;
            for (int i = 0; i <= steps; i++)
            {
                float rad = Mathf.Lerp(startDeg, endDeg, i / (float)steps) * Mathf.Deg2Rad;
                DrawFilledCircle(tex, cx + Mathf.Cos(rad) * radius, cy + Mathf.Sin(rad) * radius, r, col);
            }
        }

        private static void BlendPixel(Texture2D tex, int x, int y, Color src)
        {
            Color dst = tex.GetPixel(x, y);
            float outA = src.a + dst.a * (1f - src.a);
            if (outA <= 0.001f) return;
            Color res = new Color(
                (src.r * src.a + dst.r * dst.a * (1f - src.a)) / outA,
                (src.g * src.a + dst.g * dst.a * (1f - src.a)) / outA,
                (src.b * src.a + dst.b * dst.a * (1f - src.a)) / outA,
                outA);
            tex.SetPixel(x, y, res);
        }

        #endregion
    }
}
