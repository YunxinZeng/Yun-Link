"""Run an existing AndroidDesk test harness via Android Instrumentation. Never targets production packages."""
from pathlib import Path
import subprocess as sp,os,sys,json,time,hashlib,shutil
cases="""checkbox_adaptive_bitrate:EnableAdaptiveBitrate
checkbox_enable_hdr:EnableHdr
checkbox_full_range:FullRange
checkbox_reverse_resolution:ReverseResolution:settings_picture_layout
checkbox_rotable_screen:RotableScreen
checkbox_enable_pip:EnablePip
checkbox_reduce_refresh_rate:ReduceRefreshRate
checkbox_enable_audiofx:EnableAudioFx
checkbox_enable_spatializer:EnableSpatializer
checkbox_multi_controller:MultiController:settings_gamepad
checkbox_combine_joycons:CombineJoyCons:settings_gamepad
checkbox_gamepad_motion_sensors:GamepadMotionSensors:settings_gamepad
checkbox_mouse_nav_buttons:MouseNavButtons:settings_input
checkbox_absolute_mouse_mode:AbsoluteMouseMode:settings_input
checkbox_touchscreen_trackpad:TouchscreenTrackpad:settings_input
checkbox_enable_esc_menu:EnableEscMenu:settings_input
checkbox_enable_sops:EnableSops
checkbox_host_audio:PlayHostAudio
checkbox_swap_quit_and_disconnect:SwapQuitAndDisconnect
checkbox_lock_screen_after_disconnect:LockScreenAfterDisconnect
checkbox_clipboard_sync_text:EnableClipboardSyncText
checkbox_clipboard_sync_image:EnableClipboardSyncImage
checkbox_enable_stun:EnableStun
checkbox_enable_perf_overlay:EnablePerfOverlay:settings_performance_overlay
checkbox_disable_warnings:DisableWarnings"""
def run(*args,**kw):
 return sp.check_output([str(x) for x in args],timeout=125,**kw)
def main():
 serial,scratch=sys.argv[1:3]
 lab=Path(scratch).absolute()/'desk'
 target='dev.androiddesk.client.parity'
 pkg='dev.androiddesk.probe.desk'
 lab.mkdir(parents=True,exist_ok=True)
 def adb(*a):return run('adb','-s',serial,*a)
 for phase in ('write','read'):
  adb('shell','am','force-stop',target)
  command=['shell','am','instrument','-w','-e','phase',phase,'-e','cases',','.join(cases.splitlines()),pkg+'/dev.androiddesk.qa.DeskProbe']
  answer=adb(*command).decode();print(answer,flush=True)
  if 'INSTRUMENTATION_CODE: -1' not in answer:raise RuntimeError('instrumentation failed')
  out=adb('exec-out','run-as',target,'cat','files/parity-test.json')
  data=json.loads(out)
  (lab/(phase+'.json')).write_bytes(out)
  print(phase,len(data['settings']),data['navigation'],[(k,v.get('status')) for k,v in data['checks'].items() if v.get('status')!='changed'],flush=True)
 adb('shell','am','force-stop',target)
if __name__=='__main__':main()


