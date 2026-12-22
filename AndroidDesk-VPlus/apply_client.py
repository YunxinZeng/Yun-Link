# SPDX-License-Identifier: GPL-3.0-only
# 2026-12-16 AndroidDesk. Apply only to the AndroidDesk integration tree.
from pathlib import Path
import shutil
def apply(dst):
    root=Path(__file__).resolve().parent
    main=dst/'app/src/main'
    java=main/'java'
    v=java/'com/limelight'
    from product_brand import apply_brand
    apply_brand(dst)
    # Direct migration sources remain on disk for comparison only.
    for f in (*root.glob("Desk*.kt"), *root.glob("Dock*.kt")):
        if f.name not in {"DeskDirectOptions.kt","DeskCodec.kt","DeskTouch.kt"}:
            shutil.copyfile(f,v/f.name)
    # Explicitly started, shell-only companion, compiled into the signed APK.
    bridge=java/'dev/yunlink/dock'
    bridge.mkdir(parents=True,exist_ok=True)
    for f in (root/'dock-bridge').glob('*.java'):
        shutil.copyfile(f,bridge/f.name)
    (dst/'app/libs').mkdir(exist_ok=True)
    def patch(path,*pairs):
        s=path.read_text('utf8')
        for a,b in pairs:
            if s.count(a)!=1:raise ValueError(a)
            s=s.replace(a,b)
        path.write_text(s,encoding='utf8',newline='\n')
    patch(v/'Game.kt',('    override fun onPerfUpdateV(performanceInfo: PerformanceInfo) {','''    // AndroidDesk, 2026-12-16: aggregate non-identifying performance measurements.
    private val deskSession = DeskSession()
    override fun onPerfUpdateV(performanceInfo: PerformanceInfo) {
        deskSession.observe(this,performanceInfo)'''))
    patch(v/'nvstream/http/NvHTTP.kt',
        ('LimeLog.info("${getCompleteUrl(baseUrl, path, query, displayName)} -> $respString")','LimeLog.info("AndroidDesk host response received")'),
        ('LimeLog.warning("${getCompleteUrl(baseUrl, path, query, displayName)} -> ${e.message}")\n                e.printStackTrace()','LimeLog.warning("AndroidDesk host request failed")'),
        ('LimeLog.warning("${request.url} -> TLS handshake failed; rebuilding HTTP client and retrying once")','LimeLog.warning("TLS handshake failed; rebuilding HTTP client and retrying once")'),
        ('if (verbose) LimeLog.info("$url -> $body")','if (verbose) LimeLog.info("AndroidDesk host reply received")'))
    from settings_port import adapt
    adapt(v,patch)
    # Scope discovery and saved endpoints to this product. Never poll a previous lab database.
    for agent in ("NsdManagerDiscoveryAgent.kt","JmDNSDiscoveryAgent.kt"):
        p=v/"nvstream/mdns"/agent
        patch(p,("_nvstream._tcp","_androiddesk._tcp"))
    patch(v/"computers/ComputerDatabaseHelper.kt",*((f'"computers{suffix}.db"',f'"desk_hosts{suffix}.db"') for suffix in ("","2","3","4")))
    patch(v/"utils/ConfigurationSyncManager.kt",('"computers.db"','"desk_hosts.db"'))
    # The stream activity retains the V+ lifecycle, surface and session engine.
    game=v/'Game.kt'
    s=game.read_text('utf8')
    patch(game,('import com.limelight.utils.FullscreenProgressOverlay\n',''),
          ('var progressOverlay: FullscreenProgressOverlay?', 'var progressOverlay: DeskConnection?'),
          (s[s.index('        progressOverlay = FullscreenProgressOverlay'):s.index('    /** Shared keyboard-event listener')],
           '        StreamReconnectBackdrop.consume()\n        progressOverlay = DeskConnection(this).also { it.show() }\n    }\n\n'))
    cb=v/'ConnectionCallbackHandler.kt'
    s=cb.read_text('utf8')
    # LAN diagnostics stay local unless external network checks are explicitly enabled.
    probe='MoonBridge.testClientConnectivity(\n            ServerHelper.CONNECTION_TEST_SERVER, 443, portFlags\n        )'
    assert s.count(probe)==2
    cb.write_text(s.replace(probe,'if (game.getSharedPreferences("desk",0).getBoolean("externalNetworkTest",false)) '+probe+' else MoonBridge.ML_TEST_RESULT_INCONCLUSIVE'),'utf8')
    patch(cb,(s[s.index('            game.progressOverlay?.setMessage('):s.index('    fun stageComplete(')],'        }\n    }\n\n'),
          ('Dialog.displayDialog(\n                    game, game.resources.getString(R.string.conn_error_title),\n                    dialogText, true\n                )','DeskConnection.failed(game,connection.deskStartError ?: dialogText,errorCode)'),
          ('Dialog.displayDialog(\n                        game, game.resources.getString(R.string.conn_terminated_title),\n                        finalMessage, true\n                    )','DeskConnection.failed(game,finalMessage)'))
    patch(v/'nvstream/NvConnection.kt', ('        return MoonBridge.startConnection(','''        if (com.limelight.BuildConfig.DEBUG) android.util.Log.i("DeskHandshake",
            "JNI ${context.negotiatedWidth}x${context.negotiatedHeight} fps=${context.streamConfig.refreshRate} kbps=${context.streamConfig.bitrate}")
        return MoonBridge.startConnection('''))
    # Never pass an empty codec mask to LiStartConnection (native assertion).
    field = '        context.serverCodecModeSupport = h.getServerCodecModeSupport(serverInfo).toInt()'
    patch(v/'nvstream/NvConnection.kt',(field,field + """
        if (context.serverCodecModeSupport == 0) {
            deskStartError="电脑没有报告可用编码器，请检查显卡和驱动后重新开启连接。"
            return false
        }"""))
    patch(v/'nvstream/NvConnection.kt',('        context.serverCodecModeSupport = h.getServerCodecModeSupport(serverInfo).toInt()', '        deskStartError=null\n'+field),
          ('    private val context: ConnectionContext = ConnectionContext()', '    @Volatile var deskStartError:String?=null\n        private set\n    private val context: ConnectionContext = ConnectionContext()'))
    patch(cb,('''                        overlay.dismiss()
                        game.progressOverlay = null''','''                        overlay.delayed()'''),
              ('DeskConnection.failed(game,finalMessage)','DeskConnection.failed(game,finalMessage,errorCode)'))
    patch(game,('''                    streamView.postDelayed({
                        progressOverlay?.dismiss()''','''                    streamView.postDelayed({
                        if (destroying || isFinishing || decoderRenderer !== newRenderer) return@postDelayed
                        DeskConnection.attachControls(this) { showGameMenuDialog(null) }
                        progressOverlay?.dismiss()'''))
    audio=v/'binding/audio/AndroidAudioRenderer.kt'
    patch(audio,('    private var track: AudioTrack? = null','''    private var deskPcm = 0L
    private var deskSignal = 0L
    private var deskLog = 0L
    private var track: AudioTrack? = null'''),
        ('        val writtenSamples = currentTrack.write(audioData, 0, audioData.size)','''        val writtenSamples = currentTrack.write(audioData, 0, audioData.size)
        if (com.limelight.BuildConfig.DEBUG && writtenSamples > 0) {
            deskPcm += writtenSamples
            if ((0 until writtenSamples).any { kotlin.math.abs(audioData[it].toInt()) > 10 }) deskSignal++
            val now=android.os.SystemClock.elapsedRealtime()
            if (now-deskLog>=1000) {
                deskLog=now
                android.util.Log.i("DeskSound","samples=$deskPcm signalBlocks=$deskSignal head=" +
                    currentTrack.playbackHeadPosition+" hz="+savedSampleRate+" ch="+savedChannelCount)
            }
        }'''))
    patch(v/'binding/video/MediaCodecDecoderRenderer.kt',
        ('    private var firstFrameDelivered = false','''    private var deskFrames = 0L
    private val deskOutputs = java.util.concurrent.atomic.AtomicLong()
    private var deskNs = 0L
    private var firstFrameDelivered = false'''),
        ('            videoDecoder!!.setOnFrameRenderedListener({ codec, presentationTimeUs, renderTimeNanos ->','''            videoDecoder!!.setOnFrameRenderedListener({ codec, presentationTimeUs, renderTimeNanos ->
                if (com.limelight.BuildConfig.DEBUG && codec===videoDecoder) {
                    deskFrames++
                    val observed=android.os.SystemClock.elapsedRealtimeNanos()
                    if (deskNs==0L || observed-deskNs>=1000000000L) {
                        android.util.Log.i("DeskScreen","frames=$deskFrames outputs=$deskOutputs clock=$observed ns=$renderTimeNanos")
                        deskNs=observed
                    }
                }'''))
    from source_boundary import apply_boundary
    apply_boundary(dst,v)
    decoder=v/'binding/video/MediaCodecDecoderRenderer.kt'
    code=decoder.read_text('utf8')
    output='hdr10PlusOutputObserver.observeOutput('
    if code.count(output)!=3:raise ValueError('V+ decoder output branches changed')
    decoder.write_text(code.replace(output,'if (com.limelight.BuildConfig.DEBUG) deskOutputs.incrementAndGet()\n                '+output),encoding='utf8',newline='\n')
    # Retain V+ metric data, actions, sampling and gestures. Own both visible surfaces.
    hud=v/'perfhud/PerfHudView.kt'
    raw=hud.read_text('utf8')
    labels=raw[raw.index('data class PerfHudStrings'):raw.index('\n}',raw.index('data class PerfHudStrings'))+2]
    hud.write_text('package com.limelight.perfhud\n'+labels+'\n',encoding='utf8',newline='\n')
    owner=v/'PerformanceOverlayManager.kt'
    text=owner.read_text('utf8').replace('import com.limelight.perfhud.PerfHudView\n','')
    if 'PerfHudView' not in text:raise ValueError('V+ HUD binding changed')
    switch=text.index('    private fun createJitterMonitorSwitchRow(): View')
    text=text[:switch]+'''    private fun createJitterMonitorSwitchRow(): View =
        deskJitterControl(activity,prefConfig.enableJitterMonitor,::setJitterMonitorEnabled)

'''+text[text.index('    private fun setJitterMonitorEnabled',switch):]
    info=v/'perfhud/PerfHudInfoSheets.kt'
    patch(info,('fpsLiveBlocks() + PerfHudSheetText.parse(activity.getString(R.string.perf_hud_fps_info))',
        'fpsLiveBlocks() + PerfHudSheetText.parse(com.limelight.deskFpsGuide)'))
    owner.write_text(text.replace('PerfHudView','DeskHud'),encoding='utf8',newline='\n')
    patch(main/'res/layout/activity_game.xml',('com.limelight.perfhud.PerfHudView','com.limelight.DeskHud'))
    sheet=v/'perfhud/PerfHudSheet.kt'
    spec=sheet.read_text('utf8').split('    private var current: Dialog?')[0]
    sheet.write_text(spec+'''    private var current: Dialog? = null
    fun dismiss(){current?.dismiss();current=null}
    fun show(spec:Spec,anchor:View?){
        dismiss()
        current=com.limelight.readingDetails(activity,spec).also{it.show()}
    }
    class ChainBarView(context:android.content.Context,segments:List<ChainSegment>):
        com.limelight.DeskTiming(context,segments)
}
''',encoding='utf8',newline='\n')
