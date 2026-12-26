# Color Splash — port tracker

This file is the single place that says **where the port stands**: what is finished end to end, what is in
progress, and what remains. Read it first in a new session.

- **The plan** (task-by-task instructions, Tasks 0–19): `docs/superpowers/plans/2026-10-31-color-splash-port.md`
- **The evidence log** (per task: files, commands, captures, smoke results, commits): `docs/PORT_LOG.md`
- **The project overview + milestone table:** `README.md`

Last updated: 2026-12-26 (web-parity branch: Task 13 full HUD). Earlier: Task 10 part 1: FX, b282f9f. Before that, the second session, after Tasks 11 (audio), 12 (UI foundation) and 14 (menus + game flow), merged to main and pushed (`c0bd82e`).
Earlier the same day: Task 8 (all 7 stages dressed) and Task 9 (stage rotation, APK size). Round 2 (Task 7 +
Task 8 layouts / kelpline) was finished by Claude after the implementer left it uncommitted.

---

## 1. Project in one paragraph

Color Splash is a Unity 6000.5.9f1 (URP 17.5) C# port of INKWAVE (MIT, © Jayden Davis, three.js), built as an
offline Android game. The package is `com.zoiko.colorsplash`. The reference source is a read-only clone in
`reference/inkwave` (git-ignored). Gameplay runs in "three space": everything sits under a world root mirrored on Z,
and the JS numbers and camelCase names are kept for traceability. Static procedural content is **baked from the
original JS** instead of being translated:
- under Node: `Tools/bake/*.mjs` (kid, weapons, special props, texlib slots);
- in headless Chrome over CDP: `Tools/bake/browser.mjs` + `Tools/bake/pages/*` (texlib, prop colliders, the stage
  export).

Runtime behaviour and shaders are ported by hand.

## 2. How to resume (commands)

All paths are relative to `D:\color_splash\Inkwave_anroid`. Run git only inside this folder: it is its own repo
(origin `https://github.com/KAMANIshashikanth/Inkwave_anroid.git`, branch `main`), nested in the parent repo
`D:\color_splash`.

| What | Command | Pass condition |
|---|---|---|
| Compile check (works with the editor open) | `powershell -ExecutionPolicy Bypass -File Tools/cc.ps1` | last line `exit 0` |
| Windows build (editor closed) | `& "C:\Program Files\Unity\Hub\Editor\6000.5.9f1\Editor\Unity.exe" -batchmode -quit -projectPath D:\color_splash\Inkwave_anroid -executeMethod Inkwave.EditorTools.GameBuilds.BuildWindowsDevelopment -logFile Builds\build_win.log` | log has `StandaloneWindows64 build Succeeded` |
| Android build | the same with `BuildAndroidDevelopment` and `-logFile Builds\build_android.log` | `Android build Succeeded`. The APK is `Builds/Android/ColorSplash.apk`, about 103 MB on disk; Unity's printed size includes symbols. |
| Smoke (Windows) | `powershell -ExecutionPolicy Bypass -File Tools/smoke.ps1 -Tag <tag> [-Weapon id] [-Subs id,…] [-Special id] [-Time dusk] [-Roster random]` | `<tag> exit 0 PASS`; `Builds/Smoke/<tag>/summary.txt` + `player.log` show `fps: avg …  errors 0` |
| Stage capture (editor batch, no `-nographics`) | `Unity.exe -batchmode -quit -projectPath . -executeMethod Inkwave.EditorTools.StageCapture.Tidewater -captureOut Builds/Captures/<dir> [-captureTime dusk] [-captureTexlib off] [-captureDressing off]` | PNGs in `<dir>` |
| Web reference shot | `node Tools/bake/browser.mjs --angle d3d11 --url "/reference/inkwave/index.html?map=tidewater&time=day&autostart=300&quality=high" --shot <png> --wait 3 --eval "<async js: wait for __inkwave.match.state==='playing', pose __inkwave.rig.cinematic(p,p,l,l,1e6), await 2.5 s, __inkwave.R.render(), return canvas.toDataURL()>"` | a plain CDP screenshot of the game is blank, so read the canvas |
| Layout hashes (all stages) | `Unity.exe -batchmode -quit -nographics -projectPath . -executeMethod Inkwave.EditorTools.LayoutCheck.All -logFile Builds\layoutcheck_all.log` | `layout-hash summary: 12/12` |
| Other stage / no bloom | smoke `-Map kelpline`, `-Bloom off`; capture `StageCapture.Stage -captureStage <id>` | |
| Web twins of a capture | `node Tools/bake/webshots.mjs --poses <dir>/poses.json --map <id> --time day\|dusk --out <dir>/web` | `<dir>/web_<pose>.png` per pose (same camera, same test ink from `splats.json`) |
| Stage export (bake) | `node Tools/bake/browser.mjs stage "stage=<id>&time=day\|dusk&quality=low" --angle d3d11 --timeout 560` | `exported … objects …` → `Assets/_Game/Resources/Stages/<id>/` |
| Texlib slot table | `node --import ./Tools/bake/register.mjs Tools/bake/texlib-slots.mjs` | `texlib_slots.json: 50 slots` |
| Phone autopilot | install with `adb -s FMA6GMKN7DEMKB5H install -r Builds/Android/ColorSplash.apk`, then `am start -n com.zoiko.colorsplash/com.unity3d.player.UnityPlayerGameActivity -e unity "'-smoketest -smoketest-seconds 90 -smoketest-timescale 2 [-smoketest-time dusk\|-smoketest-special id]'"`, poll `/storage/emulated/0/Android/data/com.zoiko.colorsplash/files/summary.txt` (`Tools/phone-smoke.sh` does this per special) | `PASS`, fps avg; min fps is polluted by the smoke screenshots |

After every build, run `git checkout -- Assets/_Game/Scenes/Main.unity`: every build regenerates that scene, and
it must not be committed.

## 3. Milestones

| # | Scope | Status |
|---|---|---|
| M0 | Setup, config, event bus, input + touch, three-space bridge, grey box | **done** |
| M1 | Playable core on Tidewater: level, physics, player, camera, ink, squid, bots, Turf War, HUD-lite | **done**; phone passed ("no lag") |
| M2 | Procedural squidkid (baked meshes, full character.js animation) | **done**; phone passed ("too good"). Material polish deferred → Task 18 |
| M3 | All 12 mains, 15 subs, 19 specials | **done**; phone gate 19/19 specials PASS |
| M4 | All 7 stages, props, environment, textures | **in progress**: all 7 stages dressed day + dusk (Task 8 done), stages rotate between matches; left: Task 9 size budget + the phone gate (§5) |
| M5 | FX + procedural audio | **done except the phone checks**: audio (Task 11), FX (Task 10: fx.js, fxHooks.js, screenfx.js, swimWake.js); the phone listen / look left |
| M6 | UI: fonts/icons, full HUD, minimap, menus, showcase | **in progress**: UI foundation (Task 12), menus and flow (Task 14), full HUD + minimap + diorama (Task 13) done; showcase (15), locker, results medals and the phone touch check left |
| M7 | Zone Control (+ optional Boss) | **in progress**: Zone Control first pass (Task 16, web-parity branch); Boss not started (ask first) |
| M8 | Mobile polish, release | not started (Task 19) + the optimisation pass (§7) |

## 4. Completed tasks (end to end)

Each one is verified: compile check, build, smoke PASS, a log record and a commit. The evidence for each is in
`docs/PORT_LOG.md` under the same heading.

| Task | What it delivered | Commit(s) | Verified by |
|---|---|---|---|
| 0 | Baseline, `Tools/cc.ps1`, `Tools/smoke.ps1`, `docs/PORT_LOG.md` | `b855257` | other model; reviewed |
| 1 | Boomerang crash fix (non-readable CharacterGeo mesh) | `7140039` | other model; accepted after a rerun |
| 2 | Torpedo kit sub (all 15 subs done) | `8f3f45e` | other model; accepted. Its "Task 4" was fake and was reverted (`af5b03d`); see the log's review |
| 3 | Specials framework + barrage ×5, bubbler, sonar; `SpecialSystem.resolve` falls back to Slam | `0d58516` | Claude, 10/10 smoke |
| 4 | Strike, zooka, wail, blower; `Tools/bake/specials.mjs` → `Resources/SpecialProps` | `1c45286` | Claude, 5/5 smoke |
| 5 | Kraken, ink jet, mega stamp, cheer orb, zipline, crab rig — all 19 specials | `2273b8a` | M3 regression 17/17; phone 19/19 (`4ea8830`) |
| 6 | Browser baker; texlib (46 layers → Texture2DArrays, `World/Texlib.cs`, slot table); baked AO with exact layout parity (hash `8b3b5d82`); prop colliders; texlib sampling in `Level.shader` (anti-tiling, stairs, overlays, modelled detail, gel, relief, metalness) | `d7255a1`, `6067ee8` | smoke t6 / t6b 59.8 fps; web compare at the paving pose |
| 7.1 | Stage exporter `Tools/bake/pages/stage.js` (IWS1 meshes, materials, textures, lights, sky + IBL cubes) → runtime `StageLoader` / `StageMaterials` / `StageEnvironment`, `Inkwave/Prop`, `Inkwave/Env/Sky`; sun /π, SH ambient from hemisphere + IBL cube, reflections, fog; one shadow cascade; culling chunks; day ↔ dusk rotation per new match (TEMPORARY) | `0ef3c44`, `8263dbe` | smoke t7d 55.0 / dusk 56.9 |
| 7.2a | Murals in `Level.shader`; `StageAnimator` (boats, buoys, gulls + wing flap, ferris wheel, lighthouse); `StageGrade` (renderer.js grade + Khronos neutral tone map, render-graph pass) | `7ca1a9b` | smoke t7f 55.4 / 58.3; paving 144/106/102 vs web 141/100/87 |
| 7.2b | Sea: `Inkwave/Env/Sea` (open-sea SEA_VERT/FRAG), env uniforms as globals, deck distance field bake | `c77d5d6` | smoke t7g |
| 7.2c | `Inkwave/Env/Scenery` (patchScenery HZ_*), lighthouse beam, cloth (instanced, team colours), spawn pads + barriers (`StageDecor`); **post fix**: URP post off (UberPost double-gamma) | `fc62a3d` | smoke t7j 53.4 / 55.1; phone t7j day 45.0 / dusk 43.2 fps, 0 errors (`c8e6e96`) |
| 7.3 | Bloom (UnrealBloom, medium+ tiers), wet-ink coat (INK_LIGHTS / INK_LIGHT_MAPS / INK_SHADE), ambient probe fix (was ~1.9× bright), HDR captures, HDR glow vertex colours; 3 poses × day/dusk vs web (`Builds/Captures/r3-tidewater-*`) | cad927d | smoke t7k 39.9 / 38.3 (on battery; same-day baseline 38.0 / 39.1) |
| 8.1–2 | `Tools/bake/layouts.mjs` → `Resources/Stages/<id>/layout.json`, `World/LayoutData.cs`, double-precision build geometry, `GameMain.startMap`, `-smoketest-map`; `TidewaterLayout.cs` removed | bfccd82 | `LayoutCheck.All` 12/12 hashes |
| 8.k | kelpline: stage export day + dusk, `StageBlink` (blinking lamps), grates (`Level.shader` GRATE) | 89ff8e5 | smoke t8-kelpline 36.8 / 36.2 (battery), both teams ink |
| 8.s | saltpan + props.js spinners (`StageSpin`) | d2dce6d | smoke 55.5 / 57.5 |
| 8.t / 8.c | terraces, crossmarket (819k tris, the heaviest) | 0036e50, a8ca15a | smoke 53.8 / 54.6, 50.8 / 52.7 |
| 8.l | lockgate + marina water (`Sea.shader` MARINA, `Waterline.shader`, RG hull field, cloud panorama, far cube) | ff3427e | smoke 53.8 / 54.5 |
| 8.h | halyard, dusk lamp pools (`Level.shader` LAMP_LIGHTS), palm sway (`PROP_SWAY`), planar reflection (`MarinaReflection`, medium+) | 24d5fbe | smoke 52.0 / 52.6; lockgate with reflection 44.9 |
| 9.1 | stage × time rotation between matches (temporary), teardown; GPU leak fix (stage meshes, level mesh, AO) | 612dbf3 | `t9-rotate` 14 switches, graphics memory flat ~335 MB |
| 10.1 | FX part 1: `Fx/FxSystem.cs` = fx.js (pools: droplets, puffs, glows, rings + immediate marks, shells, beams + pillars, GPU motes; scheduler; every recipe) drawn as one dynamic quad mesh per pool (no SSBOs) + instanced shells / beams, `Shaders/Fx/Fx*.shader` (GLSL ported, three-space math); `Fx/FxHooks.cs` = fxHooks.js (event bus + polling: shot trails, muzzle extras, hit splashes, special-ready sparkles + ring, charger glow / laser dot / beam trail, roller spray, bomb danger rings + beeps, slam / storm / super-jump layers, footsteps, dives, sea spray, feathers); droplets paint / speck / ripple the ink; `-smoketest-fx off` A/B switch | b282f9f | smoke t10 / roller / charger / booyah PASS, 0 errors; A/B 57.5 → 55.9 fps (−2.8 %); phone 39.6 → 39.8 fps, frames > 50 ms 25 → 20 |
| 10.2 | FX part 2: `Fx/ScreenFx.cs` + `Shaders/Post/ScreenFx.shader` = screenfx.js (full-screen composite after the grade + lens-ink metaballs; tone mapping moves after it while active), `Fx/SwimWake.cs` + the wake block in `Level.shader` = swimWake.js | bdfa54b | smoke t10-screen / t10c PASS, 0 errors; A/B 53.1 → 54.3 fps; **phone regression open**: 39.8 → 35.1 fps (PORT_LOG) |
| 11 | Audio: `Tools/bake/pages/audio.*` bakes audio.js / music.js (201 SFX incl. kit sounds, 6 songs as intro + seamless loop) → `Resources/Audio`; `AudioSystem` (voice caps, merge window, 3D rolloff, taper), `MusicPlayer` (scheduled loops, beat-matched changes, duck), main.js event → sound wiring + ambience | da64c86, eb63984 | smoke t11 PASS, 0 missing clips |
| 12 | UI foundation: `Tools/bake/woff2.mjs` (WOFF2 → TTF, no user files needed), `Tools/bake/pages/ui-art.*` (two-tone icons, glyphs, logo splats, stage art), `UiTheme`, `UiKit`, `UiIcons` | f290f70 | Chrome TTF = WOFF2 render; icon contact sheet |
| 13 | Full HUD (hud.js) + minimap (GPU ink) + map diorama + Super Jump planning; touch-safe layout; HUD art bake | web-parity | 7 smokes PASS incl. touch 20:9 + left-handed; Ink.Hud 0.76 ms |
| 14 | Menus + flow: title over an attract match, main, mode, stage select, loadout, settings (touch + camera tab, button size / opacity / left-handed), how-to, credits (MIT), pause, results + XP; `Settings` → `colorsplash.settings`, `Profile`; Android back; pause on backgrounding; `Dev/MenuWalk.cs` | eb63984, e843caf | menu walk 16:9 + 20:9 PASS (17 screens, 0 errors); persistence relaunch ok |

## 5. In progress — Task 9 (M4 close): what is left

Done: every stage dressed and playable day + dusk (`-smoketest-map <id>`, `-smoketest-time dusk`); between matches the
game rotates stage × time (`GameMain.startMatch`, temporary until the menus) with a clean teardown.

1. **Size budget (step 2):** the plan wants the APK under 150 MB. With all 7 stages it was 180.2 MB (`Builds/build_android.log`:
   textures 210 MB + stage bytes 386 MB before compression). Android builds now park the desktop-only texlib 512 set
   outside Resources and store the AO lightmaps as EAC R11; the sky / env cubes are RGBE (half the bytes); Gradle's
   incremental packaging left 20 MB of holes in the APK, so builds now start from a fresh one: **142.9 MB (136 MiB), under
   budget** (step 2 done for size). LZ4HC made it worse (309 MB: the APK's deflate packs the stage bytes far tighter). Next levers if needed: dedupe the prop atlas `t0` (the same 2048² in 6 stages), prop LOD on
   the low tier, zones-only lightmaps until Task 16.
   With the audio + menus (Tasks 11–14) it reached 155.3 MB; Android audio overrides and the stage texture dedupe (`Tools/bake/dedupe-stage-tex.mjs`, `Resources/Stages/_shared`) bring it to **147.6 MB**. Re-run the dedupe after any stage export.
2. **Texture memory per stage on the low tier** (step 2): not measured on the device yet.
3. **Phone gate (step 3):** the user plays at least 3 stages by touch (the rotation brings a new stage each match).
   The Task 7 verdict is also still pending (§10).
4. **See-through window** (levelMaterial `uSeeOn`): deferred to Task 13 (HUD).

## 6. Remaining tasks (8 → 19), in order

**Web-parity count (2026-12-26, user request): 33 pending at the start** = 30 web features + Boss Battle (optional) + 2 release items (phone fps regression, release build). Status: A done; B done (medals, locker); C done (showcase); D first pass (rules, flood, bots, HUD, marks — zones dressing export + bot tuning + 6-stage smokes left); E, F, G open. Groups: A HUD/map 15 (Task 13 — done), B menus 2 (locker, results medals), C showcase 3 (Task 15), D Zone Control 5 (Task 16), E character polish 5 (Task 18), F Boss 1 (Task 17, ask first), G release 2 (fps regression, Task 19). Excluded by earlier decisions: Online / lobby / Cargo stage, news pop-ups, retired weapons, desktop-only settings.

The full instructions are in the plan; this is the condensed to-do list.

- **Task 9 — M4 close:** rotation done (§4 9.1); APK size and texture memory budget (APK under 150 MB), phone gate with
  at least 3 stages played by the user (§5).
- **Task 10 — FX (M5):** DONE (§4 10.1 + 10.2).
  - port fx.js (pooled particles via instanced draws, not ParticleSystem), fxHooks, screenfx (uGUI overlay) and
    swimWake (the ink wake in `Level.shader`: `uWake*` / `uSwimH/F`);
  - `FxStubs.cs` is the contract;
  - smoke with roller / charger / booyah; keep the fps drop under 10 %.
- **Task 11 — Audio (M5 close):** DONE except the phone listen (§4).
  - bake audio.js / music.js through OfflineAudioContext in Chrome → WAV + `audio.json`;
  - port `AudioSystem` (48 voices, 24 loops), `MusicPlayer` and the mixer;
  - smoke must log 0 `missing clip`;
  - the user listens on the phone.
- **Task 12 — UI foundation:** DONE (§4; the fonts were decoded from the repo WOFF2, no user files needed). Bake the icons, art and map thumbnails in the browser; add `UiIcons`, `UiTheme` and `UiUtil`.
- **Task 13 — Full HUD:** DONE (§4) except the phone touch check.
- **Task 14 — Menus and flow:** DONE except the phone touch / backgrounding check (§4, §10).
  - title → setup → loadout → match → results, plus settings persistence (`PlayerPrefs` `colorsplash.settings`),
    credits (MIT + "Original game: INKWAVE by Jayden Davis") and pause on app backgrounding;
  - remove the day/dusk rotation;
  - add `Dev/MenuWalk.cs`.
- **Task 15 — Showcase:** DONE (pedestal, podium, locker) except the M6 phone gate.
- **Task 16 — Zone Control (M7):** first pass DONE (PORT_LOG); left: zones stage-dressing export (terraces chapel etc.), bot capture tuning, smokes on the other 6 stages, phone check.
- **Task 17 — Boss mode:** optional. **Ask the user first.**
- **Task 18 — Character material polish:** cloth graphics, parallax iris, gummy hair, tank gauge; the lid and mouth
  rigs baked as blend shapes.
- **Task 19 — Release (M8):** device profile, release AAB (keystore from env vars; the user creates it), no INTERNET
  permission, icon/splash (ask the user, no INKWAVE branding), a profiling pass on the device.

## 7. Deferred optimisation pass (user decision 2026-10-31: features first, then one pass "smooth as slime")

Phone (OPPO CPH2371, low tier) averages: M3 52–59 fps → Task 7.1 40.8 / 38.2 → Task 7.2 45.0 / 43.2 (day / dusk).
Known costs and hitch sources, in rough order:
- the stage dressing is about 677k triangles on the low bake: lower the prop LOD for the low tier, cull more
  aggressively, give far scenery a cheaper shader;
- the per-pixel cost of the sea shader (four wave taps, sky gradient, haze) and of the texlib sampling (hex
  anti-tiling = 9 taps);
- the 512 texlib set and all stages' `.zones` lightmaps ship in the Android build: strip them;
- first-use shader compiles (add a warm-up), per-frame allocations in specials (`G.actors.ToArray` …) and the
  `StageDecor` cloth draws (a new MaterialPropertyBlock per batch);
- the smoke's own screenshots freeze the phone about 0.5 s, so ignore min fps in phone summaries;
- bloom costs about 2.8 fps on the Windows iGPU (medium / high tiers only; the phone's low tier skips it);
- the marina planar reflection costs about 9 fps on lockgate on the desktop high tier (53.8 → 44.9; medium+ only, as the
  web; the reflection camera renders without shadows);
- crossmarket's dressing is 819k triangles (the heaviest stage);
- managed memory grows about 1 MB per stage switch (`t9-rotate`); GPU memory is flat;
- every stage's dressing ships in Resources (kelpline adds 50 MB on disk; the Windows build is 428 MB): strip the
  zones-only and desktop-only data on Android, and consider loading stages from AssetBundles / Addressables.

## 8. Decisions in force (do not re-open)

- Offline only (no Online mode). Rebrand "Color Splash", `com.zoiko.colorsplash`. Keep the MIT credit.
- Squid form IS ported (the "no squid" rule is only for the sibling PaintBattle project, which is never touched).
- Port `physics.js` instead of using PhysX. Keep JS names. Bake static procedural content; port runtime code and
  shaders.
- The stage dressing loads at runtime from `Resources/Stages/<id>/`; no editor prefab importer.
- `StageEnvironment` replaces the plan's name `Environment`, which would clash with `System.Environment`.
- The phone uses the `low` tier; the texlib is 256 on touch and 512 on desktop high.
- Commit after each task. **Push only when the user asks.** No sub-agents. Never kill the user's Unity editor.

## 9. Pitfalls (paid for already)

- **URP post must stay off** (`renderPostProcessing = false`). URP's UberPost converts linear → sRGB when it believes
  it is the last pass, so the grade pass after it encodes twice: players only, crushed and over-saturated. Whether
  UberPost is stripped varies by build (`player.log`: "UberPost is not supported").
- **PowerShell 5.1** `Get-Content -Raw` reads UTF-8 as ANSI and mangles `—`/`→`. Edit UTF-8 docs with Edit, Bash or
  Node, never with a PowerShell read-modify-write.
- **Unity colour API:** `Material.SetColor` and `Light.color` treat values as sRGB. Write three's linear colours with
  `SetVector`, and give lights `linear.gamma`.
- **GLSL → HLSL:**
  - `mat2(a,b,c,d)` is column-major: write a `float2x2` by rows so that `M*v == mul(M,v)`;
  - `mod` ≠ `fmod` for negative values;
  - world-keyed patterns read the three-space position (z negated); cross products flip under the mirror.
- **Cube maps** baked in three space are rearranged for Unity's mirrored world on load (+Z ↔ −Z, s/t flips).
- **JsonUtility** cannot read nested arrays or dictionaries: the exporter flattens them. Missing arrays come back
  empty, never null.
- **Merged meshes** spanning the whole stage defeat culling: StageLoader chunks them (cells ≥ 20 m, ≤ 8×8).
- **Batch captures:** never use `-nographics`; the first render of a session misses lighting (do a warm-up capture).
  Cloth is drawn from `beginCameraRendering` with `[ExecuteAlways]` so that captures see it.
- **Headless Chrome:** use `--angle d3d11`; the web game reaches `playing` after about 45 s. A CDP screenshot of the
  game is blank: render, then read the canvas.
- **HDR vertex colours:** props.js `glow` pieces multiply their vertex colour by up to 6 so they bloom. Any exporter or
  loader that stores colours in 8 bits clips them (the stage exporter now writes half floats for those meshes).
- **Unity SH:** `SphericalHarmonicsL2.AddDirectionalLight` evaluates to about 2× straight on; project the ambient
  probe by hand (StageEnvironment.ambientSH).
- **Frame-rate records** depend on the laptop's power state: on battery the same build runs ~30 % slower. Before
  calling a regression, rebuild the previous commit and rerun it under the same conditions.
- **Captures** render into an HDR target (GreyBoxTools.Capture); an 8-bit target clamps the frame before bloom and
  tone mapping.
- More in `docs/PORT_LOG.md` and plan §A4: layout-hash parity, partial-class init order, kit registration, skinned
  rest positions, and so on.

## 10. Waiting on the user

- **Menus + audio on the phone (Tasks 11 + 14):** navigate every menu by touch, play a match, press home mid-match (expect the pause menu, then resume with sound), and listen (shots, splats, swim, music, the judge drum roll). APK: `Builds/Android/ColorSplash.apk`.

- The phone verdict on Task 7 (does Tidewater with the full dressing feel smooth enough by touch, day and dusk?) and
  a first look at kelpline (the APK built in round 2 has both; until the menus, use the smoke args or the editor's
  Inkwave ▸ Play menu to pick kelpline).
- Later: font files (Task 12), Boss mode yes/no (Task 17), release keystore + icon art (Task 19).
