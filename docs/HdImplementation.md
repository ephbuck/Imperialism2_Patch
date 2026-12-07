# HD map and cohesive UI

Updated November 20, 2026. This is an **opt-in implementation under gameplay validation**, not a completed HD release. The normal multiplayer/audio installation remains in legacy mode unless the startup patch and `windowed-map.ini` marker are installed together.

## Implemented

- Native-density expanded map at 1×. The mouse wheel zooms the detail map in 25% steps up to 2×. The native viewport shrinks as the map zooms, so the minimap marker and map hit-testing follow the area on screen.
- One immutable `HdLayout` supplies map bounds, UI placement and inverse input mapping. The sidebar targets 20% of client width; the complete native controls must fit and the map retains at least 576x512 pixels. Effective scale combines automatic sizing, `UiScale` and reported Windows DPI, then limits to fit. The limit is logged explicitly.
- Top status text and the bottom ribbon stay centered over the map. The top rail and sidebar filler use the untouched backdrop from picture 1031 in `Data/MapView.rsrc`, so the frame can extend without repeating live labels or controls. Continuous molding fills the width and the decorative ends stay at the outer edges. The sidebar keeps all four Explorer information rows together and extends the stone shafts down to the complete help and end-turn bases. The HD renderer reads picture 808 from the installed `Data/GWorld.rsrc` and caches its indexed artwork and transparency. The map-frame artwork scales with the adjoining trim, and the right-edge ornaments follow their original sidebar rows during resize.
- Bounded 110-slot streaming cache, exact tile ownership checks at all four recovered selection/background readers, and on-demand native terrain regeneration after eviction. The inline native object and signed-byte slot format are unchanged.
- Native camera, clipping, minimap, and animation retention dimensions use the map viewport. Map input converts the displayed point to a native map pixel. Live tracking uses the real cursor rather than a clamped legacy position.
- Expanded native map bounds are scoped to drawing and related rendering operations. Outside that scope, the native root retains its original map bounds so sidebar and minimap clicks reach their controls.
- Edge scrolling starts after a 120 ms hover inside the configured band. The compositor slides between native camera positions over 100 ms. Map clicks follow the frame on screen, including at 2×. Menus and mouse capture pause edge scrolling, and sidebar controls keep their mouse gesture through release.
- The native selected-unit flash draws to the HD map backing. Animation ticks that invalidate map tiles queue a bounded redraw on the game thread, including tiles beyond the original 576×512 viewport. When a larger window pushes the camera back inside the map, the native camera setter also moves the animation rectangles. The game still advances frames and alternates the selection phase on its own idle schedule. F9 diagnostics count animation redraws and selection flashes.
- Sea-zone borders use the current map viewport when rejecting offscreen segments. The native sea-border pass still handles fog, world wrapping and line drawing.
- Pointer decoding preserves the native fixed camera-origin point at `0x75C010`, even when native scrolling occurs inside a mouse dispatch. Replacing this internal origin with the pointer causes camera jumps; pointer-driven tile selection still uses physical map coordinates.
- The minimap viewport marker derives width and height independently from the actual visible map pixels, at the native bitmap's two pixels per 64-pixel terrain pitch. It follows the camera and minimap bitmap origin, rounds each span to the nearest minimap pixel, and refreshes after layout changes. Minimap drawing acquires the live minimap even when the native size setter has not run. Native click/drag geometry receives the corresponding covered tile counts; inactive/non-map drawing keeps the original marker path.
- Full-screen management pages fit their native 800x600 canvas to the available window independently of the map sidebar scale. At 1280x900, transport, production, trade and research now use a centered 1200x900 canvas instead of 957x718. Text and controls grow together without cropping or changing the original aspect ratio. Native cursor-polling controls use this canvas's inverse coordinates while the map is hidden, rather than receiving a stale map proxy.
- Live interface glyphs on the scaled canvas are drawn at the pane's output resolution with the original fonts and grayscale antialiasing. The compositor checks each original glyph region against the published pixels before replacing it, so overwritten labels and later artwork are preserved. This covers the status rail, unit panes, management pages, and in-game menus. Native menu edit controls scale their fonts with their bounds. Separate help and prompt windows use grayscale rendering at their own native dimensions. Lettering baked into artwork and movies remains bitmap artwork.
- The magnifying glass switches between the fitted native ocean overview and the expanded detail map. The HD compositor and input routing recognize when the game has parked the detail pane offscreen and redraw it when it returns.
- Coalesced presentation, resize/DPI layout generations, windowed/borderless modes, configuration reload and diagnostic captures. A new layout is redrawn before its map is presented or used for map input.
- The entire composed frame is assembled in a separate GDI bitmap and published with one BitBlt. Sidebar filler, controls and menu clears never draw directly to the visible destination. Background-erase messages no longer publish a frame from inside an unfinished native paint; presentation also waits until map-drawing scopes finish. The extra frame backing is replaced on resize and released on shutdown.
- Map transfer borrows the native DIB's HBITMAP (`DIB+8`) for one BitBlt, flushes that copy, and restores the borrowed bitmap's previous selection. The engine retains ownership. If the bitmap cannot be selected/copied, the existing raw-DIB path remains available. This removes the slow StretchDIBits conversion in the usual map path while retaining complete native redraws. Static UI textures are composed once per layout; live controls still update on every frame. Background and copy DCs are released on layout replacement.
- Edge scrolling suppresses blocked north/south requests at the actual camera limits. The native setter otherwise invalidates the entire map even when the camera cannot move. Horizontal movement at a corner remains available.
- Exact executable digest checks, native signatures, startup rollback, protected code writes, instruction-cache flushing, and executable trampolines with tracked rollback allocations.

The bitmap UI scales the original artwork and interface text together. The map uses the game's original fonts at larger sizes as the window grows, with lighter cyan sea names. The native renderer measures and centers labels at their selected font size. Full map draws remain the correctness path. The optimized bitmap transfer and measured 4K scrolling timings are documented below.

## Build and use

Use a copied legitimate installation. The default installation target is the isolated `obj/graphics-game` sandbox. The patcher accepts the researched patched GOG 1.03 image (`998384BB...7CA7CC`) or its exact startup-patched image (`BE5DA3D7...8E4FAE`), and refuses other digests.

```powershell
# Compile without changing an installation:
.\src\BuildWindowedMap.ps1 -BuildOnly

# Compile and deploy into the existing isolated copy:
.\src\BuildWindowedMap.ps1

# Or explicitly select another copied installation:
.\src\BuildWindowedMap.ps1 -GameDirectory 'X:\Copies\Imperialism II HD'
```

The build embeds the managed renderer into `dplayx.dll` and adds a startup thunk to the copied executable. It backs up existing EXE/DLL files once as `*.before-windowed-map`. Assets, music and saves are not replaced. The production build also compiles the optional renderer because the IL export references its startup class; without the marker/startup patch, it does not install graphics hooks.

Add this section to the copied installation's `dplayx.ini`:

```ini
[Graphics]
WindowWidth=1920
WindowHeight=1080
UiScale=1
MapTextScale=0
SidebarFraction=0.20
EdgeScrollMargin=128
NativeBitmapCopy=1
Borderless=0
```

`WindowWidth/Height` are requested client pixels, limited to 800x600 through 3840x2160 and the monitor's available window area. Borderless mode uses the selected window's monitor at its current resolution, up to those limits; it does not change desktop display settings. At ultrawide aspect ratios, the sidebar can occupy less than 20% so the complete column fits vertically. `UiScale` is an accessibility multiplier, not map zoom. Invalid numeric values are ignored or bounded.

`MapTextScale=0` automatically raises map label sizes from 100% at an 800-pixel-wide client to 125% at 1920 pixels and above. Use a value from `1` to `1.5` for a fixed scale. `1` selects the original sizes and colors. Press F8 to reload the graphics settings.

`EdgeScrollMargin` is the activation distance in physical map pixels (default 128, bounded to 8-128 and at most one quarter of the smaller map dimension). Reduce it for a narrower activation band. F8 reloads this setting.

`NativeBitmapCopy` defaults to 1. Set it to 0 and press F8 to use the previous raw-DIB conversion path for diagnosis. Automatic fallback remains available if borrowing the native bitmap fails.

- **F8:** reload the graphics section and apply its requested size/layout.
- **F9:** save UI/map backing buffers, a composed frame PNG and geometry/performance counters in `hd-captures` beside the copied executable.
- **F11:** switch between windowed and borderless presentation.
- **Mouse wheel over the detail map:** scroll up to zoom in and down to return to 1×. The camera follows the pointer in the game's native tile-sized steps. The magnifying glass still opens the ocean overview.

For legacy mode, close the copied game and rename `windowed-map.ini` to `windowed-map.disabled`, then restart. The startup thunk calls ordinary COM initialization and installs no graphics hooks. To restore installation files completely, close the game and copy the preserved `Imperialism II.exe.before-windowed-map` and `dplayx.dll.before-windowed-map` back over their corresponding files. Preserve the backups and saves.

## Evidence and newly resolved questions

The current original-map baseline was reproduced in the isolated copy using REA/Frida: map origin (10,58), viewport 576x512, camera (4160,1344), and a final source rectangle offset by the 64-pixel guard. Runtime Evidence `ev_f628ecc514f8af4d9dbf7d32d2c7c6f8a6fdce9c964e7ca0a6ce91c891fcf0f7`; local complete bundle: `obj/hd-validation/rea-baseline.json`. The loaded DirectDraw module was the system DLL. The observation is instrumented and is not a performance benchmark.

The pre-existing windowed build was played to the same save at 1280x900. Additional terrain was visible, together with black UI gaps and decorative pieces at the old map edge. A native DIB dump confirmed that the map-edge pieces were already inside the tactical surface, rather than a final-composition artifact. Runtime dump Evidence `ev_1d2cbf315194a8b1722b522c8abcc1633dd1e2d57a89b8a951c96ac100ecf525`; local investigation bundle: `obj/hd-validation/rea-hd-investigation.json`.

Focused static evidence retained in this repository:

- [cache-consumers.json](evidence/hd-ui/cache-consumers.json), `ev_31023cb2d799afb59ef09043dccdcee6cd965e8ef4c3be97f73795ddbb499ce1`: existing selection/background readers.
- [cache-neighbors.json](evidence/hd-ui/cache-neighbors.json), `ev_70fc35e31097506cb7d0b1ad01206f8c00e5c16e8046f886ef73c8b739b996cf`: the previously missed fourth reader at `0x559BF1`. A bounded byte-pattern scan of `.text` also found exactly these four instances of the two recovered indexed-load encodings; that scan alone is not a proof that no other encoding/indirect reader exists.
- [map-frame-thunks.json](evidence/hd-ui/map-frame-thunks.json), `ev_1610f09aa69cf677d7dbf328e335d7093f76ea3d1c5b2e9ce977da3478e20484`: map-frame thunk resolves to `0x60A240`.
- [map-frame-body.json](evidence/hd-ui/map-frame-body.json), `ev_6a617135cd536d28906a8902d5f1cfae4deb8a9f3f19d5cc73fb050ac3bc9422`: two masked 58x512 source strips and a fixed 518-pixel right offset. Only its map-Draw call is replaced; unrelated callers keep native behavior.
- [sidebar-runtime.json](evidence/hd-ui/sidebar-runtime.json): the sidebar received correct logical coordinates before the bounds fix, but the expanded native map intercepted them. After the fix, minimap recentering changed the camera to (4800,1280); an idle observation verified native hit-test bounds were restored to 576x512 while drawing used 1012x795. The observed allocation indices stayed within the 110-slot cache.
- [edge-scroll-handler.txt](evidence/hd-ui/edge-scroll-handler.txt): ordinary Rizin disassembly of the native root handler at `0x4B6C60`, its guarded point conversion at `0x4B6CE8`, four-pixel bounds, throttle and direction dispatch. The existing installed Rizin was used directly because the REA MCP provider's executable was not on PATH. This file is explicitly not REA Evidence. [edge-scroll-runtime.json](evidence/hd-ui/edge-scroll-runtime.json) retains REA/Frida observations associating the live root's mouse virtual method with thunk `0x4082CE`, which resolves to that handler. The later boundary probe had no retained hits; it does not establish execution of those boundary tests.
- [edge-scroll-fixed-runtime.json](evidence/hd-ui/edge-scroll-fixed-runtime.json) observes the revised boundary path reaching native directional dispatch. [edge-camera-origin-runtime.json](evidence/hd-ui/edge-camera-origin-runtime.json) observes the fixed native camera-origin point `(0,0)`, the native map/controller association, and a signature-checked live camera-origin decoder bypass used to test the origin-preservation correction. The permanent managed fix preserves that specific point rather than patching the decoder call; the live test mutation lasts until restart. Runtime instrumentation is not a performance benchmark.
- [minimap-before-runtime.json](evidence/hd-ui/minimap-before-runtime.json) observes a 1012x795 map while the minimap still used the original `(10,9)` spans after layout refresh. [minimap-fixed-runtime.json](evidence/hd-ui/minimap-fixed-runtime.json) retains updated minimap spans after wide and tall layouts. [minimap-marker-native.txt](evidence/hd-ui/minimap-marker-native.txt) is ordinary Rizin disassembly of the native size setter, bitmap-origin computation and marker block, not REA Evidence. [minimap-pixel-checks.json](evidence/hd-ui/minimap-pixel-checks.json) records actual white-pixel bounds from captured native UI buffers: 32x25 for map 1012x795, 91x38 for 2902x1229, and 30x53 for 949x1701. Each capture's dimensions match independent rounding of map width/32 and height/32.
- [management-screen-runtime.json](evidence/hd-ui/management-screen-runtime.json) associates transport (2014), production (2011), trade (2009), diplomacy (2008), research (2300) and map (2012) with the native root view. This read-only trace guided the screen-coordinate fix; the subsequent manual interaction checks below used the rebuilt game without instrumentation.

- [scroll-copy-runtime.json](evidence/hd-ui/scroll-copy-runtime.json) retains the November 20 REA/Frida investigation. Stage observations (`ev_2d504a5a8dd91228f56debfbfb58c4b553727f207d2a4e35312779dca394aeb2`) put about 90 ms between final copy setup and completion, versus about 15 ms in terrain iteration in sampled full 4K draws. `ev_c6fc63d79645f0fdea51dfe1cd066893bdabfe986b9b384c83089f02bb1e345d` identifies the native DIB's bitmap handle at +8. A controlled same-frame GDI comparison (`ev_037a94b6ccca647d1c13232d4105b00585afdbfc9d60abac591ab11eddd2c6dc`) measured three raw-DIB copies at 90-93 ms and three bitmap copies at 5 ms, with zero differing RGB pixels. Its exact script is [benchmark-native-copy.js](evidence/hd-ui/benchmark-native-copy.js). Instrumented timings are diagnostic observations; final performance measurements below use a fresh process without instrumentation. An earlier invalid-pointer probe in this bundle is a failed observation, not supporting evidence.

Terminal partial instructions in bounded extracts are not evidence. Static observations do not establish execution. REA runtime records lack an authenticated executable subject; external file hashing, module paths and validated signatures provide the stated target association.

## Automated validation

```powershell
.\src\TestHd.ps1
# Geometry/rendering iteration without rerunning networking:
.\src\TestHd.ps1 -SkipMultiplayer
```

Executed successfully during this implementation:

- 205 existing viewport geometry checks.
- 13,746 HD layout and pane round-trip checks, including legacy, 1080p, 1440p, 4K, 3440x1440, fractional UI scales, and simulated 100/150/200% DPI inputs. Management canvases fill one available axis and remain independent of sidebar scale.
- 321 minimap geometry checks cover accurate viewport spans, width-only and height-only changes, camera/bitmap alignment, horizontal wrapping, fractional UI scaling, DPI, portrait and ultrawide layouts.
- 18,675 x86 cache checks, executing emitted stubs and the original eviction instructions. These include fourth-consumer coverage, regeneration callback arguments, stale owners, invalid slots, refusal/rollback and protected neighboring members.
- 39 native input fixture checks, including the shifted HD map origin, scaled pane boundaries, idle map-proxy availability at each UI boundary, and preserving the fixed native camera-origin query inside mouse dispatch.
- 1,984 edge-scroll checks execute the original native direction-classification instructions, testing 16/32/64/128-pixel margins and four map layouts against nine native view sizes, all four edges, corners, the band boundary, map interior, UI exclusion, margin limits, the 128-pixel default and inactive-map rejection. Added cases suppress blocked vertical requests while preserving horizontal corner movement and legal northward movement.
- 145 projection/bounds/callback checks: 36 execute the original game's projection instructions, including its vertical-output-first ABI and horizontal wrapping; four verify scoped native map bounds are restored; five execute the edge callback through its native ThisCall call-site shape; 100 alternate handled/fallthrough paths through the emitted minimap block stub, verifying owner arguments and balanced native exits.
- 666 actual GDI compositor/DIB/input checks at 36 resolution/DPI/UI combinations. These scan every output pixel for uncovered chunks and verify an actual 64x64 landmark remains 64x64 under UI scaling. They also cover complete lower-sidebar information, a first-loaded selected unit with populated labels, bottom-up/top-down DIB orientation, RGB555/RGB565 conversion and stable GDI handle counts across resizing. Management-page checks cover frame/control placement, cleared margins, inverse input coordinates and rejection of hidden-map cursor proxies. Enhanced-metafile recordings verify that map and menu presentations each send exactly one BitBlt to the visible destination. A counterfactual run using direct composition fails this check with 929 visible commands instead of one. New bitmap-copy fixtures compare every pixel in offset rectangles at odd source pitches for RGB555, RGB565 and 32-bit DIBs in both orientations; they check unchanged source pixels, restored bitmap selection, occupied-bitmap fallback and the diagnostic switch. Warm-frame fixtures confirm cached backgrounds still show live control updates.
- Rendering-probe fixture suite and JavaScript syntax check.
- Complete 12-stage multiplayer/world-sync integration suite against the HD-built DLL. The Windows firewall prompt raised by the test executable was not accepted or automated.

These fixtures do **not** establish gameplay, physical monitor DPI transitions, native modal ownership, native ABI coverage beyond the executed snippets, animation correctness or 4K speed. The local automated transcript is `obj/hd-validation/final-automated-tests.txt`.

## Remaining acceptance gates

Live visual checks now pass at 1280x900, 1920x1080, 3840x2160 borderless and 3440x1440 windowed, using the same loaded save and populated Explorer panel. The internal old map border and black UI gaps are absent, all four information rows remain visible, and the top/bottom groups are centered. Minimap recentering, Explorer selection, F8 resizing and F11 borderless transitions were exercised. The earlier firewall dialog no longer blocks these checks; its settings were not automated.

The corrected EXE/DLL were installed in `Imperialism II - Patched`, with timestamped `*.before-hd-ui-20261116-121710` backups of replaced files. This resolved the mismatch where that folder still contained the older renderer during the reported screenshot. The subsequent flicker fix is installed there as module `4b399b1a-1291-428d-9481-131a1b193656`, DLL SHA256 `29187C384079472DA446F9733CE9974C62E1220C19386057589288C826F8CB17`, recorded in its `hd-build.json`. The preceding DLL/manifest were preserved as `*.before-flicker-fix-20261116-123919`.

A fresh installed-game launch exposed an additional first-load case: a save with a selected Explorer could populate the initial background snapshot with text. The filler now repeats only a small empty texture beside the portrait and separate stone strips, instead of repeating the full row containing labels and icons. The new fixture poisons that old row with a marker. Live 1280x900 and 4K checks were repeated against the final installed DLL after this correction.

After the user reported frequent UI flicker, source inspection showed that the background and controls were being repainted in many operations on the visible DC. Offscreen frame composition fixes that exposure. The user exercised the buffered test copy at 1280x900 and confirmed "Steady now" while moving around the map. A later allocation-failure cleanup guard was added and all automated checks rerun before the normal installation was rebuilt. The open test copy was left running for the user; its saves remain in the sandbox. An attempted REA/Frida attach to the preceding process failed with VirtualAllocEx access denied, so no native runtime trace was claimed and no Frida session was created.

The subsequent edge-scrolling report exposed two separate issues: idle pointer queries lacked a map proxy, and the native handler tested the old view's outer four-pixel boundary. Adapting its boundary point enabled scrolling, but pointer substitution also affected a fixed camera-origin decoder call during mouse movement. Preserving `0x75C010` corrected the jumps. [edge-scroll-camera-steps.json](evidence/hd-ui/edge-scroll-camera-steps.json) records the permanent managed fix producing native up/right/left camera deltas of exactly 64 pixels on the requested axis, including repeated right/left steps. The user confirmed consistent panning, then requested a larger activation band. All automated checks were rerun with the 32-pixel default and configurable margins.

The edge-scroll handoff installed module `78a13853-cb72-4f8a-98ec-05a642d91abf`, DLL SHA256 `71AB6CF13376AD369E0DC147BA47147DC79D3A3A82917521B9BF2AF4AE7C5B61`, with `EdgeScrollMargin=32`. Previous normal-install files were backed up as `*.before-edge-scroll-20261116-131003`. The test copy was closed after authorized restart testing, and the normal installation was launched for handoff.

The user subsequently increased the normal installation's setting to `EdgeScrollMargin=128`. The committed configuration and source fallback also use 128, and the native classifier suite explicitly covers that margin.

The November 19 minimap/management-screen handoff installed module `3739b88b-4d71-4fe6-9f1e-30da69bfa505`, DLL SHA256 `F7F44B084D329CD3291F43145DF5F90B3644D1A972C557045081FE382D2F8C01`. The exact live-tested binaries were copied after closing the owned test process; prior normal-install files are preserved as `*.before-management-hd-20261119-231136`. The installed manifest, file hashes and startup log matched at that handoff. Assets, music and normal saves were not replaced. The normal launch reached the game's legacy low-disk warning, despite Windows reporting about 644 GiB free; that prompt was left for the user.

Manual checks used the isolated copy's populated Spain 1701 autosave. All four management screens rendered at 1280x900 with complete headers, sides and bottom controls. Production's Textile Looms allocation changed 16 -> 15 -> 16 and resource/labor displays followed; a Fabric trade offer was enabled and withdrawn. Research category selection, the Later Steam Engine details popup, Show All and Next Page worked. Research also rendered at 3840x2160 borderless and returned to windowed mode. Returning to the map preserved minimap recentering and its 32x25 marker. No turn was advanced, allocations/offers were restored, and no save action was performed. This is focused interaction coverage, not full economic simulation validation.

Uninstrumented diagnostic samples reported zero terrain restore misses/errors. GDI handles were 396 at 1280x900 and 4K, and 399 after the ultrawide window transition; this short run is not a leak endurance test. At 4K, presentation p50/p95 was 6.641/12.664 ms. Only seven native draw samples were collected (p50/p95 32.151/111.499 ms), so these are observations rather than an acceptance benchmark; the provisional interaction target is not established.

The pre-buffering installed-build 4K capture accumulated 223 draw samples, p50/p95 110.778/113.368 ms, with presentation p50/p95 9.237/15.485 ms and 396 GDI handles. This exceeded the provisional draw/interaction budget. The November 20 measurements below supersede this timing for the current copy path.

The November 20 final implementation retains full native map redraws. An incremental prototype passed several hundred frame comparisons after separating terrain from labels, but tracing showed that transfer conversion dominated its time; that prototype and its extra hooks were removed. The retained fix borrows the bitmap for fast copying, caches static UI textures, and suppresses blocked vertical edge requests.

The same copied Spain 1701 save at 3840x2160 (map 3036x1844) was panned continuously before and after the change in fresh uninstrumented processes. [Before](evidence/hd-ui/scroll-before-3840x2160.txt): 477 draw samples, median/p95 114.004/126.231 ms; presentation 7.412/9.347 ms. [After](evidence/hd-ui/scroll-after-3840x2160.txt): 600 recent draw samples, median/p95 28.303/33.521 ms; presentation 5.659/6.584 ms, 867 native bitmap copies and zero fallbacks. Both captures end at camera (5184,1216), with zero terrain restore misses/errors. These are rolling phase timings during panning, not end-to-end FPS or input-latency measurements. The original 64-pixel camera steps and native throttle remain; 60 FPS scrolling is not established.

The final tested build is installed in `Imperialism II - Patched` and the isolated copy as module `9318690e-5f3e-4cda-aa08-3fc38c60283a`, DLL SHA256 `584D4FB38AE008FA760FEE5F83EDF6D8F69E5D5F9839AF87AD1CF869BF89D023`. Normal-install EXE/DLL/manifest backups use `*.before-scroll-performance-20261120-123009`; installed file hashes match the tested manifest. The updated test copy is left open in windowed mode; the normal installation uses these files on its next launch. No turn was advanced and no save action was performed during the scrolling tests.

At the south camera limit (4416,1984), two captures taken while the pointer remained at the bottom edge both recorded exactly 1,646 map draws and 1,651 bitmap copies: [first](evidence/hd-ui/scroll-bottom-limit-first.txt), [second](evidence/hd-ui/scroll-bottom-limit-second.txt). The blocked native invalidation loop stopped. The final bitmap-transfer fixtures also exposed and corrected the old raw-DIB fallback's Y offset for partial top-down source rectangles.

The full HD release still has the following acceptance gates:

1. Complete live checks at 800x600 and 2560x1440 for the final build; repeat the matrix after further rendering changes. Inspect other populated sidebar states and long text, beyond the Explorer panel already checked.
2. Exercise selections before/after eviction, hover, right/double clicks, dragging, idle animation, scrolling, minimap recenter/indicator, seam/bottom limits and both worlds. Compare decoder outputs to visible tiles, especially beyond the old viewport. Confirm regeneration does not change native animation cadence or reenter unsafe draw state.
3. Native report dialogs currently retain their original unscaled map-relative placement; adapting them remains separate work. The four requested management screens and research detail popup have focused live coverage above. Verify remaining tooltips/modals, combat and other non-map screens, world/load transitions, minimize/restore, alt-tab and physical DPI/monitor changes. Native modal ownership and arbitrary regional clipping remain explicit runtime questions, not established capabilities.
4. Extend the uninstrumented scrolling measurements above to CPU usage, endurance and end-to-end input/frame cadence. Test machine: EPHRAIM-PC, i9-13900K, RTX 3080 Ti, 64 GiB RAM; primary 3840x2160 and secondary 3440x1440 reported by Windows. Record baseline and HD idle CPU, private/working-set memory, GDI handles, pan/selection frame cadence, draw/present p50/p95 and cache faults. Use a provisional p95 interaction target of 33.3 ms; qualify or optimize it from actual results. Draw and presentation counters are separate timings, not an end-to-end frame-time claim.
5. Compare incremental/background updates with forced full redraws; repeated resizes must settle without GDI/memory growth. Recheck legacy mode by disabling the marker. Two-process gameplay with HD/legacy combinations remains separate from the passing transport fixtures.

Local corrected captures are `obj/hd-validation/sidebar-fixed-1280x900.png`, `sidebar-fixed-3840x2160.png` and `sidebar-fixed-3440x1440.png`. The first two show the background-corrected build before frame buffering; the ultrawide capture predates that background correction. New minimap captures are `minimap-fixed-1280x900.png`, `minimap-fixed-3440x1440.png` and `minimap-fixed-1200x1800.png` in the same folder. Management captures are `transport-after-1280x900.png`, `production-after-1280x900.png`, `trade-after-1280x900.png`, `research-after-1280x900.png` and `research-after-3840x2160.png`; baseline captures remain alongside them. The final local automated transcript records 35,781 numeric checks, plus rendering-probe fixtures and syntax check; the earlier networking validation was run separately. The expected counterfactual failure is retained in `obj/hd-validation/flicker-regression-reproduction.txt`.
