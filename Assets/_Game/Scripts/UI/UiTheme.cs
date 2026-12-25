// UI tokens (Task 12) from styles/ui.css :root and docs/CONTRACTS.md §"Fonts / UI tokens": the ink-dark palette, the
// accent pair (the current team palette, ui.css --a / --b), the two web fonts (decoded from the repo's WOFF2 by
// Tools/bake/woff2.mjs into Resources/UI/Fonts) and the type scale. Sizes are canvas units of the 720-high menu canvas
// (ui.css --u = 1/100 of the 16:9 viewport width ≈ 12.8 units there).
using UnityEngine;

namespace Inkwave
{
    public static class UiTheme
    {
        public static readonly Color K = Ctx.hex("#15121c");      // outline ink
        public static readonly Color K2 = Ctx.hex("#1f1a2c");
        public static readonly Color K3 = Ctx.hex("#2c2540");
        public static readonly Color MUTED = Ctx.hex("#c3bdd6");
        public static readonly Color HV = Ctx.hex("#e3ff2e");     // high-visibility yellow (NEW tags, ready pips)
        public static readonly Color PANEL = new Color(20 / 255f, 16 / 255f, 32 / 255f, 0.9f);   // --bg
        public static readonly Color ROW = new Color(1, 1, 1, 0.05f);
        public static readonly Color DANGER = Ctx.hex("#ff4d6a");
        public static readonly Color WHITE = Color.white;

        // the accent pair follows the team palette (main.js _applyAccent → menus.setAccent(a, b))
        public static Color A = Ctx.hex("#ff8a14"), B = Ctx.hex("#2f5bff");
        public static System.Action onAccent;
        public static void setAccent(Color a, Color b) { A = a; B = b; onAccent?.Invoke(); }
        public static Color ink(Color c) => (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) > 0.62f ? K : Color.white;   // text on an accent fill
        public static Color dark(Color c, float k = 0.72f) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        static Font _display, _body;
        // Titan One: chunky display face (headings, buttons); Rubik: UI text (the decoded file is the variable font's default
        // instance, weight 400 — bold UI text uses FontStyle.Bold)
        public static Font display => _display != null ? _display : (_display = Resources.Load<Font>("UI/Fonts/TitanOne-latin") ?? UiSprites.font);
        public static Font body => _body != null ? _body : (_body = Resources.Load<Font>("UI/Fonts/Rubik-latin") ?? UiSprites.font);

        // type scale (canvas units)
        public const int FS_XS = 13, FS_S = 15, FS_M = 18, FS_L = 22, FS_H3 = 28, FS_H2 = 40, FS_H1 = 64;
    }
}
