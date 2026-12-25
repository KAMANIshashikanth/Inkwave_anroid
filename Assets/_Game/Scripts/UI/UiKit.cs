// uGUI widget kit for the menus (Task 12/14): the web build's CSS building blocks (rounded ink panels with the hard
// drop shadow, Titan One headings with the dark stroke, pill buttons, sliders, switches, segmented pickers, tabs,
// scroll lists) made from code. Rounded corners are runtime-generated 9-slice sprites, scaled per use through
// Image.pixelsPerUnitMultiplier, so one texture serves every radius.
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Inkwave
{
    public static class UiKit
    {
        const int R = 32;   // corner radius of the generated sprites, in texels
        static Sprite _round, _ring, _pill, _grad, _vgrad;

        // filled rounded rect (9-slice, border R+1)
        public static Sprite round => _round != null ? _round : (_round = rounded(false));
        // rounded outline, 5 texels wide at R
        public static Sprite ring => _ring != null ? _ring : (_ring = rounded(true));
        public static Sprite gradient => _grad != null ? _grad : (_grad = grad(true));     // left → right, opaque → clear
        public static Sprite vgradient => _vgrad != null ? _vgrad : (_vgrad = grad(false)); // bottom → top, opaque → clear

        static Sprite rounded(bool outline)
        {
            int n = 2 * R + 4;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = outline ? "ui-ring" : "ui-round" };
            var px = new Color32[n * n];
            float c0 = R + 2, c1 = n - R - 2;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float cx = Mathf.Clamp(fx, c0, c1), cy = Mathf.Clamp(fy, c0, c1);
                    float d = Mathf.Sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy));
                    float a = Mathf.Clamp01(R + 0.5f - d);
                    if (outline) a *= Mathf.Clamp01(d - (R - 5.5f));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            float b = R + 2;
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        }

        static Sprite grad(bool horizontal)
        {
            int n = 64;
            var tex = new Texture2D(horizontal ? n : 1, horizontal ? 1 : n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n];
            for (int i = 0; i < n; i++) { float t = i / (n - 1f); px[i] = new Color32(255, 255, 255, (byte)(255 * (1 - t * t * (3 - 2 * t)))); }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100);
        }

        // ------------------------------------------------------------------ layout helpers
        public static RectTransform node(string name, Transform parent) => UiSprites.node(name, parent);

        // anchor a rect at (ax, ay) of its parent, pivot (px, py), at pos with size (all canvas units)
        public static RectTransform place(this RectTransform rt, float ax, float ay, float px, float py, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(px, py);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }
        // stretch inside the parent with insets (left, bottom, right, top)
        public static RectTransform fill(this RectTransform rt, float l = 0, float b = 0, float r = 0, float t = 0)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
            return rt;
        }

        public static Image image(Transform parent, string name, Color color, Sprite sprite = null, bool raycast = false)
        {
            var rt = node(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = raycast;
            return img;
        }

        public static Image roundImage(Transform parent, string name, Color color, float radius, bool raycast = false, bool outline = false)
        {
            var img = image(parent, name, color, outline ? ring : round, raycast);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = (R + 2f) / Mathf.Max(1, radius);
            return img;
        }

        // an ink panel: hard drop shadow (ui.css --stk-k), dark outline and the fill. Returns the fill (content parent).
        public static Image panel(Transform parent, string name, Color fill, float radius = 18, bool shadow = true, float outline = 3)
        {
            var root = node(name, parent);
            if (shadow) { var s = roundImage(root, "shadow", new Color(0, 0, 0, 0.45f), radius + outline); s.rectTransform.fill(-outline + 5, -outline - 6, -outline - 5, -outline + 6); }
            if (outline > 0) { var o = roundImage(root, "edge", UiTheme.K, radius + outline); o.rectTransform.fill(-outline, -outline, -outline, -outline); }
            var f = roundImage(root, "fill", fill, radius, true);
            return f;
        }

        // ------------------------------------------------------------------ text
        public static Text text(Transform parent, string str, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft, Font font = null, FontStyle style = FontStyle.Normal, string name = "text")
        {
            var rt = node(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = font ?? UiTheme.body; t.fontSize = size; t.color = color; t.alignment = align; t.fontStyle = style;
            t.text = str; t.raycastTarget = false; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }
        // Titan One with the ui.css dark stroke + hard shadow (headings, big buttons)
        public static Text title(Transform parent, string str, int size, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft, float stroke = 2.5f)
        {
            var t = text(parent, str, size, color ?? Color.white, align, UiTheme.display, FontStyle.Normal, "title");
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (stroke > 0)
            {
                var o = t.gameObject.AddComponent<Outline>(); o.effectColor = UiTheme.K; o.effectDistance = new Vector2(stroke, -stroke);
                var o2 = t.gameObject.AddComponent<Outline>(); o2.effectColor = UiTheme.K; o2.effectDistance = new Vector2(-stroke, stroke);
                var sh = t.gameObject.AddComponent<Shadow>(); sh.effectColor = UiTheme.K; sh.effectDistance = new Vector2(stroke * 1.4f, -stroke * 1.8f);
            }
            return t;
        }

        // ------------------------------------------------------------------ press feedback + click
        // A touch-first press behaviour: squash on press, spring back on release, click only if released inside without a
        // drag (so lists keep scrolling under a finger), and the menu tick sound.
        public class Press : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler, IPointerExitHandler
        {
            public Action onClick;
            public string sound = "ui_click";
            public float squash = 0.94f;
            public bool interactable = true;
            public Transform scaleTarget;   // what squashes (default: this object)
            float s = 1, target = 1;
            public void OnPointerDown(PointerEventData e) { if (interactable) target = squash; }
            public void OnPointerUp(PointerEventData e) { target = 1; }
            public void OnPointerExit(PointerEventData e) { target = 1; }
            public void OnPointerClick(PointerEventData e)
            {
                if (!interactable || e.dragging) return;
                if (!string.IsNullOrEmpty(sound)) G.audio?.play(sound);
                onClick?.Invoke();
            }
            void Update()
            {
                if (Mathf.Abs(s - target) < 0.001f) return;
                s = Mathf.Lerp(s, target, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 22));
                (scaleTarget != null ? scaleTarget : transform).localScale = new Vector3(s, s, 1);
            }
            void OnDisable() { s = target = 1; (scaleTarget != null ? scaleTarget : transform).localScale = Vector3.one; }
        }

        public static Press press(GameObject go, Action onClick, string sound = "ui_click")
        {
            var p = go.GetComponent<Press>() ?? go.AddComponent<Press>();
            p.onClick = onClick; p.sound = sound;
            var g = go.GetComponent<Graphic>();
            if (g != null) g.raycastTarget = true;
            return p;
        }

        // A menu button: ink panel + optional icon + Titan One label (+ a sub line). style: "dark" | "light" | "accent"
        public class Btn
        {
            public RectTransform rt; public Image fill; public Text label, sub; public Image icon; public Press press;
            public string style;
            public void setStyle(string st)
            {
                style = st;
                Color f = st == "light" ? Color.white : st == "accent" ? UiTheme.A : UiTheme.K2;
                Color ink = st == "light" ? UiTheme.K : st == "accent" ? UiTheme.ink(UiTheme.A) : Color.white;
                fill.color = f;
                if (label != null) { label.color = ink; foreach (var o in label.GetComponents<Shadow>()) o.enabled = st == "dark"; }
                if (sub != null) sub.color = st == "dark" ? UiTheme.MUTED : new Color(ink.r, ink.g, ink.b, 0.8f);
                if (icon != null) icon.color = ink;
            }
        }

        public static Btn button(Transform parent, string label, Action onClick, string style = "dark", Sprite icon = null, string sub = null, int size = UiTheme.FS_H3, float radius = 14)
        {
            var b = new Btn();
            b.fill = panel(parent, "btn:" + label, Color.white, radius);
            b.rt = (RectTransform)b.fill.transform.parent;
            float x = 22;
            if (icon != null)
            {
                b.icon = image(b.fill.transform, "icon", Color.white, icon);
                b.icon.preserveAspect = true;
                float ih = Mathf.Min(44, size * 1.35f);
                b.icon.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(18, 0), new Vector2(ih, ih));
                x = 18 + ih + 12;
            }
            b.label = title(b.fill.transform, label, size, Color.white, sub != null ? TextAnchor.LowerLeft : TextAnchor.MiddleLeft, 2);
            if (sub != null)
            {
                b.label.rectTransform.fill(x, 0, 12, 0); b.label.rectTransform.anchorMin = new Vector2(0, 0.42f);
                b.sub = text(b.fill.transform, sub, UiTheme.FS_S, UiTheme.MUTED, TextAnchor.UpperLeft, null, FontStyle.Bold, "sub");
                b.sub.rectTransform.fill(x + 2, 0, 12, 0); b.sub.rectTransform.anchorMax = new Vector2(1, 0.42f);
            }
            else b.label.rectTransform.fill(x, 0, 12, 0);
            // the fill takes the touch; the whole button (shadow and edge too) squashes
            b.press = press(b.fill.gameObject, onClick);
            b.press.scaleTarget = b.rt;
            b.setStyle(style);
            return b;
        }

        // a small round icon button (header back arrow)
        public static Press iconButton(Transform parent, Sprite icon, Action onClick, float size = 54, string sound = "ui_back")
        {
            var f = panel(parent, "iconbtn", UiTheme.K2, size * 0.5f);
            ((RectTransform)f.transform.parent).sizeDelta = new Vector2(size, size);
            var ic = image(f.transform, "icon", Color.white, icon);
            ic.preserveAspect = true;
            ic.rectTransform.fill(size * 0.2f, size * 0.2f, size * 0.2f, size * 0.2f);
            var p = press(f.gameObject, onClick, sound);
            p.scaleTarget = f.transform.parent;
            return p;
        }

        // ------------------------------------------------------------------ controls
        public class SliderCtl { public Slider slider; public Text value; public Func<float, string> fmt; public void refresh(float v) { slider.SetValueWithoutNotify(v); if (value != null) value.text = fmt(v); } }

        public static SliderCtl slider(Transform parent, float min, float max, float step, float value, Func<float, string> fmt, Action<float> onChange)
        {
            var root = node("slider", parent);
            var ctl = new SliderCtl { fmt = fmt };
            var track = roundImage(root, "track", new Color(0, 0, 0, 0.55f), 8);
            track.rectTransform.anchorMin = new Vector2(0, 0.5f); track.rectTransform.anchorMax = new Vector2(1, 0.5f);
            track.rectTransform.offsetMin = new Vector2(0, -8); track.rectTransform.offsetMax = new Vector2(-96, 8);
            track.raycastTarget = true;
            var fillArea = node("fillArea", track.transform).fill(2, 2, 2, 2);
            var fillImg = roundImage(fillArea, "fill", UiTheme.A, 6);
            var handleArea = node("handleArea", track.transform).fill(12, 0, 12, 0);
            var knob = roundImage(handleArea, "knob", Color.white, 18, true);
            knob.rectTransform.sizeDelta = new Vector2(36, 20);   // the Slider stretches the handle over the track height (16): 16 + 20 = a 36 circle
            var ring0 = roundImage(knob.transform, "edge", UiTheme.K, 18, false, true);
            ring0.rectTransform.fill(-2, -2, -2, -2);
            var s = root.gameObject.AddComponent<Slider>();
            s.transition = Selectable.Transition.None;
            s.fillRect = fillImg.rectTransform; s.handleRect = knob.rectTransform; s.targetGraphic = knob;
            s.direction = Slider.Direction.LeftToRight;
            s.minValue = min; s.maxValue = max;
            s.navigation = new Navigation { mode = Navigation.Mode.None };
            s.SetValueWithoutNotify(value);
            ctl.slider = s;
            ctl.value = title(root, fmt(value), UiTheme.FS_L, Color.white, TextAnchor.MiddleRight, 1.6f);
            ctl.value.rectTransform.place(1, 0.5f, 1, 0.5f, Vector2.zero, new Vector2(90, 30));
            float lastSnd = 0;
            s.onValueChanged.AddListener(v =>
            {
                float q = step > 0 ? Mathf.Round(v / step) * step : v;
                q = Mathf.Clamp(q, min, max);
                if (Mathf.Abs(q - v) > 1e-5f) s.SetValueWithoutNotify(q);
                ctl.value.text = fmt(q);
                if (Time.unscaledTime - lastSnd > 0.06f) { lastSnd = Time.unscaledTime; G.audio?.play("ui_slider"); }
                onChange(q);
            });
            return ctl;
        }

        public class ToggleCtl
        {
            public RectTransform rt; public Image bg, knob; public Text label; public bool on; public Action<bool> onChange;
            public void refresh(bool v)
            {
                on = v;
                bg.color = v ? UiTheme.A : new Color(0, 0, 0, 0.55f);
                knob.rectTransform.anchoredPosition = new Vector2(v ? 96 - 22 : 22, 0);
                label.text = v ? "ON" : "OFF";
                label.color = v ? UiTheme.ink(UiTheme.A) : UiTheme.MUTED;
                label.alignment = v ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            }
        }

        public static ToggleCtl toggle(Transform parent, bool value, Action<bool> onChange)
        {
            var t = new ToggleCtl { onChange = onChange };
            t.rt = node("toggle", parent);
            t.bg = roundImage(t.rt, "bg", Color.black, 20, true);
            t.bg.rectTransform.place(1, 0.5f, 1, 0.5f, Vector2.zero, new Vector2(96, 40));
            t.label = text(t.bg.transform, "OFF", UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleRight, null, FontStyle.Bold);
            t.label.rectTransform.fill(12, 0, 12, 0);
            var kh = node("knobArea", t.bg.transform).place(0, 0.5f, 0, 0.5f, Vector2.zero, new Vector2(96, 40));
            t.knob = roundImage(kh, "knob", Color.white, 16);
            t.knob.rectTransform.place(0, 0.5f, 0.5f, 0.5f, new Vector2(22, 0), new Vector2(32, 32));
            press(t.bg.gameObject, () => { t.refresh(!t.on); t.onChange?.Invoke(t.on); }, "ui_toggle");
            t.refresh(value);
            return t;
        }

        // a segmented picker (ui.css .iw-seg): options (value, label); the selected pill takes the accent
        public class SegCtl
        {
            public RectTransform rt; public object value; public Action<object> onChange;
            public readonly System.Collections.Generic.List<(object v, Image bg, Text t)> items = new System.Collections.Generic.List<(object, Image, Text)>();
            public void refresh(object v)
            {
                value = v;
                foreach (var it in items)
                {
                    bool sel = Equals(it.v, v);
                    it.bg.color = sel ? UiTheme.A : new Color(1, 1, 1, 0.06f);
                    it.t.color = sel ? UiTheme.ink(UiTheme.A) : UiTheme.MUTED;
                }
            }
            public void cycle(int d)
            {
                int i = items.FindIndex(x => Equals(x.v, value));
                int n = items.Count;
                var nv = items[((i < 0 ? 0 : i) + d + n) % n].v;
                refresh(nv); onChange?.Invoke(nv);
            }
        }

        public static SegCtl seg(Transform parent, (object v, string label)[] options, object value, Action<object> onChange, float itemW = 96, float h = 40)
        {
            var c = new SegCtl { onChange = onChange };
            c.rt = node("seg", parent);
            var bg = roundImage(c.rt, "bg", new Color(0, 0, 0, 0.5f), h * 0.5f);
            float w = options.Length * itemW + 8;
            bg.rectTransform.place(1, 0.5f, 1, 0.5f, Vector2.zero, new Vector2(w, h));
            for (int i = 0; i < options.Length; i++)
            {
                var o = options[i];
                var pill = roundImage(bg.transform, "opt", Color.white, (h - 8) * 0.5f, true);
                pill.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(4 + i * itemW, 0), new Vector2(itemW - 2, h - 8));
                var t = text(pill.transform, o.label, UiTheme.FS_S, Color.white, TextAnchor.MiddleCenter, UiTheme.display);
                t.rectTransform.fill();
                var v = o.v;
                press(pill.gameObject, () => { if (Equals(c.value, v)) return; c.refresh(v); c.onChange?.Invoke(v); }, "ui_toggle");
                c.items.Add((v, pill, t));
            }
            c.refresh(value);
            return c;
        }

        // a vertical scroll list; returns the content rect (children laid out top-down with spacing)
        public static RectTransform scrollList(Transform parent, float spacing = 8, float padding = 6)
        {
            var view = node("scroll", parent);
            var vimg = view.gameObject.AddComponent<Image>(); vimg.color = new Color(1, 1, 1, 0.003f); vimg.raycastTarget = true;
            view.gameObject.AddComponent<RectMask2D>();
            var content = node("content", view);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var lg = content.gameObject.AddComponent<VerticalLayoutGroup>();
            lg.spacing = spacing; lg.padding = new RectOffset((int)padding, (int)padding, (int)padding, (int)padding);
            lg.childForceExpandHeight = false; lg.childControlHeight = true; lg.childControlWidth = true; lg.childForceExpandWidth = true;
            var fit = content.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var sr = view.gameObject.AddComponent<ScrollRect>();
            sr.content = content; sr.horizontal = false; sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Elastic; sr.scrollSensitivity = 30; sr.inertia = true; sr.decelerationRate = 0.12f;
            return content;
        }

        // a fixed-height row inside a layout group
        public static RectTransform row(Transform parent, float height, string name = "row")
        {
            var rt = node(name, parent);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = height; le.minHeight = height;
            return rt;
        }

        // a horizontal meter (loadout stat bars, XP)
        public static Image meter(Transform parent, float k, Color color, float h = 12)
        {
            var bg = roundImage(parent, "meter", new Color(0, 0, 0, 0.5f), h * 0.5f);
            var f = roundImage(bg.transform, "fill", color, h * 0.5f - 1);
            f.rectTransform.anchorMin = Vector2.zero; f.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(k), 1);
            f.rectTransform.offsetMin = new Vector2(2, 2); f.rectTransform.offsetMax = new Vector2(-2, -2);
            return f;
        }
        public static void setMeter(Image fill, float k) => fill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(k), 1);
    }
}
