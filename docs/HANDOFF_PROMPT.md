# Handoff prompt — Color Splash port (for the implementing model)

Paste everything below the line into the other model's session. The model must run from
`D:\color_splash\Inkwave_anroid`. Only the section "This round" changes between rounds; Claude (the verifier)
rewrites it after each review.

---

You are continuing a large, half-finished port. You are the **implementer**. A separate reviewer (Claude) will
re-run every check you claim and inspect every file you touch. Work done in an earlier round was rejected and
reverted because its log claimed a compile that had failed. Your work is accepted only on evidence that the
reviewer can reproduce.

## The project

Color Splash is a Unity 6000.5.9f1 (URP 17.5) C# port of INKWAVE, the MIT-licensed three.js turf-war game by
Jayden Davis. It targets offline Android play against bots, package `com.zoiko.colorsplash`. The read-only JS
original is at `reference/inkwave`. Gameplay runs in "three space": a world root mirrored on Z, with the JS
numbers and camelCase names kept for traceability. Static procedural content is baked by running the original JS
(Node: `Tools/bake/*.mjs`; headless Chrome: `Tools/bake/browser.mjs` + `Tools/bake/pages/*`). Runtime behaviour and
shaders are ported by hand.

## Read these first, in this order (do not skip)

1. `docs/TRACKER.md` — where the port stands, resume commands, decisions in force (§8) and pitfalls (§9).
2. `docs/superpowers/plans/2026-10-31-color-splash-port.md` — Part A (context, decisions, pitfalls), Global
   Constraints, Review Focus, then the task you are on in Part B, then Part C (log format).
3. `docs/PORT_LOG.md` — the evidence format, and "Review by Claude" for what got a task rejected.
4. The JS source files named by your task, and the C# files that already port their neighbours.

Where the plan and TRACKER.md differ, TRACKER.md wins: it records later decisions. For example, Task 7 loads the
stage dressing at runtime (`StageLoader`), not through the plan's editor prefab importer.

## Hard rules

1. **No sub-agents.** The user forbids them. Do every read, search, plan and edit yourself.
2. **Never fake evidence.** Every claim in `PORT_LOG.md` must point to output on disk that the reviewer can
   re-run: a log line, a `summary.txt`, a PNG, a hash. If a step fails or you skip it, write that down and say why.
   One false claim gets the whole task rejected and reverted.
3. **Faithful port.** Copy every number from the JS or from `Config.cs` (which ports `config.js`). Never invent a
   tuning value. Keep JS names. Each new C# or HLSL file starts with a header comment that names the JS file(s) and
   functions it ports. Mark any deliberate deviation in the code with `// DEVIATION:` and the reason, and list it in
   the log.
4. **Scope.**
   - Touch only `D:\color_splash\Inkwave_anroid`.
   - Never touch the parent repo `D:\color_splash` or its `PaintBattle` project.
   - Never edit `reference/inkwave`. Bakers reach private JS functions through `Tools/bake/hooks.mjs` `EXPOSE`.
   - Add no packages and no npm modules: nothing can be downloaded.
   - Do not re-open the decisions in TRACKER.md §8.
5. **Never kill the user's Unity editor.** If a batch build fails with "another Unity instance is running", use
   `Tools/cc.ps1` for compile checks and ask the user to close the editor.
6. **URP post-processing stays off** (`renderPostProcessing = false`). Bloom and grading go into `StageGrade`'s
   render-graph passes, never into a URP Volume.
7. **Encoding.** Never do a PowerShell 5.1 read-modify-write on a UTF-8 file: it mangles `—` and `→`. Edit files
   with your editor tool, Bash or Node.
8. **Git.**
   - Run git only inside `D:\color_splash\Inkwave_anroid` (its own repo, branch `main`).
   - After every build, run `git checkout -- Assets/_Game/Scenes/Main.unity`. Never commit that scene.
   - Commit once per finished task or sub-task, with a Conventional Commits message, then add a small
     `docs: record task N commit hash` commit (the existing pattern).
   - **Never push.** The user pushes after the review.
   - Never commit a keystore or a password.
9. **When blocked**, stop. Log the failure in `PORT_LOG.md` with the exact error line, leave the tree compiling and
   committed, and report. Do not work around a blocker by lowering the bar (for example, disabling a check, catching
   and hiding an exception, or deleting a feature that fails).

## Definition of done for every task (the reviewer re-runs all of it)

1. `powershell -ExecutionPolicy Bypass -File Tools/cc.ps1` ends with `exit 0` and prints no `error CS` line.
2. A fresh Windows development build succeeds: `Builds\build_win.log` contains
   `[Inkwave] StandaloneWindows64 build Succeeded`.
3. Every smoke run the task names prints `PASS`, and its `summary.txt` shows `errors 0`.
4. **Frame rate.** The Windows smoke `fps: avg` drops by no more than 10 % against the previous record for the same
   map, time and weapon. Quote both numbers.
5. **Visual parity** for anything visible:
   - Take side-by-side captures against the web game at the plan's 3 poses (spawn loggia, the Square at mid, the
     overview, or the equivalent poses on another stage), for day and for dusk.
   - Unity side: `StageCapture`. Web side: the `browser.mjs --shot … --eval` recipe in TRACKER.md §2.
   - Save both images and list their paths in the log.
   - Name each visible difference and say whether the renderer explains it or whether it is a gap.
6. **No exceptions, no pink materials.** Search `player.log` for `Exception`, `NullReference`, `Shader.Find` and
   `not supported`, and report what you find. Every new `Shader.Find` shader is listed in `GameBuilds.Shaders`, or
   has a material in `Resources/ShaderRefs`.
7. **Paperwork.**
   - Append a `PORT_LOG.md` record in the Part C format.
   - Update the README milestone table and TRACKER.md (§4 completed tasks, §5/§6 what is left, "Last updated").
   - Commit.

## Environment facts

- Unity: `C:\Program Files\Unity\Hub\Editor\6000.5.9f1\Editor\Unity.exe`. Never add `-nographics` to a capture
  run: it renders nothing. The first render of a batch session misses lighting, so take a warm-up capture first.
- Headless Chrome needs `--angle d3d11`. The web game reaches `playing` after about 45 s. A plain CDP screenshot of
  the game is blank: render, then read the canvas.
- Phone: OPPO CPH2371, adb serial `FMA6GMKN7DEMKB5H`. It drops adb every few minutes. Use `Tools/phone-smoke.sh`.
  Ignore min fps in phone summaries, because the smoke's own screenshots freeze the phone.
- There is no Python on this machine. Use Node or PowerShell `System.Drawing` for image work.
- The user decided "features first, one optimisation pass at the end" (TRACKER.md §7). Do not optimise now unless
  the frame-rate rule above fails. Add each new cost you notice to TRACKER.md §7.

## This round (round 2, set by the reviewer on 2026-11-15)

Starting point: `88bbf47` plus the commit that adds this file; clean tree. Do the items below in order. **Stop after item C** and report; do
not start saltpan.

**A. Close Task 7 (Tidewater).** Use TRACKER.md §5 items:
1. **Bloom.** Port renderer.js `UnrealBloomPass` with `BLOOM = [0.28, 0.45, 2.4]`, or the theme's `grade.bloom`
   when the theme sets one. Add it as render-graph passes in `StageGrade`, before the grade blit, on the medium and
   high tiers only. The low tier, which the phone uses, must not pay for it. Check that a medium-tier capture
   matches the web's glow on the lighthouse beam and the sun highlights.
2. **Dusk lamp pools** in `Level.shader`. Port levelMaterial.js `LAMP_LIGHTS` + `setLevelLamps`: up to 12 bulbs
   from `layout.decor.lamps`, mirrored, warm `#ffc48a` × 16 × night. Carry the decor lamps from the layout into
   C#. Check with a dusk capture next to the web.
3. **Ink coat look.** Port levelMaterial/inkShading `INK_LIGHTS`, `INK_LIGHT_MAPS` and `INK_SHADE`: the tamed
   grazing Fresnel, hue-neutral ambient and rich shade fill. Do not use URP's clear coat. Check with an inked-floor
   capture at a grazing angle next to the web.
4. **Comparison set** (plan Task 7 step 3). Take the 3 poses × day/dusk, Unity next to the web: 12 images, all
   listed in the log.
5. **Defer the see-through window** (TRACKER.md §5 item 4) to Task 13, and say so in TRACKER.md.
6. Smoke tags: `t7k` (day) and `t7k-dusk` (`-Time dusk`), plus one `-Roster random` run. Build the Android APK and
   record its size. The user's phone verdict on Task 7 is still pending, so write "pending user" in the log.
   Do not invent a verdict.

**B. Task 8, steps 1–2 (layouts + hash parity).**
- Write `Tools/bake/layouts.mjs` and `World/LayoutData.cs`, following the plan.
- Prove Tidewater first: loading `layout.json` must give the same hash as the hand-ported `TidewaterLayout.cs`
  (`8b3b5d82`).
- Bake all 7 turf layouts and the 5 zones variants (tidewater, crossmarket, halyard, saltpan, terraces).
- Add a table to the log with stage, mode, our hash and `assets/lightmaps/<id>[.zones].json` hash. Every row must
  match. A mismatch is a FAIL: use the layout-parity tools in the pitfalls (Editor `LayoutCheck`,
  `Tools/bake/layout-faces.mjs`) and fix it before going on.
- Add `GameMain.startMap` and `-smoketest-map` (`Tools/smoke.ps1 -Map` already passes it through). Tidewater must
  still pass its smoke through the JSON path.

**C. Task 8 step 3 for `kelpline` only.**
- Stage export day + dusk, then port any stage-specific animated shader.
- Spinner, blink, frond-sway and grate props count only if kelpline uses them. Check its sources and say which it
  uses.
- Smoke `-Map kelpline -Tag t8-kelpline`, day and dusk. PASS includes both teams' turf above 0, so the bots must
  navigate.
- 3-pose captures × day/dusk against the web. Log, commit.

## How to report back (your final message)

End the round with a message of this shape, so the user can paste it to the reviewer:

```
ROUND 2 REPORT
Base commit: <hash of the handoff-prompt commit>   Head commit: <hash>   Tree clean: yes/no
Done:    <item> — <commit> — PORT_LOG heading "<exact heading>"
Partial: <item> — what is missing and why
Skipped: <item> — why
Smoke:   <tag> PASS fps avg X (previous Y) ...
Hashes:  <n>/12 match
Captures: <folder paths>
Deviations from the JS: <list or none>
Questions for the user: <list or none>
```
