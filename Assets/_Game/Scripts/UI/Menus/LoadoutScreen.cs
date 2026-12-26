// menus.js _scr_loadout (Task 14): the weapon grid in WEAPON_ORDER, the detail card (class, name, blurb, the five
// stat bars) and the sub / special pickers (◀ ▶ through SUB_ORDER / SPECIAL_ORDER; "" keeps the weapon's own), plus
// PRACTICE (try the loadout solo on the last stage). The squidkid showcase pedestal is Task 15; until then the big
// weapon icon stands on the right.
using UnityEngine;
using UnityEngine.UI;

namespace Inkwave
{
    public class LoadoutScreen : MenuScreen
    {
        public static string returnTo = "main";
        public override string parent => returnTo;
        readonly System.Collections.Generic.List<(string id, Image edge, Image fill)> tiles = new System.Collections.Generic.List<(string, Image, Image)>();
        Text dClass, dName, dBlurb, subName, subText, spName, spText, spCost, bigName;
        readonly Image[] statFill = new Image[5];
        readonly Text[] statVal = new Text[5];
        UiIcons.TwoTone subIcon, spIcon, bigIcon;
        Image standDisc;   // (the weapon icon stand: hidden while the showcase pedestal shows the kid)

        static readonly (string key, string label, string icon)[] STATS =
            { ("range", "RANGE", "target"), ("damage", "DAMAGE", "bolt"), ("rate", "FIRE RATE", "clock"), ("mobility", "MOBILITY", "feather"), ("paint", "INK COVERAGE", "drop") };

        public override void build()
        {
            header("LOADOUT", "Pick your weapon, sub and special");
            var cap = UiKit.text(root, "WEAPON", UiTheme.FS_S, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
            cap.rectTransform.place(0, 1, 0, 0.5f, new Vector2(52, -146), new Vector2(200, 22));
            var ids = Config.WEAPON_ORDER;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                if (!Config.WEAPONS.TryGetValue(id, out var w)) continue;
                int col = i % 6, rowI = i / 6;
                var edge = UiKit.roundImage(root, "w:" + id, UiTheme.K, 16, true);
                edge.rectTransform.place(0, 1, 0, 1, new Vector2(44 + col * 122, -162 - rowI * 118), new Vector2(116, 112));
                var fill = UiKit.roundImage(edge.transform, "fill", UiTheme.K2, 13);
                fill.rectTransform.fill(3, 3, 3, 3);
                var ih = UiKit.node("ic", fill.transform).place(0.5f, 1, 0.5f, 1, new Vector2(0, -4), new Vector2(64, 64));
                var ic = UiIcons.weapon(ih, id, UiTheme.A); ic.rt.fill();
                var n = UiKit.title(fill.transform, w.name, UiTheme.FS_S, Color.white, TextAnchor.MiddleCenter, 1.4f);
                n.horizontalOverflow = HorizontalWrapMode.Wrap; n.verticalOverflow = VerticalWrapMode.Truncate; n.resizeTextForBestFit = true; n.resizeTextMinSize = 10; n.resizeTextMaxSize = UiTheme.FS_S;
                n.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 20), new Vector2(108, 20));
                var k = UiKit.text(fill.transform, (w.@class ?? w.kind).ToUpperInvariant(), 10, UiTheme.MUTED, TextAnchor.MiddleCenter, UiTheme.display);
                k.rectTransform.place(0.5f, 0, 0.5f, 0, new Vector2(0, 5), new Vector2(108, 14));
                UiKit.press(edge.gameObject, () => pick(id), "ui_toggle").scaleTarget = edge.transform;
                tiles.Add((id, edge, fill));
            }

            // ---- detail card
            var d = UiKit.panel(root, "detail", UiTheme.PANEL, 18);
            var drt = (RectTransform)d.transform.parent;
            drt.anchorMin = new Vector2(0, 0); drt.anchorMax = new Vector2(0, 0); drt.pivot = new Vector2(0, 0);
            drt.anchoredPosition = new Vector2(44, 24); drt.sizeDelta = new Vector2(728, 300);
            dClass = UiKit.text(d.transform, "", UiTheme.FS_XS, UiTheme.A, TextAnchor.MiddleLeft, UiTheme.display);
            dClass.rectTransform.place(0, 1, 0, 0.5f, new Vector2(20, -20), new Vector2(300, 18));
            dName = UiKit.title(d.transform, "", 36, Color.white, TextAnchor.MiddleLeft, 2.2f);
            dName.rectTransform.place(0, 1, 0, 0.5f, new Vector2(20, -50), new Vector2(380, 44));
            dBlurb = UiKit.text(d.transform, "", UiTheme.FS_S, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
            dBlurb.rectTransform.place(0, 1, 0, 1, new Vector2(20, -76), new Vector2(340, 44));
            for (int i = 0; i < STATS.Length; i++)
            {
                float y = -138 - i * 32;
                var si = UiKit.image(d.transform, "si", UiTheme.A, UiIcons.glyph(STATS[i].icon)); si.preserveAspect = true;
                si.rectTransform.place(0, 1, 0, 0.5f, new Vector2(20, y), new Vector2(18, 18));
                var sl = UiKit.text(d.transform, STATS[i].label, UiTheme.FS_XS, Color.white, TextAnchor.MiddleLeft, UiTheme.display);
                sl.rectTransform.place(0, 1, 0, 0.5f, new Vector2(44, y), new Vector2(120, 18));
                var mh = UiKit.node("m", d.transform).place(0, 1, 0, 0.5f, new Vector2(160, y), new Vector2(150, 14));
                statFill[i] = UiKit.meter(mh, 0.5f, UiTheme.A, 14);
                ((RectTransform)statFill[i].transform.parent).fill();
                statVal[i] = UiKit.title(d.transform, "", UiTheme.FS_M, Color.white, TextAnchor.MiddleRight, 1.2f);
                statVal[i].rectTransform.place(0, 1, 1, 0.5f, new Vector2(360, y), new Vector2(40, 22));
            }
            pickerCard(d.transform, new Vector2(392, -20), "SUB", "sub", out subIcon, out subName, out subText, out _, (dir) => cycle(ref G.profile.sub, Config.SUB_ORDER, G.profile.weaponDef.sub, dir));
            pickerCard(d.transform, new Vector2(392, -158), "SPECIAL", "special", out spIcon, out spName, out spText, out spCost, (dir) => cycle(ref G.profile.special, Config.SPECIAL_ORDER, G.profile.weaponDef.special, dir));

            // ---- showcase stand-in + practice
            var pr = UiKit.button(root, "PRACTICE", practice, "accent", UiIcons.glyph("play"), "Try this loadout solo", 34, 16);
            pr.rt.place(1, 1, 1, 1, new Vector2(-40, -36), new Vector2(380, 92));
            pr.press.sound = "ui_confirm";
            var disc = standDisc = UiKit.roundImage(root, "stand", new Color(1, 1, 1, 0.06f), 150);
            disc.rectTransform.place(1, 0.5f, 0.5f, 0.5f, new Vector2(-230, -40), new Vector2(300, 300));
            var bh = UiKit.node("big", disc.transform).fill(30, 30, 30, 30);
            bigIcon = UiIcons.weapon(bh, "shooter", UiTheme.A); bigIcon.rt.fill();
            bigName = UiKit.title(root, "", 30, Color.white, TextAnchor.MiddleCenter, 2.2f);
            bigName.rectTransform.place(1, 0, 0.5f, 0, new Vector2(-230, 70), new Vector2(400, 40));
        }

        void pickerCard(Transform parent, Vector2 pos, string label, string set, out UiIcons.TwoTone icon, out Text name, out Text text, out Text cost, System.Action<int> onCycle)
        {
            var c = UiKit.roundImage(parent, "pick:" + set, new Color(1, 1, 1, 0.06f), 14);
            c.rectTransform.place(0, 1, 0, 1, pos, new Vector2(318, 126));
            var ih = UiKit.roundImage(c.transform, "icbg", UiTheme.K, 12);
            ih.rectTransform.place(0, 1, 0, 1, new Vector2(12, -12), new Vector2(56, 56));
            icon = UiIcons.twoTone(ih.transform, set, set == "sub" ? "bomb" : "slam", UiTheme.A); icon.rt.fill(4, 4, 4, 4);
            var l = UiKit.text(c.transform, label, UiTheme.FS_XS, UiTheme.MUTED, TextAnchor.MiddleLeft, UiTheme.display);
            l.rectTransform.place(0, 1, 0, 0.5f, new Vector2(80, -18), new Vector2(120, 18));
            name = UiKit.title(c.transform, "", 22, Color.white, TextAnchor.MiddleLeft, 1.6f);
            name.rectTransform.place(0, 1, 0, 0.5f, new Vector2(80, -44), new Vector2(160, 30));
            name.horizontalOverflow = HorizontalWrapMode.Wrap; name.verticalOverflow = VerticalWrapMode.Truncate; name.resizeTextForBestFit = true; name.resizeTextMinSize = 12; name.resizeTextMaxSize = 22;
            cost = UiKit.text(c.transform, "", UiTheme.FS_XS, UiTheme.HV, TextAnchor.MiddleLeft, UiTheme.display);
            cost.rectTransform.place(0, 1, 0, 0.5f, new Vector2(170, -18), new Vector2(80, 18));
            text = UiKit.text(c.transform, "", 12, Color.white, TextAnchor.UpperLeft, null, FontStyle.Bold);
            text.rectTransform.place(0, 1, 0, 1, new Vector2(12, -74), new Vector2(296, 48));
            for (int k = 0; k < 2; k++)
            {
                int dir = k == 0 ? -1 : 1;
                var b = UiKit.roundImage(c.transform, k == 0 ? "prev" : "next", UiTheme.K, 14, true);
                b.rectTransform.place(1, 1, 1, 1, new Vector2(k == 0 ? -50 : -10, -12), new Vector2(36, 36));
                var g = UiKit.image(b.transform, "g", Color.white, UiIcons.glyph(k == 0 ? "back" : "next")); g.preserveAspect = true; g.rectTransform.fill(8, 8, 8, 8);
                UiKit.press(b.gameObject, () => onCycle(dir), "ui_toggle").scaleTarget = b.transform;
            }
        }

        // ◀ ▶ through the order list; the weapon's own pick is stored as "" (follows the weapon when it changes)
        void cycle(ref string field, string[] order, string own, int dir)
        {
            string curId = string.IsNullOrEmpty(field) ? own : field;
            int i = System.Array.IndexOf(order, curId);
            int n = order.Length;
            string next = order[((i < 0 ? 0 : i) + dir + n) % n];
            field = next == own ? "" : next;
            G.profile.save();
            refresh();
        }

        void pick(string id)
        {
            if (G.profile.weapon == id) return;
            G.profile.weapon = id;
            G.profile.save();
            refresh();
            Showcase.I?.showLoadout(id, UiTheme.A, G.profile.style);   // the kid hops and twirls into the new weapon
        }

        void practice()
        {
            GameMain.instance.startMatch(new MatchSetup { mode = "practice", map = G.profile.lastMap, time = G.profile.lastTime, difficulty = G.settings.difficulty, duration = 0 });
        }

        void refresh()
        {
            var p = G.profile; var w = p.weaponDef;
            foreach (var t in tiles)
            {
                bool sel = t.id == w.id;
                t.edge.color = sel ? UiTheme.A : UiTheme.K;
                t.fill.color = sel ? UiTheme.K3 : UiTheme.K2;
            }
            dClass.text = (w.@class ?? w.kind).ToUpperInvariant();
            dName.text = w.name;
            dBlurb.text = w.blurb;
            float[] sv = { w.stats.range, w.stats.damage, w.stats.rate, w.stats.mobility, w.stats.paint };
            for (int i = 0; i < 5; i++) { UiKit.setMeter(statFill[i], sv[i]); statVal[i].text = Mathf.RoundToInt(sv[i] * 100).ToString(); }
            if (Config.SUBS.TryGetValue(p.subId, out var sd)) { subName.text = sd.name; subText.text = sd.blurb; }
            subIcon.set("sub", UiIcons.subKey(p.subId), UiTheme.A);
            if (Config.SPECIALS.TryGetValue(p.specialId, out var spd)) { spName.text = spd.name; spText.text = spd.blurb; }
            spCost.text = $"{w.specialCost:0}p";
            spIcon.set("special", UiIcons.specialKey(p.specialId), UiTheme.A);
            bigIcon.set("weapon", UiIcons.weaponKey(w.id), UiTheme.A);
            bigName.text = w.name;
        }

        public override void onShow()
        {
            refresh();
            // the squidkid on the showcase pedestal in the free right-hand area (main.js _onScreen('loadout') → showLoadout)
            var sc = Showcase.ensure();
            sc.focus = new Vector2(1 - 230f / Mathf.Max(1, root.rect.width), 0.5f);
            sc.showLoadout(G.profile.weapon, UiTheme.A, G.profile.style);
            standDisc.gameObject.SetActive(false);
        }
    }
}
