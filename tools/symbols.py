"""Addresses CMR04 Rewind needs, as found in the reference executable.

Each entry becomes a signature (tools/sigmaker.py -> src/core/signatures.inc):
  Code  : the address itself is code (patch site or function entry); `ref` must start an instruction
  Abs32 : a data address read from the instruction at `at` (operand = ref + addend)
  Rel32 : the destination of the call/jmp at `at`
Names: fn_ function entry, site_ patch site, g_ global data, t_ table.
Nearby patch sites are reached from one anchor plus a fixed distance; the features check the
original bytes at every site, so a different build fails cleanly instead of being patched blindly.
"""


def S(name, kind, ref, at=None, addend=0, wild=None):
    """wild=(offset, length): bytes of a Code site that Rewind rewrites, left out of the pattern
    so an executable already modified there is still recognised."""
    return dict(name=name, kind=kind, ref=ref, at=at, addend=addend, wild=wild)


SYMBOLS = [
    # ---- engine functions called from code caves ----
    S('fn_nplayers', 'Rel32', 0x41ef50, at=0x4743e3),       # NPLAYERS(): players in the current race
    S('fn_tvmode', 'Rel32', 0x406560, at=0x47442d),         # Xbox "TV mode" stub, 1 on PC
    S('fn_screen_w', 'Rel32', 0x517a90, at=0x474410),
    S('fn_screen_h', 'Rel32', 0x517ac0, at=0x47441a),
    S('fn_vp_create', 'Rel32', 0x535780, at=0x478201),
    S('fn_vp_set', 'Rel32', 0x5350b0, at=0x478221),
    S('fn_vp_setargs', 'Rel32', 0x535010, at=0x477aef),
    S('fn_vp_destroy', 'Code', 0x534fd0),
    S('fn_draw_quad', 'Rel32', 0x50f860, at=0x474542),      # draws the split-screen divider
    S('fn_rng', 'Rel32', 0x53e620, at=0x41f893),            # Mersenne Twister & mask

    # ---- camera / field of view ----
    S('site_fov_imm_a', 'Code', 0x41aa83, wild=(4, 4)),     # mov [esp+14h], 1.375 (aspect mode 0)
    S('site_fov_imm_b', 'Code', 0x41ab02, wild=(4, 4)),     # mov [esp+14h], 1.375 (default camera)
    S('g_fov_table', 'Abs32', 0x5804f0, at=0x41aacf),       # 1.375 (aspect mode 0)
    S('g_fov_player', 'Abs32', 0x5804c0, at=0x41aa6a),      # 4 x 1.5 per player
    S('g_fov_alt', 'Abs32', 0x56c080, at=0x4753d9),         # 1.375

    # ---- HUD ----
    S('g_hud_width', 'Abs32', 0x56ced0, at=0x468823),       # 640.0 reference width of HUD sprites/text
    S('g_pixel_scale_x', 'Abs32', 0xa5dca0, at=0x4e430c),   # screen width / 640
    S('t_layout_main', 'Abs32', 0x597120, at=0x48b14e),     # single-player HUD layouts, 0xf4 each
    S('t_layout_mp', 'Abs32', 0x597400, at=0x48b154),       # multiplayer HUD layouts, 0xa8 each
    S('fn_osd_init', 'Code', 0x48b0e0),                     # OSD_Main_Initialise: picks the layouts
    S('fn_text_draw', 'Code', 0x50af70),                    # draws a string (pen in 640-wide units)
    S('fn_text_width', 'Code', 0x50ab50),                   # width of a string
    S('fn_glyph_add', 'Code', 0x50adb0),                    # queues one character quad
    S('fn_tex_width', 'Code', 0x523650),                    # width of a texture, in texels
    S('fn_tex_height', 'Code', 0x523660),                   # height of a texture, in texels
    S('site_dds_reader', 'Code', 0x5152b2),                 # push 'DDS '; push <reader>: registers the DDS reader

    # ---- draw distances ----
    S('fn_grass', 'Code', 0x4b3b40),                        # grass placement and drawing
    S('g_grass_zones', 'Abs32', 0x818528, at=0x4b3d49),
    S('g_grass_far', 'Abs32', 0x817368, at=0x4b4028),
    S('g_grass_fade', 'Abs32', 0x56af0c, at=0x4b3f5b),
    S('fn_obj_distance', 'Code', 0x4799f0),                 # distance used for object LOD
    S('fn_lod', 'Code', 0x47a0e0),                          # LOD selection, instance list writer
    S('site_inst_reader', 'Code', 0x47aba8, wild=(1, 4)),   # mov ebx, instance list
    S('g_inst_list', 'Abs32', 0x7d4a70, at=0x47aba8),

    # ---- viewports and split screen ----
    S('fn_vp_shutdown', 'Code', 0x477780),
    S('fn_vp_args', 'Code', 0x477820),
    S('fn_vp_for_player', 'Code', 0x478040),
    S('fn_rect_for_player', 'Code', 0x478150),
    S('fn_vp_init', 'Code', 0x478200),
    S('g_vp_left', 'Abs32', 0x7aff4c, at=0x478284),
    S('g_vp_right', 'Abs32', 0x7aff50, at=0x4782a9),
    S('g_osd_mp_layout', 'Abs32', 0x7e800c, at=0x48b15f),   # current multiplayer layout pointer
    S('fn_bar', 'Code', 0x4743e0),                          # split-screen divider
    S('g_bar_width', 'Abs32', 0x596e0c, at=0x4744df),
    S('g_half', 'Abs32', 0x56a630, at=0x4744d9),            # 0.5
    S('site_tv_hud_centre', 'Code', 0x4694fc),              # TV mode: HUD elements centred at 160
    S('site_mphud', 'Code', 0x4886e1),                      # TV mode in the multiplayer HUD
    S('site_tv_timebox', 'Code', 0x48c002),                 # TV mode: time box centred
    S('site_tv_splitbox', 'Code', 0x48ba34),                # TV mode: split boxes per player
    S('site_split_boxes', 'Code', 0x48bb68),                # split box x per player
    S('site_map_enable', 'Code', 0x504478, wild=(0, 5)),    # mov eax, [route map enabled]
    S('g_map_enabled', 'Abs32', 0xa5e6d4, at=0x504478),
    S('fn_start_clock', 'Code', 0x485d60),                  # start countdown

    # ---- per-player "finished" state ----
    S('t_states', 'Abs32', 0x5ad678, at=0x4d78e0),          # (update, draw) per state
    S('g_state_machine', 'Abs32', 0xa41574, at=0x4d78ee),   # +4: per player, byte 0 = current state, 1 = next
    S('fn_world_draw', 'Code', 0x4758e0),                   # draws the stage: called by every race state's draw
    S('fn_finish_update', 'Code', 0x4d5ee0),
    S('fn_finish_draw', 'Code', 0x4d43a0),
    S('g_fin_phase', 'Abs32', 0xa414d4, at=0x4d5f0f),
    S('g_fin_fade', 'Abs32', 0xa414ec, at=0x4d5f14),
    S('g_fin_f0', 'Abs32', 0xa414f0, at=0x4d5f19),
    S('g_fin_time', 'Abs32', 0xa414a0, at=0x4d6043),
    S('g_fin_time_hi', 'Abs32', 0xa414a4, at=0x4d6048),

    # ---- unlocks and Quick Race ----
    S('fn_is_car_unlocked', 'Code', 0x50e3b0),
    S('fn_is_stage_unlocked', 'Code', 0x50e3f0),
    S('fn_is_country_unlocked', 'Code', 0x50e670),
    S('fn_qr_cars', 'Code', 0x41f870),                      # random car per player from a class

    # ---- controls ----
    S('fn_ctl_record', 'Code', 0x41f1f0),                   # saved controls of (player, device)
    S('fn_ctl_builder', 'Code', 0x4fb730),                  # saved controls -> per-player action table

    S('site_ctl_assign', 'Code', 0x4b94cb),                 # call: gives the control just pressed to the chosen action
    S('site_ctl_default', 'Code', 0x4fbfac),                # call: default controls of a device never set up
    S('g_ctl_device', 'Abs32', 0x6f8e44, at=0x41f214),      # device each player uses
    S('fn_input_device', 'Code', 0x532e20),                 # device number -> its record

    # ---- cameras and HUD ----
    S('t_chase_offsets', 'Abs32', 0x57ffc0, at=0x416290, addend=0x24),  # 12 x (x, height, -distance)
    S('g_draw_osd', 'Abs32', 0x596a2c, at=0x4762f6),         # render switch: HUD, route map, start clock
    S('fn_hud_speedo', 'Code', 0x4871a0),                   # speedometer (ret 8)
    S('fn_hud_time', 'Code', 0x48bfe0),                     # time / split boxes (ret 0Ch)
    S('fn_hud_bar', 'Code', 0x48db20),                      # stage progress bar (ret 8)
    S('fn_hud_notes', 'Code', 0x489aa0),                    # co-driver pace note box (ret 8)

    # ---- quitting ----
    S('g_quit', 'Abs32', 0xa5dec0, at=0x4c54e0),            # set by the menu's Quit; the main loop then shuts down
    S('g_restart', 'Abs32', 0xa5dec4, at=0x4d1ab4),         # non-zero: restart instead of quitting

    # ---- network ----
    S('g_net_mode', 'Abs32', 0xa41e80, at=0x4dc5b0),        # 0 LAN, 1 Internet, 2 fixed server
    S('fn_server_value', 'Code', 0x550614),                 # text of a value of a server (server, key, default)
    S('g_address_letters', 'Abs32', 0x5a85b8, at=0x4caec3), # characters the "fixed server" field takes

    # ---- display modes ----
    S('fn_mode_list', 'Code', 0x406680),                    # lists the display modes of an adapter, 4:3 only

    # ---- folder of the game ----
    S('site_install_path', 'Code', 0x50283c),               # call: reads INSTALL_PATH, or the developers' folder

    # ---- memory ----
    S('site_heap_size', 'Code', 0x5027df, wild=(7, 4)),     # mov [esp+120h], 5500000h: size of the game's memory arena
]
