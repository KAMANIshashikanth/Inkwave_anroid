// menus.js _scr_locker (web-parity B): choose your squidkid — SQUIDKIDS (the named preset looks), HAIR (tentacle style +
// headgear), FACE (eyes, brows, skin) and OUTFIT. The kid stands on the showcase pedestal at the right (closer framing,
// drag to spin) and reacts to each change (Showcase.setStyle: a squash-pop / twirl, or a dive into the ink and back out
// for a preset / shuffle). The look is saved to the profile (G.profile.style) and worn in every match.
// Deviation: the option tiles are named chips and colour swatches, not rendered portraits (showcase.js portrait()).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class LockerScreen : MenuScreen
    {
        public static string returnTo = "main";
        public override string parent => returnTo;
        static readonly (string id, string label, string icon)[] TABS = { ("kids", "SQUIDKIDS", "users"), ("hair", "HAIR", "hair"), ("face", "FACE", "eye"), ("outfit", "OUTFIT", "shirt") };
        string tab = "kids";
        RectTransform body;
        readonly List<(string key, Image edge)> tabBtns = new List<(string, Image)>();
        readonly List<(System.Func<bool> on, Image edge)> chips = new List<(System.Func<bool>, Image)>();
        Text nameT, blurbT;

        static CharacterStyle.Style cur => G.profile.style ??= new CharacterStyle.Style();
        // the resolved look (fills the -1 fields from the name like the Character does)
        static CharacterStyle.Style resolved => CharacterStyle.resolveStyle(cur, hashName(G.profile.name ?? "Player"));
        static uint hashName(string s) { uint x = 2166136261; foreach (char c in s.ToLowerInvariant()) { x ^= c; x *= 16777619; } return x; }

        public override void build()
        {
            header("LOCKER", "Choose your squidkid — tentacles, headgear, eyes, skin and outfit");
            for (int i = 0; i < TABS.Length; i++)
            {
                var tb = TABS[i]; string key = tb.id;
                var edge = UiKit.roundImage(root, "tab:" + key, UiTheme.K2, 14, true);
                edge.rectTransform.place(0, 1, 0, 1, new Vector2(44 + i * 176, -140), new Vector2(168, 52));
                var ic = UiKit.image(edge.transform, "i", Color.white, UiIcons.glyph(tb.icon)); ic.preserveAspect = true; ic.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(12, 0), new Vector2(26, 26));
                var t = UiKit.title(edge.transform, tb.label, UiTheme.FS_M, Color.white, TextAnchor.MiddleLeft, 1.4f); t.rectTransform.fill(44, 0, 6, 0);
                UiKit.press(edge.gameObject, () => { tab = key; refresh(); }, "ui_toggle").scaleTarget = edge.transform;
                tabBtns.Add((key, edge));
            }
            body = UiKit.node("body", root).place(0, 1, 0, 1, new Vector2(44, -206), new Vector2(700, 420));
            var shuffle = UiKit.button(root, "SHUFFLE", () => apply(CharacterStyle.randomStyle(() => Random.value), "random"), "dark", UiIcons.glyph("dice"), null, 20, 12);
            shuffle.rt.place(0, 0, 0, 0, new Vector2(44, 24), new Vector2(200, 52));
            var done = UiKit.button(root, "DONE", () => M.show(returnTo), "accent", UiIcons.glyph("check"), null, 24, 14);
            done.rt.place(0, 0, 0, 0, new Vector2(258, 24), new Vector2(200, 52));
            nameT = UiKit.title(root, "", 30, Color.white, TextAnchor.MiddleCenter, 2.2f);
            nameT.rectTransform.place(1, 0, 0.5f, 0, new Vector2(-230, 64), new Vector2(420, 40));
            blurbT = UiKit.text(root, "", UiTheme.FS_S, UiTheme.MUTED, TextAnchor.UpperCenter, null, FontStyle.Bold);
            blurbT.rectTransform.place(1, 0, 0.5f, 1, new Vector2(-230, 60), new Vector2(420, 44));
        }

        public override void onShow()
        {
            var sc = Showcase.ensure();
            sc.focus = new Vector2(1 - 230f / Mathf.Max(1, root.rect.width), 0.52f);
            sc.showLocker(cur, UiTheme.A, G.profile.weapon);
            refresh();
        }
        public override void onHide() { }

        void apply(CharacterStyle.Style st, string cause)
        {
            G.profile.style = st.Clone();
            G.profile.save();
            Showcase.I?.setStyle(st, cause);
            G.audio?.play(cause == "preset" || cause == "random" ? "ui_confirm" : "ui_toggle", new AudioOpts { volume = 0.6f });
            paintChips();
            caption(null);
        }

        void caption(CharacterStyle.Preset p)
        {
            if (p == null) foreach (var q in CharacterStyle.PRESETS) if (same(q.style, resolved)) { p = q; break; }
            nameT.text = p != null ? p.name.ToUpperInvariant() : (G.profile.name ?? "Player").ToUpperInvariant();
            blurbT.text = p != null ? p.blurb : "Your own look";
        }
        static bool same(CharacterStyle.Style a, CharacterStyle.Style b) => a.hair == b.hair && a.skin == b.skin && a.outfit == b.outfit && a.eyes == b.eyes && a.hat == b.hat && a.brows == b.brows;

        void refresh()
        {
            foreach (var (key, edge) in tabBtns) edge.color = key == tab ? UiTheme.A : UiTheme.K2;
            foreach (Transform c in body) Object.Destroy(c.gameObject);
            chips.Clear();
            float y = 0;
            void section(string title) { var t = UiKit.text(body, title, UiTheme.FS_S, UiTheme.MUTED, TextAnchor.MiddleLeft, UiTheme.display); t.rectTransform.place(0, 1, 0, 1, new Vector2(4, -y), new Vector2(400, 22)); y += 28; }
            // a row of chips: names (or colour swatches), wrapping at the body width
            void chipsRow(int n, System.Func<int, string> label, System.Func<int, Color?> swatch, System.Func<int, bool> on, System.Action<int> pick, float w = 128)
            {
                float x = 0;
                for (int i = 0; i < n; i++)
                {
                    if (x + w > 700) { x = 0; y += 56; }
                    int k = i;
                    var edge = UiKit.roundImage(body, "chip", UiTheme.K, 12, true);
                    edge.rectTransform.place(0, 1, 0, 1, new Vector2(x, -y), new Vector2(w - 8, 48));
                    var fill = UiKit.roundImage(edge.transform, "f", UiTheme.K2, 10); fill.rectTransform.fill(3, 3, 3, 3);
                    var sw = swatch?.Invoke(i);
                    if (sw != null) { var d = UiKit.image(fill.transform, "sw", sw.Value, UiSprites.disc); d.rectTransform.place(0, 0.5f, 0, 0.5f, new Vector2(8, 0), new Vector2(28, 28)); }
                    var t = UiKit.text(fill.transform, label(i), UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, null, FontStyle.Bold);
                    t.rectTransform.fill(sw != null ? 42 : 12, 0, 6, 0); t.resizeTextForBestFit = true; t.resizeTextMinSize = 10; t.resizeTextMaxSize = UiTheme.FS_S;
                    UiKit.press(edge.gameObject, () => pick(k), null).scaleTarget = edge.transform;
                    chips.Add((() => on(k), edge));
                    x += w;
                }
                y += 64;
            }
            var R = resolved;
            switch (tab)
            {
                case "kids":
                    section("SQUIDKIDS");
                    chipsRow(CharacterStyle.PRESETS.Length, i => CharacterStyle.PRESETS[i].name, null, i => same(CharacterStyle.PRESETS[i].style, resolved),
                        i => { apply(CharacterStyle.PRESETS[i].style, "preset"); caption(CharacterStyle.PRESETS[i]); }, 140);
                    break;
                case "hair":
                    section("TENTACLES");
                    chipsRow(CharacterStyle.HAIR_STYLES, i => CharacterStyle.HAIR_STYLE_NAMES[i], null, i => resolved.hair == i, i => { var s = resolved.Clone(); s.hair = i; apply(s, "hair"); });
                    section("HEADGEAR");
                    chipsRow(CharacterStyle.HATS.Length, i => CharacterStyle.HAT_NAMES[i], null, i => resolved.hat == i, i => { var s = resolved.Clone(); s.hat = i; apply(s, "hair"); }, 150);
                    break;
                case "face":
                    section("EYES");
                    chipsRow(CharacterStyle.IRIS.Length, i => CharacterStyle.IRIS_NAMES[i], i => Ctx.hex(CharacterStyle.IRIS[i][0]), i => resolved.eyes == i, i => { var s = resolved.Clone(); s.eyes = i; apply(s, "eyes"); });
                    section("BROWS");
                    chipsRow(CharacterStyle.BROWS.Length, i => CharacterStyle.BROW_NAMES[i], null, i => resolved.brows == i, i => { var s = resolved.Clone(); s.brows = i; apply(s, "eyes"); }, 150);
                    section("SKIN");
                    chipsRow(CharacterStyle.SKIN_TONES.Length, i => CharacterStyle.SKIN_NAMES[i], i => Ctx.hex(CharacterStyle.SKIN_TONES[i]), i => resolved.skin == i, i => { var s = resolved.Clone(); s.skin = i; apply(s, "skin"); });
                    break;
                default:
                    section("OUTFIT");
                    chipsRow(CharacterStyle.OUTFITS.Length, i => CharacterStyle.OUTFIT_NAMES[i], null, i => resolved.outfit == i, i => { var s = resolved.Clone(); s.outfit = i; apply(s, "outfit"); }, 174);
                    break;
            }
            paintChips();
            caption(null);
        }
        void paintChips() { foreach (var (on, edge) in chips) edge.color = on() ? UiTheme.A : UiTheme.K; }
        public override bool back() { M.show(returnTo); return true; }
    }
}
