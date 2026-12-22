# Colin McRae Rally 04: engine notes

Notes collected while building CMR04 Rewind. Addresses are virtual addresses in the 1.0 PC
executable the project was developed against (32-bit, image base `0x400000`, 3,756,032 bytes,
file offset = VA − `0x400000`). Rewind itself locates everything by signature, so these
addresses are for reading the code, not for hard-coding.

Tools: `python tools/cmr4re.py dis|xref|imm|str|dump ...` (see the script header).

## Executable

- Imports `d3d9.dll!Direct3DCreate9`, `DINPUT8.dll!DirectInput8Create`, `DSOUND.dll` (ordinals),
  `VERSION.dll`, `WSOCK32.dll`, plus the usual system DLLs. Rewind is a `dinput8.dll` proxy.
- No Large Address Aware flag by default (`IMAGE_FILE_HEADER.Characteristics = 0x10f`).
- Settings live in `HKLM\SOFTWARE\Codemasters\Colin McRae Rally 04` (32-bit view:
  `WOW6432Node`). The game has no UAC manifest, so its writes are redirected to
  `HKCU\Software\Classes\VirtualStore\MACHINE\SOFTWARE\WOW6432Node\Codemasters\Colin McRae Rally 04`
  and that copy wins. Values: `INSTALL_PATH`, `WIDTH`, `HEIGHT`, `LANGUAGE`, `SPEC_SELECTION1-3`,
  `ADAPTER_VID/PID`, ... A hardware re-detection can reset the resolution to 640x480.
- `INSTALL_PATH` is read once, by the call at `0x50283c`. When it is missing the game takes, and records, the default
  `D:\cmr4_pc_data`; with no files there it crashes at `0x524b7a` (texture made from a null pointer).
- Saved controls (`0x41f1f0(player, device)`): the second byte holds the choices of the controls page, bit 0 steering on
  buttons, bit 1 pedals on buttons, bit 2 pedals swapped; then one control per action from byte 4 (12/13 accelerator and
  brake on buttons, 22/23 on axes). `0x4fbf30` sets a new gamepad to pedals on buttons, and `0x4b8d90`, which gives a pressed
  control to an action, refuses an axis there. A device lists its buttons first, then the hats, then the axes.
- Display modes: `0x406680(adapter)` lists the modes of the graphics card, at start and for the options menu, and
  keeps only the 4:3 ones (8:3 and 12:3 too with `MULTIMONITOR`), in a table of 127 entries at `0x619fd0`. With none
  left the game stops with "GraphicsSS_SetupRender Adapter has no modes !". The resolution in use need not be listed.

## Camera and field of view

- The engine is **Vert-**: the horizontal FOV is fixed (1.375 rad = 78.8°) and the vertical
  FOV shrinks with the aspect ratio (about 38° at 3440x1440, 63° at 4:3).
- Projection builder `0x513800` (only caller `0x513900`, current camera in `[0xa93808]`):
  `cot = cos(fov/2)/sin(fov/2)` with `fov = [cam+4]`; `m00 = cot·argX`, `m11 = cot·argY`, where
  the args come from the current viewport (`[[0xae47d0]+0x1c/+0x20]`).
- The camera FOV is chosen at `0x41aa53` from the camera type `[esi*4+0x6397c4]` through the
  jump table `0x41ab30`:
  - per-player value `[esi*4+0x5804c0]` (4 floats, default 1.5, also written at `0x417a6f`);
  - immediate 1.375 at `0x41aa83` (`mov [esp+14h], 3FB00000h`) and at the default case `0x41ab02`;
  - `[0x5804f0]` = 1.375 (aspect mode 0); `[0x5804e8]/[0x5804ec]/[0x5804f4]/[0x5804f8]` are used
    only by the multi-monitor aspect modes 1 and 2 (`0x41eef0` returns the mode);
  - `[esi*0x10f0+0x640420]` for scripted cameras.
- `.rdata 0x56c080` = 1.375, read at `0x4753d9` by another camera.
- Hor+ conversion used by Rewind: `new = 2·atan(tan(old/2)·(W/H)/A)`, where `A` is the aspect
  whose vertical view you want to keep (4/3 keeps the full original vertical FOV).
- The Service Area camera (`0x4ed4e3`) is left alone.

## Viewports

| Function | Address | Notes |
|---|---|---|
| `VP_CREATE()` | `0x535780` | Allocates from a pool of **40** (`0x5357f0`, called once at `0x502e5a`); returns NULL when full and the caller crashes at `0x535791` |
| `VP_DESTROY(vp)` | `0x534fd0` | `ret 4` |
| `VP_SET(vp,x,y,w,h)` | `0x5350b0` | |
| `VP_SETARGS(vp,argX,argY)` | `0x535010` | projection scale factors |
| `VP_GETARGS` / `VP_GETRECT` / `VP_APPLY` | `0x535040` / `0x535190` / `0x5351e0` | |
| `SCREEN_W()` / `SCREEN_H()` | `0x517a90` / `0x517ac0` | |

- `Graphics_Viewports_Initialise` `0x478200` creates `[0x7aff40]` full screen, `[0x7aff44]/[0x7aff48]`
  top/bottom halves, `[0x7aff4c]/[0x7aff50]` left/right halves, `[0x7aff54..60]` quadrants, and
  registers the shutdown `0x477780` (via `0x50bf70`/`0x536e50`), which destroys them at the end
  of the stage.
- `VP_ARGS` `0x477820` sets the args per split mode; `VP_FOR_PLAYER` `0x478040` and
  `RECT_FOR_PLAYER` `0x478150` pick the viewport and HUD rectangle of a player. `[0xa414dc]`
  forces the full-screen viewport.
- The 2-player **vertical** split already exists: it was the Xbox 16:9 layout. The stub `0x406560`
  ("TV mode") always returns 1 (4:3) on PC; 43 call sites use it, most of them for the
  single-player HUD, so only the multiplayer-gated sites should be forced to 2.
- `0x478049 mov edi,1` / `0x478159 mov esi,1` select top/bottom instead of left/right.

## Players and game mode

- `NPLAYERS()` `0x41ef50` returns `[0x651c89]`, copied from the menu value `[0x651c88]`.
- Game mode: `0x41eed0` reads `[0x651c9c]`, `0x41eec0` writes it. 2 = Quick Race.
- Player records: `0x793730 + i·0x5878`, car id at `+0` (`0x465c70(player, car)` sets it,
  `0x465c90(player)` reads it).

## HUD (OSD)

- Virtual space: 640 wide per pane horizontally scaled by `[0xa5dca0]` (screen width / 640) and
  vertically by `[0xa5da14]`.
- `OSD_Main_Initialise` `0x48b0e0` picks the layout index: main layouts `0x597120 + i·0xf4`
  (selected pointer `[0x7e8010]`), multiplayer layouts `0x597400 + i·0xa8` (`[0x7e800c]`).
  Index 2 at `0x597550` is the Xbox vertical-split layout; `Data\Osd\OSD_PAL.ini` names the
  layouts (`OSD_FULLSCREEN_4_3`, `OSD_VERTICAL_SPLIT_16_9`, ...).
- Main layout 0 fields: `+0x00..0x0c` dial start/size (floats), then integers for dial, needle,
  gear, info box, LEDs, speed, time box (`+0x7c..`), split box (`+0x8c..`), progress bar
  (`+0x9c..+0xa8`), co-driver arrow. The float `0x56ced0` (640.0, 38 readers) is the HUD
  reference width.
- Multiplayer layout: `+0x70` progress bar end, `+0x98/+0x9c` and `+0xa0/+0xa4` co-driver arrow
  position for the two arrow-position options (`0x41f4b0`); the arrow is drawn in its own
  viewport `[0x7e824c]`.
- Start countdown: drawn by `0x485d60` with the table `0x596f48` (x = 256, sprite width 88).
- Time box `0x48c002`, split boxes `0x48ba34`/`0x48bb68`, divider bar `0x4743e0`/`0x4744a8`
  (drawn with `0x50f860`), route map enable `[0xa5e6d4]` (read at `0x504478`).

## Per-player state machine

- State machine `0xa41574` (4 slots), callback table `0x5ad678`: `(update, draw)` pairs per
  state. The update dispatcher `0x4f6570` calls `update(machine, player)`.
- "Finished" state: update `0x4d5ee0`, draw `0x4d43a0` (the box with the finishing position,
  strings `1st`/`2nd`/... from the language file). It keeps its timer and fade in **shared**
  globals `0xa414a0/a4` (time), `0xa414d4` (phase), `0xa414ec` (fade), `0xa414f0`, so the first
  player who stops hides the box for everybody else. `0xa414e8` is set externally by `0x4d4390`.
- Box centre at `0x4d43dc`: 320 in full screen, 160 when TV mode says split 16:9.

## Draw distances

- Grass `0x4b3b40`: radius 60 m (`push 42700000h` ×4, fade `fld [0x56af0c]` ×3), zone structs
  `0x818528..0x818568` (0x80 each), far list `0x817368` (12 bytes each), draw function stack
  arrays at `0x4b40c9..0x4b423d`; caps: 170 total (`0x4b3d70`), 150 far (`0x4b4009`), 20 near.
- Objects: distance function `0x4799f0` (single caller `0x47a18c`), tail at `0x479a10`.
- LOD: high→low threshold `[esp+20h]` in `0x47a0e0`, conditional multiply at `0x47a1f4`/`0x47a20b`.
- Instance list `0x7d4a70` (8 bytes each), cap 500 (`cmp 1F4h` at `0x47a2c0`), writes at
  `0x47a2ca/0x47a2d1`, reader `0x47aba8`.

## Cars, classes and Quick Race

- Car code names `0x5c30e8` (id → `XSARA`, `FOCWRC`, `SUB44S`, `P206`, `MITLNCR`, `MGZR`, `CITSAXO`,
  `GOLF`, `PUMA`, `FIATPUNT`, `AUDI`, `6R4`, `LAN037`, `P205T16`, `FORR200`, `MGB`, `CIT2CV`,
  `ESCORT`, `COOPER`, `LANSD`, `FORTRAN`, `MITPAJ`, `SUB22B`).
- Class lists (`0xff`-terminated): 0 = 4WD `0x580768`, 1 = 2WD `0x580760`, 2 = Group B `0x580770`,
  3 = Bonus `0x580778`. `0x41ac20(class)` counts, `0x41ac80(index, class)` returns the car id.
  Ids 11 (6R4) and 18 (Cooper) are in no list and have no data.
- Quick Race start `0x4c4bd0` sets mode 2 and calls `0x41f870(class = 0)` (random car per player)
  and `0x41f810` (random rally and stage); "next random stage" repeats both at `0x4d4e3d`.
- RNG: `0x53e620(0)` = Mersenne Twister (`0x53e370`) & mask; CRT `rand` is `0x5411ee`.

## Unlocks and secrets

- `IsCarUnlocked` `0x50e3b0`, `IsStageUnlocked(country, stage)` `0x50e3f0`, `IsCountryUnlocked`
  `0x50e670`.
- Secrets: unlocked mask `[0x651cac]` (set by `0x509c10`), enabled mask `[0x651ca8]` (`0x509c40`),
  check `0x509ca0`; indices 0 Group B, 1 all cars, 2 all tracks, 3 expert, 5 tests, 6 mirror.
  Codes are derived from the access number by `0x509d70`.

## Network play

- The game has complete network play for 8 players on GameSpy libraries: QR2 (a match describes
  itself), server browsing (the lists) and GT2 (reliable UDP), all over WSOCK32, imported by ordinal.
- `[0xa41e80]` is the kind of match: 0 local network, 1 Internet, 2 fixed server. The host uses one
  UDP socket for the game and for QR2, port 30000 unless changed (`[0xa41b80]`). A joiner opens two,
  one to ask and one to play, on ports chosen by Windows.
- Command line, read at `0x5019f0` and used from `0x5030d8`: `-HOST`, `-HOSTNAME` (23 characters),
  `-NAME` (15), `-PORT`, `-PASSWORD` (15), `-JOIN address` (15). In names anything but letters,
  digits, spaces and full stops becomes `_`. With `-JOIN`, `-PORT` is the port that answers questions;
  the port of the game comes in the answer (`hostport`).
- The fixed server address is read with `inet_addr` (`0x5510ae`). The field takes the characters of
  the string at `[0x5a85b8]`, by default `0123456789.`.
- GameSpy names: `cmr4pc.master.gamespy.com` (UDP 27900, registers a match) and
  `cmr4pc.ms9.gamespy.com` (TCP 28910, the list). Game name `cmr4pc`.
- The list and its details use the numbers of an answer without checking them: `numplayers` and
  `maxplayers` are printed with `%2i/%i` in a small buffer (`0x4cbc7a`), `gametype`, `cartype`,
  `damage`, `ranking`, `rally` and the digits of `stages` are indices into tables. The answers to the
  game's own questions carry no names, only values in the order asked, but everything is read through
  `0x550614` (server, key, default): `src/core/features/answers.cpp` cleans the values there.
- Lobbies: Rewind gives every remote player an address of 127.77.0.x on this PC and carries the
  datagrams to the other side itself (`src/core/net`), so the game's network code is untouched.

## Language files

`Data\Strings\*.Lng`: `"LANG"`, version, count at `+8`, then `count` offsets relative to the
end of the table, then zero-terminated strings. The id is the index (e.g. `0x4d4` = `1st`,
`0x29c` = `1ST PLACE`, `0x390` = `Rally Results`). The game fetches strings with `0x5375b0(id)`.

## Track files and textures

- A stage is `Data\Tracks\<country>\<stage>` with `.BGX` (geometry and data), `.TBF` (textures),
  `.PFX` (people and effects), `.CAM`. All three big ones are `BIGF` containers (`Source\Common\BigFile.cpp`):
  `"BIGF"`, count, header size (rounded up to the alignment), alignment `0x40`, 20 signature bytes,
  then 24-byte entries: `name[16]`, size, offset from the end of the header. Data is padded with `?`.
  `tools/hd/bigf.py` reads and writes them; rewriting any original `.TBF` gives the same bytes.
- A `.TBF` holds plain DDS files with mip chains: 5032 distinct textures over all stages, DXT1
  (3822), DXT5 (1126), DXT3 (84), mostly 128 or 256 px, 82 at 512, one at 1024. Names are shared by
  the stages of a country. Prefixes: `T_`/`TDN_`/`RD_` road, `GR_`/`HF_`/`MD_` ground, `BK_` rock,
  `TRE_`/`TRS_` trees, `BSH_`/`HDG_` bushes, `SL_`/`FL_` per-stage maps, `CS_` service area.
- The game opens them with `CreateFileA` (the `.tbf` path is built at `0x50c430`, `.bgx` at
  `0x50c3d0`, from `\data\tracks\%s\`). Rewind hooks that import to serve files from `Rewind\HD`.
- Texture upload `0x524830` (called from `0x524e20`) copies each mip level using the width and
  height of the Direct3D surface it locked, `(w/4)·(h/4)` blocks of 8 or 16 bytes for DXT, so the
  size of a texture is not fixed by the code.

## Memory

- The game allocates everything from one block taken at start: `0x5365b0` (called once from
  `0x5027ea`) gets its parameters from `0x5364e0` and the size from the immediate at `0x5027df`,
  `mov [esp+120h], 5500000h` (85 MiB). Allocator `0x535e90`, free `0x536290`; the largest
  request it accepts is `[0xae48ac]`.
- Stage files are read whole into that block by `0x50b9e0` (open `0x5026d0`, allocate, read
  `0x515d60`). The result is not checked: when the allocation fails the next use of the buffer
  (`0x536bf0`, which tests the `BIGF` magic) crashes at `0x536bf4`. A 58 MB `.TBF` does this, so
  Rewind enlarges the block by what the files of `Rewind\HD` need.
