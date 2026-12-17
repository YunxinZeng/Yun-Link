// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

internal val deskSections = linkedMapOf(
    "串流质量" to linkedMapOf(
        "画面与刷新率" to "list_resolution list_fps checkbox_reverse_resolution".split(" "),
        "传输带宽" to "seekbar_bitrate_kbps checkbox_adaptive_bitrate list_abr_mode".split(" "),
        "编码与动态范围" to "video_format checkbox_enable_hdr list_hdr_mode".split(" "),
        "缩放与纠错" to "seekbar_resolutions_scale list_fec_mode seekbar_fec_percentage".split(" "),
    ),
    "显示与性能" to linkedMapOf(
        "屏幕与窗口" to "use_external_display list_screen_combination_mode checkbox_stretch_video checkbox_rotable_screen list_screen_position seekbar_screen_offset_x seekbar_screen_offset_y checkbox_enable_pip".split(" "),
        "色彩与亮度" to "checkbox_full_range checkbox_enable_hdr_high_brightness checkbox_hdr_brightness_override seekbar_hdr_peak_brightness_nits".split(" "),
        "解码与帧调度" to "frame_pacing decoder_input_buffer_mode list_hevc_low_latency_mode checkbox_enable_host_cadence_precise_sync checkbox_reduce_refresh_rate seekbar_output_buffer_queue_limit checkbox_force_mtk_max_operating_rate".split(" "),
        "帧生成" to "pref_framegen_pick_lossless_dll pref_framegen_selftest checkbox_framegen_enabled checkbox_framegen_adaptive_enabled list_framegen_quality_preset seekbar_framegen_internal_width seekbar_framegen_slow_threshold_ms checkbox_framegen_present_real_first".split(" "),
    ),
    "触控与键鼠" to linkedMapOf(
        "触控与手势" to "list_native_mouse_mode_preset checkbox_enable_enhanced_touch checkbox_enhanced_touch_on_which_side enhanced_touch_zone_divider pointer_velocity_factor seekbar_flat_region_pixels checkbox_touchscreen_trackpad checkbox_screen_ds5_single_tap_to_click pref_enable_double_click_drag seekbar_double_tap_time_threshold checkbox_sync_touch_event_with_display".split(" "),
        "鼠标与触控板" to "checkbox_optimize_hardware_touchpad seekbar_hardware_touchpad_pointer_speed checkbox_mouse_nav_buttons checkbox_absolute_mouse_mode checkbox_absolute_mouse_lock list_mouse_axis_correction checkbox_mouse_middle checkbox_mouse_wheel".split(" "),
        "键盘与输入法" to "checkbox_enable_esc_menu list_esc_menu_key checkbox_touch_keyboard_auto_invoke checkbox_remote_ime_auto_show checkbox_enable_keyboard_toggle_in_native_touch seekbar_keyboard_toggle_fingers_native_touch checkbox_special_key_map checkbox_shizuku_keyboard_accessibility shizuku_keyboard_authorization".split(" "),
    ),
    "手柄与王冠" to linkedMapOf(
        "控制器与映射" to "list_host_gamepad_selection checkbox_multi_controller checkbox_flip_face_buttons stick_calibration seekbar_deadzone controller_mouse_settings checkbox_enable_start_key_menu checkbox_gamepad_touchpad_as_mouse checkbox_combine_joycons checkbox_gamepad_motion_sensors checkbox_gamepad_motion_fallback checkbox_usb_driver checkbox_usb_bind_all".split(" "),
        "震动与触觉" to "list_game_rumble_mode checkbox_native_device_haptics seekbar_vibrate_fallback_strength checkbox_audio_vibration list_audio_vibration_mode list_audio_vibration_scene seekbar_audio_vibration_strength".split(" "),
        "DualSense" to "list_ds5_simulation_mode list_dualsense_output_mode checkbox_dualsense_direct_bluetooth checkbox_dualsense_wireless_bridge checkbox_experimental_haptic_protocols".split(" "),
        "屏幕手柄" to "checkbox_show_onscreen_controls list_osc_layout seekbar_osc_opacity checkbox_only_show_L3R3 checkbox_show_guide_button checkbox_half_height_osc_portrait reset_osc".split(" "),
        "王冠与布局" to "checkbox_show_onscreen_keyboard crown_config_management crown_store_view crown_import_package".split(" "),
    ),
    "音频" to linkedMapOf(
        "声音输出" to "list_audio_config list_audio_codec checkbox_host_audio checkbox_enable_audio_passthrough list_audio_passthrough_buffer checkbox_ac3_iec61937 checkbox_enable_audiofx checkbox_enable_spatializer".split(" "),
        "麦克风回传" to "checkbox_enable_mic list_mic_initial_state list_mic_menu_action_mode checkbox_show_mic_button list_mic_button_position list_mic_icon_color seekbar_mic_bitrate_kbps".split(" "),
        "人声处理" to "list_mic_volume_processing_mode checkbox_mic_volume_processing checkbox_mic_gain seekbar_mic_gain_db checkbox_mic_balance seekbar_mic_balance_target checkbox_mic_voice_enhancement".split(" "),
    ),
    "连接与浮层" to linkedMapOf(
        "后台与断开" to "list_background_stream_behavior list_quit_behavior checkbox_lock_screen_after_disconnect checkbox_swap_quit_and_disconnect checkbox_resume_stream checkbox_extreme_resume checkbox_background_audio checkbox_enable_post_stream_toast".split(" "),
        "主机与共享" to "checkbox_clipboard_sync_text checkbox_clipboard_sync_image checkbox_control_only checkbox_enable_sops checkbox_enable_stun".split(" "),
        "性能监控" to "checkbox_enable_perf_overlay list_perf_overlay_style perf_overlay_display_items perf_overlay_gesture_mode list_perf_overlay_clock_format list_perf_overlay_orientation list_perf_overlay_position seekbar_perf_overlay_bg_opacity".split(" "),
        "会话快捷操作" to "game_menu_cards checkbox_enable_float_ball list_float_ball_position seekbar_float_ball_auto_hide_delay list_float_ball_single_click_action list_float_ball_double_click_action list_float_ball_long_click_action".split(" "),
    ),
    "应用与备份" to linkedMapOf(
        "外观与语言" to "list_languages checkbox_small_icon_mode background_source background_image_url local_image_picker reset_background_image checkbox_disable_warnings".split(" "),
        "配置与同步" to "config_sync_export config_sync_import config_sync_select_directory config_sync_import_external_snapshot checkbox_config_sync_background_sync reset_all_settings".split(" "),
        "帮助与许可" to "documentation_handbook open_source_notices about_us check_for_updates pref_developer_unlock title_privacy_policy checkbox_enable_analytics sponsor_panel title_moonlight_vplus_pc_download".split(" "),
    ),
    "设备检测" to linkedMapOf(
        "诊断工具" to "capability_diagnostic pyrowave_capability_diagnostic controller_diagnostic preference_mic_test".split(" "),
    ),
)
