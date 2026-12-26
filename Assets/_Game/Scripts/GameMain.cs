// Port of src/main.js — boot, stage build, main loop and game-flow orchestration: menus ⇄ attract mode ⇄ matches ⇄
// results (Task 14). The game boots into the title screen over an attract match (bots inking the stage while the camera
// orbits), the stage select starts a Turf War or a practice round, the pause menu and the results screen sit over the
// match, and the profile collects XP. Smoke runs (-smoketest) skip the menus and play straight away, as before.
// Audio (Task 11): main.js's event → sound wiring, the music per screen / match phase, and the harbour ambience.
using System.Collections;
using System.Collections.Generic;
using Inkwave.World;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class GameMain : MonoBehaviour
    {
        public static GameMain instance;
        public Camera cam;
        FxHooks fxHooks;
        ScreenFx screenFx;
        SwimWake swimWake;
        public Light sun;
        public TouchControls touch;
        public Hud hud;
        public LevelView levelView;
        public TeamPalette palette;
        public MenuSystem menus;
        public float fps;
        float fpsAcc; int fpsN;
        readonly List<System.Action> unsubs = new List<System.Action>();

        // command line / smoke-test overrides
        public static bool autopilot;
        public static float matchSeconds;
        public static string startWeapon;   // the local player's main weapon (smoke tests: -smoketest-weapon)
        public static string startSub;      // … and sub (-smoketest-sub; default: the weapon's own)
        public static bool rotateInAutopilot;   // -smoketest-rotate: smoke runs exercise the stage rotation (teardown + rebuild)
        public static bool noScreenFx, noWake;   // -smoketest-screenfx off / -smoketest-wake off (A/B frame-rate runs)
        public static bool smokeMapHold;     // -smoketest-maphold: the smoke holds the map open (the autopilot has no controller)
        public static bool noFx;            // -smoketest-fx off: the stub Fx (no particles, no hooks) for A/B frame-rate runs
        public static float scaleOverride;    // -smoketest-scale f: the render scale instead of the tier's (A/B: fragment-bound?)
        public static int msaaOverride = -1;  // -smoketest-msaa n: MSAA samples instead of the tier's
        public static bool noBloom;         // -smoketest-bloom off: the tier keeps its bloom setting but the pass is skipped (A/B frame-rate runs)
        public static bool randomRoster;    // -smoketest-roster random: every bot gets a random weapon / sub / special
        public static int rosterSeed;       // the roster's RNG seed (logged in summary.txt so a run can be replayed)
        public static string startSpecial;  // the local player's special (-smoketest-special; default: the weapon's own)
        public static string autopilotMode;      // the autopilot match's rules when they differ from the stage variant (-smoketest-mode boss)
        public static string stageMode = "turf";   // the layout variant built: 'turf' | 'zones' (Zone Control)
        public static string stageTime = "day";   // 'day' | 'dusk' (MAPS[].times → the environment theme; -smoketest-time)
        public static string startMap = "tidewater";   // the stage (Config.MAPS id; -smoketest-map, else the stage select)
        public static bool menuWalk;        // -menuwalk (Dev/MenuWalk.cs): boot into the menus even in a batch run
        public GameObject stageDressing;
        public MatchSetup lastSetup;
        bool stageBuilt, directPlay;
        string musicTrack;
        float resultsT = -1;

        void Awake()
        {
            instance = this;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            // the game runs its own physics (physics.js port): Unity's 3D / 2D engines have nothing to simulate, and no script
            // uses FixedUpdate — stop stepping them and run the fixed loop rarely
            UnityEngine.Physics.simulationMode = SimulationMode.Script;
            Physics2D.simulationMode = SimulationMode2D.Script;
            Time.fixedDeltaTime = 0.1f;
            G.settings = defaultSettings ? new Settings() : Settings.load();
            if (forceTouch) { G.settings.touchControls = "on"; G.settings.leftHanded = forceLeftHanded; }
            G.profile = Profile.load();
            G.input = new InputState();
            bool touchMode = TouchControls.shouldUseTouch(G.settings);
            touchDefaults(touchMode);
            G.quality = Config.rendererQuality(G.settings, touchMode);
            G.input.setTouchMode(touchMode);
            touch = new TouchControls(G.input);
            touch.mount();
            G.input.onPause = () => pauseMatch();
            var fxs = noFx ? null : new FxSystem(G.quality);   // fx.js (+ fxHooks.js below, once the camera is known)
            G.fx = fxs ?? new Fx();
            G.audio = new AudioSystem();
            Kits.init();   // kits/index.js: the kit weapons register themselves
            SpecialSystem.init();
            if (cam == null) cam = Camera.main;
            if (fxs != null) { fxs.cam = cam; fxHooks = new FxHooks(fxs); if (!noScreenFx) screenFx = new ScreenFx { cam = cam }; }
            if (!noWake) swimWake = new SwimWake();
            if (cam != null && cam.GetComponent<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
            applyRenderQuality(touchMode);
            applyFrameCap();
            PsoWarmup.begin();   // Vulkan pipelines from the shipped traces, built on job threads behind the title screen
            // dev trace (editor / development builds): the local player's special lifecycle in the log, so a press that never
            // reaches the game can be told apart from a special that starts but shows nothing
            if (Debug.isDebugBuild)
            {
                on("special:ready", e => { if (e.actor == G.match?.local) Debug.Log("[Inkwave] special ready (press F / Q / SP)"); });
                on("special:start", e => { if (e.actor == G.match?.local) Debug.Log($"[Inkwave] special start: {e.id}"); });
                on("special:end", e => { if (e.actor == G.match?.local) Debug.Log($"[Inkwave] special end: {e.id} ({e.reason})"); });
            }
            bindAudioEvents();
        }

        // touch devices default to the low tier for its memory footprint (small atlas, small shadow map), and to no
        // shadows — each default only while the player has not picked one themselves
        static void touchDefaults(bool touchMode)
        {
            if (touchMode && !G.settings.qualityChosen) G.settings.quality = "low";
            if (touchMode && !G.settings.shadowsChosen) G.settings.shadows = false;
            if (touchMode && !G.settings.fpsCapChosen) G.settings.fpsCap = -1;   // auto: 60 while cool, a steady 30 when hot
        }

        void applyRenderQuality(bool touchMode)
        {
            var q = G.quality;
            // pixelRatio caps the density against a CSS pixel; on a phone that is the render scale against the panel
            float dpr = Screen.dpi > 0 ? Screen.dpi / 160f : 1;
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = touchMode ? Mathf.Clamp(q.pixelRatio / Mathf.Max(1, dpr), 0.5f, 1f) : 1f;
                urp.msaaSampleCount = q.msaa >= 4 ? 4 : q.msaa >= 2 ? 2 : 1;
                if (scaleOverride > 0) urp.renderScale = scaleOverride;
                if (msaaOverride >= 0) urp.msaaSampleCount = msaaOverride >= 4 ? 4 : msaaOverride >= 2 ? 2 : 1;
                urp.shadowDistance = 60;
                // environment.js _fitShadow: ONE sun shadow map over the arena at the tier's size (not URP's 4 cascades,
                // which redraw the whole-stage dressing meshes four times)
                urp.shadowCascadeCount = 1;
                urp.mainLightShadowmapResolution = q.shadowSize;
            }
        }

        // settings.fpsCap: -1 = auto (Core/FramePacer), 0 = match the display (main.js: requestAnimationFrame pacing), else 60 / 30
        public static int forceFps;   // -smoketest-fps auto|30|60 (-1 = auto): overrides the setting in autopilot runs
        public static bool forceTouch, forceLeftHanded;   // smoke: -smoketest-touch on / -smoketest-lefthanded
        public static bool defaultSettings;   // smoke runs: the default settings, not the phone's saved ones (comparable numbers)
        int baseFps = 60;
        // the frame-rate target for this frame: the setting / pacer, and at most 30 on a phone while a menu covers the
        // game (the attract match behind the title needs no 60 fps; half the frames = half the heat and battery there)
        void refreshFrameRate()
        {
            int want = pacerOn ? pacer.target : baseFps;
            var m = G.match;
            if (!autopilot && G.input != null && G.input.touch.active && menus != null && menus.visible && (m == null || m.attract || m.paused || G.mode != "match"))
                want = Mathf.Min(want, 30);
            if (Application.targetFrameRate != want) Application.targetFrameRate = want;
        }
        public readonly FramePacer pacer = new FramePacer();
        bool pacerOn => forceFps < 0 || (forceFps == 0 && !autopilot && G.settings.fpsCap < 0);
        void applyFrameCap()
        {
            if (pacerOn) { Application.targetFrameRate = pacer.target; return; }
            if (forceFps > 0) { Application.targetFrameRate = baseFps = forceFps; return; }
            int cap = G.settings.fpsCap;
            if (cap <= 0)
            {
                int hz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
                cap = hz >= 30 ? hz : 60;
            }
            Application.targetFrameRate = baseFps = autopilot ? 60 : cap;
        }

        // A setting changed in the menus (key, or null after RESET TO DEFAULTS): apply what can change live; quality, AO,
        // bloom and the paint atlas size follow on the next stage load, as in the web build.
        public void applySettings(string key)
        {
            var s = G.settings;
            bool touchMode = TouchControls.shouldUseTouch(s);
            if (key == null || key == "touchControls" || key == "quality" || key == "shadows")
            {
                touchDefaults(touchMode);
                G.input.setTouchMode(touchMode);
                G.quality = Config.rendererQuality(s, touchMode);
                applyRenderQuality(touchMode);
                if (sun != null) sun.shadows = s.shadows ? LightShadows.Soft : LightShadows.None;
            }
            if (key == null || key == "master" || key == "music" || key == "sfx") (G.audio as AudioSystem)?.applySettings(s);
            if (key == null || key == "fpsCap") applyFrameCap();
            if (key == null || key == "touchScale" || key == "touchOpacity" || key == "leftHanded" || key == "touchControls") touch?.applySettings();
            if (key == null || key == "colorblind") { if (G.match != null && (G.match.attract || G.mode != "match")) setPalette(pickPalette()); }
        }

        void Start()
        {
            applyEditorPlayPick();
            if (autopilot || directPlay)
            {
                // smoke runs and the editor's Inkwave ▸ Play pick go straight into a match (no menus); the sounds load up front
                // as behind the menus' loading screen
                buildStage();
                if (G.audio is AudioSystem au) au.preload(au.allNames);
                startMatch();
                return;
            }
            StartCoroutine(boot());
        }

        // editor Play mode only (Inkwave ▸ Play ▸ …, Editor/PlayLaunch.cs): the stage / time picked there, straight into a
        // match; smoke runs keep their own -smoketest-map / -smoketest-time
        void applyEditorPlayPick()
        {
#if UNITY_EDITOR
            if (autopilot || menuWalk) return;
            if (!UnityEditor.SessionState.GetBool("inkwave.play.direct", false)) return;
            UnityEditor.SessionState.EraseBool("inkwave.play.direct");
            string m = UnityEditor.EditorPrefs.GetString("inkwave.play.map", ""), t = UnityEditor.EditorPrefs.GetString("inkwave.play.time", "");
            if (m != "") startMap = m;
            if (t == "day" || t == "dusk") stageTime = t;
            directPlay = true;
#endif
        }

        // ------------------------------------------------------------------ boot → title (main.js boot + _startAttract)
        IEnumerator boot()
        {
            menus = MenuSystem.create();
            registerScreens();
            menus.onScreen = onScreen;
            menus.showLoading("WARMING UP…");
            yield return null; yield return null;
            startMap = G.profile.lastMap; stageTime = G.profile.lastTime;
            menus.setLoading(0.15f, "BUILDING THE STAGE…");
            yield return null;
            buildStage();
            menus.setLoading(0.6f, "MIXING THE INK…");
            yield return null;
            // the sounds a match needs, loaded a slice per frame (each first play would otherwise read its clip mid-frame)
            var names = new List<string>((G.audio as AudioSystem)?.allNames ?? new string[0]);
            for (int i = 0; i < names.Count; i += 24)
            {
                (G.audio as AudioSystem)?.preload(names.GetRange(i, Mathf.Min(24, names.Count - i)));
                menus.setLoading(0.6f + 0.35f * i / Mathf.Max(1, names.Count));
                yield return null;
            }
            startAttract();
            menus.setLoading(1, "READY!");
            yield return null;
            menus.hideLoading();
            menus.show("title");
        }

        void registerScreens()
        {
            menus.register("title", () => new TitleScreen());
            menus.register("main", () => new MainScreen());
            menus.register("mode", () => new ModeScreen());
            menus.register("setup", () => new SetupScreen());
            menus.register("loadout", () => new LoadoutScreen());
            menus.register("locker", () => new LockerScreen());
            menus.register("settings", () => new SettingsScreen());
            menus.register("howto", () => new HowToScreen());
            menus.register("credits", () => new CreditsScreen());
            menus.register("pause", () => new PauseScreen());
            menus.register("results", () => new ResultsScreen());
        }

        // main.js menus.onShow: the menu songs (title on the title screen, the lobby tune elsewhere); the HUD hides in menus
        void onScreen(string s)
        {
            if (G.mode == "menu" && s != null && s != "pause")
            {
                string t = s == "title" ? "title" : s == "results" ? musicTrack : "menu";
                if (t != null && t != musicTrack) playMusic(t);
            }
            if (hud != null) hud.setVisible(G.mode == "match" && G.match != null && !G.match.attract && s != "results");
            // the showcase studio (pedestal / podium) belongs to these screens only (main.js _onScreen → showcase.hide())
            if (s != "loadout" && s != "locker" && s != "results") Showcase.I?.hide();
        }

        void playMusic(string t, float fade = 1.2f)
        {
            musicTrack = t;
            if (t == null) G.music?.stop(fade); else G.music?.play(t, fade);
        }

        // ------------------------------------------------------------------ stage
        void buildStage()
        {
            // the stage layout baked from the JS (Tools/bake/layouts.mjs → World/LayoutData.cs), Turf War pieces
            // (Zone Control builds the stage's zones variant: variants.js onlyIn / notIn pieces, its own colliders + lightmap)
            var layout = LayoutData.load(startMap, stageMode);
            if (layout == null) { Debug.LogError($"[inkwave] stage {startMap} has no baked layout — falling back to tidewater"); startMap = "tidewater"; layout = LayoutData.load(startMap, stageMode); }
            // the set dressing's solid props join the level (physics, nav, paint, the lightmap layout), as in main.js
            var level = new Level(layout, StageColliders.load(layout.id, stageMode));
            G.level = level;
            G.physics = new Physics(level);
            var q = G.quality;
            G.paint = new PaintSystem(level, Mathf.Max(512, q.paintAtlas), q.paintAtlas >= 4096 ? 30 : 18);
            bool texlib = Texlib.bind(q, G.input.touch.active);
            string lmKey = stageMode == "zones" && Resources.Load<TextAsset>("Lightmaps/" + layout.id + ".zones") != null ? layout.id + ".zones" : layout.id;
            levelView = new LevelView(level, G.paint, q.id != "low", lmKey, texlib, q.id == "low");
            G.nav = new NavGraph(level, G.physics);
            setPalette(pickPalette());
            G.projectiles = new Projectiles();
            G.subs = new SubSystem();
            G.specials = new SpecialSystem();
            G.rig = new CameraRig();
            buildEnvironment(layout.id);
            stageBuilt = true;
            Debug.Log($"[Inkwave] stage {layout.id}: layout {level.layoutHash ?? "-"}, AO {(levelView.lightmap != null ? "on" : "off")}, texlib {(texlib ? Texlib.size.ToString() : "off")}, {level.blocks.Count} blocks, {level.renderTris} tris, atlas {G.paint.size} @ {G.paint.ppm:0.0} ppm, nav {G.nav.validIds.Count}/{G.nav.nodes.Count} nodes");
        }

        // The stage dressing + environment baked from the web build (StageLoader / StageEnvironment); without a bake, M1's
        // stand-in: a sun, an ambient fill and a flat sea
        void buildEnvironment(string stageId)
        {
            if (sun == null) sun = FindAnyObjectByType<Light>();
            if (sun == null) sun = new GameObject("Sun").AddComponent<Light>();
            var sj = StageLoader.describe(stageId, stageTime);
            if (sj != null)
            {
                stageDressing = StageLoader.load(sj, stageMode);
                StageEnvironment.apply(sj, sun, cam, G.settings.shadows, G.quality.bloom && G.settings.bloom && !noBloom);
                var owner = stageDressing.GetComponent<StageOwner>();
                StageEnvironment.envGlobals(sj, owner.materials);
                (G.fx as FxSystem)?.setLighting(StageEnvironment.fxSunDir, StageEnvironment.fxSunCol, StageEnvironment.fxSunIntensity, StageEnvironment.fxSky, StageEnvironment.fxHorizon, StageEnvironment.fxGround);
                StageDecor.instance?.setTeamColors(G.teamColors);
                LevelView.setMurals(owner.materials.muralTexture(), sj.murals?.table);
                LevelView.setLamps(G.level, sj.night);   // main.js _applyNight → setLevelLamps (dusk lamp pools)
                // marina stages: the planar reflection on medium and up (environment.js _renderReflection; low = none)
                if (MarinaReflection.isMarina(G.level.layout)) MarinaReflection.setup(cam, stageDressing, G.quality.id);
                return;
            }
            LevelView.setMurals(null, null);
            LevelView.setLamps(G.level, 0);
            Debug.LogWarning($"[inkwave] no stage bake for {stageId}/{stageTime} — stand-in environment");
            sun.type = LightType.Directional;
            sun.intensity = 1.3f;
            sun.shadows = G.settings.shadows ? LightShadows.Soft : LightShadows.None;
            sun.transform.rotation = Quaternion.LookRotation(ThreeSpace.toUnity(-new Vector3(-0.41f, 0.83f, -0.38f).normalized));
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.6f, 0.6f, 0.6f);
            RenderSettings.ambientGroundColor = new Color(0.4f, 0.38f, 0.35f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.8f, 0.95f);
            var sea = ThreeSpace.create("sea");
            sea.AddComponent<MeshFilter>().sharedMesh = Geo.box(600, 0.02f, 600).translate(0, PLAYER.waterY, 0).ensureColor(new Color(0.2f, 0.55f, 0.72f)).toMesh("sea");
            sea.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Inkwave/Debug/VertexColorLit"));
        }

        // main.js _pickPalette: colour-blind settings force the safe pair, else a random palette per match
        static TeamPalette pickPalette() => G.settings.colorblind ? Config.COLORBLIND_PALETTE : Config.TEAM_PALETTES[(int)(random() * Config.TEAM_PALETTES.Length)];

        public void setPalette(TeamPalette p)
        {
            palette = p;
            G.teamHex = new[] { p.a, p.b };
            G.teamColors = new[] { hex(p.a), hex(p.b) };
            LevelView.setTeamColors(G.teamColors[0], G.teamColors[1]);
            StageDecor.instance?.setTeamColors(G.teamColors);
            G.projectiles?.refreshColors();
            G.subs?.refreshColors();
            foreach (var a in G.actors) a.character.setColor(G.teamColors[a.team]);
            UiTheme.setAccent(G.teamColors[0], G.teamColors[1]);   // main.js _applyAccent: the menus follow the palette
        }

        // everything buildStage made for the current stage (main.js rebuilds the world when a match picks another stage)
        void teardownStage()
        {
            G.match?.dispose(); G.match = null;
            G.projectiles?.clear(); G.subs?.dispose(); G.specials?.clear();
            G.fx?.clear(); fxHooks?.reset(); swimWake?.reset();
            levelView?.dispose(); levelView = null;
            G.paint?.dispose(); G.paint = null;
            if (stageDressing != null) Destroy(stageDressing);
            stageDressing = null;
            StageEnvironment.dispose();
            stageBuilt = false;
            StartCoroutine(unloadSoon());
        }

        // the old stage's Resources (textures, geometry / cube bytes) go once nothing points at them any more: a frame
        // later, when the Destroy calls above have run
        IEnumerator unloadSoon()
        {
            yield return null;
            yield return Resources.UnloadUnusedAssets();
            System.GC.Collect();
        }

        void clearWorld()
        {
            ZoneMarks.clear();
            G.match?.dispose(); G.match = null;
            G.paint.clear();
            G.projectiles.clear();
            G.fx?.clear(); fxHooks?.reset(); swimWake?.reset();
            G.subs.clear();
            G.specials.clear();
        }

        // ------------------------------------------------------------------ attract mode (main.js _startAttract / _updateAttract)
        float attractT, shotT; int shotIdx; Actor attractFollow;

        void startAttract()
        {
            clearWorld();
            G.rig.dioFlip = false;
            var m = new Match(new MatchOpts { attract = true, duration = 99999, difficulty = "normal", input = G.input, rig = G.rig });
            G.match = m;
            m.setup(); m.start();
            foreach (var a in m.actors) a.respawnTimer = 0;
            attractT = 0; shotT = 0; shotIdx = 0;
            attractShot();
            G.mode = "menu";
            hud?.setVisible(false);
        }

        void attractShot()
        {
            string[] shots = { "orbit", "follow", "orbit2", "follow" };
            string s = shots[shotIdx++ % shots.Length];
            shotT = s.StartsWith("follow") ? 7 : 10;
            if (s == "orbit") G.rig.orbit(new Vector3(0, 1, 0), 34, 17, 0.05f, random() * 6);
            else if (s == "orbit2") G.rig.orbit(new Vector3(0, 2, -8), 18, 7, -0.07f, random() * 6);
            else
            {
                var alive = G.match.actors.FindAll(a => a.alive);
                var a = alive.Count > 0 ? alive[(int)(random() * alive.Count)] : null;
                if (a != null) { G.rig.follow(a, true); G.rig.yaw = a.yaw; G.rig.pitch = -0.28f; attractFollow = a; }
            }
        }

        void updateAttract(float dt)
        {
            attractT += dt; shotT -= dt;
            if (menus != null && menus.current == "title") { if (G.rig.mode != "orbit") G.rig.orbit(new Vector3(0, 1, 0), 34, 17, 0.05f, 0); }
            else if (shotT <= 0) attractShot();
            if (G.rig.mode == "follow" && attractFollow != null)
            {
                var a = attractFollow;
                if (!a.alive) shotT = Mathf.Min(shotT, 0.5f);
                G.rig.yaw += (Mathf.Repeat(a.yaw - G.rig.yaw + Mathf.PI * 3, Mathf.PI * 2) - Mathf.PI) * (1 - Mathf.Exp(-2 * dt));
            }
            var cov = G.paint.coverage();
            if (attractT > 110 || cov.x + cov.y > 0.72f) { setPalette(pickPalette()); startAttract(); }
        }

        // ------------------------------------------------------------------ match
        int matchN;

        // smoke runs / editor direct play: the match the command line asks for (the Task 9 stage × time rotation stays for
        // -smoketest-rotate, which exercises the teardown)
        public void startMatch()
        {
            if (matchN++ > 0 && autopilot && rotateInAutopilot)
            {
                int i = System.Array.FindIndex(Config.MAPS, d => d.id == startMap);
                string next = Config.MAPS[(i + 1) % Config.MAPS.Length].id, time = stageTime == "day" ? "dusk" : "day";
                if (LayoutData.load(next) != null && StageLoader.describe(next, time) != null)
                {
                    startMap = next; stageTime = time;
                    teardownStage();
                    buildStage();
                }
            }
            beginMatch(new MatchSetup { mode = autopilotMode ?? stageMode, map = startMap, time = stageTime, difficulty = G.settings.difficulty, duration = matchSeconds > 0 ? matchSeconds : G.settings.matchLength },
                startWeapon != null && Config.WEAPONS.ContainsKey(startWeapon) ? startWeapon : "shooter", startSub, startSpecial);
        }

        // the stage select / loadout / play again (main.js startMatch): loading overlay, (re)build the stage if it changed,
        // then the match with the profile's loadout
        public void startMatch(MatchSetup s)
        {
            if (s == null) return;
            StartCoroutine(startRoutine(s));
        }

        IEnumerator startRoutine(MatchSetup s)
        {
            menus?.show(null);
            menus?.showLoading(s.practice ? "SETTING UP PRACTICE…" : "LOADING STAGE…");
            playMusic(null, 0.3f);
            (G.audio as AudioSystem)?.stopAll(0.2f);
            G.music?.unduck();
            yield return null; yield return null;
            string wantMode = s.mode == "zones" && !s.practice ? "zones" : "turf";
            if (!stageBuilt || s.map != startMap || s.time != stageTime || wantMode != stageMode)
            {
                startMap = s.map; stageTime = s.time; stageMode = wantMode;
                if (stageBuilt) { teardownStage(); yield return null; }
                menus?.setLoading(0.3f, "BUILDING THE STAGE…");
                yield return null;
                buildStage();
            }
            else setPalette(pickPalette());
            menus?.setLoading(0.9f, "READY?");
            yield return null;
            var p = G.profile;
            beginMatch(s, p.weapon, p.subId, p.specialId);
            menus?.hideLoading();
        }

        void beginMatch(MatchSetup s, string weapon, string sub, string special)
        {
            clearWorld();
            lastSetup = s;
            resultsT = -1;
            var m = new Match(new MatchOpts
            {
                // (Zone Control runs its own 5 minutes + overtime; smoke runs keep their -smoketest-seconds)
                duration = s.practice ? 99999 : autopilot ? s.duration : s.mode == "zones" ? ZONES.duration : s.mode == "boss" ? (s.duration > 0 ? s.duration : Boss.BOSS_MODE.duration) : Mathf.Min(MATCH.maxDuration, s.duration > 0 ? s.duration : MATCH.defaultDuration),
                mode = s.practice ? "turf" : s.mode == "zones" ? "zones" : s.mode == "boss" ? "boss" : "turf",
                difficulty = s.difficulty ?? G.settings.difficulty,
                playerName = autopilot ? "You" : G.profile.name,
                autopilot = autopilot,
                practice = s.practice,
                weapon = weapon,
                sub = sub,
                special = special,
                input = G.input, rig = G.rig,
            });
            G.match = m;
            m.setup();
            ZoneMarks.build(m.zones);   // Zone Control: the zones' outlines on the floor (none in Turf War)
            prewarmKitAssets(m);
            wireEvents();
            if (hud == null) hud = Hud.create();
            hud.setLevel(G.level, G.paint);
            hud.clearOver();
            hud.setVisible(true);
            G.mode = "match";
            m.start();
            if (s.practice) { G.rig.follow(m.local, true); playMusic("battle"); }
        }

        public void playAgain() { if (lastSetup != null) startMatch(lastSetup); }

        // the meshes a kit fetches on first use — a sub's prop when first thrown, a special's props when first started — load
        // here, during the match intro, instead of stalling the frame of that first throw (cached for the session)
        static readonly string[] SPECIAL_PROPS = { "crab", "jetpack", "kraken", "missile", "speaker" };
        static void prewarmKitAssets(Match m)
        {
            foreach (var a in m.actors) if (!string.IsNullOrEmpty(a.subId)) WeaponModel.getSubDef(a.subId);
            foreach (var k in SPECIAL_PROPS) SpecialProps.get(k);
            WeaponModel.getWeaponDef("sp_stamp");
        }

        // pause (touch II button, Android back, app backgrounded): main.js _pause → the pause menu, music ducked, the
        // world's sounds held
        public void pauseMatch()
        {
            var m = G.match;
            if (menus == null || m == null || m.attract || G.mode != "match" || m.paused || m.state == "judge") return;
            m.paused = true;
            touch?.releaseAll();
            G.input.exitLock();
            AudioListener.pause = true;
            G.music?.duck(0.5f, 99);
            G.audio?.play("ui_click");
            menus.show("pause");
        }

        public void resumeMatch()
        {
            var m = G.match;
            menus?.show(null);
            if (m == null) return;
            m.paused = false;
            AudioListener.pause = false;
            G.music?.unduck();
        }

        // quit from the pause menu / leave the results: back to the menus over a fresh attract match on this stage
        public void quitMatch() => toMenu("main");

        public void toMenu(string screen)
        {
            AudioListener.pause = false;
            G.music?.unduck();
            (G.audio as AudioSystem)?.stopAll(0.2f);
            musicTrack = null;
            hud?.setVisible(false);
            hud?.hideSplatted(true);
            hud?.clearOver();
            startAttract();
            menus?.show(screen);
        }

        void OnApplicationPause(bool paused) { if (paused) pauseMatch(); }
        void OnApplicationFocus(bool focus) { if (!focus && !autopilot && Application.isMobilePlatform) pauseMatch(); }

        void wireEvents()
        {
            foreach (var u in unsubs) u();
            unsubs.Clear();
            unsubs.Add(on("splatted", e =>
            {
                var m = G.match; if (m == null || m.attract) return;
                var victim = e.victim as Actor; var attacker = e.attacker as Actor;
                if (attacker != null && attacker.isLocal) hud?.feed($"You splatted {victim.name}!", G.teamColors[m.local.team], "kill");
                else if (victim.isLocal)
                {
                    // the card shows what did it (hud.js splatCause): the attacker's main weapon, or the sub / special / the sea
                    hud?.showSplatted(attacker != null ? attacker.name : e.cause == "water" ? null : "enemy ink", attacker != null ? G.teamColors[attacker.team] : hex("#6fd0ff"), PLAYER.respawnTime, attacker, e.cause);
                    G.rig.spectateFrom(attacker != null && attacker.alive ? attacker : null, victim.pos, victim.pos);
                    Haptics.buzz(90);
                }
                else if (m.local != null && victim.team == m.local.team) hud?.feed($"{victim.name} was splatted{(attacker != null ? " by " + attacker.name : "")}", G.teamColors[victim.enemyTeam], "death");
                else if (attacker != null && m.local != null && attacker.team == m.local.team) hud?.feed($"{attacker.name} splatted {victim.name}", G.teamColors[attacker.team], "ally");
            }));
            unsubs.Add(on("respawn", e =>
            {
                var actor = e.actor as Actor;
                if (actor != null && actor.isLocal)
                {
                    hud?.hideSplatted(); G.rig.follow(actor, true); G.rig.yaw = actor.yaw; G.rig.pitch = -0.12f;
                    // a Super Jump planned on the map while splatted launches now (normal charge + flight)
                    G.match?.controller?.launchQueuedJump();
                }
            }));
            // settings.cameraShake scales every shake (ui: Camera shake)
            unsubs.Add(on("shake", e => { if (G.match != null && !G.match.attract) G.rig.addShake(e.amount * G.settings.cameraShake, e.pos == Vector3.zero ? (Vector3?)null : e.pos); }));
            unsubs.Add(on("recoil", e => { if (G.match != null && !G.match.attract) G.rig.recoil(e.amount); }));
            unsubs.Add(on("match:count", e => { hud?.countdown(e.n); G.audio?.play("final_count"); }));
            unsubs.Add(on("match:oneminute", e => { if (G.match == null || G.match.attract) return; hud?.banner("one_minute"); G.audio?.play("one_minute"); if (G.match.mode != "boss") playMusic("battle_final"); }));
            unsubs.Add(on("match:state", e =>
            {
                var m = e.match as Match;
                if (m == null || m.attract || m != G.match) return;
                if (e.state == "intro") { if (m.boss != null) bossIntro(m); else { intro(); G.audio?.play("ready"); } }
                if (e.state == "playing")
                {
                    if (!m.practice) { hud?.banner("go"); G.audio?.play("go_horn"); }
                    if (m.mode != "boss") playMusic("battle");   // boss mode: the boss audio director scores it by phase
                    if (m.local != null) G.rig.follow(m.local, true);
                }
                if (e.state == "finish")
                {
                    bool bossWon = m.mode == "boss" && m.boss != null && m.boss.dead;   // the defeat already had its moment (boss:defeat)
                    hud?.banner("timesup");
                    if (!bossWon) G.audio?.play("times_up");
                    if (m.mode != "boss") { if (musicTrack != "battle_final") playMusic(null, 0.4f); G.rig.overview(); }
                    if (m.boss != null) bossFinishCam(m.boss);
                }
                if (e.state == "judge") judge(m);
            }));
        }

        // main.js _judge: the drum roll + reveal on the HUD, the fanfare, the results song 2.6 s later, then the results
        void judge(Match m)
        {
            if (m.result != null && m.result.mode == "boss") { StartCoroutine(bossResults(m)); return; }
            if (m.result != null && m.result.mode == "zones") hud?.judgeZones(m.result.counts, m.result.penalty, m.result.winner, m.result.reason, m.result.overtime);
            else if (m.result != null) hud?.judge(m.result.coverage.x, m.result.coverage.y);
            var loc = m.local;
            bool won = loc != null && m.result != null && m.result.winner == loc.team;
            var sum = new MatchSummary { won = won, practice = m.practice, coverage = m.result?.coverage ?? Vector2.zero, map = startMap, time = stageTime, mode = m.mode, reason = m.result?.reason, counts = m.result?.counts, penalty = m.result?.penalty };
            foreach (var a in m.actors)
                sum.players.Add(new MatchSummary.PlayerLine { name = a.name, weapon = a.weapon.id, team = a.team, turf = a.stats.turf, splats = a.stats.splats, deaths = a.stats.deaths, local = a.isLocal, style = (a.character as Character)?.style?.Clone() });
            // Zone Control XP (PROGRESSION.zones): turf counts for less, ink laid on the live zone counts extra, a knockout win pays a flat bonus
            if (loc != null && !autopilot) sum.xp = m.mode == "zones"
                ? G.profile.award(won, loc.stats.turf * PROGRESSION.zonesTurfScale + loc.stats.zoneTurf * PROGRESSION.zonesXpPerZoneTurfPoint, loc.stats.splats, won && m.result?.reason == "knockout" ? Mathf.RoundToInt(PROGRESSION.zonesXpKnockout) : 0)
                : G.profile.award(won, loc.stats.turf, loc.stats.splats);
            ResultsScreen.data = sum;
            StartCoroutine(judgeSounds(won));
            resultsT = autopilot ? -1 : 5.2f;
        }

        IEnumerator judgeSounds(bool won)
        {
            yield return new WaitForSeconds(3.0f);
            // (the HUD judge plays the drum roll and the reveal sting)
            G.audio?.play(won ? "victory_fanfare" : "defeat_jingle");
            yield return new WaitForSeconds(2.6f);
            if (G.match != null && G.match.state == "judge") playMusic(won ? "results_win" : "results_lose");
        }

        // Boss Battle intro: sweep in over the arena as HULLBREAKER bursts out of its home ground (boss time 1.8 s), hold on
        // the roar while the title card plays, then swing back down behind the squad's pad for GO (main.js _bossIntro)
        void bossIntro(Match m)
        {
            var b = m.boss; var pad = G.level.spawnPads[0]; var B = b.pos; float fy = b.yaw;
            float fx = Mathf.Sin(fy), fz = Mathf.Cos(fy), sx = fz, sz = -fx;       // its forward (toward the squad) and a side
            var reveal = new Vector3(B.x + fx * 15 + sx * 5, B.y + 4.6f, B.z + fz * 15 + sz * 5);
            var push = new Vector3(B.x + fx * 12 + sx * 3.2f, B.y + 3.4f, B.z + fz * 12 + sz * 3.2f);
            var behind = new Vector3(pad.x, pad.y + 2.6f, pad.z - 5.2f);
            var chest = new Vector3(B.x, B.y + 2.6f, B.z); var head = new Vector3(B.x, B.y + 3.4f, B.z);
            var high = new Vector3(pad.x + 6, pad.y + 17, pad.z + 4); var mid = new Vector3((pad.x + B.x) / 2, 0, (pad.z + B.z) / 2);
            G.rig.cinematic(high, reveal, mid, chest, 1.9f, () =>
            {
                if (G.match != m || m.state != "intro") return;
                G.rig.cinematic(reveal, push, chest, head, 3.0f, () =>
                {
                    if (G.match != m || m.state != "intro") return;
                    G.rig.cinematic(push, behind, head, new Vector3(pad.x, pad.y + 1.6f, pad.z + 6), 2.1f, () => { });
                });
            });
            G.rig.yaw = 0; G.rig.pitch = -0.12f; G.rig.dioFlip = false;
            G.audio?.play("ready");
            StartCoroutine(bossIntroBanner(m));
            playMusic(null);
        }
        IEnumerator bossIntroBanner(Match m)
        {
            yield return new WaitForSeconds(5.3f);
            if (G.match == m && m.state == "intro") hud?.banner("ready");
        }
        // round over: circle the boss (sinking, or roaring over a squad that ran out of time)
        void bossFinishCam(Boss.BossEntity b)
        {
            var c = new Vector3(b.pos.x, b.pos.y + 2.2f, b.pos.z); var cam = G.camPos;
            G.rig.orbit(c, 15, 5.5f, 0.09f, Mathf.Atan2(cam.x - c.x, cam.z - c.z));
        }
        // Boss Battle results: no turf judge — straight to VICTORY / DEFEAT with the fight's numbers (main.js _bossResults)
        IEnumerator bossResults(Match m)
        {
            hud?.hideSplatted();
            yield return new WaitForSeconds(0.4f);
            if (G.match != m) yield break;
            var R = m.result; var bo = R.boss; bool won = bo != null && bo.win;
            var loc = m.local;
            var sum = new MatchSummary { won = won, practice = false, coverage = R.coverage, map = startMap, time = stageTime, mode = "boss", boss = bo };
            foreach (var a in m.actors)
                sum.players.Add(new MatchSummary.PlayerLine { name = a.name, weapon = a.weapon.id, team = 0, turf = a.stats.turf, splats = a.stats.splats, deaths = a.stats.deaths, local = a.isLocal, style = (a.character as Character)?.style?.Clone(), damage = a.stats.bossDmg, weakHits = a.stats.weakHits, bot = a.isBot });
            if (loc != null && !autopilot) sum.xp = G.profile.award(won, loc.stats.turf, loc.stats.splats, Mathf.RoundToInt(loc.stats.bossDmg * 0.04f));
            ResultsScreen.data = sum;
            G.audio?.play(won ? "victory_fanfare" : "defeat_jingle");
            playMusic(won ? "results_win" : "results_lose");
            resultsT = autopilot ? -1 : 0.05f;
        }

        void intro()
        {
            var L = G.level;
            var local = G.match.local;
            int team = local != null ? local.team : 0; var pad = L.spawnPads[team];
            float sgn = team == 0 ? 1 : -1;   // the layout is a 180° mirror: Bravo's shot is Alpha's rotated about the centre
            // sweep from high over the enemy base down behind the player (a stage can open on its own hero shot instead)
            var I = L.layout.intro;
            var from = I != null ? new Vector3(I.from.x * sgn, I.from.y, I.from.z * sgn) : new Vector3(18 * sgn, 26, 30 * sgn);
            var to = new Vector3(pad.x, pad.y + 2.6f, pad.z - (I?.toBack ?? 5.2f) * sgn);
            var lookFrom = I != null ? new Vector3(I.lookFrom.x * sgn, I.lookFrom.y, I.lookFrom.z * sgn) : new Vector3(0, 0, 10 * sgn);
            var lookTo = new Vector3(pad.x, pad.y + 1.6f, pad.z + 6 * sgn);
            G.rig.cinematic(from, to, lookFrom, lookTo, 3.6f);
            G.rig.yaw = team == 0 ? 0 : Mathf.PI; G.rig.pitch = -0.12f;
            G.rig.dioFlip = team == 1;
            hud?.banner("ready");
        }

        // ------------------------------------------------------------------ audio wiring (main.js _bindEvents → audio)
        float lastHitSnd, lastHurtSnd;
        readonly Dictionary<object, float> formT = new Dictionary<object, float>();

        void bindAudioEvents()
        {
            on("hit", e =>
            {
                if (G.match == null || G.match.attract) return;
                if (e.attacker is Actor a && a.isLocal && G.time - lastHitSnd > 0.06f) { lastHitSnd = G.time; G.audio?.play("hit_marker", new AudioOpts { volume = 0.6f }); }
            });
            on("damage", e =>
            {
                if (G.match == null || G.match.attract || !(e.victim is Actor v) || !v.isLocal) return;
                if (G.time - lastHurtSnd > 0.25f) { lastHurtSnd = G.time; G.audio?.play("hurt", new AudioOpts { volume = 0.7f }); }
                if (e.amount >= 40) { G.rig.addShake(Mathf.Clamp((e.amount - 30) / 220, 0, 0.4f) * G.settings.cameraShake); Haptics.buzz(35); }
            });
            on("actor:form", e => { if (e.actor != null) formT[e.actor] = G.time; });
            on("actor:dive", e =>
            {
                if (!(e.actor is Actor a) || G.match == null || G.match.attract) return;
                if (formT.TryGetValue(a, out var ft) && G.time - ft < 0.2f) return;
                bool near = a.isLocal || (a.pos - G.camPos).sqrMagnitude < 18 * 18;
                if (near) G.audio?.play("swim_splash", new AudioOpts { pos = a.isLocal ? (Vector3?)null : a.pos, volume = (a.isLocal ? 0.5f : 0.32f) * Mathf.Min(1, 0.55f + e.speed / 16) });
            });
            on("splatted", e =>
            {
                var m = G.match; if (m == null || m.attract) return;
                var victim = e.victim as Actor; var attacker = e.attacker as Actor;
                if (attacker != null && attacker.isLocal) G.audio?.play("splat_enemy", new AudioOpts { volume = 0.9f });
                else if (victim != null && victim.isLocal) { G.audio?.play("splatted_self"); G.music?.duck(0.45f, 2.2f); }
                else if (victim != null && m.local != null && victim.team == m.local.team) G.audio?.play("ally_splatted", new AudioOpts { volume = 0.5f });
            });
            on("special:ready", e => { if (e.actor is Actor a && a.isLocal && G.match != null && !G.match.attract) G.audio?.play("special_ready"); });
            on("special:use", e => { if (e.actor is Actor a && a.isLocal && G.match != null && !G.match.attract && Config.SPECIALS.TryGetValue(e.id ?? "", out var sp)) hud?.banner("special", sp.name.ToUpperInvariant() + "!"); });
            // footsteps (character animation → 'actor:footstep'): surface-aware, only for actors near the camera
            on("actor:footstep", e =>
            {
                if (!(e.actor is Actor a) || !a.alive || a.form == "squid") return;
                var p = e.pos == Vector3.zero ? a.pos : e.pos;
                if (!a.isLocal && (G.camPos - p).sqrMagnitude > 18 * 18) return;
                string name = e.surface == 1 ? "step_ink" : e.surface == 2 ? "step_enemy" : "step_dry";
                float vol = (a.isLocal ? 0.7f : 0.45f) * Mathf.Min(1, 0.45f + e.speed / 8);
                G.audio?.play(name, new AudioOpts { pos = a.isLocal ? (Vector3?)null : p, volume = vol });
            });
        }

        // harbour soundscape (main.js _updateAmbience): continuous sea wash + occasional gull cries out over the water;
        // the marina adds rigging clinks in the gusts and now and then a ship's horn
        AudioLoop amb; float gullT = 4, gustT = 2, clinkT, hornT = 33; int clinks;
        void updateAmbience(float dt)
        {
            if (G.audio == null || G.level == null) return;
            amb ??= G.audio.loop("harbor_ambience", new AudioOpts { volume = 0.55f });
            gullT -= dt;
            var B = G.level.bounds;
            if (gullT <= 0)
            {
                gullT = 7 + random() * 12;
                float a = random() * Mathf.PI * 2;
                var p = new Vector3(Mathf.Cos(a) * (B.maxX + 25), 12 + random() * 8, Mathf.Sin(a) * (B.maxZ + 20));
                G.audio.play("gull", new AudioOpts { pos = p, volume = 0.6f + random() * 0.4f, pitch = 0.9f + random() * 0.25f });
            }
            if (G.level.layout?.id == "halyard")
            {
                gustT -= dt;
                if (gustT <= 0) { gustT = 2.5f + random() * 4; clinks = 2 + (int)(random() * 4); clinkT = 0; }
                if (clinks > 0 && (clinkT -= dt) <= 0)
                {
                    clinks--; clinkT = 0.12f + random() * 0.45f;
                    float s = random() < 0.5f ? -1 : 1;
                    var p = new Vector3(s * (27 + random() * 14), 8 + random() * 4, (random() * 2 - 1) * 40);
                    G.audio.play("halyard_clink", new AudioOpts { pos = p, volume = 0.5f + random() * 0.5f, pitch = 0.85f + random() * 0.35f });
                }
                hornT -= dt;
                if (hornT <= 0)
                {
                    hornT = 55 + random() * 30;
                    G.audio.play("ferry_horn", new AudioOpts { pos = new Vector3((random() < 0.5f ? -1 : 1) * 95, 8, (random() * 2 - 1) * 70), volume = 0.8f });
                }
            }
        }

        // ------------------------------------------------------------------ loop (main.js _frame)
        void Update()
        {
            float raw = Time.unscaledDeltaTime;
            fpsAcc += raw; fpsN++;
            if (pacerOn) pacer.update(raw, G.mode == "match" && G.match != null && !G.match.attract && !G.match.paused && G.match.state == "playing");
            refreshFrameRate();
            if (fpsAcc > 0.5f) { fps = Mathf.Round(fpsN / fpsAcc); fpsAcc = 0; fpsN = 0; }
            float dt = Mathf.Min(Time.deltaTime, 1 / 24f);
            G.time += dt;
            var inp = G.input;
            using (Perf.Input.Auto())
            {
                inp.poll();
                inp.pollPad();
                inp.pollTouch();
                inp.updateRumble();
            }
            var m = G.match;
            bool menuUp = menus != null && menus.visible;
            touch.update(G.mode == "match" && m != null && !m.attract && !menuUp && !(hud?.menuOpen ?? false));
            if (m != null && G.level != null && G.paint != null)
            {
                // Android back (= Escape) in a live match opens the pause menu; desktop: click captures the mouse
                if (G.mode == "match" && !m.attract && !menuUp && inp.wasPressed("Escape") && !autopilot && Time.frameCount != menus?.lastChangeFrame) { pauseMatch(); }
                else if (!inp.touch.active && !inp.locked && G.mode == "match" && !menuUp && UnityEngine.InputSystem.Mouse.current?.leftButton.wasPressedThisFrame == true && m.state == "playing") inp.requestLock();
                if (inp.wasPressed("Escape") && menuUp) inp.exitLock();
                using (Perf.Controller.Auto()) m.updateController(dt);
                int sub = dt > 1 / 45f ? 2 : 1;   // substep physics on slow frames
                using (Perf.Match.Auto())
                {
                    // the pose of an earlier substep is never drawn: bots' figures pose once, in the frame's last substep
                    for (int i = 0; i < sub; i++) { Character.deferPose = i < sub - 1; m.update(dt / sub); }
                    Character.deferPose = false;
                }
                if (!m.paused)
                {
                    using (Perf.Projectiles.Auto()) G.projectiles.update(dt);
                    using (Perf.Subs.Auto()) G.subs.update(dt);
                    using (Perf.Specials.Auto()) G.specials.update(dt);
                }
                if (m.attract) updateAttract(dt);
                else if (m.state == "playing" && m.local != null && m.local.alive && G.rig.mode != "follow" && G.rig.mode != "path") G.rig.follow(m.local, true);
            }
            if (resultsT > 0 && m != null && !m.attract && m.state == "judge")
            {
                resultsT -= Time.unscaledDeltaTime;
                if (resultsT <= 0 && menus != null) { G.mode = "menu"; hud?.setVisible(false); hud?.clearOver(); menus.show("results"); }
            }
            // between a teardown and the next build (stage change from the stage select) there is no world to draw
            if (G.level == null || G.paint == null || levelView == null) { inp.endFrame(); return; }
            using (Perf.Fx.Auto())
            {
                G.fx.update(dt);
                fxHooks?.update(dt);   // main.js: fx.update, then fxHooks.update (both skip a paused match)
                screenFx?.update(dt);  // every frame (it holds still while paused)
            }
            // map diorama: held map key during live play (or while waiting to respawn) swoops the view overhead
            G.rig.setMap(m != null && !m.attract && !m.paused && m.state == "playing" && ((m.controller?.mapHeld ?? false) || smokeMapHold));
            using (Perf.Rig.Auto())
            {
                G.rig.update(dt, cam.aspect);
                G.rig.camera.apply(cam);
            }
            G.camPos = G.rig.camera.position;
            // local player camera-dependent aim must use this frame's camera
            if (m != null && m.controller != null && m.state == "playing") m.controller.computeAim();
            // bomb arc preview
            var loc = m?.local;
            // the throw arc: while aiming a sub, or holding a charged Cheer Orb
            bool orbReady = loc != null && loc.specialActive != null && loc.specialActive.id == "booyah" && loc.specialActive.data is Booyah.State ob && ob.charge >= 1;
            using (Perf.Arc.Auto()) G.projectiles.updateArc(loc, loc != null && loc.alive && (loc.weaponRunner.aimingSub || orbReady) && m.state == "playing" && !m.paused);
            // paint → atlas, shader uniforms
            using (Perf.Paint.Auto())
            {
                G.paint.setView(G.camPos);
                G.paint.flush(dt);
            }
            using (Perf.LevelView.Auto()) levelView.update(G.paint);
            if ((m == null || !m.paused) && levelView.ripples) swimWake?.update(dt, G.camPos);   // swimmers' wakes in the ink surface (main.js); the low tier draws none
            using (Perf.Hud.Auto()) if (G.mode == "match" && m != null && !m.attract) hud?.update(dt, m, fps);
            using (Perf.Ambience.Auto()) updateAmbience(dt);
            ZoneMarks.update();
            if ((Time.frameCount & 63) == 0) PsoWarmup.poll();
            inp.endFrame();
        }

        void OnDestroy()
        {
            foreach (var u in unsubs) u();
            G.match?.dispose();
            G.paint?.dispose();
            G.subs?.dispose();
            touch?.dispose();
            StageEnvironment.dispose();
        }
    }

    // Phone vibration (settings.rumble scales it; 0 = off). Android: the Vibrator service with a duration, which the
    // VIBRATE permission covers (Handheld.Vibrate is referenced so the build adds it); elsewhere nothing.
    public static class Haptics
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject vib;
        static bool tried;
#endif
        public static void buzz(int ms)
        {
            float k = G.settings?.rumble ?? 0;
            if (k <= 0.01f || GameMain.autopilot) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (!tried)
                {
                    tried = true;
                    using var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    var act = up.GetStatic<AndroidJavaObject>("currentActivity");
                    vib = act?.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
                vib?.Call("vibrate", (long)Mathf.Max(10, ms * k));
            }
            catch (System.Exception) { vib = null; }
#endif
        }
#if UNITY_ANDROID
        // never called: makes the build add android.permission.VIBRATE
        static void permissionAnchor() => Handheld.Vibrate();
#endif
    }
}
