// The player's profile (Task 14; main.js this.profile + the menus' loadout / stage picks): name, level / XP, wins and
// matches played, the loadout (weapon, sub, special) and the last stage-select choices. Persisted as JSON in
// PlayerPrefs 'colorsplash.profile'. XP per match follows PROGRESSION (win / loss base + turf points + splats).
using UnityEngine;

namespace Inkwave
{
    public static partial class G
    {
        public static Profile profile;
    }

    [System.Serializable]
    public class Profile
    {
        public string name = "Player";
        public int level = 1, xp, wins, played;
        public string weapon = "shooter", sub = "", special = "";   // "" = the weapon's own sub / special
        public string lastMap = "tidewater", lastTime = "day", lastMode = "turf";
        public CharacterStyle.Style style = new CharacterStyle.Style();   // the Locker look (-1 fields derive from the name)

        const string KEY = "colorsplash.profile";

        public static Profile load()
        {
            var p = new Profile();
            var json = PlayerPrefs.GetString(KEY, "");
            if (!string.IsNullOrEmpty(json)) { try { JsonUtility.FromJsonOverwrite(json, p); } catch { p = new Profile(); } }
            if (!Config.WEAPONS.ContainsKey(p.weapon ?? "")) p.weapon = "shooter";
            if (Config.mapById(p.lastMap) == null) p.lastMap = "tidewater";
            if (p.lastTime != "dusk") p.lastTime = "day";
            if (p.level < 1) p.level = 1;
            if (p.style == null) p.style = new CharacterStyle.Style();
            return p;
        }

        public void save()
        {
            PlayerPrefs.SetString(KEY, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public WeaponDef weaponDef => Config.WEAPONS.TryGetValue(weapon ?? "", out var w) ? w : Config.WEAPONS["shooter"];
        public string subId => !string.IsNullOrEmpty(sub) && Config.SUBS.ContainsKey(sub) ? sub : weaponDef.sub;
        public string specialId => !string.IsNullOrEmpty(special) && Config.SPECIALS.ContainsKey(special) ? special : weaponDef.special;
        public int xpToNext => PROGRESSION.xpForLevel(level);

        public class XpGain { public int before, gained, levelBefore, levelAfter; public float turf; public int splats; public bool won; }

        // a finished match: XP (PROGRESSION), level-ups, wins / played
        public XpGain award(bool won, float turfPoints, int splats, int bonus = 0)
        {
            var g = new XpGain { before = xp, levelBefore = level, turf = turfPoints, splats = splats, won = won };
            g.gained = Mathf.RoundToInt((won ? PROGRESSION.xpWin : PROGRESSION.xpLose) + turfPoints * PROGRESSION.xpPerTurfPoint + splats * PROGRESSION.xpPerSplat) + bonus;
            xp += g.gained;
            while (xp >= xpToNext) { xp -= xpToNext; level++; }
            g.levelAfter = level;
            played++;
            if (won) wins++;
            save();
            return g;
        }
    }
}
