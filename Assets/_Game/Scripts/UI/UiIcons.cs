// Sprite lookup for the icons baked from src/ui/ui-icons.js (Tools/bake/pages/ui-art.js → Resources/UI): the
// weapon / sub / special icons are two layers (the base with its ink parts black, and a white ink mask drawn over it
// tinted with the team colour — the CSS `currentColor`), the one-colour GLYPHS are white and tinted by Image.color.
// Names follow the JS: weaponIcon(idOrKind) falls back to the shooter, specialIcon(id) to the slam. A missing sprite
// warns once and draws nothing (Review Focus 5).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public static class UiIcons
    {
        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();
        static readonly HashSet<string> warned = new HashSet<string>();

        public static Sprite load(string path)
        {
            if (cache.TryGetValue(path, out var s)) return s;
            var tex = Resources.Load<Texture2D>("UI/" + path);
            s = tex != null ? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect) : null;
            if (s == null && warned.Add(path)) Debug.LogWarning($"[ui] missing sprite {path}");
            cache[path] = s;
            return s;
        }

        public static Sprite glyph(string name) => load("Icons/glyph_" + name);
        public static Sprite stage(string id, string time) => load($"Stages/{id}-{(time == "dusk" ? "dusk" : "day")}");

        // ui-icons.js weaponIcon(idOrKind): the id first, then the weapon's kind, then the shooter
        public static string weaponKey(string id)
        {
            if (id != null && Resources.Load<Texture2D>("UI/Icons/weapon_" + id) != null) return id;
            if (id != null && Config.WEAPONS.TryGetValue(id, out var w) && Resources.Load<Texture2D>("UI/Icons/weapon_" + w.kind) != null) return w.kind;
            return "shooter";
        }
        public static string specialKey(string id) => id != null && Resources.Load<Texture2D>("UI/Icons/special_" + id) != null ? id : "slam";
        public static string subKey(string id) => id != null && Resources.Load<Texture2D>("UI/Icons/sub_" + id) != null ? id : "bomb";

        // a two-tone icon: base + tinted ink layer. set: "weapon" | "sub" | "special"
        public class TwoTone
        {
            public RectTransform rt; public Image baseImg, inkImg;
            public void set(string set, string key, Color ink)
            {
                baseImg.sprite = load($"Icons/{set}_{key}");
                inkImg.sprite = load($"Icons/{set}_{key}_ink");
                inkImg.enabled = inkImg.sprite != null;
                inkImg.color = ink;
                baseImg.enabled = baseImg.sprite != null;
            }
            public void tint(Color ink) => inkImg.color = ink;
        }

        public static TwoTone twoTone(Transform parent, string set, string key, Color ink)
        {
            var t = new TwoTone();
            t.rt = UiKit.node("icon:" + set, parent);
            t.baseImg = UiKit.image(t.rt, "base", Color.white); t.baseImg.preserveAspect = true; t.baseImg.rectTransform.fill();
            t.inkImg = UiKit.image(t.rt, "ink", ink); t.inkImg.preserveAspect = true; t.inkImg.rectTransform.fill();
            t.set(set, key, ink);
            return t;
        }

        public static TwoTone weapon(Transform parent, string weaponId, Color ink) => twoTone(parent, "weapon", weaponKey(weaponId), ink);
        public static TwoTone sub(Transform parent, string subId, Color ink) => twoTone(parent, "sub", subKey(subId), ink);
        public static TwoTone special(Transform parent, string specialId, Color ink) => twoTone(parent, "special", specialKey(specialId), ink);

        // a three-layer illustration (Tools/bake/pages/menu-art.js: the How to Play rule art): the base with its team-ink parts
        // black, then the team A and team B masks tinted with the current team colours
        public class Art
        {
            public RectTransform rt; public Image baseImg, aImg, bImg;
            public void tint(Color a, Color b) { if (aImg != null) aImg.color = a; if (bImg != null) bImg.color = b; }
        }
        public static Art art(Transform parent, string id, Color a, Color b)
        {
            var t = new Art { rt = UiKit.node("art:" + id, parent) };
            Image layer(string name, Sprite s, Color c) { if (s == null) return null; var im = UiKit.image(t.rt, name, c, s); im.preserveAspect = true; im.rectTransform.fill(); return im; }
            t.baseImg = layer("base", load("Icons/" + id), Color.white);
            t.aImg = layer("a", cache.ContainsKey("Icons/" + id + "_a") || Resources.Load<Texture2D>("UI/Icons/" + id + "_a") != null ? load("Icons/" + id + "_a") : null, a);
            t.bImg = layer("b", cache.ContainsKey("Icons/" + id + "_b") || Resources.Load<Texture2D>("UI/Icons/" + id + "_b") != null ? load("Icons/" + id + "_b") : null, b);
            return t;
        }
    }
}
