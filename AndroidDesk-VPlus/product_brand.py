"""Use the product label on external Android surfaces without changing upstream credits."""
from pathlib import Path
import re

# Only strings about this app. Project names in attributions, sponsorship,
# privacy policy, remote services and external documentation remain untouched.
APP_STRINGS = frozenset("""
    accessibility_service_label notification_channel_desc title_about_mode title_about_us
    title_special_key_map title_background_stream_behavior summary_check_for_updates
    crash_report_dialog_title crash_report_subject message_decoding_error addpc_fail_vpn
    sunshine_webui_ssl_warning_msg summary_language_list summary_checkbox_usb_bind_all
    summary_checkbox_resume_stream summary_checkbox_swap_quit_and_disconnect
    summary_checkbox_enable_audiofx summary_checkbox_enable_spatializer
    summary_dualsense_output_mode summary_config_sync_auto_snapshot
    message_config_sync_backup_password_export message_config_sync_backup_password_external
    title_config_sync_restart_required message_config_sync_restart_required
    message_config_sync_restart_required_with_failures message_enable_external_config_sync
    easytier_auto_start easytier_tile_needs_consent easytier_tile_unavailable
    network_quality_no_stable_recommendation
""".split())

def apply_brand(tree: Path):
    app=tree/'app'
    main=app/'src/main'
    label=re.search(r'^def audioHapticsAppLabel = "([^"]+)"$',(app/'build.gradle').read_text('utf8'),re.M)
    if not label:
        raise ValueError('No product display name')
    service=main/'java/com/limelight/services/StreamNotificationService.kt'
    before=b'val title = "Moonlight-V+"'
    after=b'val title = getString(R.string.app_label)'
    raw=service.read_bytes()
    if raw.count(before)+raw.count(after)!=1:
        raise ValueError('Unexpected stream notification source')
    service.write_bytes(raw.replace(before,after))

    def rename(item):
        if item[2] not in APP_STRINGS:
            return item[0]
        name=re.sub(r'Moonlight(?:[ -]V\+)?',label[1],item[3])
        return item[1]+name+item[4]

    for path in (main/'res').glob('values*/strings.xml'):
        body=path.read_bytes().decode('utf8')
        result=re.sub(r'(<string name="([^"]+)"[^>]*>)(.*?)(</string>)',rename,body,flags=re.S)
        if body!=result:
            path.write_bytes(result.encode('utf8'))
