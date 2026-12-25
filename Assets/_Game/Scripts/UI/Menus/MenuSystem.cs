// Port of src/ui/menus.js's shell (Task 14): the menu canvas over the attract backdrop, one screen at a time
// (title → main → mode → setup → loadout / settings / how-to / credits; pause and results over a match), the
// light pop-in between screens, the loading overlay, the Android back button (= Escape: back in menus, pause in a
// match) and the safe area (notches). Screens are built from code (UiKit) and cached; a palette change rebuilds them
// so the accent follows the team colours, as menus.setAccent does.
// Touch first: every control is a tap target ≥ 40 units on the 720-high canvas; there is no keyboard focus cursor.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Inkwave
{
    public abstract class MenuScreen
    {
        public MenuSystem M;
        public RectTransform root;
        public string id;
        public virtual string scrim => "left";   // "none" | "left" | "dim"
        public abstract void build();
        public virtual void onShow() { }
        public virtual void onHide() { }
        public virtual void tick(float dt) { }
        public virtual bool back() => false;      // true = handled here; false = MenuSystem's default (pop to parent)
        public virtual string parent => "main";

        // the screen header (menus.js _header): round back button, the big Titan One title over an ink splat, the sub line
        protected RectTransform header(string title, string sub, bool backBtn = true)
        {
            var h = UiKit.node("header", root).place(0, 1, 0, 1, new Vector2(0, 0), new Vector2(900, 130));
            float x = 40;
            if (backBtn)
            {
                var bp = UiKit.iconButton(h, UiIcons.glyph("back"), () => M.back());
                ((RectTransform)bp.transform.parent).place(0, 1, 0, 1, new Vector2(36, -34), new Vector2(56, 56));
                x = 112;
            }
            var splat = UiKit.image(h, "splat", UiTheme.A, UiIcons.glyph("splat"));
            splat.rectTransform.place(0, 1, 0.5f, 0.5f, new Vector2(x + 26, -58), new Vector2(110, 110));
            splat.rectTransform.localRotation = Quaternion.Euler(0, 0, 18);
            var t = UiKit.title(h, title, 58, Color.white, TextAnchor.MiddleLeft, 3f);
            t.rectTransform.place(0, 1, 0, 0.5f, new Vector2(x, -60), new Vector2(760, 76));
            if (sub != null)
            {
                var s = UiKit.text(h, sub, UiTheme.FS_M, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold, "sub");
                s.rectTransform.place(0, 1, 0, 0.5f, new Vector2(x + 2, -104), new Vector2(760, 26));
                var sh = s.gameObject.AddComponent<Shadow>(); sh.effectColor = new Color(0, 0, 0, 0.6f); sh.effectDistance = new Vector2(1.5f, -1.5f);
            }
            return h;
        }
    }

    public class MenuSystem : MonoBehaviour
    {
        public static MenuSystem instance;
        public Canvas canvas;
        CanvasScaler scaler;
        RectTransform safe, layer, overlay;
        Image scrimLeft, scrimDim;
        readonly Dictionary<string, MenuScreen> screens = new Dictionary<string, MenuScreen>();
        readonly Dictionary<string, Func<MenuScreen>> factories = new Dictionary<string, Func<MenuScreen>>();
        public string current;
        MenuScreen cur;
        public Action<string> onScreen;          // GameMain: music per screen, HUD visibility
        float popT = 1;
        CanvasGroup popGroup;
        Rect lastSafe; Vector2Int lastSize;
        // loading overlay
        RectTransform loadRoot; Image loadFill; Text loadLabel, loadPct, loadTip;
        // toast
        RectTransform toastRoot; Text toastText; float toastT;
        bool dirty;
        public int lastChangeFrame = -1;   // the frame a screen opened / closed (Back must not act twice in it)

        public static MenuSystem create()
        {
            var go = new GameObject("Menus");
            DontDestroyOnLoad(go);
            var m = go.AddComponent<MenuSystem>();
            m.build();
            return m;
        }

        public void register(string id, Func<MenuScreen> make) => factories[id] = make;

        void build()
        {
            instance = this;
            if (EventSystem.current == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
                DontDestroyOnLoad(es);
            }
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;   // over the HUD (10) and the touch layer (15)
            scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            gameObject.AddComponent<GraphicRaycaster>();
            var rt = (RectTransform)transform;
            // scrims over the 3D backdrop (ui.css .iw-scrim-left / the dim behind full panels)
            scrimDim = UiKit.image(rt, "scrim-dim", new Color(UiTheme.K.r, UiTheme.K.g, UiTheme.K.b, 0.55f));
            scrimDim.rectTransform.fill();
            scrimLeft = UiKit.image(rt, "scrim-left", new Color(UiTheme.K.r, UiTheme.K.g, UiTheme.K.b, 0.86f), UiKit.gradient);
            scrimLeft.rectTransform.anchorMin = Vector2.zero; scrimLeft.rectTransform.anchorMax = new Vector2(0.62f, 1);
            scrimLeft.rectTransform.offsetMin = scrimLeft.rectTransform.offsetMax = Vector2.zero;
            safe = UiKit.node("safe", rt);
            layer = UiKit.node("screens", safe);
            popGroup = layer.gameObject.AddComponent<CanvasGroup>();
            overlay = UiKit.node("overlay", rt);
            buildLoading();
            buildToast();
            setScrim("none");
            layoutSafe();
            UiTheme.onAccent += () => dirty = true;
        }

        void layoutSafe()
        {
            lastSafe = Screen.safeArea; lastSize = new Vector2Int(Screen.width, Screen.height);
            float aspect = Screen.width / (float)Mathf.Max(1, Screen.height);
            scaler.matchWidthOrHeight = aspect >= 16f / 9 - 0.01f ? 1 : 0;   // phones (16:9 … 21:9): match height; 4:3 tablets: width
            var sa = Screen.safeArea;
            safe.anchorMin = new Vector2(sa.xMin / Screen.width, sa.yMin / Screen.height);
            safe.anchorMax = new Vector2(sa.xMax / Screen.width, sa.yMax / Screen.height);
            safe.offsetMin = safe.offsetMax = Vector2.zero;
        }

        void setScrim(string kind)
        {
            scrimLeft.enabled = kind == "left";
            scrimDim.enabled = kind == "dim";
        }

        public bool visible => current != null;
        public MenuScreen screen(string id) => screens.TryGetValue(id, out var s) ? s : null;

        MenuScreen get(string id)
        {
            if (screens.TryGetValue(id, out var s) && s.root != null) return s;
            if (!factories.TryGetValue(id, out var make)) { Debug.LogWarning($"[menus] unknown screen {id}"); return null; }
            s = make();
            s.M = this; s.id = id;
            s.root = UiKit.node("screen:" + id, layer);
            s.build();
            s.root.gameObject.SetActive(false);
            screens[id] = s;
            return s;
        }

        // show(null) hides the menus (back to the game)
        public void show(string id)
        {
            lastChangeFrame = Time.frameCount;
            // a palette change waits for the next screen change: rebuild the cached screens now, with the new accent
            if (dirty) { dirty = false; if (cur != null) { cur.onHide(); cur.root.gameObject.SetActive(false); } cur = null; current = null; foreach (var sc in screens.Values) if (sc.root != null) Destroy(sc.root.gameObject); screens.Clear(); }
            if (cur != null) { cur.onHide(); cur.root.gameObject.SetActive(false); }
            cur = null; current = null;
            if (id == null) { setScrim("none"); onScreen?.Invoke(null); return; }
            var s = get(id);
            if (s == null) { setScrim("none"); onScreen?.Invoke(null); return; }
            cur = s; current = id;
            s.root.gameObject.SetActive(true);
            setScrim(s.scrim);
            s.onShow();
            popT = 0; popGroup.alpha = 0;
            onScreen?.Invoke(id);
        }

        public void back()
        {
            if (cur == null) return;
            if (cur.back()) return;
            G.audio?.play("ui_back");
            show(cur.parent);
        }

        // throw away every built screen (palette change, settings reset): the next show rebuilds with the new accent
        public void invalidate()
        {
            string keep = current;
            if (cur != null) { cur.onHide(); }
            foreach (var s in screens.Values) if (s.root != null) Destroy(s.root.gameObject);
            screens.Clear();
            cur = null; current = null;
            if (keep != null) show(keep);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (Screen.safeArea != lastSafe || Screen.width != lastSize.x || Screen.height != lastSize.y) layoutSafe();
            if (dirty && (cur == null || current == "title")) { dirty = false; invalidate(); }
            if (popT < 1)
            {
                popT = Mathf.Min(1, popT + dt / 0.2f);
                float e = 1 - Mathf.Pow(1 - popT, 3);
                popGroup.alpha = e;
                layer.anchoredPosition = new Vector2((1 - e) * 26, 0);
            }
            // Android back = Escape (Input System): back in the menus; the in-match case is GameMain's (pause)
            if (cur != null && !loadRoot.gameObject.activeSelf && Time.frameCount != lastChangeFrame && UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame) back();
            cur?.tick(dt);
            if (toastT > 0) { toastT -= dt; toastRoot.gameObject.SetActive(toastT > 0); var g = toastRoot.GetComponent<CanvasGroup>(); g.alpha = Mathf.Clamp01(toastT * 3); }
        }

        // ------------------------------------------------------------------ loading overlay (menus.js _scr_loading)
        static readonly string[] TIPS =
        {
            "Swim in your own ink to zip around and refill your tank.",
            "Hold SQUID to dive into your ink — you are nearly invisible while swimming.",
            "Enemy ink slows you down and chips away at your health. Paint over it!",
            "Swim up any wall you have inked to reach high ground.",
            "In Turf War only turf counts when time runs out. Splats just buy you space.",
            "Your special gauge fills as you ink. Tap SP when it glows!",
            "A Splat Bomb costs most of your tank — throw it where it claims the most turf.",
            "Chargers splat in one fully-charged shot. Keep moving and use cover.",
            "Rollers paint huge stripes. Flick the roller to splash foes at range.",
            "Low on ink? Dive in, refill, then push again.",
            "Tap MAP to open the big map and spot unpainted turf.",
        };

        void buildLoading()
        {
            loadRoot = UiKit.node("loading", overlay);
            var bg = UiKit.image(loadRoot, "bg", UiTheme.K2, null, true); bg.rectTransform.fill();
            var glowA = UiKit.image(loadRoot, "glowA", new Color(1, 1, 1, 0.16f), UiKit.gradient);
            glowA.rectTransform.fill(); glowA.rectTransform.anchorMax = new Vector2(0.55f, 1);
            var inner = UiKit.node("inner", loadRoot).place(0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(1280, 720));
            UiLogo.build(inner, new Vector2(0, 110), 1f);
            var bar = UiKit.panel(inner, "bar", new Color(0.04f, 0.03f, 0.06f, 1), 16, false, 3);
            ((RectTransform)bar.transform.parent).place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-20, -40), new Vector2(440, 34));
            loadFill = UiKit.roundImage(bar.transform, "fill", UiTheme.A, 12);
            loadFill.rectTransform.anchorMin = Vector2.zero; loadFill.rectTransform.anchorMax = new Vector2(0, 1);
            loadFill.rectTransform.offsetMin = new Vector2(4, 4); loadFill.rectTransform.offsetMax = new Vector2(-4, -4);
            loadPct = UiKit.title(inner, "0%", 26, Color.white, TextAnchor.MiddleLeft, 2);
            loadPct.rectTransform.place(0.5f, 0.5f, 0, 0.5f, new Vector2(214, -40), new Vector2(100, 34));
            loadLabel = UiKit.text(inner, "LOADING…", UiTheme.FS_S, UiTheme.MUTED, TextAnchor.MiddleCenter, UiTheme.display);
            loadLabel.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -90), new Vector2(600, 24));
            var tip = UiKit.panel(inner, "tip", new Color(1, 1, 1, 0.07f), 18, false, 0);
            ((RectTransform)tip.transform.parent).place(0.5f, 0, 0.5f, 0, new Vector2(0, 66), new Vector2(790, 50));
            var chip = UiKit.roundImage(tip.transform, "chip", UiTheme.B, 9);
            chip.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(14, 0), new Vector2(50, 28));
            var ct = UiKit.title(chip.transform, "TIP", UiTheme.FS_S, Color.white, TextAnchor.MiddleCenter, 1.2f); ct.rectTransform.fill();
            loadTip = UiKit.text(tip.transform, "", UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
            loadTip.rectTransform.fill(80, 0, 16, 0);
            var ver = UiKit.text(loadRoot, "v" + Config.VERSION, UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.LowerRight, null, FontStyle.Bold);
            ver.rectTransform.place(1, 0, 1, 0, new Vector2(-26, 18), new Vector2(200, 20));
            loadRoot.gameObject.SetActive(false);
        }

        public void showLoading(string label = "LOADING…")
        {
            loadRoot.gameObject.SetActive(true);
            loadRoot.SetAsLastSibling();
            loadTip.text = TIPS[UnityEngine.Random.Range(0, TIPS.Length)];
            loadFill.color = UiTheme.A;
            setLoading(0, label);
        }
        public void setLoading(float p, string label = null)
        {
            p = Mathf.Clamp01(p);
            loadFill.rectTransform.anchorMax = new Vector2(p, 1);
            loadPct.text = Mathf.RoundToInt(p * 100) + "%";
            if (label != null) loadLabel.text = label;
        }
        public void hideLoading() => loadRoot.gameObject.SetActive(false);
        public bool loading => loadRoot.gameObject.activeSelf;

        void buildToast()
        {
            toastRoot = UiKit.node("toast", overlay).place(0.5f, 1, 0.5f, 1, new Vector2(0, -24), new Vector2(560, 46));
            toastRoot.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            var bg = UiKit.panel(toastRoot, "bg", UiTheme.K2, 14);
            toastText = UiKit.text(bg.transform, "", UiTheme.FS_M, Color.white, TextAnchor.MiddleCenter, null, FontStyle.Bold);
            toastText.rectTransform.fill(12, 0, 12, 0);
            toastRoot.gameObject.SetActive(false);
        }
        public void toast(string text, float secs = 2.4f)
        {
            toastText.text = text; toastT = secs;
            toastRoot.gameObject.SetActive(true); toastRoot.SetAsLastSibling();
        }
    }

    // The game logo (ui-icons.js logoMarkup) rebuilt for Color Splash: two ink splats in the accent pair, the title word in
    // Titan One with the dark stroke, and the subtitle pill. No INKWAVE branding.
    public static class UiLogo
    {
        public static RectTransform build(Transform parent, Vector2 pos, float scale, string word = null, string sub = null)
        {
            // the 600 × 240 logo box of logoMarkup: splat B behind, splat A with its drops and drips (baked layers)
            var r = UiKit.node("logo", parent).place(0.5f, 0.5f, 0.5f, 0.5f, pos, new Vector2(600, 240));
            r.localScale = new Vector3(scale, scale, 1);
            var sb = UiKit.image(r, "splatB", UiTheme.B, UiIcons.load("Icons/logo_splatB"));
            sb.rectTransform.fill();
            var sa = UiKit.image(r, "splatA", UiTheme.A, UiIcons.load("Icons/logo_splatA"));
            sa.rectTransform.fill();
            var t = UiKit.title(r, word ?? Config.GAME_TITLE, 82, Color.white, TextAnchor.MiddleCenter, 4f);
            t.rectTransform.place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, 22), new Vector2(900, 110));
            var pill = UiKit.panel(r, "sub", UiTheme.B, 12, true, 3);
            ((RectTransform)pill.transform.parent).place(0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0, -50), new Vector2(220, 44));
            ((RectTransform)pill.transform.parent).localRotation = Quaternion.Euler(0, 0, 2);
            var st = UiKit.title(pill.transform, (sub ?? Config.GAME_SUBTITLE).ToUpperInvariant(), 26, UiTheme.ink(UiTheme.B), TextAnchor.MiddleCenter, 0);
            st.rectTransform.fill();
            return r;
        }
    }
}
